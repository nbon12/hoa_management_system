using System.Globalization;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Violations;

// <!-- REPOWISE:START domain=violations -->
// Emails about violations (041 FR-008 to FR-011). An email is queued in the transaction of the entry that causes
// it, under a key made from the entry, so it goes out once whatever is retried. OutboxDispatcher sends it.
// <!-- REPOWISE:END -->
public sealed class ViolationMail(ApplicationDbContext db, AppLinks links)
{
    /// <summary>Queues the email to the home's owner, if the owner record has an address. The caller saves.</summary>
    public async Task QueueForOwnerAsync(Violation violation, ViolationEvent entry, CancellationToken ct)
    {
        var home = await db.Properties.Where(p => p.Id == violation.PropertyId).Select(p => new
        {
            p.Address, OwnerId = (Guid?)p.Owner!.Id, p.Owner.Email,
            Community = p.Community.CommunityName == "" ? p.Community.LegalName : p.Community.CommunityName,
        }).SingleAsync(ct);
        if (string.IsNullOrWhiteSpace(home.Email)) return;

        var b = new StringBuilder();
        b.AppendLine(home.Community).AppendLine().AppendLine(Opening(entry)).AppendLine();
        b.AppendLine($"Violation: {violation.Title}").AppendLine($"Home: {home.Address}");
        if (violation.RuleCited is not null) b.AppendLine($"Rule: {violation.RuleCited}");
        if (violation.Status == ViolationStatus.Open && violation.DueDate is { } due) b.AppendLine($"Fix by: {Day(due)}");
        if ((entry.Kind == ViolationEventKind.Recorded ? violation.Description : entry.Text) is { } text) b.AppendLine().AppendLine(text);
        b.AppendLine().AppendLine($"{(violation.Status == ViolationStatus.Open ? "See it and reply" : "See it")}: {links.Link($"/app/community/violations/{violation.Id}")}");
        Queue(entry, home.Email, $"{home.Community}: {Subject(entry.Kind)}: {violation.Title}", b.ToString(), home.OwnerId, null);
    }

    /// <summary>What became of the owner's email of each entry. An entry that isn't in the answer had no address to go to.</summary>
    public async Task<Dictionary<Guid, string>> StatesAsync(IEnumerable<ViolationEvent> entries, CancellationToken ct)
    {
        var keys = entries.Where(e => e.EmailCount > 0).ToDictionary(e => Key(e.Id, 0), e => e.Id);
        var names = keys.Keys.ToList();
        var rows = await db.OutboxMessages.AsNoTracking().Where(m => m.DedupKey != null && names.Contains(m.DedupKey))
            .Select(m => new { m.DedupKey, m.Status }).ToListAsync(ct);
        return rows.ToDictionary(r => keys[r.DedupKey!], r => r.Status switch
        {
            OutboxStatus.Sent => "sent",
            OutboxStatus.Failed => "failed",
            _ => "waiting",
        });
    }

    private void Queue(ViolationEvent entry, string to, string subject, string body, Guid? ownerId, string? userId) =>
        db.OutboxMessages.Add(new OutboxMessage
        {
            Kind = $"violation_{entry.Kind.ToString().ToLowerInvariant()}", OwnerId = ownerId, RecipientUserId = userId,
            DedupKey = Key(entry.Id, entry.EmailCount++), PayloadJson = JsonSerializer.Serialize(new AlertMessage(to, subject, body)),
        });

    private static string Key(Guid entryId, int n) => $"violation:{entryId}:{n}";

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static string Subject(ViolationEventKind kind) => kind switch
    {
        ViolationEventKind.Recorded => "Something to fix at your home",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The owner gets no email about this."),
    };

    private static string Opening(ViolationEvent entry) => entry.Kind switch
    {
        _ => $"{entry.AuthorName} recorded a rule violation at your home.",
    };
}
