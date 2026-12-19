using ERP.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.Tests;

public sealed class BrowserSeedFactAttribute : FactAttribute
{
    public BrowserSeedFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ERP_SYNTHETIC_BROWSER") != "1")
            Skip = "Run make test-browser for the owned disposable browser fixture.";
    }
}

public sealed class SyntheticFixtureTests
{
    [Fact]
    public async Task BuildersCreateIndependentSyntheticGraphs()
    {
        for (var run = 0; run < 2; run++)
        {
            await using var db = TestContext.Create();
            Assert.Empty(db.Sites);
            await SyntheticFixtures.Seed(db);
            db.ChangeTracker.Clear();
            await SyntheticFixtures.Verify(db);
            Assert.Single(await db.Employees.ToListAsync());
            Assert.Single(await db.UserRoles.ToListAsync());
            Assert.StartsWith(SyntheticFixtures.Prefix, (await db.Employees.SingleAsync()).FName);
            Assert.False((await db.UserRoles.SingleAsync()).IsAdmin);
            Assert.Empty(await db.UserAccounts.ToListAsync()); // No fixture login/password embedded.
        }
    }

    internal static void ValidateTarget(string connection, string scratch)
    {
        var root = Path.GetFullPath(scratch);
        var settings = new NpgsqlConnectionStringBuilder(connection);
        // Capability created by the runner, not a configurable reset target. Never delete/truncate here.
        if (!Path.GetFileName(root).StartsWith("erp-ui-", StringComparison.Ordinal)
            || !Directory.Exists(root) || new DirectoryInfo(root).LinkTarget != null
            || settings.Host != Path.Combine(root, "socket") || settings.Username != "erp_synthetic"
            || settings.Database is not { } database
            || !System.Text.RegularExpressions.Regex.IsMatch(database, "^erp_ui_test_[a-f0-9]{32}$")
            || !File.Exists(Path.Combine(root, "owned-database"))
            || File.ReadAllText(Path.Combine(root, "owned-database")) != database)
            throw new InvalidOperationException("Refusing a non-owned browser fixture target.");
    }

    [Fact]
    public void SeedGuardRejectsExternalDatabaseBeforeOpeningConnection()
    {
        var directory = Path.Combine(Path.GetTempPath(), "erp-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var database = "erp_ui_test_" + Guid.NewGuid().ToString("N");
            var connection = new NpgsqlConnectionStringBuilder { Host = Path.Combine(directory, "socket"), Username = "erp_synthetic", Database = database };
            Assert.Throws<InvalidOperationException>(() => ValidateTarget(connection.ConnectionString, directory));
            File.WriteAllText(Path.Combine(directory, "owned-database"), database);
            ValidateTarget(connection.ConnectionString, directory);
            connection.Host = "localhost";
            Assert.Throws<InvalidOperationException>(() => ValidateTarget(connection.ConnectionString, directory));
            connection.Host = Path.Combine(directory, "socket");
            connection.Database = "application";
            Assert.Throws<InvalidOperationException>(() => ValidateTarget(connection.ConnectionString, directory));
        }
        finally { Directory.Delete(directory, true); }
    }

    [BrowserSeedFact]
    public async Task SeedOwnedBrowserDatabase()
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection") ?? "";
        ValidateTarget(connection, Environment.GetEnvironmentVariable("ERP_SYNTHETIC_BROWSER_ROOT") ?? "");
        await using var db = new PostgreSqlDataContext(new DbContextOptionsBuilder<PostgreSqlDataContext>().UseNpgsql(connection).Options);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(new[] { "20261217051924_PostgreSqlBaseline" }, await db.Database.GetAppliedMigrationsAsync());
        // Only the browser-initialized account is allowed before seed. Reseed is refused.
        Assert.Single(await db.Employees.ToListAsync());
        Assert.Single(await db.UserRoles.ToListAsync());
        Assert.Equal("admin", (await db.UserAccounts.SingleAsync()).Username);
        foreach (var entity in db.Model.GetEntityTypes().Where(e => e.ClrType != typeof(Models.Employee)
                     && e.ClrType != typeof(Models.UserRole) && e.ClrType != typeof(Models.UserAccount)))
        {
            var table = entity.GetTableName()!;
            await using var command = db.Database.GetDbConnection().CreateCommand();
            await db.Database.OpenConnectionAsync();
            command.CommandText = "SELECT count(*) FROM \"" + table.Replace("\"", "\"\"") + "\"";
            Assert.Equal(0L, await command.ExecuteScalarAsync());
        }
        await using var transaction = await db.Database.BeginTransactionAsync();
        await SyntheticFixtures.Seed(db);
        await transaction.CommitAsync();
        db.ChangeTracker.Clear();
        await SyntheticFixtures.Verify(db);
        Assert.Equal(2, await db.Employees.CountAsync());
        Assert.Equal(2, await db.UserRoles.CountAsync());
    }
}
