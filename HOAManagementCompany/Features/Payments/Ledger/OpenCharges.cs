using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Payments.Ledger;

/// <summary>What a ledger entry needs to take part in <see cref="OpenCharges"/>.</summary>
public sealed record LedgerLine(
    Guid Id, LedgerEntryType Type, DateOnly Date, decimal Charge, decimal Payment, DateOnly? DuesMonth, Guid? Undoes)
{
    /// <summary>The online payment the entry belongs to. Only <see cref="Dues.LateFees"/> reads it.</summary>
    public Guid? Transaction { get; init; }
}

/// <summary>
/// What is still unpaid on a home's ledger (039 FR-012). Statements, due dates, late fees and the balances
/// list all ask here, so they always agree. Pure: nothing here reads the database.
/// </summary>
public static class OpenCharges
{
    public static readonly IReadOnlyList<LedgerEntryType> MoneyReturned =
        [LedgerEntryType.Refund, LedgerEntryType.Reversal, LedgerEntryType.Chargeback];

    /// <summary>Every charge with something left to pay, oldest first, and what was paid beyond all of them.</summary>
    public static (IReadOnlyList<OpenCharge> Unpaid, decimal Surplus) Of(IReadOnlyCollection<LedgerLine> ledger, IReadOnlyList<LedgerEntryType> order)
    {
        var lines = Standing(ledger);

        // Money that was refunded, or that the bank took back, pays for nothing. What is returned beyond all
        // payments stays as a charge, so that the total still matches the balance.
        var paid = lines.Sum(e => e.Payment);
        var charges = new List<OpenCharge>();
        foreach (var line in lines.Where(e => e.Charge > 0m).OrderBy(e => e.Date))
        {
            var amount = line.Charge;
            if (MoneyReturned.Contains(line.Type))
            {
                var covered = Math.Min(amount, paid);
                paid -= covered;
                amount -= covered;
            }
            if (amount > 0m)
                charges.Add(new OpenCharge(line.Id, line.Type, line.Date, amount));
        }

        var result = AllocationService.Allocate(charges, paid, order);
        var applied = result.Allocations.ToDictionary(a => a.ChargeId, a => a.Applied);
        var unpaid = charges.Select(c => c with { Amount = c.Amount - applied.GetValueOrDefault(c.Id) }).Where(c => c.Amount > 0m).ToList();
        return (unpaid, result.Surplus);
    }

    /// <summary>An entry and its undo cancel out, so neither takes part. Otherwise undoing a late fee would pay for dues.</summary>
    public static List<LedgerLine> Standing(IReadOnlyCollection<LedgerLine> ledger)
    {
        var undone = ledger.Where(e => e.Undoes is not null).Select(e => e.Undoes!.Value).ToHashSet();
        return ledger.Where(e => e.Undoes is null && !undone.Contains(e.Id)).ToList();
    }

    public static IQueryable<LedgerLine> Lines(this IQueryable<LedgerEntry> entries) =>
        entries.Select(e => new LedgerLine(e.Id, e.EntryType, e.EntryDate, e.ChargeAmount, e.PaymentAmount, e.DuesMonth, e.UndoesEntryId));
}
