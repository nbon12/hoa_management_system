using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Features.DevTools;
using HOAManagementCompany.Features.Invitations;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Security;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Configuration;

/// <summary>
/// 046 US3: what the API does when it starts as Production, with the real <c>appsettings.Production.json</c>
/// and a database that has no tables. Settings are passed the way a host passes them, so that Program.cs sees
/// them from its first line.
/// </summary>
[Collection("Integration")]
public class ProductionStartTests(TestDatabaseFixture fixture)
{
    private const string SchedulerSecret = "production-start-scheduler-secret";

    private WebApplicationFactory<Program> StartProduction(string connectionString, params (string Key, string Value)[] settings)
    {
        var all = new Dictionary<string, string>
        {
            ["environment"] = "Production",
            ["ConnectionStrings:DefaultConnection"] = connectionString,
            ["Jwt:Secret"] = "production-start-test-key-that-is-long-enough",
            ["Storage:ServiceUrl"] = fixture.MinioEndpoint,
            ["Storage:AccessKey"] = fixture.MinioAccessKey,
            ["Storage:SecretKey"] = fixture.MinioSecretKey,
            ["Stripe:SecretKey"] = "sk_live_placeholder",
            ["Stripe:PublishableKey"] = "pk_live_placeholder",
            ["Stripe:WebhookSigningSecret"] = "whsec_placeholder",
            ["Jobs:SchedulerSharedSecret"] = SchedulerSecret,
        };
        foreach (var (key, value) in settings) all[key] = value;
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in all) builder.UseSetting(key, value);
        });
    }

    /// <summary>The number of rows in every table that has any, without the migrations' own table.</summary>
    private static async Task<Dictionary<string, long>> TablesWithRowsAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            "SELECT tablename FROM pg_tables WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'", conn))
        await using (var reader = await list.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        Assert.Contains("Communities", tables);

        var counts = new Dictionary<string, long>();
        foreach (var table in tables)
        {
            await using var count = new NpgsqlCommand($"SELECT count(*) FROM \"{table}\"", conn);
            if (await count.ExecuteScalarAsync() is long and > 0 and var rows) counts[table] = rows;
        }
        return counts;
    }

    // US3-AS1 and SC-004
    [Fact]
    public async Task AnEmptyDatabase_GetsItsTables_AndNothingElse()
    {
        var database = await fixture.CreateFreshDatabaseAsync(migrate: false);
        await using var factory = StartProduction(database);

        var health = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        // The deployment's own company and its default settings, which a migration creates (030).
        Assert.Equal(new Dictionary<string, long> { ["CompanyDefaultSettings"] = 1, ["ManagementCompanies"] = 1 },
            await TablesWithRowsAsync(database));
    }

    // US3-AS5: a refused start must not change the live database either.
    [Fact]
    public async Task ABadSetting_StopsTheStart_BeforeTheDatabaseIsTouched()
    {
        var database = await fixture.CreateFreshDatabaseAsync(migrate: false);
        await using var factory = StartProduction(database, ("Stripe:PublishableKey", "pk_test_placeholder"));

        var refusal = Record.Exception(() => factory.CreateClient());

        Assert.Contains("must both be live keys or both be test keys", refusal?.ToString());
        await using var conn = new NpgsqlConnection(database);
        await conn.OpenAsync();
        await using var tables = new NpgsqlCommand("SELECT count(*) FROM pg_tables WHERE schemaname = 'public'", conn);
        Assert.Equal(0L, await tables.ExecuteScalarAsync());
    }

    // US3-AS2
    [Fact]
    public async Task SettingsThatAskForDevelopmentTools_AreIgnored()
    {
        var database = await fixture.CreateFreshDatabaseAsync(migrate: false);
        await using var factory = StartProduction(database,
            ("Startup:SeedData", "true"), ("Startup:EnableSwagger", "true"),
            ("DevTools:E2ECleanupEnabled", "true"), ("DevTools:ExposeExceptionDetail", "true"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Scheduler-Secret", SchedulerSecret);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/v1/e2e/cleanup")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/e2e/auth-codes?email=a@example.com")).StatusCode);

        using var scope = factory.Services.CreateScope();
        Assert.IsNotType<VaultingAuthNotifier>(scope.ServiceProvider.GetRequiredService<Features.Auth.IAuthNotifier>());
        Assert.IsType<NoInvitationLinkObserver>(scope.ServiceProvider.GetRequiredService<IInvitationLinkObserver>());
        Assert.False(scope.ServiceProvider.GetRequiredService<IOptions<DevToolsOptions>>().Value.ExposeExceptionDetail);
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.CountAsync());
    }

    // The app's address is in three places that no build step connects: the API's settings, the web app's, and
    // the infrastructure's. A mismatch breaks sign-in or emailed links only once Production runs.
    [Fact]
    public void TheProductionAddresses_AreTheSameEverywhere()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "HOAManagementCompany.sln"))) root = Path.GetDirectoryName(root)!;

        using var settings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root, "HOAManagementCompany", "appsettings.Production.json")));
        var app = settings.RootElement.GetProperty("App").GetProperty("BaseUrl").GetString()!;
        var allowed = settings.RootElement.GetProperty("Cors").GetProperty("AllowedOrigins").EnumerateArray()
            .Select(o => o.GetString()!).ToArray();
        var web = File.ReadAllText(Path.Combine(root, "neko-hoa", "src", "environments", "environment.ts"));
        var api = Regex.Match(web, "apiBaseUrl: '(https://[^/']+)/api/v1'").Groups[1].Value;

        Assert.Equal([app], allowed);
        // SameSite=Strict, the sign-in cookie's setting in Production, needs one site for both.
        Assert.Equal($"https://api.{new Uri(app).Host}", api);
    }
}
