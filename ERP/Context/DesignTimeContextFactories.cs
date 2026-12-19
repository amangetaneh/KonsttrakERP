using ERP.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ERP.Context
{
    internal static class DesignTimeDatabase
    {
        internal static string Connection(DatabaseProvider expected)
        {
            // Only explicitly exported configuration; never load appsettings, .env or launch profiles.
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            if (DatabaseConfiguration.ReadProvider(configuration) != expected)
                throw new InvalidOperationException($"This context requires Database__Provider={expected}.");
            return DatabaseConfiguration.ReadConnectionString(configuration, expected);
        }
    }

    public sealed class PostgreSqlDesignTimeFactory : IDesignTimeDbContextFactory<PostgreSqlDataContext>
    {
        public PostgreSqlDataContext CreateDbContext(string[] args) => new(
            new DbContextOptionsBuilder<PostgreSqlDataContext>()
                .UseNpgsql(DesignTimeDatabase.Connection(DatabaseProvider.PostgreSql)).Options);
    }

#if LEGACY_SQLSERVER
    public sealed class SqlServerDesignTimeFactory : IDesignTimeDbContextFactory<DataContext>
    {
        public DataContext CreateDbContext(string[] args) => new(
            new DbContextOptionsBuilder<DataContext>()
                .UseSqlServer(DesignTimeDatabase.Connection(DatabaseProvider.SqlServer)).Options);
    }
#endif
}
