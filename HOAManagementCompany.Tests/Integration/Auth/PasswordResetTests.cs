using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Auth;

/// <summary>042 US1: getting back in with an emailed link, and what each link that doesn't work says.</summary>
public class PasswordResetTests(TestDatabaseFixture fixture) : AccountRecoveryTestBase(fixture)
{
    // US1-AS2, FR-003, FR-004
    [Fact]
    public async Task ALink_IsEmailedOnce_InAnyLetterCase_AndWorksForOneHour()
    {
        var user = await NewAccountAsync();

        var token = await NewLinkAsync(user, EmailOf(user).ToUpperInvariant());

        var mail = Assert.Single(MailTo(EmailOf(user)));
        Assert.Contains($"/reset-password#t={token}", mail.Body);
        Assert.Contains("for 1 hour", mail.Body);
        Assert.Equal(43, token.Length); // 256 bits
        var stored = await StoredLinkAsync(token);
        Assert.Equal((user, Clock.UtcNow.AddHours(1), null), (stored.UserId, stored.ExpiresAt, stored.UsedAt));
        Assert.Equal(HttpStatusCode.OK, (await CheckAsync(token)).StatusCode);
    }

    // US1-AS3, FR-002, SC-002 and the edge case of an email that can't be delivered
    [Theory]
    [InlineData("fast")]
    [InlineData("slow")]
    [InlineData("failing")]
    public async Task AKnownAndAnUnknownEmail_GetTheSameAnswer_AfterTheSameTime(string provider)
    {
        var user = await NewAccountAsync();
        var stranger = $"nobody-{Guid.NewGuid():N}@example.com";
        Email.SendDelay = provider == "slow" ? TimeSpan.FromSeconds(4) : TimeSpan.Zero;
        Email.RejectSends = provider == "failing";
        await Client.PostAsJsonAsync(Requests, new { email = $"warm-up-{Guid.NewGuid():N}@example.com" });

        async Task<(HttpStatusCode, string, TimeSpan)> AskAsync(string email)
        {
            var watch = Stopwatch.StartNew();
            // Done once the declared length is in, as over a real connection. The test server itself
            // would wait for the whole request.
            using var request = new HttpRequestMessage(HttpMethod.Post, Requests) { Content = JsonContent.Create(new { email }) };
            var res = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            var body = new byte[res.Content.Headers.ContentLength!.Value];
            await (await res.Content.ReadAsStreamAsync()).ReadExactlyAsync(body);
            return (res.StatusCode, Encoding.UTF8.GetString(body), watch.Elapsed);
        }
        var (knownStatus, knownBody, knownTime) = await AskAsync(EmailOf(user));
        var (strangerStatus, strangerBody, strangerTime) = await AskAsync(stranger);

        Assert.Equal(HttpStatusCode.Accepted, knownStatus);
        Assert.Equal(knownStatus, strangerStatus);
        Assert.Equal("""{"status":"if_eligible_a_link_was_sent"}""", knownBody);
        Assert.Equal(knownBody, strangerBody);
        Assert.All([knownTime, strangerTime], t => Assert.InRange(t.TotalSeconds, 0.95, 3));
        Assert.Empty(MailTo(stranger));
        Assert.Equal(1, await WithDbAsync(db => db.PasswordResets.CountAsync(r => r.UserId == user)));
    }

    // US1-AS4
    [Theory]
    [InlineData("")]
    [InlineData("maya")]
    public async Task SomethingThatIsntAnEmail_IsNamedAtTheField_AndNothingIsSent(string email)
    {
        Assert.NotEmpty(await ProblemsAsync(await Client.PostAsJsonAsync(Requests, new { email }), "email"));
        Assert.Empty(Email.Sent);
    }

    // US1-AS5, US1-AS12, FR-010, FR-011
    [Fact]
    public async Task AWorkingLink_NamesTheAccount_ReplacesThePassword_AndTellsTheAccount()
    {
        var user = await NewAccountAsync();
        var token = await NewLinkAsync(user);
        Assert.Equal(EmailOf(user), (await JsonAsync(await CheckAsync(token))).GetProperty("email").GetString());

        var res = await ResetAsync(token);

        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.StartsWith("neko_refresh=;", Assert.Single(res.Headers.GetValues("Set-Cookie")));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(user, Password)).StatusCode);
        var notice = MailTo(EmailOf(user))[^1];
        Assert.Equal("Your NekoHOA password was changed", notice.Subject);
        Assert.Contains("/forgot-password", notice.Body);
    }

    // US1-AS6, SC-004: used, or voided by another link or by a change while signed in
    [Theory]
    [InlineData("used")]
    [InlineData("another link")]
    [InlineData("a change")]
    public async Task AUsedLink_IsRefused_AndChangesNothing(string how)
    {
        var user = await NewAccountAsync();
        var token = await NewLinkAsync(user);
        var first = how switch
        {
            "used" => await ResetAsync(token),
            "another link" => await ResetAsync(await NewLinkAsync(user)),
            _ => await ChangeAsync(await SignInAsync(user)),
        };
        Assert.True(first.IsSuccessStatusCode);

        await AssertRefusedAsync(await CheckAsync(token), HttpStatusCode.Gone, "RESET_LINK_USED");
        await AssertRefusedAsync(await ResetAsync(token, "Th1rd!Password"), HttpStatusCode.Gone, "RESET_LINK_USED");

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, NewPassword)).StatusCode);
        // Used stays used, also once it is too old (FR-005).
        Clock.UtcNow = Clock.UtcNow.AddHours(2);
        await AssertRefusedAsync(await CheckAsync(token), HttpStatusCode.Gone, "RESET_LINK_USED");
    }

    // US1-AS7, SC-004
    [Fact]
    public async Task AnExpiredLink_IsRefused_AndChangesNothing()
    {
        var user = await NewAccountAsync();
        var token = await NewLinkAsync(user);
        Clock.UtcNow = Clock.UtcNow.AddHours(1).AddSeconds(-1);
        Assert.Equal(HttpStatusCode.OK, (await CheckAsync(token)).StatusCode);

        Clock.UtcNow = Clock.UtcNow.AddSeconds(1);

        await AssertRefusedAsync(await CheckAsync(token), HttpStatusCode.Gone, "RESET_LINK_EXPIRED");
        await AssertRefusedAsync(await ResetAsync(token), HttpStatusCode.Gone, "RESET_LINK_EXPIRED");
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, Password)).StatusCode);
    }

    // US1-AS8
    [Fact]
    public async Task ALinkThatWasNeverIssued_IsRefused()
    {
        await AssertRefusedAsync(await CheckAsync("never-issued"), HttpStatusCode.NotFound, "RESET_LINK_INVALID");
        await AssertRefusedAsync(await ResetAsync("never-issued"), HttpStatusCode.NotFound, "RESET_LINK_INVALID");
    }

    // US1-AS10, FR-006
    [Theory]
    [InlineData("Sh0rt!", "at least 8 characters")]
    [InlineData("no-upper-case-1", "uppercase")]
    [InlineData("NO-LOWER-CASE-1", "lowercase")]
    [InlineData("No-Number-Here", "digit")]
    [InlineData("NoSymbol123", "non alphanumeric")]
    public async Task APasswordThatBreaksARule_IsNamed_AndTheLinkStillWorks(string password, string named)
    {
        var user = await NewAccountAsync();
        var token = await NewLinkAsync(user);

        Assert.Contains(named, Assert.Single(await ProblemsAsync(await ResetAsync(token, password), "newPassword")));

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(token)).StatusCode);
    }

    // US1-AS11, FR-008, and the US1 Independent Test
    [Fact]
    public async Task ALockedOutPerson_GetsBackIn_AtOnce()
    {
        var user = await NewAccountAsync();
        for (var i = 0; i < 10; i++) await LoginAsync(user, "Wr0ng!Password");
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(user, Password)).StatusCode);

        await ResetAsync(await NewLinkAsync(user));

        await AssertSignedInAsync(await SignInAsync(user, NewPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(user, Password)).StatusCode);
    }

    // US1-AS13
    [Fact]
    public async Task TheSameLinkTwiceAtOnce_ChangesThePasswordOnce()
    {
        var user = await NewAccountAsync();
        var token = await NewLinkAsync(user);
        string[] passwords = ["F1rst!Password", "S3cond!Password"];

        var answers = await Task.WhenAll(passwords.Select(p => ResetAsync(token, p)));

        var winner = Assert.Single(Enumerable.Range(0, 2), i => answers[i].StatusCode == HttpStatusCode.NoContent);
        await AssertRefusedAsync(answers[1 - winner], HttpStatusCode.Gone, "RESET_LINK_USED");
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user, passwords[winner])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(user, passwords[1 - winner])).StatusCode);
    }

    // US4-AS2, FR-012
    [Fact]
    public async Task TheSixthLinkInAnHour_IsNotSent_AndTheAnswerIsTheSame()
    {
        var user = await NewAccountAsync();
        for (var i = 0; i < 5; i++) await NewLinkAsync(user);

        var res = await Client.PostAsJsonAsync(Requests, new { email = EmailOf(user) });

        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        Assert.Equal("""{"status":"if_eligible_a_link_was_sent"}""", await res.Content.ReadAsStringAsync());
        Assert.Equal(5, MailTo(EmailOf(user)).Count);
        Assert.Equal(5, await WithDbAsync(db => db.PasswordResets.CountAsync(r => r.UserId == user)));
        Clock.UtcNow = Clock.UtcNow.AddHours(1).AddSeconds(1);
        await NewLinkAsync(user);
    }

    // US4-AS3, FR-014
    [Fact]
    public async Task NoLinkPasswordOrAddress_IsLoggedOrStored()
    {
        var user = await NewAccountAsync();
        // The sign-in limit is the same for everyone here, so only what this feature does is logged below.
        var token = await NewLinkAsync(user);
        await CheckAsync(token);
        await ResetAsync(token, "weak");
        await ResetAsync(token);
        await CheckAsync(token);
        await Client.PostAsJsonAsync(Requests, new { email = "stranger-042@example.com" });

        var logs = string.Join('\n', LogSink.JsonLines);

        Assert.Contains("PasswordReset: User={UserId}", logs);
        Assert.Contains(user, logs);
        Assert.All([token, AuthCrypto.Hash(token), NewPassword, EmailOf(user), "stranger-042@example.com"], secret => Assert.DoesNotContain(secret, logs));
        Assert.Equal(AuthCrypto.Hash(token), (await StoredLinkAsync(token)).TokenHash);
    }
}
