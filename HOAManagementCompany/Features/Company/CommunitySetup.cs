using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Company;

/// <summary>What a community's current homes look like for the set-up list. Retired homes aren't counted.</summary>
/// <param name="OwnersToInvite">Homes that "Invite owners" would reach: an owner email, no resident and no open invitation.</param>
/// <param name="HomesWithPeople">Homes with a resident or an open resident invitation.</param>
public sealed record SetupFigures(int Homes, int OwnersToInvite, int HomesWithPeople, int HomesCharged, decimal MonthlyTotal)
{
    public static readonly SetupFigures None = new(0, 0, 0, 0, 0m);
}

public sealed record CommunitySetupDto(
    string Next, IReadOnlyList<string> Done, int Homes, int OwnersToInvite, int HomesWithPeople, int HomesCharged, decimal MonthlyTotal);

/// <summary>
/// The set-up list of a community (030 FR-029a): what is done and what comes next. The settings page and the
/// portfolio both ask here, so they always agree. It only guides: activation has its own rule (FR-010).
/// </summary>
public static class CommunitySetup
{
    public const string AppointManager = "appoint-manager";
    public const string AddHomes = "add-homes";
    public const string InviteResidents = "invite-residents";
    public const string CheckDues = "check-dues";
    public const string MarkActive = "mark-active";

    public static CommunitySetupDto For(bool hasManager, SetupFigures f)
    {
        (string Step, bool Done)[] steps =
        [
            (AppointManager, hasManager),
            (AddHomes, f.Homes > 0),
            (InviteResidents, f.HomesWithPeople > 0 && f.OwnersToInvite == 0),
            (CheckDues, f.HomesCharged > 0),
        ];
        return new CommunitySetupDto(
            steps.FirstOrDefault(s => !s.Done).Step ?? MarkActive, steps.Where(s => s.Done).Select(s => s.Step).ToList(),
            f.Homes, f.OwnersToInvite, f.HomesWithPeople, f.HomesCharged, f.MonthlyTotal);
    }

    /// <summary>The portfolio's "Next step" (FR-034); null when there is nothing to do.</summary>
    public static string? NextStep(CommunityStatus status, bool hasManager, SetupFigures figures) => status switch
    {
        CommunityStatus.Onboarding => For(hasManager, figures).Next,
        CommunityStatus.Active when !hasManager => AppointManager,
        _ => null,
    };

    /// <summary>One query for all of them. A community without homes isn't in the answer.</summary>
    public static async Task<Dictionary<Guid, SetupFigures>> SetupFiguresAsync(
        this ApplicationDbContext db, IReadOnlyCollection<Guid> communityIds, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.Properties.AsNoTracking()
            .Where(p => communityIds.Contains(p.CommunityId) && p.Status != PropertyStatuses.Retired)
            .Select(p => new
            {
                p.CommunityId,
                p.MonthlyAssessment,
                HasEmail = p.Owner != null && p.Owner.Email != "",
                HasPeople = p.UserProperties.Any() || db.Invitations.Any(i => i.PropertyId == p.Id && i.Kind == InvitationKind.Residency
                    && (i.State == InvitationState.Scheduled || (i.State == InvitationState.Pending && i.ExpiresAt > now))),
            })
            .GroupBy(p => p.CommunityId)
            .Select(g => new
            {
                g.Key,
                Figures = new SetupFigures(g.Count(), g.Count(p => p.HasEmail && !p.HasPeople), g.Count(p => p.HasPeople),
                    g.Count(p => p.MonthlyAssessment > 0m), g.Sum(p => p.MonthlyAssessment)),
            })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => r.Figures);
    }
}
