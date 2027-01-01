using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Homes;

/// <summary>038 US3: inviting the owners of homes, through 030's resident invitations.</summary>
public class OwnerInvitationTests(TestDatabaseFixture fixture) : HomesTestBase(fixture)
{
    private const string Path = "/owner-invitations";

    private static Task<HttpResponseMessage> InviteAllAsync(HttpClient client, Guid community, Guid? after = null) =>
        client.PostAsJsonAsync(Homes(community, Path), new { after });

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private string TokenSentTo(string email) =>
        Regex.Match(Email.Sent.Last(m => m.Target == email).Body, "/invite#t=([A-Za-z0-9_-]{43})").Groups[1].Value;

    /// <summary>Creates an account from the link in the last email to <paramref name="email"/>, and returns its signed-in client.</summary>
    private async Task<HttpClient> SignUpAsync(string email, string firstName, string lastName)
    {
        var res = await CreateClient().PostAsJsonAsync("/api/v1/invitations/register", new { token = TokenSentTo(email), firstName, lastName, password = "Str0ng!Pass" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return ClientWithToken((await JsonAsync(res)).GetProperty("token").GetString()!);
    }

    private Task<List<Invitation>> InvitationsAsync(Guid community) =>
        WithDbAsync(db => db.Invitations.AsNoTracking().Where(i => i.CommunityId == community).OrderBy(i => i.CreatedAt).ToListAsync());

    // US3-AS1, SC-001: the chunk's "a new community reaches 'homes added and owners invited' with no seed data".
    [Fact]
    public async Task ANewCommunity_GoesFromNothing_ToAnOwnerSeeingTheirHome()
    {
        var companyId = await CreateCompanyAsync();
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(companyId)).Email);
        var (rosa, maya, theo) = (NewEmail(), NewEmail(), NewEmail());

        // The company adds the community and invites its manager, who signs up.
        var created = await admin.PostAsJsonAsync("/api/v1/communities", new
        {
            legalName = "Willow Bend HOA, Inc.", communityName = $"Willow Bend {Guid.NewGuid():N}", county = "Wake", formationDate = "2001-05-01", managementStartDate = "2027-01-01",
        });
        created.EnsureSuccessStatusCode();
        var community = (await JsonAsync(created)).GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync($"/api/v1/communities/{community}/memberships", new { email = rosa, role = (int)CommunityRole.CommunityManager })).EnsureSuccessStatusCode();
        using var manager = await SignUpAsync(rosa, "Rosa", "Valdez");

        // The manager imports the homes and invites the owners. Nobody is emailed yet.
        var file = "Address,City,State,ZIP,Owner,Owner email,Monthly dues,Due day\n"
            + $"12 Lantern Way,Cary,NC,27513,Maya Ortiz,{maya},185,15\n14 Lantern Way,Cary,NC,27513,Theo and Ana Lindqvist,{theo},185,15\n16 Lantern Way,Cary,NC,27513,Priya Raman,,185,15\n";
        (await manager.PostAsync(Homes(community, "/import"), new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(file)), "file", "homes.csv" } })).EnsureSuccessStatusCode();
        var invited = await JsonAsync(await InviteAllAsync(manager, community));
        Assert.Equal((2, 0), (invited.GetProperty("invited").GetInt32(), invited.GetProperty("leftOut").GetArrayLength()));
        var invitedPage = await ListAsync(manager, community);
        Assert.Equal([3, 1, 2, 0], Counts(invitedPage));
        Assert.DoesNotContain(Email.Sent, m => m.Target == maya || m.Target == theo);

        // The company marks it Active, and the links go out.
        (await admin.PostAsync($"/api/v1/communities/{community}/activate", null)).EnsureSuccessStatusCode();
        Assert.Single(Email.Sent, m => m.Target == maya);
        Assert.Single(Email.Sent, m => m.Target == theo);

        // Maya signs up from hers and opens her home.
        using var owner = await SignUpAsync(maya, "Maya", "Ortiz");
        var property = await JsonAsync(await owner.GetAsync("/api/v1/property"));
        Assert.Equal(("12 Lantern Way", 185m, 15), (property.GetProperty("address").GetString(), property.GetProperty("monthlyAssessment").GetDecimal(), property.GetProperty("assessmentDueDay").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/dashboard")).StatusCode);
        var joinedPage = await ListAsync(manager, community);
        Assert.Equal([3, 1, 1, 0], Counts(joinedPage));
    }

    // US3-AS2, US3-AS3, FR-009
    [Fact]
    public async Task InvitingAllOwners_ReachesEachHomeThatNeedsIt_Once()
    {
        var s = await SetupAsync();
        var (first, second, expired) = (NewEmail(), NewEmail(), NewEmail());
        var firstHome = await AddHomeAsync(s.Manager, s.CommunityId, Home("1 A St", email: first));
        var secondHome = await AddHomeAsync(s.Manager, s.CommunityId, Home("2 A St", email: second));
        await AddHomeAsync(s.Manager, s.CommunityId, Home("3 A St", email: null));
        await CreateResidentAsync(await AddHomeAsync(s.Manager, s.CommunityId, Home("4 A St", email: NewEmail())));
        var invitedHome = await AddHomeAsync(s.Manager, s.CommunityId, Home("5 A St", email: NewEmail()));
        await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, invitedHome, NewEmail(), s.ManagerId, InvitationState.Pending);
        var retired = await AddHomeAsync(s.Manager, s.CommunityId, Home("6 A St", email: NewEmail()));
        await WithDbAsync(db => db.Properties.Where(p => p.Id == retired).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));
        var expiredHome = await AddHomeAsync(s.Manager, s.CommunityId, Home("7 A St", email: expired));
        var (oldId, _) = await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, expiredHome, expired, s.ManagerId, InvitationState.Pending);
        await WithDbAsync(db => db.Invitations.Where(i => i.Id == oldId).ExecuteUpdateAsync(u => u.SetProperty(i => i.ExpiresAt, Clock.UtcNow.AddMinutes(-1))));

        var preview = await JsonAsync(await s.Manager.GetAsync(Homes(s.CommunityId, Path)));
        Assert.Equal((3, 1, true), (preview.GetProperty("ready").GetInt32(), preview.GetProperty("noEmail").GetInt32(), preview.GetProperty("sendsNow").GetBoolean()));
        Assert.Empty(Email.Sent);

        var result = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId));
        var again = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId));

        Assert.Equal((3, 0, JsonValueKind.Null), (result.GetProperty("invited").GetInt32(), result.GetProperty("leftOut").GetArrayLength(), result.GetProperty("next").ValueKind));
        Assert.Equal(0, again.GetProperty("invited").GetInt32());
        Assert.Equal(new[] { first, second, expired }.Order(), Email.Sent.Select(m => m.Target).Order());
        var open = (await InvitationsAsync(s.CommunityId)).Where(i => i.SentAt is not null && i.RevokedAt is null && i.PropertyId != invitedHome).ToList();
        Assert.Equal(new[] { (firstHome, first), (secondHome, second), (expiredHome, expired) }.Order(), open.Select(i => (i.PropertyId!.Value, i.Email)).Order());
        Assert.All(open, i => Assert.Equal(Clock.UtcNow.AddHours(72), i.ExpiresAt));
        // US3-AS6: the expired one was replaced.
        Assert.Equal(InvitationRevokeReason.Superseded, (await InvitationsAsync(s.CommunityId)).Single(i => i.Id == oldId).RevokeReason);
    }

    // US3-AS2, "when the community is marked Active"
    [Fact]
    public async Task WhileTheCommunityIsBeingSetUp_InvitationsWait()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        await AddHomeAsync(s.Manager, s.CommunityId, Home(email: NewEmail()));

        var preview = await JsonAsync(await s.Manager.GetAsync(Homes(s.CommunityId, Path)));
        await InviteAllAsync(s.Manager, s.CommunityId);

        Assert.False(preview.GetProperty("sendsNow").GetBoolean());
        Assert.Equal(InvitationState.Scheduled, Assert.Single(await InvitationsAsync(s.CommunityId)).State);
        Assert.Empty(Email.Sent);
    }

    // US3-AS4
    [Fact]
    public async Task AnOwnerWhoCantBeInvited_IsNamed_AndTheOthersStillAre()
    {
        var s = await SetupAsync();
        var (busy, fine) = (NewEmail(), NewEmail());
        await AddHomeAsync(s.Manager, s.CommunityId, Home("1 Self St", email: EmailOf(s.ManagerId).ToUpperInvariant()));
        var busyHome = await AddHomeAsync(s.Manager, s.CommunityId, Home("2 Busy St", email: busy));
        await AddHomeAsync(s.Manager, s.CommunityId, Home("3 Fine St", email: fine));
        await WithDbAsync(async db =>
        {
            var invitation = new Invitation
            {
                Id = Guid.NewGuid(), Kind = InvitationKind.Residency, CompanyId = s.CompanyId, CommunityId = s.CommunityId, PropertyId = busyHome, Email = busy,
                NormalizedEmail = busy, State = InvitationState.Revoked, SenderUserId = s.ManagerId, CreatedAt = Clock.UtcNow,
            };
            db.Invitations.Add(invitation);
            db.InvitationDeliveries.AddRange(Enumerable.Range(0, 5).Select(_ => new InvitationDelivery
            {
                Id = Guid.NewGuid(), InvitationId = invitation.Id, NormalizedEmail = busy, AttemptedAt = Clock.UtcNow.AddHours(-1),
            }));
            await db.SaveChangesAsync();
        });

        var result = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId));

        Assert.Equal(1, result.GetProperty("invited").GetInt32());
        Assert.Equal(
        [
            "1 Self St: You can't give yourself a role or a home. Ask another Company Administrator or this community's Community Manager.",
            "2 Busy St: This person already got the most invitation emails allowed in a day. Try again tomorrow.",
        ], result.GetProperty("leftOut").EnumerateArray().Select(x => $"{x.GetProperty("address").GetString()}: {x.GetProperty("reason").GetString()}").Order());
        Assert.Equal([fine], Email.Sent.Select(m => m.Target));
    }

    [Fact]
    public async Task AnEmailThatCouldntBeSent_IsReported()
    {
        var s = await SetupAsync();
        await AddHomeAsync(s.Manager, s.CommunityId, Home(email: NewEmail()));
        Email.RejectSends = true;

        var result = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId));

        Assert.Equal(0, result.GetProperty("invited").GetInt32());
        Assert.StartsWith("The email couldn't be sent.", result.GetProperty("leftOut")[0].GetProperty("reason").GetString());
    }

    // FR-009: batches cover every home exactly once.
    [Fact]
    public async Task ALargeCommunity_IsInvitedInBatches()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        await WithDbAsync(async db =>
        {
            db.Properties.AddRange(Enumerable.Range(1, HomeService.InviteBatch + 5).Select(n => HomeRules.NewHome(s.CommunityId, new HomeFields
            {
                Address = $"{n} Elm St", City = "Cary", State = "NC", Zip = "27513", OwnerName = "Maya Ortiz", OwnerEmail = $"owner{n}@example.com", MonthlyDues = 1m, DueDay = 1,
            }, Clock.UtcNow, Today)));
            await db.SaveChangesAsync();
        });

        var first = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId));
        var second = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId, first.GetProperty("next").GetGuid()));

        Assert.Equal((50, 5, JsonValueKind.Null), (first.GetProperty("invited").GetInt32(), second.GetProperty("invited").GetInt32(), second.GetProperty("next").ValueKind));
        Assert.Equal(55, (await InvitationsAsync(s.CommunityId)).Select(i => i.PropertyId).Distinct().Count());
    }

    // Edge case: "One person owns several homes".
    [Fact]
    public async Task AnOwnerOfTwoHomes_GetsAnInvitationForEach()
    {
        var s = await SetupAsync();
        var email = NewEmail();
        var homes = new[] { await AddHomeAsync(s.Manager, s.CommunityId, Home("1 A St", email: email)), await AddHomeAsync(s.Manager, s.CommunityId, Home("2 A St", email: email)) };

        var result = await JsonAsync(await InviteAllAsync(s.Manager, s.CommunityId));

        Assert.Equal(2, result.GetProperty("invited").GetInt32());
        Assert.Equal(homes.Order(), (await InvitationsAsync(s.CommunityId)).Select(i => i.PropertyId!.Value).Order());
        Assert.Equal(2, Email.Sent.Count(m => m.Target == email));
    }

    // Homes from seed data may have no owner record at all.
    [Fact]
    public async Task AHomeWithNoOwnerRecord_CountsAsHavingNoEmail_AndDoesntStopTheOthers()
    {
        var s = await SetupAsync();
        var bare = await CreatePropertyAsync(s.CommunityId, "1 Bare St");
        await WithDbAsync(db => db.Owners.Where(o => o.PropertyId == bare).ExecuteDeleteAsync());
        await AddHomeAsync(s.Manager, s.CommunityId, Home("2 Fine St", email: NewEmail()));

        var preview = await JsonAsync(await s.Manager.GetAsync(Homes(s.CommunityId, Path)));
        var result = await InviteAllAsync(s.Manager, s.CommunityId);

        Assert.Equal((1, 1), (preview.GetProperty("ready").GetInt32(), preview.GetProperty("noEmail").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(1, (await JsonAsync(result)).GetProperty("invited").GetInt32());
    }

    // FR-009a: a bulk invitation that is already running must not use an address that was just corrected.
    [Fact]
    public async Task AnEmailCorrectedWhileOwnersAreBeingInvited_IsNotSentTheOldWay()
    {
        var s = await SetupAsync();
        var (slow, mistyped, right) = (NewEmail(), NewEmail(), NewEmail());
        var homes = new List<Guid> { await AddHomeAsync(s.Manager, s.CommunityId, Home("1 A St")), await AddHomeAsync(s.Manager, s.CommunityId, Home("2 A St")) };
        // The database orders ids by their bytes, as Guid's text does.
        homes.Sort((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));
        await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homes[0]}"), new { ownerEmail = slow });
        await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homes[1]}"), new { ownerEmail = mistyped });
        Email.SendDelay = TimeSpan.FromSeconds(3);

        var inviting = InviteAllAsync(s.Manager, s.CommunityId);
        while (Email.Started == 0) await Task.Delay(20);
        (await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homes[1]}"), new { ownerEmail = right })).EnsureSuccessStatusCode();
        var result = await JsonAsync(await inviting);

        Assert.Equal((1, 0), (result.GetProperty("invited").GetInt32(), result.GetProperty("leftOut").GetArrayLength()));
        Assert.Equal([slow], Email.Sent.Select(m => m.Target));
        Assert.DoesNotContain(await InvitationsAsync(s.CommunityId), i => i.Email == mistyped);
    }

    // US3-AS7 while the community is being set up, which is when typos are usually found.
    [Fact]
    public async Task ChangingTheOwnersEmail_RevokesAnInvitationThatIsStillWaiting()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        var (mistyped, right) = (NewEmail(), NewEmail());
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home(email: mistyped));
        await InviteAllAsync(s.Manager, s.CommunityId);

        (await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{home}"), new { ownerEmail = right })).EnsureSuccessStatusCode();
        await InviteAllAsync(s.Manager, s.CommunityId);
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email);
        (await admin.PostAsync($"/api/v1/communities/{s.CommunityId}/activate", null)).EnsureSuccessStatusCode();

        Assert.Equal(InvitationRevokeReason.OwnerEmailChanged, (await InvitationsAsync(s.CommunityId)).Single(i => i.Email == mistyped).RevokeReason);
        Assert.Equal([right], Email.Sent.Select(m => m.Target));
    }

    // FR-009a: "nor anyone's access"
    [Fact]
    public async Task ChangingTheOwnersEmail_ChangesNobodysAccess()
    {
        var s = await SetupAsync();
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home(email: NewEmail()));
        using var resident = await ClientForAsync((await CreateResidentAsync(home)).Email);

        var res = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{home}"), new { ownerEmail = NewEmail() });

        Assert.Equal("HasAccess", (await JsonAsync(res)).GetProperty("access").GetString());
        Assert.Equal(HttpStatusCode.OK, (await resident.GetAsync("/api/v1/property")).StatusCode);
    }

    // FR-011, 017 FR-A1a as amended: nothing but seed and development code issues a claim code.
    [Fact]
    public void OnlySeedAndDevelopmentCode_IssuesClaimCodes()
    {
        var source = Board.BoardScopeEnforcementStaticAnalysisTests.LocateFeaturesDirectory().Parent!;
        var separator = System.IO.Path.DirectorySeparatorChar;
        var callers = source.GetFiles("*.cs", SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(source.FullName, f.FullName).Replace(separator, '/'))
            .Where(f => !f.StartsWith("obj/") && !f.StartsWith("bin/") && f != "Features/Auth/ClaimCodeService.cs")
            .Where(f => Regex.IsMatch(File.ReadAllText(System.IO.Path.Combine(source.FullName, f)), @"claimCodes?(Service)?\.IssueAsync\(", RegexOptions.IgnoreCase))
            .Order().ToList();

        Assert.Equal(["Features/DevTools/E2EClaimCodeEndpoint.cs", "Seed/AuthSeeder.cs"], callers);
    }

    // US3-AS5
    [Fact]
    public async Task InvitingOneOwner_MarksTheHomeInvited()
    {
        var s = await SetupAsync();
        var email = NewEmail();
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home(email: email));

        var res = await s.Manager.PostAsJsonAsync($"/api/v1/communities/{s.CommunityId}/residents/invitations", new { propertyId = home, email });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Single(Email.Sent, m => m.Target == email);
        Assert.Equal("Invited", (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0].GetProperty("access").GetString());
        Assert.True((await JsonAsync(await s.Manager.GetAsync(Homes(s.CommunityId, $"/{home}")))).GetProperty("sendsNow").GetBoolean());
    }

    // US3-AS7, FR-009a
    [Fact]
    public async Task ChangingTheOwnersEmail_RevokesTheInvitationToTheOldOne_AndNoOther()
    {
        var s = await SetupAsync();
        var (mistyped, right, tenant) = (NewEmail(), NewEmail(), NewEmail());
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home(email: mistyped));
        await InviteAllAsync(s.Manager, s.CommunityId);
        var oldToken = TokenSentTo(mistyped);
        await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, home, tenant, s.ManagerId, InvitationState.Pending);

        // The same address in other letters isn't a change, and neither is another field.
        await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{home}"), new { ownerEmail = mistyped.ToUpperInvariant(), dueDay = 3 });
        Assert.DoesNotContain(await InvitationsAsync(s.CommunityId), i => i.State == InvitationState.Revoked);

        (await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{home}"), new { ownerEmail = right })).EnsureSuccessStatusCode();

        var all = await InvitationsAsync(s.CommunityId);
        Assert.Equal((InvitationState.Revoked, InvitationRevokeReason.OwnerEmailChanged, s.ManagerId),
            all.Where(i => i.Email == mistyped).Select(i => (i.State, i.RevokeReason!.Value, i.RevokedByUserId!)).Single());
        Assert.Equal(InvitationState.Pending, all.Single(i => i.Email == tenant).State);
        var used = await CreateClient().PostAsJsonAsync("/api/v1/invitations/preview", new { token = oldToken });
        Assert.Equal((HttpStatusCode.Gone, "INVITATION_INVALID"), (used.StatusCode, await CodeAsync(used)));
        var invite = await s.Manager.PostAsJsonAsync($"/api/v1/communities/{s.CommunityId}/residents/invitations", new { propertyId = home, email = right });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
    }

    // US3-AS8, SC-004
    [Theory]
    [InlineData(CommunityRole.BoardMember)]
    [InlineData(CommunityRole.Accountant)]
    [InlineData(CommunityRole.Resident)]
    [InlineData(null)]
    public async Task OnlyAManager_MayInviteTheOwners(CommunityRole? role)
    {
        var s = await SetupAsync();
        await AddHomeAsync(s.Manager, s.CommunityId, Home(email: NewEmail()));
        var email = role switch
        {
            null => (await CreateManagerAsync(await CreateCommunityInAsync(s.CompanyId))).Email, // manages another community
            CommunityRole.Resident => (await CreateResidentAsync(await CreatePropertyAsync(s.CommunityId, "1 Old Rd"))).Email,
            { } r => (await CreateStaffAsync(s.CommunityId, r)).Email,
        };
        using var caller = await ClientForAsync(email);

        foreach (var res in new[] { await caller.GetAsync(Homes(s.CommunityId, Path)), await InviteAllAsync(caller, s.CommunityId) })
            Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (res.StatusCode, await CodeAsync(res)));

        Assert.Empty(await InvitationsAsync(s.CommunityId));
        Assert.Empty(Email.Sent);
    }
}
