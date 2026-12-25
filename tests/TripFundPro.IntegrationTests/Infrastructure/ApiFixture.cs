using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using TripFundPro.Api.Auth;
using TripFundPro.Api.Endpoints;
using TripFundPro.Application.Features.Categories;

namespace TripFundPro.IntegrationTests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}

/// <summary>
/// The real API (all middleware, auth, validation, EF Core and SQL Server) hosted in memory. One database for the
/// run; every test creates its own users and events, so tests do not depend on each other.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Password = "Integration-Test-1";

    private TripFundApiFactory? factory;
    private string? storageRoot;
    private IReadOnlyList<CategoryDto>? categories;

    public SqlServerFixture Sql { get; } = new();

    public async Task InitializeAsync()
    {
        await Sql.InitializeAsync();
        if (TestEnvironment.SkipReason is not null) return;

        storageRoot = Path.Combine(Path.GetTempPath(), "tripfund-it-" + Guid.NewGuid().ToString("N"));
        factory = new TripFundApiFactory(Sql.NewDatabase("api"), storageRoot);
        using var client = factory.CreateClient(); // starts the host, which migrates the database
        var health = await client.GetAsync("/health");
        health.EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        if (factory is not null) await factory.DisposeAsync();
        await Sql.DisposeAsync();
        if (storageRoot is not null && Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
    }

    private TripFundApiFactory Factory => factory ?? throw new InvalidOperationException("The API is not running.");

    public HttpClient Anonymous() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Registers a new account and returns a client that sends its bearer token.</summary>
    public async Task<UserSession> NewUserAsync(string displayName)
    {
        var email = $"{displayName.Replace(' ', '.').ToLowerInvariant()}.{Guid.NewGuid():N}@example.test";
        var client = Anonymous();
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, displayName), Json.Options);
        var tokens = await response.ReadAsync<TokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return new UserSession(client, email, displayName, tokens);
    }

    public async Task<Guid> CategoryIdAsync(UserSession user, string name)
    {
        categories ??= await user.Client.GetJsonAsync<List<CategoryDto>>("/api/categories");
        return categories.Single(c => c.Name == name).Id;
    }

    private sealed class TripFundApiFactory(string connectionString, string storageRoot) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // UseSetting values are visible while Program.cs registers services, unlike late configuration sources.
            builder.UseEnvironment("IntegrationTest");
            builder.UseSetting("ConnectionStrings:TripFundDb", connectionString);
            builder.UseSetting("Jwt:SigningKey", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("FileStorage:Provider", "Local");
            builder.UseSetting("FileStorage:LocalRootPath", storageRoot);
            // In-memory requests all share one "unknown" client address, so the per-IP limits would trip across tests.
            builder.UseSetting("RateLimits:AuthPerMinute", "10000");
            builder.UseSetting("RateLimits:PublicPerMinute", "10000");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
        }
    }
}

public sealed record UserSession(HttpClient Client, string Email, string DisplayName, TokenResponse Tokens);
