using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using Microsoft.AspNetCore.Identity;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Security;

/// <summary>Records the codes the app would email, so a test can play the mailbox owner.</summary>
public sealed class CapturingAuthNotifier : IAuthNotifier
{
    public ConcurrentDictionary<string, string> CodesByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task SendVerificationCodeAsync(string email, string code, CancellationToken ct = default)
    {
        CodesByEmail[email] = code;
        return Task.CompletedTask;
    }

    public Task SendClaimCodeAsync(string contact, string code, CancellationToken ct = default) => Task.CompletedTask;
    public Task<bool> SendPasswordLinkAsync(string email, string link, CancellationToken ct = default) => Task.FromResult(true);
}

public abstract class OwnerProfileTestBase(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    protected const string ResidentEmail = "resident@nekohoa.dev";
    protected const string Password = "Password1!";
    protected readonly CapturingAuthNotifier Mailbox = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.RemoveAll<IAuthNotifier>();
        services.AddSingleton<IAuthNotifier>(Mailbox);
    }

    protected async Task<HttpStatusCode> SignInAsync(string email)
    {
        var res = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password });
        if (res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            Client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        }
        return res.StatusCode;
    }

    protected async Task<JsonElement> GetOwnerAsync()
    {
        var res = await Client.GetAsync("/api/v1/property/owner");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    protected Task<HttpResponseMessage> PatchAsync(object body) =>
        Client.PatchAsJsonAsync("/api/v1/property/owner", body);
}

// 019-C FR-C6 / T051 / T058 (US3 scenario 2): no immediate email change; bounded, validated fields;
// privileged fields cannot be over-posted.
public class OwnerProfileTests(TestDatabaseFixture fixture) : OwnerProfileTestBase(fixture)
{
    [Fact]
    public async Task EmailChange_DoesNotApplyImmediately_AndSendsACodeToTheNewAddress()
    {
        await SignInAsync(ResidentEmail);
        const string newEmail = "pending-019c@nekohoa.dev";

        var res = await PatchAsync(new { email = newEmail });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ResidentEmail, body.GetProperty("email").GetString());
        Assert.Equal(newEmail, body.GetProperty("pendingEmail").GetString());
        Assert.True(Mailbox.CodesByEmail.ContainsKey(newEmail));

        var owner = await GetOwnerAsync();
        Assert.Equal(ResidentEmail, owner.GetProperty("email").GetString());
        Assert.Equal(newEmail, owner.GetProperty("pendingEmail").GetString());

        // The login identity has not moved either.
        Assert.Equal(HttpStatusCode.OK, await SignInAsync(ResidentEmail));
    }

    [Fact]
    public async Task EmailChange_WrongCode_IsRefused_AndChangesNothing()
    {
        await SignInAsync(ResidentEmail);
        const string newEmail = "wrong-code-019c@nekohoa.dev";
        await PatchAsync(new { email = newEmail });
        var real = Mailbox.CodesByEmail[newEmail];
        var wrong = real == "000000" ? "111111" : "000000";

        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = newEmail, code = wrong, currentPassword = Password });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("INVALID_OR_EXPIRED", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(ResidentEmail, (await GetOwnerAsync()).GetProperty("email").GetString());
    }

    // 042 FR-015: whoever moves the sign-in email can have a link sent there, so a session isn't enough.
    [Theory]
    [InlineData("Wr0ng!Password")]
    [InlineData("")]
    public async Task EmailChange_WithoutTheCurrentPassword_IsRefused_AndKeepsTheCodeUsable(string password)
    {
        await SignInAsync(ResidentEmail);
        var newEmail = $"no-password-{Guid.NewGuid():N}@nekohoa.dev";
        await PatchAsync(new { email = newEmail });
        var code = Mailbox.CodesByEmail[newEmail];

        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = newEmail, code, currentPassword = password });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var problem = Assert.Single((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray());
        Assert.Equal("currentPassword", problem.GetProperty("field").GetString());
        var owner = await GetOwnerAsync();
        Assert.Equal((ResidentEmail, newEmail), (owner.GetProperty("email").GetString(), owner.GetProperty("pendingEmail").GetString()));
    }

    [Fact]
    public async Task EmailChange_CodeRequestedByAnotherUser_CannotBeConfirmed()
    {
        // resident2 (a different account) has an email-change request pending; resident holds the
        // code but must not be able to spend it.
        const string newEmail = "cross-user-019c@nekohoa.dev";
        using (var scope = Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var other = await users.FindByEmailAsync("resident2@nekohoa.dev");
            await scope.ServiceProvider.GetRequiredService<EmailVerificationService>().RequestAsync(
                newEmail, EmailVerificationService.PurposeEmailChange, other!.Id, CancellationToken.None);
        }
        var code = Mailbox.CodesByEmail[newEmail];

        await SignInAsync(ResidentEmail);
        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = newEmail, code, currentPassword = Password });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(ResidentEmail, (await GetOwnerAsync()).GetProperty("email").GetString());
    }

    [Fact]
    public async Task EmailChange_RequestedForAnotherHome_IsNotShownOrConfirmableHere()
    {
        // The same user asked for a change while another of their homes was selected.
        await SignInAsync(ResidentEmail);
        const string newEmail = "other-home-019c@nekohoa.dev";
        using (var scope = Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var me = await users.FindByEmailAsync(ResidentEmail);
            await scope.ServiceProvider.GetRequiredService<EmailVerificationService>().RequestAsync(
                newEmail, EmailVerificationService.PurposeEmailChange, me!.Id, CancellationToken.None, Guid.NewGuid());
        }
        var code = Mailbox.CodesByEmail[newEmail];

        Assert.NotEqual(newEmail, (await GetOwnerAsync()).GetProperty("pendingEmail").ToString());
        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = newEmail, code, currentPassword = Password });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(ResidentEmail, (await GetOwnerAsync()).GetProperty("email").GetString());
    }

    public static TheoryData<string, object> InvalidPatches() => new()
    {
        { "firstName", new { firstName = new string('a', 101) } },
        { "firstName", new { firstName = "" } },
        { "lastName", new { lastName = new string('a', 101) } },
        { "ownerName2", new { ownerName2 = new string('a', 201) } },
        { "mailingAddress", new { mailingAddress = new string('a', 501) } },
        { "email", new { email = new string('a', 250) + "@x.io" } },
        { "email", new { email = "not-an-email" } },
        { "phone", new { phone = "555-12" } },
        { "phone", new { phone = "call me maybe" } },
    };

    [Theory]
    [MemberData(nameof(InvalidPatches))]
    public async Task OversizedOrMalformedField_IsRejectedWithFieldMessage(string field, object patch)
    {
        await SignInAsync(ResidentEmail);

        var res = await PatchAsync(patch);

        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALIDATION_ERROR", body.GetProperty("code").GetString());
        Assert.Contains(body.GetProperty("errors").EnumerateArray(),
            e => string.Equals(e.GetProperty("field").GetString(), field, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("(919) 555-1234", "+19195551234")]
    [InlineData("919.555.1234", "+19195551234")]
    [InlineData("+44 20 7946 0958", "+442079460958")]
    public async Task Phone_IsStoredAsE164(string typed, string stored)
    {
        await SignInAsync(ResidentEmail);

        var res = await PatchAsync(new { phone = typed });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(stored, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("phone").GetString());
    }

    [Fact]
    public async Task PrivilegedFields_CannotBeOverPosted()
    {
        await SignInAsync(ResidentEmail);
        var before = await GetOwnerAsync();

        var res = await PatchAsync(new
        {
            votingRights = !before.GetProperty("votingRights").GetBoolean(),
            accountNumber = "HACKED-0001",
            communityName = "Elsewhere",
            id = Guid.NewGuid(),
        });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var after = await GetOwnerAsync();
        Assert.Equal(before.GetProperty("votingRights").GetBoolean(), after.GetProperty("votingRights").GetBoolean());
        Assert.Equal(before.GetProperty("accountNumber").GetString(), after.GetProperty("accountNumber").GetString());
        Assert.Equal(before.GetProperty("communityName").GetString(), after.GetProperty("communityName").GetString());
        Assert.Equal(before.GetProperty("id").GetString(), after.GetProperty("id").GetString());
    }
}

// 019-C FR-C6 / T051 / T057: the change applies only after the owner proves control of the new
// address, and the login identity follows it. Its own class: it moves the seeded resident's email.
public class OwnerEmailChangeTests(TestDatabaseFixture fixture) : OwnerProfileTestBase(fixture)
{
    [Fact]
    public async Task VerifiedEmailChange_AppliesOnConfirm_AndSyncsTheLoginIdentity()
    {
        await SignInAsync(ResidentEmail);
        const string newEmail = "Moved-019c@NekoHOA.dev";
        await PatchAsync(new { email = newEmail });
        var code = Mailbox.CodesByEmail[newEmail];

        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = newEmail, code, currentPassword = Password });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(newEmail.ToLowerInvariant(), body.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("pendingEmail").ValueKind);

        // 042 FR-015: the old address is told, in case it wasn't its owner.
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Infrastructure.Persistence.ApplicationDbContext>();
            var notice = Assert.Single(db.OutboxMessages.Where(m => m.Kind == "account_notice").ToList());
            Assert.Contains(ResidentEmail, notice.PayloadJson);
            Assert.Contains("sign-in email was changed", notice.PayloadJson);
        }

        // Sign-in follows the verified address; the old one no longer works.
        Client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(ResidentEmail));
        Assert.Equal(HttpStatusCode.OK, await SignInAsync(newEmail));
        Assert.Equal(newEmail.ToLowerInvariant(), (await GetOwnerAsync()).GetProperty("email").GetString());

        // The code is single-use.
        var again = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = newEmail, code, currentPassword = Password });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task EmailChange_ToAnAddressAnotherAccountUses_IsRefusedOnConfirm()
    {
        // Run against whichever address the seeded resident currently signs in with.
        var current = await SignInAsync(ResidentEmail) == HttpStatusCode.OK ? ResidentEmail : "moved-019c@nekohoa.dev";
        await SignInAsync(current);
        const string taken = "resident2@nekohoa.dev";
        await PatchAsync(new { email = taken });
        var code = Mailbox.CodesByEmail[taken];

        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm", new { email = taken, code, currentPassword = Password });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("EMAIL_IN_USE", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(current, (await GetOwnerAsync()).GetProperty("email").GetString());
    }
}

// 019-C FR-C6 (review on #102): an email change mails an address the caller picks, so the PATCH has
// the per-user `resident-writes` limit — a resident can't mail-bomb through it.
public class OwnerPatchRateLimitTests(TestDatabaseFixture fixture) : OwnerProfileTestBase(fixture)
{
    private const int Limit = 3;

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["RateLimiting:ResidentWritesPermitsPerMinute"] = Limit.ToString() };

    [Fact]
    public async Task EmailChangeRequests_AreLimitedPerUser()
    {
        await SignInAsync(ResidentEmail);

        for (var i = 0; i < Limit; i++)
            Assert.Equal(HttpStatusCode.OK, (await PatchAsync(new { email = $"bomb{i}-019c@nekohoa.dev" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PatchAsync(new { email = "bomb-over-019c@nekohoa.dev" })).StatusCode);

        Assert.Equal(Limit, Mailbox.CodesByEmail.Keys.Count(k => k.StartsWith("bomb", StringComparison.Ordinal)));
    }
}

// Review on #102: when the caller's sign-in isn't the owner's contact address, confirming a contact
// address that another account signs in with (a spouse's, say) is allowed — no login moves, so there is
// nothing to collide with. Its own class: it rewrites the seeded owner's email.
public class OwnerContactEmailTests(TestDatabaseFixture fixture) : OwnerProfileTestBase(fixture)
{
    [Fact]
    public async Task ContactEmailMatchingAnotherLogin_IsApplied_WhenTheCallersLoginStaysPut()
    {
        await SignInAsync(ResidentEmail);
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Infrastructure.Persistence.ApplicationDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var me = await users.FindByEmailAsync(ResidentEmail);
            var propertyId = db.UserProperties.First(up => up.UserId == me!.Id).PropertyId;
            db.Owners.First(o => o.PropertyId == propertyId).Email = "household-019c@nekohoa.dev";
            await db.SaveChangesAsync();
        }

        const string spouseLogin = "resident2@nekohoa.dev";
        await PatchAsync(new { email = spouseLogin });
        var res = await Client.PostAsJsonAsync("/api/v1/property/owner/email/confirm",
            new { email = spouseLogin, code = Mailbox.CodesByEmail[spouseLogin], currentPassword = Password });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(spouseLogin, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("email").GetString());
        // Both sign-ins are untouched.
        Client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.OK, await SignInAsync(ResidentEmail));
        Assert.Equal(HttpStatusCode.OK, await SignInAsync(spouseLogin));
    }
}
