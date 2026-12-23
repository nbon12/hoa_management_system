using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.DocumentChat;

/// <summary>Why the chat can't be used right now; null when it can.</summary>
public enum ChatBlock
{
    /// <summary>Switched off, or this environment has no AI key.</summary>
    Unavailable,
    /// <summary>An owner whose board hasn't opened the chat to owners.</summary>
    OwnersNotIncluded,
    PersonLimit,
    CommunityLimit
}

public sealed record ChatState(
    bool Available, string? Blocked, int LeftToday, DateTimeOffset ResetsAt, bool CanManage, bool? OwnersCanAsk,
    int? UsedThisMonth, int? MonthlyLimit);

// <!-- REPOWISE:START domain=document-chat -->
// Who may ask, and how much (035 FR-002, FR-004, FR-005). A question is counted by writing its usage row
// before the AI is called. Two advisory locks, community then person, make "count, then write" one step,
// so simultaneous questions can't both take the last one. The order is fixed, so they can't deadlock.
// Only an answer that never started (Failed) gives the question back.
// <!-- REPOWISE:END -->
public sealed class ChatAccess(
    ApplicationDbContext db, ICommunityScopeResolver scope, IOptions<DocumentChatOptions> options,
    IOptions<AnthropicOptions> anthropic, TimeProvider clock)
{
    private const int CommunityKeySpace = 35_001;
    private const int PersonKeySpace = 35_002;

    private bool IsOn => options.Value.Enabled && anthropic.Value.IsConfigured;

    /// <summary>Null when this person has nothing to do with the community, so it looks like a missing one.</summary>
    public async Task<ChatState?> StateAsync(ClaimsPrincipal user, Guid communityId, CancellationToken ct)
    {
        var standing = await StandingAsync(user, communityId, ct);
        if (standing == Standing.None)
            return null;
        var canManage = await scope.DecideAsync(user, communityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct) == ScopeDecision.Allowed;
        var person = await UsedByPersonAsync(UserId(user), ct);
        var community = await UsedInCommunityAsync(communityId, ct);
        var block = Block(standing, person, community);
        return new ChatState(block is null, block?.ToString(),
            Math.Max(0, options.Value.QuestionsPerPersonPerDay - person), ResetsAt(block), canManage,
            canManage ? await db.Communities.Where(c => c.Id == communityId).Select(c => c.OwnerChatEnabled).SingleAsync(ct) : null,
            canManage ? community : null, canManage ? options.Value.QuestionsPerCommunityPerMonth : null);
    }

    /// <summary>Checks everything and counts the question. Throws the refusal to show when it can't be asked.</summary>
    public async Task<(DocumentChatUsage Usage, int LeftToday)> TakeAsync(ClaimsPrincipal user, Guid communityId, CancellationToken ct)
    {
        var standing = await StandingAsync(user, communityId, ct);
        if (standing == Standing.None)
            throw new DomainException("FORBIDDEN", "You do not have access to this community.", StatusCodes.Status403Forbidden);
        if (Block(standing, 0, 0) is { } closed)
            throw Refusal(closed);

        var userId = UserId(user);
        return await AdvisoryLock.RunAsync(db, CommunityKeySpace, communityId, async () =>
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PersonKeySpace}, hashtext({userId}))", ct);
            var person = await UsedByPersonAsync(userId, ct);
            if (Block(standing, person, await UsedInCommunityAsync(communityId, ct)) is { } full)
                throw Refusal(full);
            var usage = new DocumentChatUsage
            {
                Id = Guid.NewGuid(), CommunityId = communityId, UserId = userId, AskedAt = clock.GetUtcNow(),
                Outcome = DocumentChatOutcome.Started, Model = options.Value.Model,
            };
            db.DocumentChatUsages.Add(usage);
            await db.SaveChangesAsync(ct);
            return (usage, options.Value.QuestionsPerPersonPerDay - person - 1);
        }, ct);
    }

    private enum Standing { None, OwnerNotIncluded, MayAsk }

    private async Task<Standing> StandingAsync(ClaimsPrincipal user, Guid communityId, CancellationToken ct)
    {
        // Write, because an archived community's documents can't be read, so there is nothing to ask about.
        if (await scope.DecideAsync(user, communityId, CommunityCapability.AskDocuments, ScopeOperation.Write, ct) == ScopeDecision.Allowed)
            return Standing.MayAsk;
        var userId = UserId(user);
        var opened = await db.UserProperties.AsNoTracking()
            .Where(up => up.UserId == userId && up.Property.CommunityId == communityId && up.Property.Community.Status == CommunityStatus.Active)
            .Select(up => (bool?)up.Property.Community.OwnerChatEnabled)
            .FirstOrDefaultAsync(ct);
        return opened switch { null => Standing.None, true => Standing.MayAsk, false => Standing.OwnerNotIncluded };
    }

    private ChatBlock? Block(Standing standing, int person, int community) =>
        !IsOn ? ChatBlock.Unavailable
        : standing == Standing.OwnerNotIncluded ? ChatBlock.OwnersNotIncluded
        : community >= options.Value.QuestionsPerCommunityPerMonth ? ChatBlock.CommunityLimit
        : person >= options.Value.QuestionsPerPersonPerDay ? ChatBlock.PersonLimit
        : null;

    private DomainException Refusal(ChatBlock block) => block switch
    {
        ChatBlock.Unavailable => new("CHAT_UNAVAILABLE", "Asking questions isn't available right now.", StatusCodes.Status503ServiceUnavailable),
        ChatBlock.OwnersNotIncluded => new("OWNERS_NOT_INCLUDED", "Your board hasn't opened this to owners.", StatusCodes.Status403Forbidden),
        ChatBlock.CommunityLimit => new("COMMUNITY_LIMIT", $"Your community has used its questions for this month. More are available from {ResetsAt(block):MMMM d}.", StatusCodes.Status429TooManyRequests),
        _ => new("PERSON_LIMIT", "You've used your questions for today. You can ask more after midnight UTC.", StatusCodes.Status429TooManyRequests),
    };

    private Task<int> UsedByPersonAsync(string userId, CancellationToken ct)
    {
        var from = Today;
        return db.DocumentChatUsages.CountAsync(u => u.UserId == userId && u.AskedAt >= from && u.Outcome != DocumentChatOutcome.Failed, ct);
    }

    private Task<int> UsedInCommunityAsync(Guid communityId, CancellationToken ct)
    {
        var from = Month;
        return db.DocumentChatUsages.CountAsync(u => u.CommunityId == communityId && u.AskedAt >= from && u.Outcome != DocumentChatOutcome.Failed, ct);
    }

    private DateTimeOffset Today => new(clock.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero);
    private DateTimeOffset Month => Today.AddDays(1 - Today.Day);
    private DateTimeOffset ResetsAt(ChatBlock? block) => block == ChatBlock.CommunityLimit ? Month.AddMonths(1) : Today.AddDays(1);

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? string.Empty;
}
