using ERP.Configuration;
using ERP.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.Tests
{
    public class DatabaseConfigurationTests
    {
        private static IConfiguration Config(string? provider = null, string connection = "Host=localhost;Database=synthetic") =>
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = provider,
                ["ConnectionStrings:DefaultConnection"] = connection,
                ["AppSettings:Token"] = new string('s', 64),
                ["Cors:AllowedOrigins"] = "http://localhost:5173"
            }).Build();

        [Theory]
        [InlineData(null)]
        [InlineData("PostgreSql")]
        [InlineData("postgresql")]
        public void PostgreSqlIsTheDefaultAndAcceptsExplicitConfiguration(string? provider)
        {
            Assert.Equal(DatabaseProvider.PostgreSql, RuntimeSettings.FromConfiguration(Config(provider)).Provider);
        }

        [Theory]
        [InlineData("SqlServer")]
        [InlineData("sqlserver")]
        public void LegacySqlServerRequiresExplicitSelection(string provider)
        {
#if LEGACY_SQLSERVER
            Assert.Equal(DatabaseProvider.SqlServer, RuntimeSettings.FromConfiguration(Config(provider, "Server=localhost;Database=synthetic")).Provider);
#else
            var error = Assert.Throws<InvalidOperationException>(() => RuntimeSettings.FromConfiguration(Config(provider, "Server=localhost;Database=synthetic")));
            Assert.Contains("make install-legacy build-legacy", error.Message);
            Assert.DoesNotContain("Server=localhost", error.Message);
#endif
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("SQLite")]
        [InlineData("PostgreSql,SqlServer")]
        public void RejectsUnknownOrEmptyProviderNames(string provider)
        {
            Assert.Throws<InvalidOperationException>(() => RuntimeSettings.FromConfiguration(Config(provider)));
        }

        [Theory]
        [InlineData("PostgreSql", "")]
        [InlineData("PostgreSql", "Host=localhost")]
        [InlineData("PostgreSql", "Database=synthetic")]
        [InlineData("PostgreSql", "Server=localhost;Database=synthetic;MultipleActiveResultSets=True")]
        [InlineData("SqlServer", "Server=localhost")]
        [InlineData("SqlServer", "Host=localhost;Database=synthetic")]
        [InlineData("PostgreSql", "Host=localhost;Database=CHANGE_ME")]
        public void RejectsMissingPlaceholderOrWrongProviderConnections(string provider, string connection)
        {
            Assert.Throws<InvalidOperationException>(() => RuntimeSettings.FromConfiguration(Config(provider, connection)));
        }

        [Theory]
        [InlineData("PostgreSql")]
        [InlineData("SqlServer")]
        public void ParserDiagnosticsDoNotEchoConnectionValues(string provider)
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RuntimeSettings.FromConfiguration(Config(provider, "unknown=SyntheticPrivateValue")));
            Assert.DoesNotContain("SyntheticPrivateValue", exception.ToString());
        }

        [Theory]
        [InlineData("PostgreSql", "Host=localhost;Database=synthetic", "Npgsql.EntityFrameworkCore.PostgreSQL")]
#if LEGACY_SQLSERVER
        [InlineData("SqlServer", "Server=localhost;Database=synthetic", "Microsoft.EntityFrameworkCore.SqlServer")]
#endif
        public void ApplicationServicesResolveTheSelectedContext(string provider, string connection, string expectedName)
        {
            using var services = new ServiceCollection()
                .AddSingleton(RuntimeSettings.FromConfiguration(Config(provider, connection)))
                .AddApplicationDatabase().BuildServiceProvider();
            using var scope = services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<DataContext>();
            Assert.Equal(expectedName, context.Database.ProviderName);
            Assert.Equal(provider == "PostgreSql", context is PostgreSqlDataContext);
            Assert.Same(context, scope.ServiceProvider.GetRequiredService<DataContext>());
        }

        [Fact]
        public void PostgreSqlDatesKeepExistingWallClockSemanticsAndMigrationsAreIsolated()
        {
            using var postgres = new PostgreSqlDataContext(new DbContextOptionsBuilder<PostgreSqlDataContext>()
                .UseNpgsql("Host=localhost;Database=synthetic").Options);
#if LEGACY_SQLSERVER
            using var legacy = new DataContext(new DbContextOptionsBuilder<DataContext>()
                .UseSqlServer("Server=localhost;Database=synthetic").Options);
#endif
            var dates = postgres.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties())
                .Where(property => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime)).ToList();
            Assert.NotEmpty(dates);
            Assert.All(dates, property => Assert.Equal("timestamp without time zone", property.GetColumnType()));
            var baseline = Assert.Single(postgres.Database.GetMigrations());
            Assert.EndsWith("_PostgreSqlBaseline", baseline);
#if LEGACY_SQLSERVER
            var oldMigrations = legacy.Database.GetMigrations().ToList();
            Assert.NotEmpty(oldMigrations);
            Assert.DoesNotContain(baseline, oldMigrations);
            Assert.All(oldMigrations, migration => Assert.DoesNotContain("PostgreSql", migration));
#else
            Assert.Equal("20261217051924_PostgreSqlBaseline", baseline);
            var references = typeof(DataContext).Assembly.GetReferencedAssemblies().Select(name => name.Name).ToList();
            Assert.DoesNotContain("Microsoft.EntityFrameworkCore.SqlServer", references);
            Assert.DoesNotContain("Microsoft.Data.SqlClient", references);
            Assert.DoesNotContain(typeof(DataContext).Assembly.GetTypes(), type => type.Name == "SqlServerDesignTimeFactory");
#endif
        }
    }
}
