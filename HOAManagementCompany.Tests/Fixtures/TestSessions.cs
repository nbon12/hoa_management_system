using System.Security.Claims;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>042: what a test needs to make an access token the API takes as a live session.</summary>
public static class TestSessions
{
    /// <summary>The claim that ties a token to the account's password. An unknown account gets one that is refused.</summary>
    public static Claim SessionStampClaim(this IServiceProvider services, string userId)
    {
        using var scope = services.CreateScope();
        var user = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AsNoTracking()
            .FirstOrDefault(u => u.Id == userId);
        return new Claim(SessionStamp.Claim, user is null ? "no-such-account" : SessionStamp.Of(user));
    }

    public static string UserId(this IServiceProvider services, string email)
    {
        using var scope = services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users
            .Where(u => u.NormalizedEmail == email.ToUpperInvariant()).Select(u => u.Id).Single();
    }
}
