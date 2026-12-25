using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace TripFundPro.IntegrationTests.Infrastructure;

/// <summary>One SQL Server for the whole test run; hands out fresh, uniquely named databases and drops them at the end.</summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private MsSqlContainer? container;
    private string? serverConnectionString;
    private readonly List<string> databases = [];

    public async Task InitializeAsync()
    {
        if (TestEnvironment.SkipReason is not null) return;

        if (TestEnvironment.ExternalSqlServer is { } external)
        {
            serverConnectionString = external;
            return;
        }

        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        serverConnectionString = container.GetConnectionString();
    }

    /// <summary>Connection string for a new empty database (created by EF migrations on first use).</summary>
    public string NewDatabase(string purpose)
    {
        if (serverConnectionString is null) throw new InvalidOperationException(TestEnvironment.SkipReason ?? "SQL Server is not started.");

        var name = $"TripFundIT_{purpose}_{Guid.NewGuid():N}"[..40];
        lock (databases) databases.Add(name);
        return new SqlConnectionStringBuilder(serverConnectionString)
        {
            InitialCatalog = name,
            TrustServerCertificate = true,
            MultipleActiveResultSets = false,
        }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync(); // the container and its databases go together
            return;
        }
        if (serverConnectionString is null) return;

        await using var conn = new SqlConnection(new SqlConnectionStringBuilder(serverConnectionString) { InitialCatalog = "master" }.ConnectionString);
        await conn.OpenAsync();
        foreach (var name in databases)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID(N'{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END
                """;
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
