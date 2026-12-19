using Microsoft.EntityFrameworkCore;

namespace ERP.Context
{
    // A distinct context keeps Npgsql migrations/snapshot separate from legacy SQL Server history.
    public sealed class PostgreSqlDataContext(DbContextOptions<PostgreSqlDataContext> options) : DataContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            // Existing workflows use local/unspecified wall-clock dates, not UTC instants.
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
                if ((Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime))
                    property.SetColumnType("timestamp without time zone");
        }
    }
}
