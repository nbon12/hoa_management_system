using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Notifications;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Alerts;

/// <summary>043 FR-010, FR-012: what the outbox adds to an email when it sends it.</summary>
public class NotificationLinksTests
{
    private static NotificationLinks Links(bool enabled, string origin, string secret = "a-secret-for-this-test-only") => new(
        new AppLinks(Options.Create(new AppLinksOptions { BaseUrl = "https://app.example.com" })),
        Options.Create(new AiConnectionOptions { Enabled = enabled, PublicBaseUrl = origin }),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Secret"] = secret }).Build());

    [Theory]
    [InlineData(true, "https://api.example.com", true)]
    [InlineData(true, "http://localhost:5212", false)]     // mail apps refuse it
    [InlineData(false, "https://api.example.com", false)]  // the address isn't served in this environment
    public void TheMailAppsAddress_IsOnlyThere_WhereTheApiCanBeReached(bool enabled, string origin, bool expected)
    {
        var message = new AlertMessage("a@example.com", "News", "Hello.\n") { Optional = new OptionalEmail("announcements", Guid.NewGuid()) };

        var sent = Links(enabled, origin).Decorate(new OutboxMessage { RecipientUserId = "u" }, message);

        Assert.Equal(expected, sent.UnsubscribeUrl is not null);
        Assert.Contains("https://app.example.com/unsubscribe#t=", sent.Body);
        Assert.Contains("https://app.example.com/app/account/notifications", sent.Body);
        Assert.StartsWith("Hello.\n\n", sent.Body);
    }

    [Fact]
    public void ALink_OnlyWorksWithTheKeyItWasSignedWith()
    {
        var target = new UnsubscribeTarget("u", "announcements", Guid.NewGuid());
        var token = Links(true, "https://api.example.com").Create(target);
        Assert.Equal(target, Links(true, "https://api.example.com").Read(token));
        Assert.Null(Links(true, "https://api.example.com", "another-secret").Read(token));
    }
}
