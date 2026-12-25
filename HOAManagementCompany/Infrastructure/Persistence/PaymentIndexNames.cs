namespace HOAManagementCompany.Infrastructure.Persistence;

/// <summary>
/// Database names of the payment-integrity unique indexes (018). Code that collapses a unique
/// violation into a replay matches on these, so they live beside the model configuration.
/// </summary>
public static class PaymentIndexNames
{
    /// <summary>At most one <c>Payment</c> ledger entry per transaction (FR-B2).</summary>
    public const string SettlementCredit = "IX_LedgerEntries_TransactionId_EntryType";

    /// <summary>Idempotency key unique within a property (FR-B4).</summary>
    public const string PropertyIdempotencyKey = "IX_PaymentTransactions_PropertyId_IdempotencyKey";
}
