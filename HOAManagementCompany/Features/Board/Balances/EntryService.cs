using System.Globalization;
using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Balances;

/// <param name="Balance">What the home owes now; below zero it is in credit.</param>
public sealed record EntryResult(Guid EntryId, decimal Balance);

// <!-- REPOWISE:START domain=balances -->
// Manual ledger entries (039 US4): a charge, a credit, a check, and undoing an entry. Nothing is ever changed
// or deleted. Each write decides again under the community lock, and holds the home's ledger still, so its
// checks can't be overtaken. The entry's id comes from the app, which makes a repeated request harmless.
// <!-- REPOWISE:END -->
public sealed class EntryService(
    ApplicationDbContext db, ICommunityScopeResolver scope, LedgerService ledger, TimeProvider clock, ILogger<EntryService> logger)
{
    public const string CheckReason = "Check received by mail";

    private sealed record Write(Domain.Entities.Property Home, DateOnly Today);

    public Task<EntryResult> ChargeAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, AmountEntry input, CancellationToken ct)
    {
        var e = EntryRules.Clean(input);
        Refuse(EntryRules.Check(e));
        return WriteAsync(user, communityId, homeId, e.Id, "Charge",
            was => was.EntryType == LedgerEntryType.Adjustment && was.ChargeAmount == e.Amount && was.Description == e.Description && was.Reason == e.Reason, w =>
        {
            if (w.Home.Status == PropertyStatuses.Retired)
                throw CompanyErrors.HomeRetired("This home was retired, so it can't be charged.");
            return Task.FromResult(new LedgerEntry { EntryType = LedgerEntryType.Adjustment, Description = e.Description!, Reason = e.Reason, ChargeAmount = e.Amount!.Value });
        }, ct);
    }

    public Task<EntryResult> CreditAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, AmountEntry input, CancellationToken ct)
    {
        var e = EntryRules.Clean(input);
        Refuse(EntryRules.Check(e));
        return WriteAsync(user, communityId, homeId, e.Id, "Credit",
            was => was.EntryType == LedgerEntryType.Credit && was.PaymentAmount == e.Amount && was.Description == e.Description && was.Reason == e.Reason, _ => Task.FromResult(
            new LedgerEntry { EntryType = LedgerEntryType.Credit, Description = e.Description!, Reason = e.Reason, PaymentAmount = e.Amount!.Value }), ct);
    }

    public async Task<EntryResult> CheckAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, CheckEntry input, CancellationToken ct)
    {
        var e = EntryRules.Clean(input);
        Refuse(EntryRules.Check(e, (await db.CommunityZoneAsync(communityId, ct)).DateAt(clock.GetUtcNow())));
        return await WriteAsync(user, communityId, homeId, e.Id, "Check",
            was => was.PaymentAmount == e.Amount && was.Description == CheckDescription(e), async w =>
        {
            if (await db.LedgerEntries.AnyAsync(x => x.PropertyId == w.Home.Id && x.EntryType == LedgerEntryType.Payment && x.TransactionId == null
                    && x.DocumentNumber == e.CheckNumber && x.PaymentAmount == e.Amount && !db.LedgerEntries.Any(u => u.UndoesEntryId == x.Id), ct))
                throw new DomainException("CHECK_RECORDED",
                    string.Create(CultureInfo.GetCultureInfo("en-US"), $"Check {e.CheckNumber} for {e.Amount:C} is already on this home's ledger. Nothing was added."),
                    StatusCodes.Status409Conflict);
            return new LedgerEntry
            {
                EntryType = LedgerEntryType.Payment, DocumentNumber = e.CheckNumber, PaymentAmount = e.Amount!.Value, Reason = CheckReason,
                Description = CheckDescription(e),
            };
        }, ct);
    }

    private static string CheckDescription(CheckEntry e) =>
        $"Check {e.CheckNumber}, received {EntryRules.ReceivedOn(e)!.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";

    /// <summary>Adds the same amount in the other direction, linked to the entry it undoes (FR-011).</summary>
    public Task<EntryResult> UndoAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, Guid entryId, UndoEntry input, CancellationToken ct)
    {
        var e = EntryRules.Clean(input);
        Refuse(EntryRules.Check(e));
        return WriteAsync(user, communityId, homeId, e.Id, "Undo", was => was.UndoesEntryId == entryId && was.Reason == e.Reason, async w =>
        {
            var wrong = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == entryId && x.PropertyId == w.Home.Id, ct)
                        ?? throw CompanyErrors.Forbidden();
            var undoneBy = await db.LedgerEntries.Where(u => u.UndoesEntryId == entryId).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (!BalancesService.MayUndo(wrong, undoneBy))
                throw new DomainException("CANT_UNDO", undoneBy is not null ? "Someone already undid this entry."
                    : wrong.TransactionId is not null ? "An online payment can't be undone here. Refund it instead."
                    : "An undo can't be undone. Add the entry again instead.", StatusCodes.Status409Conflict);
            return new LedgerEntry
            {
                // What was charged is credited; a payment that wasn't one is taken back.
                EntryType = wrong.ChargeAmount > 0m ? LedgerEntryType.Credit : LedgerEntryType.Reversal,
                Description = $"Undo: {wrong.Description}", Reason = e.Reason, UndoesEntryId = entryId,
                ChargeAmount = wrong.PaymentAmount, PaymentAmount = wrong.ChargeAmount,
            };
        }, ct);
    }

    private Task<EntryResult> WriteAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, Guid id, string kind,
        Func<LedgerEntry, bool> isSame, Func<Write, Task<LedgerEntry>> make, CancellationToken ct) =>
        CommunityLocks.RunAsync(db, communityId, async () =>
        {
            // A revoke or an archive that committed while this request waited for the lock wins.
            if (BoardHttp.RefusalFor(await scope.DecideAsync(user, communityId, CommunityCapability.ManageCharges, ScopeOperation.Write, ct)) is { } refusal)
                throw refusal;
            var home = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == homeId && p.CommunityId == communityId, ct)
                       ?? throw CompanyErrors.Forbidden();
            await ledger.LockAsync(homeId, ct);

            var actor = HomeService.Actor(user);
            // Sent again: because the button was pressed twice, or the answer was lost. If the person changed it in
            // between, the first one stands, and they must look before they add another.
            if (await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct) is { } recorded)
                return recorded.PropertyId == homeId && recorded.EnteredByUserId == actor && isSame(recorded)
                    ? new EntryResult(id, await ledger.GetCurrentBalanceAsync(homeId, ct))
                    : throw new DomainException("ENTRY_ID_USED", "An earlier try was already added. Close this, and check the ledger before you add another.",
                        StatusCodes.Status409Conflict);

            var now = clock.GetUtcNow();
            var today = (await db.CommunityZoneAsync(communityId, ct)).DateAt(now);
            var entry = await make(new Write(home, today));
            entry.Id = id;
            entry.PropertyId = homeId;
            entry.EntryDate = today;
            entry.CreatedAt = now;
            entry.EnteredByUserId = actor;
            entry.EnteredByName = await db.Users.Where(u => u.Id == actor).Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstAsync(ct);
            await ledger.AppendAsync(entry, ct);
            CompanyLog.LedgerEntryAdded(logger, actor, communityId, homeId, id, kind, now);
            return new EntryResult(id, entry.RunningBalance);
        }, ct);

    private static void Refuse(IEnumerable<CompanyErrors.FieldError> errors)
    {
        if (errors.ToArray() is { Length: > 0 } problems)
            throw CompanyErrors.Validation(problems);
    }
}
