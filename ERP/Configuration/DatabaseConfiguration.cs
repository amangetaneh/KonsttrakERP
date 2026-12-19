using ERP.Context;
#if LEGACY_SQLSERVER
using Microsoft.Data.SqlClient;
#endif
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.Configuration
{
    public static class DatabaseConfiguration
    {
        public static DatabaseProvider ReadProvider(IConfiguration configuration)
        {
            var name = configuration["Database:Provider"] ?? "PostgreSql";
            if (name.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase)) return DatabaseProvider.PostgreSql;
            if (name.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
            {
#if LEGACY_SQLSERVER
                return DatabaseProvider.SqlServer;
#else
                throw LegacyUnavailable();
#endif
            }
            throw new InvalidOperationException("Set Database__Provider to PostgreSql (default) or SqlServer (legacy).");
        }

        public static string ReadConnectionString(IConfiguration configuration, DatabaseProvider provider)
        {
            var value = configuration.GetConnectionString("DefaultConnection");
            if (!string.IsNullOrWhiteSpace(value) && !value.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var valid = provider == DatabaseProvider.PostgreSql
                        ? ValidPostgreSql(value)
                        : ValidSqlServer(value);
                    if (valid) return value;
                }
                catch (ArgumentException) { /* Never include the input or parser exception in diagnostics. */ }
            }
            throw new InvalidOperationException($"Set ConnectionStrings__DefaultConnection to a valid {provider} connection string with a host and database.");
        }

        private static bool ValidPostgreSql(string value)
        {
            var connection = new NpgsqlConnectionStringBuilder(value);
            return !string.IsNullOrWhiteSpace(connection.Host) && !string.IsNullOrWhiteSpace(connection.Database);
        }

        private static bool ValidSqlServer(string value)
        {
#if LEGACY_SQLSERVER
            var connection = new SqlConnectionStringBuilder(value);
            return !string.IsNullOrWhiteSpace(connection.DataSource) && !string.IsNullOrWhiteSpace(connection.InitialCatalog);
#else
            throw LegacyUnavailable();
#endif
        }

        private static InvalidOperationException LegacyUnavailable() => new(
            "SQL Server is unavailable in this PostgreSQL build. Run make install-legacy build-legacy and use make run-api-legacy or db-update-legacy.");

        public static IServiceCollection AddApplicationDatabase(this IServiceCollection services)
        {
            services.AddDbContext<PostgreSqlDataContext>((provider, options) =>
                options.UseNpgsql(provider.GetRequiredService<RuntimeSettings>().ConnectionString));
            services.AddScoped<DataContext>(provider =>
            {
                var settings = provider.GetRequiredService<RuntimeSettings>();
                if (settings.Provider == DatabaseProvider.PostgreSql)
                    return provider.GetRequiredService<PostgreSqlDataContext>();
#if LEGACY_SQLSERVER
                return new DataContext(new DbContextOptionsBuilder<DataContext>().UseSqlServer(settings.ConnectionString).Options);
#else
                throw LegacyUnavailable();
#endif
            });
            return services;
        }
    }
}
