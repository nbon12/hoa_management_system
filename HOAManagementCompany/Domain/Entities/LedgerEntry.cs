using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

public class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public DateOnly EntryDate { get; set; }
    public string? DocumentNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal ChargeAmount { get; set; }
    public decimal PaymentAmount { get; set; }
    public decimal RunningBalance { get; set; }
    public LedgerEntryType EntryType { get; set; }

    /// <summary>Precise UTC timestamp (existing <see cref="EntryDate"/> is a <see cref="DateOnly"/>).</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    // Append-only deterministic ordering (006-stripe-payments).
    /// <summary>Monotonic per-property order key — the authoritative balance-recompute order (FR-007d).</summary>
    public long Sequence { get; set; }

    /// <summary>FK → the <see cref="PaymentTransaction"/> that produced this entry, if any (FR-007e).</summary>
    public Guid? TransactionId { get; set; }

    /// <summary>Optional operating/reserve/fee-income GL hook (FR-038).</summary>
    public string? FundCode { get; set; }

    // ── Dues and manual entries (039) ────────────────────────────────────────
    /// <summary>
    /// The first day of the month of dues this entry charges: the dues themselves, or the late fee for them.
    /// Unique per home and type, so a month can't be charged twice (039 FR-001). Null for everything else.
    /// </summary>
    public DateOnly? DuesMonth { get; set; }

    /// <summary>Who entered it by hand; null for the system and for online payments. No foreign key: the record outlives the account (039 FR-010).</summary>
    public string? EnteredByUserId { get; set; }

    /// <summary>That person's name when they entered it.</summary>
    public string? EnteredByName { get; set; }

    /// <summary>Why it was entered. For staff only, never sent to residents (039 FR-013).</summary>
    public string? Reason { get; set; }

    /// <summary>The entry this one undoes. Each entry is undone at most once (039 FR-011).</summary>
    public Guid? UndoesEntryId { get; set; }

    public Property Property { get; set; } = null!;
    public PaymentTransaction? Transaction { get; set; }
}
