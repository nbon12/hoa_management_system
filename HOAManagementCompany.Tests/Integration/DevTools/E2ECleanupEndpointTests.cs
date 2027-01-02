using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Board.Architectural;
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
/// 045 FR-006: a test user whom a kept record names can't be deleted. The cleanup leaves those and still removes
/// the others, or the next run would start with every test user of the last one.
/// </summary>
public class E2ECleanupKeepsAuthorsTests(TestDatabaseFixture fixture) : ArcTestBase(fixture)
{
    // A new table that refuses to let its user go fails TheCleanup_KnowsEveryTableThatKeepsItsUser. Add it to the cleanup, and then here.
    public static TheoryData<string> Keepers =>
    [
        "ArchitecturalInfoRequest.RequestedByUserId", "ArchitecturalOwnerComment.AuthorUserId", "ArchitecturalVote.VoterUserId",
        "Invitation.SenderUserId", "ViolationEvent.AuthorUserId",
    ];

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["DevTools:E2ECleanupEnabled"] = "true" };

    [Theory]
    [MemberData(nameof(Keepers))]
    public async Task ATestUserWhomAKeptRecordNames_Stays_AndTheOthersGo(string keeper)
    {
        var scenario = await CreateScenarioAsync(3);
        var (author, other, real) = (scenario.Board[0].UserId, scenario.Board[1].UserId, scenario.Board[2].UserId);
        var applicationId = await CreateApplicationAsync(scenario);
        using (var scope = NewScope())
        {
            var db = Db(scope);
            foreach (var id in new[] { author, other })
                await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Email, $"e2e+{id}@test.dev"));
            db.Add(keeper switch
            {
                "ArchitecturalInfoRequest.RequestedByUserId" => new ArchitecturalInfoRequest { ApplicationId = applicationId, RequestedByUserId = author, Message = "Which color?" },
                "ArchitecturalOwnerComment.AuthorUserId" => new ArchitecturalOwnerComment { ApplicationId = applicationId, AuthorUserId = author, Body = "It is cedar." },
                "ArchitecturalVote.VoterUserId" => new ArchitecturalVote { ApplicationId = applicationId, VoterUserId = author, Choice = ArcVoteChoice.Approve },
                "Invitation.SenderUserId" => new Invitation
                {
                    Id = Guid.NewGuid(), Kind = InvitationKind.Membership, Role = CommunityRole.BoardMember, CommunityId = scenario.CommunityId,
                    CompanyId = await db.Communities.Where(c => c.Id == scenario.CommunityId).Select(c => c.ManagementCompanyId).SingleAsync(),
                    Email = "new@example.com", NormalizedEmail = "new@example.com", State = InvitationState.Revoked, SenderUserId = author, CreatedAt = Clock.UtcNow,
                },
                "ViolationEvent.AuthorUserId" => (object)new Violation
                {
                    Id = Guid.NewGuid(), CommunityId = scenario.CommunityId, PropertyId = scenario.PropertyId, Title = "Fence",
                    Events = [new ViolationEvent { Id = Guid.NewGuid(), Number = 1, Kind = ViolationEventKind.Closed, AuthorUserId = author, AuthorName = "Morgan Tester" }],
                },
                _ => throw new ArgumentOutOfRangeException(nameof(keeper), keeper, null),
            });
            await db.SaveChangesAsync();
        }

        var req = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/e2e/cleanup");
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-shared-secret-placeholder");
        var resp = await Client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var check = NewScope();
        var left = await Db(check).Users.Where(u => u.Id == author || u.Id == other || u.Id == real).Select(u => u.Id).ToListAsync();
        Assert.Equal(new[] { author, real }.Order(), left.Order());
    }

    [Fact]
    public void TheCleanup_KnowsEveryTableThatKeepsItsUser()
    {
        using var scope = NewScope();
        var keepers = Db(scope).Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys())
            .Where(k => k.PrincipalEntityType.ClrType == typeof(ApplicationUser)
                && k.DeleteBehavior is DeleteBehavior.Restrict or DeleteBehavior.NoAction)
            .Select(k => $"{k.DeclaringEntityType.ClrType.Name}.{k.Properties.Single().Name}").Order().ToArray();

        Assert.Equal(((IEnumerable<object[]>)Keepers).Select(row => (string)row[0]), keepers);
    }
}
