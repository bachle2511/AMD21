using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PollSurvey.Api.Data;
using Xunit;

namespace PollSurvey.IntegrationTests;

public class PollApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string LocalDbServer = @"(localdb)\MSSQLLocalDB";
    private const string TestConnectionVariable = "POLLSURVEY_TEST_CONNECTION_STRING";
    private static readonly Uri HttpsAddress = new("https://pollsurvey.test/");
    public static string Origin => HttpsAddress.GetLeftPart(UriPartial.Authority);

    private readonly string _databaseName;
    private readonly string _connectionString;
    private readonly string _dataSource;
    private readonly TimeProvider? _clock;
    private readonly int? _expiryIntervalSeconds;

    public PollApiFactory() : this(clock: null)
    {
    }

    protected PollApiFactory(TimeProvider? clock)
        : this($"PollSurveyIntegration_{Guid.NewGuid():N}", clock, expiryIntervalSeconds: null)
    {
    }

    private PollApiFactory(
        string databaseName,
        TimeProvider? clock,
        int? expiryIntervalSeconds,
        string? isolatedConnectionString = null)
    {
        _databaseName = databaseName;
        _connectionString = isolatedConnectionString ?? CreateConnectionString(databaseName);
        _dataSource = new SqlConnectionStringBuilder(_connectionString).DataSource;
        _clock = clock;
        _expiryIntervalSeconds = expiryIntervalSeconds;
    }

    // This independent host shares only the already-migrated test database and clock.
    public PollApiFactory CreateHostWithExpiryWorker(int intervalSeconds) =>
        new(_databaseName, _clock, intervalSeconds, _connectionString);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTests");
        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        builder.UseSetting("ConnectionStrings:PollSurvey", _connectionString);
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:PollSurvey"] = _connectionString,
                ["PollExpiry:Enabled"] = _expiryIntervalSeconds is null ? "false" : "true",
                ["PollExpiry:IntervalSeconds"] = (_expiryIntervalSeconds ?? 5).ToString(System.Globalization.CultureInfo.InvariantCulture)
            }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<PollSurveyDbContext>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<DbContextOptions<PollSurveyDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<PollSurveyDbContext>>();
            services.AddDbContext<PollSurveyDbContext>(options => options.UseSqlServer(_connectionString));
            services.RemoveAll<IDataProtectionProvider>();
            services.AddSingleton<IDataProtectionProvider, EphemeralDataProtectionProvider>();
            if (_clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(_clock);
            }
        });
    }

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PollSurveyDbContext>();
        VerifyConnection(db);
        Assert.False(await db.Database.CanConnectAsync(cancellationToken));

        // Migrations create the unique database. Teardown deliberately leaves it intact.
        await db.Database.MigrateAsync(cancellationToken);
        await VerifyDatabaseNameAsync(db, cancellationToken);
    }

    public HttpClient NewSession(bool handleCookies = true)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = HttpsAddress,
            AllowAutoRedirect = false,
            HandleCookies = handleCookies
        });
        client.DefaultRequestHeaders.Add("Origin", Origin);
        return client;
    }

    public async Task<TResult> WithDatabaseAsync<TResult>(
        Func<PollSurveyDbContext, CancellationToken, Task<TResult>> action)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PollSurveyDbContext>();
        VerifyConnection(db);
        await VerifyDatabaseNameAsync(db, cancellationToken);
        return await action(db, cancellationToken);
    }

    private void VerifyConnection(PollSurveyDbContext db)
    {
        var connection = new SqlConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString);
        Assert.Equal(_dataSource, connection.DataSource, ignoreCase: true);
        Assert.Equal(_databaseName, connection.InitialCatalog);
        Assert.Empty(connection.AttachDBFilename);
    }

    private static string CreateConnectionString(string databaseName)
    {
        var configured = Environment.GetEnvironmentVariable(TestConnectionVariable);
        SqlConnectionStringBuilder connection;
        try
        {
            connection = string.IsNullOrWhiteSpace(configured)
                ? new SqlConnectionStringBuilder
                {
                    DataSource = LocalDbServer,
                    IntegratedSecurity = true,
                    Encrypt = true,
                    TrustServerCertificate = true,
                    ConnectTimeout = 15
                }
                : new SqlConnectionStringBuilder(configured);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException($"{TestConnectionVariable} must be a valid SQL Server connection string.");
        }

        if (string.IsNullOrWhiteSpace(connection.DataSource) || connection.AttachDBFilename.Length != 0)
        {
            throw new InvalidOperationException($"{TestConnectionVariable} must identify a SQL Server instance without AttachDbFilename.");
        }

        // Ignore any supplied database name so tests cannot target a configured application catalog.
        connection.InitialCatalog = databaseName;
        return connection.ConnectionString;
    }

    private async Task VerifyDatabaseNameAsync(PollSurveyDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT DB_NAME()";
        Assert.Equal(_databaseName, (string?)await command.ExecuteScalarAsync(cancellationToken));
    }
}
