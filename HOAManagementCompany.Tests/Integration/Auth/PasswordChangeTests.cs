using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Auth;

/// <summary>042 US2 and US3: changing a password while signed in, and who is signed out by a change or a reset.</summary>
public class PasswordChangeTests(TestDatabaseFixture fixture) : AccountRecoveryTestBase(fixture)
{
    // US2-AS2, FR-010, FR-011, and the US2 Independent Test
    [Fact]
    public async Task Changing_KeepsThisBrowserSignedIn_AndReplacesThePassword()
    {
        var user = await NewAccountAsync();
        var browser = await SignInAsync(user);

        var renewed = await BrowserAsync(await ChangeAsync(browser));

        await AssertSignedInAsync(renewed);
        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(renewed)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(user, Password)).StatusCode);
        Assert.Equal("Your NekoHOA password was changed", Assert.Single(MailTo(EmailOf(user))).Subject);
    }

    // FR-010: "stay signed in here" includes the home that was selected.
    [Fact]
    public async Task Changing_KeepsTheSelectedHome()
    {
        var (_, user, _) = await ResidentWithDocumentAsync();
        var second = await WithDbAsync(async db =>
        {
            var copy = await db.Properties.AsNoTracking().SingleAsync(p => db.UserProperties.Any(l => l.UserId == user && l.PropertyId == p.Id));
            copy.Id = Guid.NewGuid();
            copy.AccountNumber = $"T-{copy.Id:N}"[..20];
            db.Properties.Add(copy);
            db.UserProperties.Add(new UserProperty { UserId = user, PropertyId = copy.Id, LinkedAt = DateTimeOffset.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
            return copy.Id;
        });
        var browser = await SignInAsync(user);
        browser = await BrowserAsync(await browser.Http.PostAsJsonAsync("/api/v1/auth/switch-property", new { propertyId = second }));

        browser = await BrowserAsync(await ChangeAsync(browser));

        var property = await JsonAsync(await browser.Http.GetAsync("/api/v1/property"));
        Assert.Equal(second, property.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task AVeryLongCurrentPassword_WorksAsItDoesAtSignIn()
    {
        var user = await NewAccountAsync();
        var longPassword = "Aa1!" + new string('x', 300);
        var hash = new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), longPassword);
        await WithDbAsync(db => db.Users.Where(u => u.Id == user).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash)));

        await BrowserAsync(await ChangeAsync(await SignInAsync(user, longPassword), longPassword));
    }

    // US2-AS3
    [Fact]
    public async Task AWrongCurrentPassword_IsNamed_AndChangesNothing()
    {
        var user = await NewAccountAsync();
        var browser = await SignInAsync(user);

        var res = await ChangeAsync(browser, currentPassword: "Wr0ng!Password");

        Assert.Equal(["That isn't your current password."], await ProblemsAsync(res, "currentPassword"));
        await AssertSignedInAsync(browser);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, Password)).StatusCode);
        Assert.Empty(MailTo(EmailOf(user)));
    }

    // US2-AS4
    [Theory]
    [InlineData("Sh0rt!")]
    [InlineData("nouppercase1!")]
    [InlineData("")]
    public async Task APasswordThatBreaksARule_IsNamed_AndChangesNothing(string password)
    {
        var user = await NewAccountAsync();
        var browser = await SignInAsync(user);

        Assert.NotEmpty(await ProblemsAsync(await ChangeAsync(browser, newPassword: password), "newPassword"));

        await AssertSignedInAsync(browser);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, Password)).StatusCode);
    }

    // US2-AS5, FR-007
    [Fact]
    public async Task AfterTooManyWrongPasswords_EvenTheRightOneIsRefused()
    {
        var user = await NewAccountAsync();
        var browser = await SignInAsync(user);
        for (var i = 0; i < 10; i++) await ProblemsAsync(await ChangeAsync(browser, currentPassword: "Wr0ng!Password"), "currentPassword");

        await AssertRefusedAsync(await ChangeAsync(browser), HttpStatusCode.TooManyRequests, "TOO_MANY_ATTEMPTS");

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(user, NewPassword)).StatusCode);
    }

    // US2-AS6
    [Fact]
    public async Task WithoutASession_ItIsRefused() =>
        await AssertRefusedAsync(await Client.PostAsJsonAsync(Changes, new { currentPassword = Password, newPassword = NewPassword }),
            HttpStatusCode.Unauthorized, "UNAUTHORIZED");

    // US3-AS1, US3-AS5, SC-003
    [Fact]
    public async Task AChange_EndsTheOtherBrowser_AtItsNextRequest_AndNobodyElses()
    {
        var user = await NewAccountAsync();
        var here = await SignInAsync(user);
        var there = await SignInAsync(user);
        var somebodyElse = await SignInAsync(await NewAccountAsync());

        here = await BrowserAsync(await ChangeAsync(here));

        await AssertSignedOutAsync(there);
        await AssertSignedInAsync(here);
        await AssertSignedInAsync(somebodyElse);
        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(somebodyElse)).StatusCode);
    }

    // US3-AS2, US3-AS5, SC-003
    [Fact]
    public async Task AReset_EndsEveryBrowser_AndNobodyElses()
    {
        var user = await NewAccountAsync();
        Browser[] browsers = [await SignInAsync(user), await SignInAsync(user)];
        var somebodyElse = await SignInAsync(await NewAccountAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(await NewLinkAsync(user))).StatusCode);

        foreach (var browser in browsers) await AssertSignedOutAsync(browser);
        await AssertSignedInAsync(somebodyElse);
    }

    // A tab whose access token has ended can still sign out for good.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SigningOut_WithoutAWorkingAccessToken_EndsTheSessionOfItsCookie(bool withCookie)
    {
        var user = await NewAccountAsync();
        var browser = await SignInAsync(user);
        var other = await SignInAsync(user);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Add("Authorization", "Bearer ended");
        if (withCookie) request.Headers.Add("Cookie", browser.Cookie);

        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(request)).StatusCode);

        Assert.Equal(withCookie ? HttpStatusCode.Unauthorized : HttpStatusCode.OK, (await RenewAsync(browser)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(other)).StatusCode);
    }

    // FR-010: a request that was let in just before the change ends only what its own password opened.
    [Fact]
    public async Task ALateSignOutUnderTheOldPassword_LeavesTheNewSessionAlone()
    {
        var user = await NewAccountAsync();
        var browser = await SignInAsync(user);
        var oldStamp = Services.SessionStampClaim(user).Value;
        browser = await BrowserAsync(await ChangeAsync(browser));

        using (var scope = NewScope())
            await scope.ServiceProvider.GetRequiredService<AuthService>().LogoutAsync(user, oldStamp);

        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(browser)).StatusCode);
    }

    // The cookie alone is enough to sign out, so a page on another site must not be able to send it.
    [Fact]
    public async Task SigningOutWithTheCookieAlone_FromAnotherSite_EndsNothing()
    {
        var browser = await SignInAsync(await NewAccountAsync());
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Add("Cookie", browser.Cookie);
        request.Headers.Add("Origin", "https://evil.example");

        Assert.False((await Client.SendAsync(request)).Headers.Contains("Set-Cookie"));

        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(browser)).StatusCode);
    }

    // US3-AS3, and the US3 Independent Test
    [Theory]
    [InlineData("change")]
    [InlineData("reset")]
    public async Task AConnectedAiApp_IsDisconnected(string how)
    {
        var (_, user, _) = await ResidentWithDocumentAsync();
        var app = await ConnectAsync(user);
        var (waitingCode, waitingClient) = await ApproveAsync(user);
        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(app.Access)).StatusCode);

        var done = how == "change" ? await ChangeAsync(await SignInAsync(user)) : await ResetAsync(await NewLinkAsync(user));
        Assert.True(done.IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await PingMcpAsync(app.Access)).StatusCode);
        await AssertInvalidGrantAsync(await RefreshAsync(app.Refresh, app.ClientId));
        await AssertInvalidGrantAsync(await ExchangeAsync(waitingCode, waitingClient));
        var list = await JsonAsync(await (await SignInAsync(user, NewPassword)).Http.GetAsync("/api/v1/ai-connections"));
        Assert.Equal(0, list.GetProperty("total").GetInt32());
    }

    // US3-AS4. Holding the account's row keeps both requests between reading the old password and saving.
    // Whichever goes first when it is let go, the other session has to be dead.
    [Theory]
    [InlineData("renews")]
    [InlineData("signs in")]
    [InlineData("switches mode")]
    public async Task ASessionMadeDuringTheChange_DoesntWork(string other)
    {
        var user = await NewAccountAsync();
        var here = await SignInAsync(user);
        var there = await SignInAsync(user);

        Task<HttpResponseMessage> made, change;
        await using (var holder = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await holder.OpenAsync();
            await using var tx = await holder.BeginTransactionAsync();
            await using (var hold = new NpgsqlCommand("""SELECT 1 FROM "AspNetUsers" WHERE "Id" = @id FOR UPDATE""", holder, tx))
            {
                hold.Parameters.AddWithValue("id", user);
                await hold.ExecuteScalarAsync();
            }
            made = other switch
            {
                "renews" => RenewAsync(there),
                "signs in" => LoginAsync(user, Password),
                _ => there.Http.PostAsJsonAsync("/api/v1/auth/board-mode", new { mode = "Resident" }),
            };
            await WaitingAsync(1);
            change = ChangeAsync(here);
            await WaitingAsync(2);
            await tx.CommitAsync();
        }

        // FR-010: and the browser it was changed in keeps its new one.
        here = await BrowserAsync(await change);
        await AssertSignedInAsync(here);
        if ((await made).IsSuccessStatusCode) await AssertSignedOutAsync(await BrowserAsync(await made));
        await AssertSignedOutAsync(there);
        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(here)).StatusCode);

        async Task WaitingAsync(int count) => await WaitingForTheRowAsync(count);
    }

    // US3-AS4, the other order: the change is first in line for the account's row, so it commits before the
    // other request saves the session it made under the old password. Nothing revokes that session after it is
    // saved; only its old session stamp ends it (FR-009).
    [Theory]
    [InlineData("renews")]
    [InlineData("signs in")]
    [InlineData("switches mode")]
    public async Task ASessionMadeDuringTheChange_DoesntWork_WhenTheChangeGoesFirst(string other)
    {
        var user = await NewAccountAsync();
        var here = await SignInAsync(user);
        var there = await SignInAsync(user);

        Task<HttpResponseMessage> made, change;
        await using (var holder = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await holder.OpenAsync();
            await using var tx = await holder.BeginTransactionAsync();
            await using (var hold = new NpgsqlCommand("""SELECT 1 FROM "AspNetUsers" WHERE "Id" = @id FOR UPDATE""", holder, tx))
            {
                hold.Parameters.AddWithValue("id", user);
                await hold.ExecuteScalarAsync();
            }
            change = ChangeAsync(here);
            await WaitingForTheRowAsync(1);
            made = other switch
            {
                "renews" => RenewAsync(there),
                "signs in" => LoginAsync(user, Password),
                _ => there.Http.PostAsJsonAsync("/api/v1/auth/board-mode", new { mode = "Resident" }),
            };
            await WaitingForTheRowAsync(2);
            await tx.CommitAsync();
        }

        here = await BrowserAsync(await change);
        await AssertSignedInAsync(here);
        var late = await made;
        if (other == "renews")
        {
            // The renewal reads the old session after the change revoked it, so it gets none at all. It waits for
            // the account before it touches its token, so that the two never wait for each other.
            Assert.DoesNotContain(LogSink.JsonLines, line => line.Contains("40P01"));
            await AssertRefusedAsync(late, HttpStatusCode.Unauthorized, "INVALID_REFRESH_TOKEN");
        }
        else
        {
            // The sign-in or mode switch read the old password before the change and saved its session after,
            // so the session exists and is not revoked; it still must not renew.
            var lateBrowser = await BrowserAsync(late);
            await AssertRefusedAsync(await RenewAsync(lateBrowser), HttpStatusCode.Unauthorized, "INVALID_REFRESH_TOKEN");
        }
        await AssertSignedOutAsync(there);
        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(here)).StatusCode);
    }

    private async Task WaitingForTheRowAsync(int count)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await WithDbAsync(db => db.Database.SqlQuery<int>(
                    $"""SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'""").SingleAsync()) >= count)
                return;
            await Task.Delay(100);
        }
        Assert.Fail($"{count} requests should be waiting for the account's row.");
    }
}

/// <summary>042 US4-AS1, FR-012: all four requests use the per-client sign-in limit.</summary>
public class AccountRecoveryRateLimitTests(TestDatabaseFixture fixture) : AccountRecoveryTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() => new Dictionary<string, string?>
    {
        ["RateLimiting:AuthPermitsPerMinute"] = "2",
        ["RateLimiting:TrustedEdge:SecretHeaderName"] = "X-Edge-Auth",
        ["RateLimiting:TrustedEdge:SecretHeaderValue"] = "edge-secret-test",
    };

    [Theory]
    [InlineData(Requests, HttpStatusCode.Accepted)]
    [InlineData(Checks, HttpStatusCode.NotFound)]
    [InlineData(Resets, HttpStatusCode.NotFound)]
    [InlineData(Changes, HttpStatusCode.UnprocessableEntity)]
    public async Task ABurstFromOneClient_IsRefused_AndAnotherClientIsnt(string path, HttpStatusCode served)
    {
        var browser = ClientWithToken(MintToken(await NewAccountAsync()));
        async Task<HttpStatusCode> SendAsync(string client)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(new { email = "nobody@example.com", token = "never-issued", newPassword = NewPassword, currentPassword = "Wr0ng!Password" }),
            };
            request.Headers.Add("X-Edge-Auth", "edge-secret-test");
            request.Headers.Add("CF-Connecting-IP", client);
            return (await browser.SendAsync(request)).StatusCode;
        }

        Assert.Equal(served, await SendAsync("203.0.113.42"));
        Assert.Equal(served, await SendAsync("203.0.113.42"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync("203.0.113.42"));
        Assert.Equal(served, await SendAsync("203.0.113.43"));
    }
}

/// <summary>042: end-to-end tests read the newest link, where test support is on.</summary>
public class PasswordLinkVaultTests(TestDatabaseFixture fixture) : AccountRecoveryTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["DevTools:E2ECleanupEnabled"] = "true" };

    [Fact]
    public async Task TheNewestLink_IsReadableFromTheVault()
    {
        var user = await NewAccountAsync();
        var token = await NewLinkAsync(user);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(token)).StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/e2e/auth-codes?contact={Uri.EscapeDataString(EmailOf(user))}");
        request.Headers.Add("X-Scheduler-Secret", "test-scheduler-shared-secret-placeholder");
        var body = await JsonAsync(await Client.SendAsync(request));

        Assert.EndsWith($"/reset-password#t={token}", body.GetProperty("resetLink").GetString());
    }
}
