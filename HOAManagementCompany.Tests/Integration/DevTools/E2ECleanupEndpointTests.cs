using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Company;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.DevTools;

/// <summary>
/// The e2e cleanup endpoint is config-gated (DevTools:E2ECleanupEnabled) rather than gated on the
/// host environment name, so it works in the deployed Dev environment where the Playwright
/// registration smoke test runs. These verify both sides of the gate.
/// </summary>
public class E2ECleanupEnabledTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["DevTools:E2ECleanupEnabled"] = "true" };

    // 017-A FR-A6: the endpoint additionally requires the scheduler shared secret.
    private const string TestSchedulerSecret = "test-scheduler-shared-secret-placeholder";

    private static HttpRequestMessage CleanupRequest(string? secret)
    {
        var req = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/e2e/cleanup");
        if (secret is not null) req.Headers.Add("X-Scheduler-Secret", secret);
        return req;
    }

    [Fact]
    public async Task Returns_ok_when_enabled_with_valid_secret()
    {
        var resp = await Client.SendAsync(CleanupRequest(TestSchedulerSecret));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Returns_unauthorized_without_secret_even_when_enabled()
    {
        var resp = await Client.SendAsync(CleanupRequest(secret: null));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Returns_unauthorized_with_wrong_secret_even_when_enabled()
    {
        var resp = await Client.SendAsync(CleanupRequest("wrong-secret"));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }
}

public class E2ECleanupDisabledTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["DevTools:E2ECleanupEnabled"] = "false" };

    [Fact]
    public async Task Returns_not_found_when_disabled()
    {
        var resp = await Client.DeleteAsync("/api/v1/e2e/cleanup");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}

/// <summary>
/// 045 FR-006: a test user who wrote in a history that is kept can't be deleted. The cleanup leaves that one and
/// still removes the others, or the next run would start with every test user of the last one.
/// </summary>
public class E2ECleanupKeepsAuthorsTests(TestDatabaseFixture fixture) : CompanyTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["DevTools:E2ECleanupEnabled"] = "true" };

    [Fact]
    public async Task ATestUserWhoRecordedAViolation_Stays_AndTheOthersGo()
    {
        var communityId = await CreateCommunityInAsync(await CreateCompanyAsync());
        var homeId = await CreatePropertyAsync(communityId);
        var (author, other, real) = await WithDbAsync(async db =>
        {
            var ids = new[] { await CreateUserAsync(db), await CreateUserAsync(db), await CreateUserAsync(db) };
            foreach (var id in ids[..2])
                await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Email, $"e2e+{id}@test.dev"));
            db.Violations.Add(new Violation
            {
                Id = Guid.NewGuid(), CommunityId = communityId, PropertyId = homeId, Title = "Fence",
                Events = [new ViolationEvent { Id = Guid.NewGuid(), Number = 1, Kind = ViolationEventKind.Closed, AuthorUserId = ids[0], AuthorName = "Morgan Tester" }],
            });
            await db.SaveChangesAsync();
            return (ids[0], ids[1], ids[2]);
        });

        var req = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/e2e/cleanup");
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-shared-secret-placeholder");
        var resp = await Client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var left = await WithDbAsync(db => db.Users.Where(u => u.Id == author || u.Id == other || u.Id == real).Select(u => u.Id).ToListAsync());
        Assert.Equal(new[] { author, real }.Order(), left.Order());
    }

    // A new table that refuses to let its user go must be added to the cleanup, and then here.
    [Fact]
    public async Task TheCleanup_KnowsEveryTableThatKeepsItsUser()
    {
        var keepers = await WithDbAsync(db => Task.FromResult(db.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys())
            .Where(k => k.PrincipalEntityType.ClrType == typeof(ApplicationUser)
                && k.DeleteBehavior is DeleteBehavior.Restrict or DeleteBehavior.NoAction)
            .Select(k => $"{k.DeclaringEntityType.ClrType.Name}.{k.Properties.Single().Name}").Order().ToList()));

        Assert.Equal(
        [
            "ArchitecturalInfoRequest.RequestedByUserId", "ArchitecturalOwnerComment.AuthorUserId", "ArchitecturalVote.VoterUserId",
            "Invitation.SenderUserId", "ViolationEvent.AuthorUserId",
        ], keepers);
    }
}
