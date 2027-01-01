using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Homes;

/// <summary>038 US4: retiring a home and bringing it back.</summary>
public class RetireHomeTests(TestDatabaseFixture fixture) : HomesTestBase(fixture)
{
    private static Task<HttpResponseMessage> RetireAsync(HttpClient client, Guid community, Guid home) => client.PostAsync(Homes(community, $"/{home}/retire"), null);

    private static Task<HttpResponseMessage> RestoreAsync(HttpClient client, Guid community, Guid home) => client.PostAsync(Homes(community, $"/{home}/restore"), null);

    /// <summary>$20.00 owed, so the history has something to lose.</summary>
    private Task AddChargeAsync(Guid home) => WithDbAsync(async db =>
    {
        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(), PropertyId = home, Sequence = 1, EntryDate = Today, Description = "Dues", ChargeAmount = 20m, RunningBalance = 20m,
            EntryType = LedgerEntryType.RegularAssessment,
        });
        await db.SaveChangesAsync();
    });

    private static object Enrollment => new { amountType = "balance", draftDay = 1, setupIntentId = "seti_test", mandateAccepted = true };

    // US4-AS2, FR-010
    [Fact]
    public async Task RetiringAHome_EndsItsAutopayAndInvitations_AndKeepsItsHistory()
    {
        var s = await SetupAsync();
        var home = await CreatePropertyAsync(s.CommunityId, "16 Lantern Way");
        var (janeId, janeEmail) = await CreateResidentAsync(home);
        var (samId, samEmail) = await CreateResidentAsync(home);
        var autopay = await CreateAutopayAsync(home, janeId);
        var (pendingId, token) = await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, home, "kim@example.com", s.ManagerId, InvitationState.Pending);
        var otherHome = await CreatePropertyAsync(s.CommunityId, "18 Lantern Way");
        var otherAutopay = await CreateAutopayAsync(otherHome, null);
        var (otherInvitation, _) = await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, otherHome, "lee@example.com", s.ManagerId, InvitationState.Pending);
        await AddChargeAsync(home);

        var res = await RetireAsync(s.Manager, s.CommunityId, home);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True((await JsonAsync(res)).GetProperty("retired").GetBoolean());
        var schedules = await WithDbAsync(db => db.RecurringPayments.AsNoTracking().Where(r => r.Id == autopay || r.Id == otherAutopay).ToDictionaryAsync(r => r.Id));
        Assert.Equal(("inactive", RecurringCancellationReasons.HomeRetired), (schedules[autopay].Status, schedules[autopay].CancellationReason));
        Assert.Equal("active", schedules[otherAutopay].Status);
        var invitations = await WithDbAsync(db => db.Invitations.AsNoTracking().Where(i => i.CommunityId == s.CommunityId).ToDictionaryAsync(i => i.Id));
        Assert.Equal((InvitationState.Revoked, InvitationRevokeReason.HomeRetired), (invitations[pendingId].State, invitations[pendingId].RevokeReason));
        Assert.Equal(InvitationState.Pending, invitations[otherInvitation].State);
        var link = await CreateClient().PostAsJsonAsync("/api/v1/invitations/preview", new { token });
        Assert.Equal((HttpStatusCode.Gone, "INVITATION_INVALID"), (link.StatusCode, await CodeAsync(link)));

        // Each resident is told once, and can still see what the home owes.
        Assert.Equal(new[] { janeEmail, samEmail }.Order(), Email.Sent.Select(m => m.Target).Order());
        Assert.All(Email.Sent, m => Assert.Contains("your community retired this home", m.Body));
        Assert.Equal(2, await WithDbAsync(db => db.UserProperties.CountAsync(up => up.PropertyId == home)));
        using var jane = await ClientForAsync(janeEmail);
        var ledger = await JsonAsync(await jane.GetAsync("/api/v1/payments/ledger"));
        Assert.Equal(1, ledger.GetProperty("items").GetArrayLength());
        Assert.Equal(20m, ledger.GetProperty("items")[0].GetProperty("runningBalance").GetDecimal());
        Assert.Equal("retired", (await JsonAsync(await jane.GetAsync("/api/v1/property"))).GetProperty("status").GetString());

        // Repeating it changes and sends nothing.
        Assert.Equal(HttpStatusCode.OK, (await RetireAsync(s.Manager, s.CommunityId, home)).StatusCode);
        Assert.Equal(2, Email.Sent.Count);
        Assert.Single(LogSink.JsonLines, l => l.Contains("HomeChange") && l.Contains(home.ToString()) && l.Contains("\"Retired\""));
    }

    // US4-AS3
    [Fact]
    public async Task ARetiredHome_IsOnlyUnderRetired_AndNotCountedElsewhere()
    {
        var s = await SetupAsync();
        var retired = await AddHomeAsync(s.Manager, s.CommunityId, Home("16 Lantern Way", "Priya Raman"));
        var mine = await AddHomeAsync(s.Manager, s.CommunityId, Home("18 Lantern Way"));
        await WithDbAsync(db => db.DirectoryFields.Where(f => f.PropertyId == retired).ExecuteUpdateAsync(u => u.SetProperty(f => f.Shared, true)));
        using var neighbor = await ClientForAsync((await CreateResidentAsync(mine)).Email);
        Assert.Equal(1, (await JsonAsync(await neighbor.GetAsync("/api/v1/community/directory"))).GetProperty("neighbors").GetArrayLength());

        (await RetireAsync(s.Manager, s.CommunityId, retired)).EnsureSuccessStatusCode();

        var current = await ListAsync(s.Manager, s.CommunityId);
        Assert.Equal(["18 Lantern Way"], Addresses(current));
        Assert.Equal([1, 0, 0, 1], Counts(current));
        Assert.Equal(["16 Lantern Way"], Addresses(await ListAsync(s.Manager, s.CommunityId, "?filter=retired")));
        var residents = await JsonAsync(await s.Manager.GetAsync($"/api/v1/communities/{s.CommunityId}/residents"));
        Assert.Equal((1, 1, 0), (residents.GetProperty("total").GetInt32(), residents.GetProperty("counts").GetProperty("all").GetInt32(), residents.GetProperty("counts").GetProperty("noResident").GetInt32()));
        var directory = await JsonAsync(await neighbor.GetAsync("/api/v1/community/directory"));
        Assert.Equal((0, 1), (directory.GetProperty("neighbors").GetArrayLength(), directory.GetProperty("totalHouseholds").GetInt32()));
    }

    // US4-AS4
    [Fact]
    public async Task ARetiredHome_TakesNoInvitationAndNoAutopay()
    {
        var s = await SetupAsync();
        var home = await CreatePropertyAsync(s.CommunityId, "16 Lantern Way");
        using var resident = await ClientForAsync((await CreateResidentAsync(home)).Email);
        (await RetireAsync(s.Manager, s.CommunityId, home)).EnsureSuccessStatusCode();

        var invite = await s.Manager.PostAsJsonAsync($"/api/v1/communities/{s.CommunityId}/residents/invitations", new { propertyId = home, email = "kim@example.com" });
        var enroll = await resident.PutAsJsonAsync("/api/v1/payments/recurring", Enrollment);
        var saveCard = await resident.PostAsync("/api/v1/payments/recurring/setup-intent", null);

        foreach (var res in new[] { invite, enroll, saveCard })
            Assert.Equal((HttpStatusCode.Conflict, "HOME_RETIRED"), (res.StatusCode, await CodeAsync(res)));
        Assert.False(await WithDbAsync(db => db.Invitations.AnyAsync(i => i.PropertyId == home)));
        Assert.False(await WithDbAsync(db => db.RecurringPayments.AnyAsync(r => r.PropertyId == home)));
    }

    // FR-010: "No more dues are charged to it", so none are offered either.
    [Fact]
    public async Task ARetiredHome_IsOfferedNoNextDues_OnlyWhatItOwes()
    {
        var s = await SetupAsync();
        var home = await CreatePropertyAsync(s.CommunityId);
        await AddChargeAsync(home);
        using var resident = await ClientForAsync((await CreateResidentAsync(home)).Email);
        var before = await JsonAsync(await resident.GetAsync("/api/v1/payments/options"));
        (await RetireAsync(s.Manager, s.CommunityId, home)).EnsureSuccessStatusCode();

        var after = await JsonAsync(await resident.GetAsync("/api/v1/payments/options"));
        var dashboard = await JsonAsync(await resident.GetAsync("/api/v1/dashboard"));

        Assert.Equal((20m, 250m), (before.GetProperty("currentBalance").GetDecimal(), before.GetProperty("nextAssessment").GetDecimal()));
        Assert.Equal((20m, 0m, JsonValueKind.Null), (after.GetProperty("currentBalance").GetDecimal(), after.GetProperty("nextAssessment").GetDecimal(), after.GetProperty("nextAssessmentDueDate").ValueKind));
        Assert.Equal((20m, JsonValueKind.Null), (dashboard.GetProperty("currentBalance").GetDecimal(), dashboard.GetProperty("balanceDueDate").ValueKind));
    }

    // FR-010, after two lots are merged: the retired one was linked first, and must not be the one they land on and pay.
    [Fact]
    public async Task SomeoneWithACurrentHomeToo_IsSignedInToThatOne()
    {
        var s = await SetupAsync();
        var retired = await CreatePropertyAsync(s.CommunityId, "16 Lantern Way");
        var current = await CreatePropertyAsync(s.CommunityId, "18 Lantern Way");
        var (janeId, janeEmail) = await CreateResidentAsync(retired);
        await LinkResidentAsync(janeId, current);
        await WithDbAsync(db => db.UserProperties.Where(up => up.PropertyId == retired)
            .ExecuteUpdateAsync(u => u.SetProperty(up => up.LinkedAt, DateTimeOffset.UtcNow.AddYears(-1))));
        async Task<(string?, string?[])> SignInAsync()
        {
            using var jane = await ClientForAsync(janeEmail);
            var homes = (await JsonAsync(await jane.GetAsync("/api/v1/auth/me"))).GetProperty("properties");
            return ((await JsonAsync(await jane.GetAsync("/api/v1/property"))).GetProperty("address").GetString(),
                homes.EnumerateArray().Select(h => h.GetProperty("address").GetString()).ToArray());
        }
        Assert.Equal("16 Lantern Way", (await SignInAsync()).Item1);

        (await RetireAsync(s.Manager, s.CommunityId, retired)).EnsureSuccessStatusCode();

        var (landedOn, listed) = await SignInAsync();
        Assert.Equal("18 Lantern Way", landedOn);
        Assert.Equal(["18 Lantern Way", "16 Lantern Way"], listed);
    }

    // US4-AS7
    [Fact]
    public async Task AResidentOfARetiredHome_CanStillBeRemoved()
    {
        var s = await SetupAsync();
        var home = await CreatePropertyAsync(s.CommunityId, "16 Lantern Way");
        var (janeId, janeEmail) = await CreateResidentAsync(home);
        using var jane = await ClientForAsync(janeEmail);
        (await RetireAsync(s.Manager, s.CommunityId, home)).EnsureSuccessStatusCode();
        var url = $"/api/v1/communities/{s.CommunityId}/residents/{home}";

        var before = await JsonAsync(await s.Manager.GetAsync(url));
        var removed = await s.Manager.DeleteAsync($"{url}/{janeId}");

        Assert.Equal(janeId, Assert.Single(before.GetProperty("residents").EnumerateArray()).GetProperty("userId").GetString());
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(0, (await JsonAsync(await s.Manager.GetAsync(url))).GetProperty("residents").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.GetAsync("/api/v1/property")).StatusCode);
    }

    // US4-AS2 while the community is being set up: nobody may be emailed a link at activation.
    [Fact]
    public async Task RetiringAHome_RevokesAnInvitationThatIsStillWaiting()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home());
        (await s.Manager.PostAsJsonAsync(Homes(s.CommunityId, "/owner-invitations"), new { })).EnsureSuccessStatusCode();

        (await RetireAsync(s.Manager, s.CommunityId, home)).EnsureSuccessStatusCode();
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email);
        (await admin.PostAsync($"/api/v1/communities/{s.CommunityId}/activate", null)).EnsureSuccessStatusCode();

        Assert.Equal((InvitationState.Revoked, InvitationRevokeReason.HomeRetired),
            await WithDbAsync(db => db.Invitations.Where(i => i.PropertyId == home).Select(i => new ValueTuple<InvitationState, InvitationRevokeReason>(i.State, i.RevokeReason!.Value)).SingleAsync()));
        Assert.Empty(Email.Sent);
    }

    // 030 FR-024d: with only retired homes, the Residents area is empty, not waiting for homes to be added.
    [Fact]
    public async Task WithOnlyRetiredHomes_TheResidentsAreaStillKnowsThereAreHomes()
    {
        var s = await SetupAsync();
        (await RetireAsync(s.Manager, s.CommunityId, await CreatePropertyAsync(s.CommunityId))).EnsureSuccessStatusCode();
        var residents = await JsonAsync(await s.Manager.GetAsync($"/api/v1/communities/{s.CommunityId}/residents"));
        Assert.Equal((0, true), (residents.GetProperty("total").GetInt32(), residents.GetProperty("propertiesLoaded").GetBoolean()));
    }

    // Edge case: "A retired home's address is added again".
    [Fact]
    public async Task AddingARetiredHomesAddress_SaysToBringItBack()
    {
        var s = await SetupAsync();
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home());
        (await RetireAsync(s.Manager, s.CommunityId, home)).EnsureSuccessStatusCode();

        var body = await JsonAsync(await s.Manager.PostAsJsonAsync(Homes(s.CommunityId), Home()));

        Assert.Equal(("HOME_EXISTS", $"12 Lantern Way is a retired home in {s.Name}. Bring it back instead."), (body.GetProperty("code").GetString(), body.GetProperty("message").GetString()));
    }

    // US4-AS5
    [Fact]
    public async Task BringingAHomeBack_KeepsEverythingButAutopayAndInvitations()
    {
        var s = await SetupAsync();
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home());
        var (residentId, residentEmail) = await CreateResidentAsync(home);
        var autopay = await CreateAutopayAsync(home, residentId);
        var (invitation, _) = await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, home, "kim@example.com", s.ManagerId, InvitationState.Pending);
        var before = (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0].GetRawText();
        await AddChargeAsync(home);
        (await RetireAsync(s.Manager, s.CommunityId, home)).EnsureSuccessStatusCode();

        var res = await RestoreAsync(s.Manager, s.CommunityId, home);

        Assert.Equal((HttpStatusCode.OK, before), (res.StatusCode, await res.Content.ReadAsStringAsync()));
        Assert.Equal(before, (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0].GetRawText());
        Assert.Equal(20m, (await JsonAsync(await s.Manager.GetAsync(Homes(s.CommunityId, $"/{home}")))).GetProperty("balance").GetDecimal());
        Assert.Equal(1, await WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.PropertyId == home)));
        Assert.Single(LogSink.JsonLines, l => l.Contains("HomeChange") && l.Contains(home.ToString()) && l.Contains("\"BroughtBack\""));
        Assert.Equal("inactive", await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).Select(r => r.Status).SingleAsync()));
        Assert.Equal(InvitationState.Revoked, await WithDbAsync(db => db.Invitations.Where(i => i.Id == invitation).Select(i => i.State).SingleAsync()));
        using var resident = await ClientForAsync(residentEmail);
        Assert.Equal("active", (await JsonAsync(await resident.GetAsync("/api/v1/property"))).GetProperty("status").GetString());
        Assert.NotEqual("HOME_RETIRED", (await resident.PutAsJsonAsync("/api/v1/payments/recurring", Enrollment)) is { IsSuccessStatusCode: false } refused ? await CodeAsync(refused) : null);
    }

    // US4-AS6, SC-004
    [Theory]
    [InlineData(CommunityRole.BoardMember)]
    [InlineData(CommunityRole.Accountant)]
    [InlineData(CommunityRole.Resident)]
    [InlineData(null)]
    public async Task OnlyAManagerOfTheCommunity_MayRetireOrBringBack(CommunityRole? role)
    {
        var s = await SetupAsync();
        var current = await CreatePropertyAsync(s.CommunityId, "1 Old Rd");
        var retired = await CreatePropertyAsync(s.CommunityId, "2 Old Rd");
        (await RetireAsync(s.Manager, s.CommunityId, retired)).EnsureSuccessStatusCode();
        var ownCommunity = await CreateCommunityInAsync(s.CompanyId);
        var email = role switch
        {
            null => (await CreateManagerAsync(ownCommunity)).Email, // manages another community
            CommunityRole.Resident => (await CreateResidentAsync(current)).Email,
            { } r => (await CreateStaffAsync(s.CommunityId, r)).Email,
        };
        using var caller = await ClientForAsync(email);

        var attempts = new List<HttpResponseMessage> { await RetireAsync(caller, s.CommunityId, current), await RestoreAsync(caller, s.CommunityId, retired) };
        if (role is null) // the same homes, under the caller's own community
            attempts.AddRange([await RetireAsync(caller, ownCommunity, current), await RestoreAsync(caller, ownCommunity, retired)]);

        foreach (var res in attempts)
            Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (res.StatusCode, await CodeAsync(res)));
        Assert.Equal(["active", "retired"], await WithDbAsync(db => db.Properties.Where(p => p.CommunityId == s.CommunityId).OrderBy(p => p.Address).Select(p => p.Status).ToListAsync()));
    }
}
