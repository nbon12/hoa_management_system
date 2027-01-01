using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.AiConnections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Auth;

/// <summary>Shared harness for 042: real sign-ins, the emailed link, and what a browser holds.</summary>
public abstract class AccountRecoveryTestBase(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    protected const string NewPassword = "An0ther!Password";
    protected const string Requests = "/api/v1/account/password-reset/request";
    protected const string Checks = "/api/v1/account/password-reset/check";
    protected const string Resets = "/api/v1/account/password-reset";
    protected const string Changes = "/api/v1/account/password";

    /// <summary>Answers a request for a link as soon as the work is done, so that tests don't wait.</summary>
    protected virtual PasswordTiming Timing => PasswordTiming.Default with { AnswerAfter = TimeSpan.Zero };

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.RemoveAll<PasswordTiming>();
        services.AddSingleton(Timing);
    }

    /// <summary>One signed-in browser: its access token and its refresh cookie.</summary>
    protected sealed record Browser(HttpClient Http, string Cookie);

    protected Task<string> NewAccountAsync() => WithDbAsync(async db =>
    {
        var id = await CreateUserAsync(db);
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnabled, true));
        return id;
    });

    protected Task<HttpResponseMessage> LoginAsync(string userId, string password) =>
        Client.PostAsJsonAsync("/api/v1/auth/login", new { email = EmailOf(userId), password });

    protected async Task<Browser> SignInAsync(string userId, string password = Password) =>
        await BrowserAsync(await LoginAsync(userId, password));

    protected async Task<Browser> BrowserAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var cookie = res.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("neko_refresh=")).Split(';')[0];
        return new(ClientWithToken((await JsonAsync(res)).GetProperty("token").GetString()!), cookie);
    }

    protected Task<HttpResponseMessage> RenewAsync(Browser browser)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.Add("Cookie", browser.Cookie);
        return Client.SendAsync(request);
    }

    protected static async Task AssertSignedInAsync(Browser browser) =>
        Assert.Equal(HttpStatusCode.OK, (await browser.Http.GetAsync("/api/v1/auth/me")).StatusCode);

    protected async Task AssertSignedOutAsync(Browser browser)
    {
        var refused = await browser.Http.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("UNAUTHORIZED", Code(await JsonAsync(refused)));
        var renewal = await RenewAsync(browser);
        Assert.Equal(HttpStatusCode.Unauthorized, renewal.StatusCode);
        Assert.Equal("INVALID_REFRESH_TOKEN", Code(await JsonAsync(renewal)));
    }

    protected IReadOnlyList<AlertMessage> MailTo(string address)
    {
        lock (Email.Sent) return Email.Sent.Where(m => m.Target == address).ToList();
    }

    protected static string TokenIn(AlertMessage mail) => Regex.Match(mail.Body, @"/reset-password#t=(\S+)").Groups[1].Value;

    /// <summary>Asks for a link and takes it from the one email that brings.</summary>
    protected async Task<string> NewLinkAsync(string userId, string? typed = null)
    {
        var before = MailTo(EmailOf(userId)).Count;
        var res = await Client.PostAsJsonAsync(Requests, new { email = typed ?? EmailOf(userId) });
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        return TokenIn(Assert.Single(MailTo(EmailOf(userId)).Skip(before)));
    }

    protected Task<HttpResponseMessage> CheckAsync(string token) => Client.PostAsJsonAsync(Checks, new { token });

    protected Task<HttpResponseMessage> ResetAsync(string token, string newPassword = NewPassword) =>
        Client.PostAsJsonAsync(Resets, new { token, newPassword });

    protected static Task<HttpResponseMessage> ChangeAsync(Browser browser, string currentPassword = Password, string newPassword = NewPassword) =>
        browser.Http.PostAsJsonAsync(Changes, new { currentPassword, newPassword });

    protected static async Task AssertRefusedAsync(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.Equal(status, res.StatusCode);
        Assert.Equal(code, Code(await JsonAsync(res)));
    }

    protected static async Task<string[]> ProblemsAsync(HttpResponseMessage res, string field)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var body = await JsonAsync(res);
        Assert.Equal("VALIDATION_ERROR", Code(body));
        Assert.All(body.GetProperty("errors").EnumerateArray(), e => Assert.Equal(field, e.GetProperty("field").GetString()));
        return body.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("message").GetString()!).ToArray();
    }

    protected Task<PasswordReset> StoredLinkAsync(string token) =>
        WithDbAsync(db => db.PasswordResets.AsNoTracking().SingleAsync(r => r.TokenHash == AuthCrypto.Hash(token)));
}
