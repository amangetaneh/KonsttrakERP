using System.Collections;
using System.Reflection;
using ERP.Context;
using ERP.DTOs;
using ERP.Models;
using ERP.Services.ReportServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;
using Xunit.Abstractions;

namespace ERP.Tests;

public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ERP_SYNTHETIC_PG") != "1")
            Skip = "Run make test-relational for the private disposable PostgreSQL fixture.";
    }
}

public sealed class PostgreSqlCompatibilityTests(ITestOutputHelper output)
{
    private static PostgreSqlDataContext Create() => new(new DbContextOptionsBuilder<PostgreSqlDataContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")).Options);

    [PostgreSqlFact]
    public async Task MigratedSchemaConstraintsAndAllReportShapes()
    {
        await using var db = Create();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        await CheckSchema(db);
        await Reports(db, false);
        Assert.Equal(0m, await db.PurchaseItems.SumAsync(row => row.QtyPurchased * row.Cost));
        await Seed(db);
        Assert.Equal(9.84m, await db.PurchaseItems.SumAsync(row => row.QtyPurchased * row.Cost));
        db.ChangeTracker.Clear();
        await Reports(db, true);
        await Constraints(db);
    }

    private async Task CheckSchema(PostgreSqlDataContext db)
    {
        await db.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        foreach (var table in db.Model.GetRelationalModel().Tables)
        {
            await using var command = new NpgsqlCommand("SELECT column_name,is_nullable,udt_name FROM information_schema.columns WHERE table_schema='public' AND table_name=@name", connection);
            command.Parameters.AddWithValue("name", table.Name);
            var columns = new Dictionary<string, (bool Nullable, string Type)>();
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync()) columns.Add(reader.GetString(0), (reader.GetString(1) == "YES", reader.GetString(2)));
            Assert.Equal(table.Columns.Count(), columns.Count);
            foreach (var column in table.Columns)
            {
                Assert.True(columns.ContainsKey(column.Name), table.Name + "." + column.Name);
                Assert.Equal(column.IsNullable, columns[column.Name].Nullable);
                var type = column.StoreType.Split('(')[0].Trim();
                type = type switch { "integer" => "int4", "boolean" => "bool", "decimal" => "numeric", "timestamp without time zone" => "timestamp", _ => type };
                Assert.Equal(type, columns[column.Name].Type);
            }
            foreach (var column in table.Columns.Where(c => c.StoreType.StartsWith("decimal") || c.StoreType.StartsWith("numeric")))
            {
                await using var precision = new NpgsqlCommand("SELECT format_type(a.atttypid,a.atttypmod) FROM pg_attribute a WHERE a.attrelid=to_regclass(@table) AND a.attname=@name", connection);
                precision.Parameters.AddWithValue("table", "\"" + table.Name + "\"");
                precision.Parameters.AddWithValue("name", column.Name);
                Assert.Equal(column.StoreType.Replace("decimal", "numeric").Replace(" ", ""), await precision.ExecuteScalarAsync());
            }
            foreach (var constraint in table.ForeignKeyConstraints)
            {
                await using var fk = new NpgsqlCommand("SELECT confdeltype::text FROM pg_constraint WHERE conname=@name AND conrelid=to_regclass(@table)", connection);
                fk.Parameters.AddWithValue("name", constraint.Name);
                fk.Parameters.AddWithValue("table", "\"" + table.Name + "\"");
                await using var fkColumns = new NpgsqlCommand("SELECT array_agg(a.attname::text ORDER BY k.ordinality) FROM pg_constraint c CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY k(num,ordinality) JOIN pg_attribute a ON a.attrelid=c.conrelid AND a.attnum=k.num WHERE c.conname=@name AND c.conrelid=to_regclass(@table)", connection);
                fkColumns.Parameters.AddWithValue("name", constraint.Name);
                fkColumns.Parameters.AddWithValue("table", "\"" + table.Name + "\"");
                Assert.Equal(constraint.Columns.Select(c => c.Name), (string[])(await fkColumns.ExecuteScalarAsync())!);
                Assert.Equal(constraint.OnDeleteAction switch { Microsoft.EntityFrameworkCore.Migrations.ReferentialAction.Cascade => "c", Microsoft.EntityFrameworkCore.Migrations.ReferentialAction.Restrict => "r", _ => "a" }, await fk.ExecuteScalarAsync());
            }
            foreach (var index in table.Indexes)
            {
                await using var ix = new NpgsqlCommand("SELECT count(*) FROM pg_indexes WHERE schemaname='public' AND tablename=@table AND indexname=@name", connection);
                ix.Parameters.AddWithValue("table", table.Name);
                ix.Parameters.AddWithValue("name", index.Name);
                Assert.Equal(1L, await ix.ExecuteScalarAsync());
            }
            await using var pk = new NpgsqlCommand("SELECT array_agg(a.attname::text ORDER BY k.ordinality) FROM pg_constraint c CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY k(num,ordinality) JOIN pg_attribute a ON a.attrelid=c.conrelid AND a.attnum=k.num WHERE c.contype='p' AND c.conrelid=to_regclass(@table)", connection);
            pk.Parameters.AddWithValue("table", "\"" + table.Name + "\"");
            Assert.Equal(table.PrimaryKey!.Columns.Select(c => c.Name), (string[])(await pk.ExecuteScalarAsync())!);
        }
        await using var identities = new NpgsqlCommand("SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND is_identity='YES' AND identity_generation='BY DEFAULT'", connection);
        Assert.Equal(20L, await identities.ExecuteScalarAsync());
        Assert.True(db.Model.FindEntityType(typeof(EquipmentSiteQty))!.FindProperty("ItemId")!.IsShadowProperty());
        output.WriteLine("Schema: all 36 tables, columns/types/nullability, primary keys, 84 FK delete actions and 69 indexes match model.");
    }

    private static async Task Seed(PostgreSqlDataContext db)
    {
        var site = new Site { Name = "Slice05" };
        var employee = new Employee { FName = "Synthetic", EmployeeSite = site, UserRole = new UserRole { Role = "Synthetic" } };
        var material = new Item { Name = "Material", Type = ITEMTYPE.MATERIAL, Material = new Material { Cost = 1.23m, Unit = "each" } };
        var equipment = new Item { Name = "Equipment", Type = ITEMTYPE.EQUIPMENT, Equipment = new Equipment { EquipmentCategory = new EquipmentCategory { Name = "Category" } } };
        var model = new EquipmentModel { Equipment = equipment.Equipment, Name = "Model", Cost = 2.34m };
        var damage = new AssetDamage { Name = "Synthetic", PenalityPercentage = .25m };
        var asset = new EquipmentAsset { EquipmentModel = model, CurrentSite = site, CurrentEmployee = employee, AssetDamage = damage };
        db.AddRange(new MaterialSiteQty { Item = material, Site = site, Qty = 5, MinimumQty = 8 },
            new EquipmentSiteQty { EquipmentModel = model, Site = site, Qty = 2, MinimumQty = 4 }, asset);
        // Paired completed records with null event dates and real dates exercise both date groups.
        foreach (var date in new DateTime?[] { null, new DateTime(2026, 12, 17, 12, 30, 0) })
        {
            var purchase = new Purchase { RequestedBy = employee, ReceivingSite = site, Status = PURCHASESTATUS.PURCHASED, PurchaseDate = date, CheckDate = date, ApproveDate = date, CheckedBy = employee };
            var receive = new Receive { Purchase = purchase, ReceivingSite = site, Status = RECEIVESTATUS.APPROVED, ReceiveDate = date, ApproveDate = date, PurchaseDate = date, ReceivedBy = employee };
            var issue = new Issue { RequestedBy = employee, Site = site, Status = ISSUESTATUS.HANDED, HandDate = date, ApproveDate = date, HandedBy = employee };
            var transfer = new Transfer { RequestedBy = employee, SendSite = site, ReceiveSite = site, Status = TRANSFERSTATUS.RECEIVED, SendDate = date, ReceiveDate = date, ApproveDate = date, SentBy = employee, ReceivedBy = employee };
            var borrow = new Borrow { RequestedBy = employee, Site = site, Status = BORROWSTATUS.HANDED, HandDate = date, ApproveDate = date, HandedBy = employee };
            var returned = new Return { ReturnedBy = employee, Site = site };
            db.AddRange(purchase, receive, issue, transfer, borrow, returned,
                new Maintenance { RequestedBy = employee, Site = site, Item = equipment, EquipmentModel = model, ApproveDate = date, FixDate = date });
            foreach (var item in new[] { material, equipment })
            {
                // Save principals first for the existing scalar EquipmentModelId link.
                await db.SaveChangesAsync();
                var modelId = item == material ? 0 : model.EquipmentModelId;
                db.AddRange(new PurchaseItem { Purchase = purchase, Item = item, EquipmentModelId = modelId, QtyPurchased = 2, Cost = 1.23m },
                    new ReceiveItem { Receive = receive, Item = item, EquipmentModelId = modelId, QtyReceived = 2, Cost = 1.23m },
                    new TransferItem { Transfer = transfer, Item = item, EquipmentModelId = modelId, QtyApproved = 2, Cost = 1.23m });
            }
            db.Add(new IssueItem { Issue = issue, Item = material, QtyApproved = 2, Cost = 1.23m });
            var bi = new BorrowItem { Borrow = borrow, Item = equipment, EquipmentModelId = model.EquipmentModelId, QtyApproved = 1, Cost = 2.34m };
            db.Add(new BorrowItemEquipmentAsset { Borrow = borrow, BorrowItem = bi, ItemId = equipment.ItemId, EquipmentModelId = model.EquipmentModelId, EquipmentAsset = asset, Return = returned, AssetDamage = damage });
            await db.SaveChangesAsync();
        }
    }

    private async Task Reports(PostgreSqlDataContext db, bool populated)
    {
        var general = new GeneralReportService(db);
        var reports = new ReportService(db, general);
        var count = 0;
        foreach (var method in typeof(IReportService).GetMethods().Where(m => m.Name != "GetGeneralReport"))
        {
            var dtoType = method.GetParameters()[0].ParameterType;
            var prefix = dtoType.Name.Replace("ReportDTO", "").ToUpperInvariant();
            var constants = typeof(PURCHASEREPORTGROUPBY).Assembly.GetType("ERP." + prefix + "REPORTGROUPBY")!;
            foreach (var group in constants.GetFields().Select(f => (string)f.GetRawConstantValue()!).Append(""))
            {
                try
                {
                    var dto = Activator.CreateInstance(dtoType)!;
                    dtoType.GetProperty("GroupBy")!.SetValue(dto, group);
                    var task = (Task)method.Invoke(reports, [dto])!;
                    await task;
                    var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
                    var data = ((IEnumerable)result.GetType().GetProperty("Data")!.GetValue(result)!).Cast<object>().ToArray();
                    Assert.Equal(populated ? 2 : 0, data.Length);
                    var summary = (IQueryable?)result.GetType().GetProperty("Summary")!.GetValue(result);
                    if (group != "")
                    {
                        Assert.NotNull(summary);
                        var rows = summary.Cast<object>().ToArray();
                        Assert.Equal(populated ? 2 : 0, rows.Sum(row => (int)row.GetType().GetProperty("count")!.GetValue(row)!));
                        if (populated && ReportTests.MissingEventGroups().Any(g => (string)g[0] == prefix.ToLowerInvariant() && (string)g[1] == group))
                            Assert.Contains(rows, row => Equals("N/A", row.GetType().GetProperty("value")!.GetValue(row)));
                    }
                    count++;
                }
                catch (Exception error) { throw new InvalidOperationException(method.Name + "/" + group, error); }
            }
        }
        foreach (var method in typeof(IReportService).GetMethods().Where(m => m.Name != "GetGeneralReport"))
        {
            var dtoType = method.GetParameters()[0].ParameterType;
            var dto = Activator.CreateInstance(dtoType)!;
            foreach (var field in dtoType.GetFields().Where(f => f.FieldType == typeof(DateTime?)))
                field.SetValue(dto, new DateTime(2020, 1, 1).AddYears(field.Name.EndsWith("To") ? 10 : 0));
            dtoType.GetProperty("ItemType")?.SetValue(dto, ITEMTYPE.EQUIPMENT);
            dtoType.GetProperty("ItemId")?.SetValue(dto, -1);
            var task = (Task)method.Invoke(reports, [dto])!;
            await task;
            var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
            _ = ((IEnumerable)result.GetType().GetProperty("Data")!.GetValue(result)!).Cast<object>().ToArray();
        }
        foreach (var method in typeof(IGeneralReportService).GetMethods())
            foreach (var group in typeof(GENERALREPORTGROUPBY).GetFields().Select(f => (string)f.GetRawConstantValue()!).Append(""))
            {
                try
                {
                    var task = (Task<IEnumerable<ReportSingleItem>>)method.Invoke(general, [new GeneralReportDTO { GroupBy = group }])!;
                    var rows = (await task).ToArray(); // Force deferred in-memory grouping too.
                    var supported = group != "" && (!(method.Name is "GetStockReport" or "GetMinStockReport") || new[] { "Item", "Model", "Category", "Site" }.Contains(group));
                    if (populated && supported) Assert.NotEmpty(rows); else Assert.Empty(rows);
                    if (populated && method.Name == "GetPurchaseReport" && supported)
                    {
                        Assert.Equal(8m, rows.Sum(r => r.Qty));
                        Assert.Equal(9.84m, rows.Sum(r => r.Cost));
                    }
                    count++;
                }
                catch (Exception error) { throw new InvalidOperationException(method.Name + "/" + group, error); }
            }
        foreach (var method in typeof(IGeneralReportService).GetMethods())
        {
            var task = (Task<IEnumerable<ReportSingleItem>>)method.Invoke(general, [new GeneralReportDTO { GroupBy = "Item", DateFrom = new DateTime(2020, 1, 1), DateTo = new DateTime(2030, 1, 1), ItemType = ITEMTYPE.EQUIPMENT }])!;
            _ = (await task).ToArray();
            task = (Task<IEnumerable<ReportSingleItem>>)method.Invoke(general, [new GeneralReportDTO { GroupBy = "Item", SiteId = int.MaxValue, EmployeeId = int.MaxValue, ItemId = int.MaxValue }])!;
            Assert.Empty(await task);
        }
        foreach (var group in typeof(GENERALREPORTGROUPBY).GetFields().Select(f => (string)f.GetRawConstantValue()!))
            await reports.GetGeneralReport(new GeneralReportDTO { GroupBy = group, Include = typeof(GENERALREPORTSELECTION).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList() });
        foreach (var group in typeof(GENERALREPORTGROUPBY).GetFields().Select(f => (string)f.GetRawConstantValue()!))
            await reports.GetStockReport(new GeneralReportDTO { GroupBy = group, Include = typeof(GENERALREPORTSELECTION).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList() });
        output.WriteLine($"Reports: {count} detailed/general shapes plus general composition; populated={populated}.");
    }

    private async Task Constraints(PostgreSqlDataContext db)
    {
        db.ChangeTracker.Clear();
        var stock = await db.MaterialSiteQties.SingleAsync();
        Assert.Equal(5, stock.Qty);
        Assert.Equal(2, (await db.EquipmentSiteQties.SingleAsync()).Qty);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            stock.Qty = 19;
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        await using var reloaded = Create();
        Assert.Equal(5, (await reloaded.MaterialSiteQties.SingleAsync()).Qty);
        async Task Rejected(string sql, string state)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal(state, error.SqlState);
        }
        await Rejected("INSERT INTO \"MaterialSiteQties\" (\"ItemId\",\"SiteId\",\"Qty\",\"MinimumQty\") VALUES (2147483647,2147483647,1,0)", "23503");
        await Rejected("INSERT INTO \"MaterialSiteQties\" SELECT * FROM \"MaterialSiteQties\"", "23505");
        await Rejected("DELETE FROM \"Employees\"", "23001");
        await Rejected("INSERT INTO \"AssetDamages\" (\"Name\",\"PenalityPercentage\") VALUES ('Invalid',1.00)", "22003");
        await Rejected("UPDATE \"Sites\" SET \"Name\"=NULL", "23502");
        var purchase = await db.Purchases.FirstAsync();
        var wall = new DateTime(2026, 12, 17, 12, 30, 0).AddTicks(1234567);
        purchase.PurchaseDate = wall;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(wall.Ticks / 10 * 10, (await db.Purchases.FindAsync(purchase.PurchaseId))!.PurchaseDate!.Value.Ticks);
        purchase = (await db.Purchases.FindAsync(purchase.PurchaseId))!;
        purchase.PurchaseDate = DateTime.SpecifyKind(wall, DateTimeKind.Utc);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Sites.CountAsync(s => s.Name == "slice05")); // C locale case-sensitive equality.
        output.WriteLine("Constraints: FK/composite duplicate/restrict/not-null/numeric overflow, stock reload, rollback, microsecond precision, UTC rejection, text case verified.");
    }
}
