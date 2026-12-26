# Runbook: LedgerEntries unique-index migration failure (FR-B0 / FR-B2)

**When**: A deploy halts at Cloud Run startup because the `AddPaymentsIntegrity` migration failed with a unique-constraint violation on `IX_LedgerEntries_TransactionId_EntryType`. This means a **historical duplicate settlement credit** already exists (two `Payment` entries for the same `TransactionId`). Sub-Spec B is forward-only (FR-B0) and does **not** auto-repair; the failing index is the surfacing mechanism.

## Impact
- The new revision will not start; Cloud Run keeps the prior healthy revision serving 100% traffic. No user-facing outage.
- No data is changed by the failed migration: the migration runs in one transaction, so its won-dispute reclassification rolls back with the failed index.
- Won disputes are not the cause. Before 018 a won dispute re-credited with a second `Payment` row described "Dispute won – funds restored – …". The migration reclassifies those rows to `Credit` before it builds the index. Anything left over is a real duplicate.

## Diagnose

Run against the target database (Dev/prod):

```sql
SELECT "TransactionId", "EntryType", COUNT(*) AS n, ARRAY_AGG("Id") AS entry_ids
FROM "LedgerEntries"
WHERE "TransactionId" IS NOT NULL AND "EntryType" = 'Payment'
  AND "Description" NOT LIKE 'Dispute won%'
GROUP BY "TransactionId", "EntryType"
HAVING COUNT(*) > 1
ORDER BY n DESC;
```

Each row is a duplicate settlement credit. (Other entry types, such as repeat partial refunds, may legitimately repeat, and the migration reclassifies the won-dispute rows itself, so the query leaves both out.) Inspect the entries and the parent transaction:

```sql
SELECT le."Id", le."Sequence", le."PaymentAmount", le."RunningBalance", le."CreatedAt", le."Description"
FROM "LedgerEntries" le
WHERE le."TransactionId" = '<transaction-id>' AND le."EntryType" = 'Payment'
ORDER BY le."Sequence";
```

## Resolve (per case — no bulk automation)

1. Confirm which credit is the legitimate one (earliest `Sequence` / matching receipt / matching payout).
2. Net the erroneous credit: post a compensating `Reversal` entry for its amount through the normal ledger service, so the balance is correct and the audit trail is kept. The `Reversal` has its own entry type, so it doesn't touch the index.
3. The index still can't build while both rows are `Payment`. Reclassify the erroneous row (not the legitimate one) to `Adjustment`, keeping its amount, in the same reviewed data change: `UPDATE "LedgerEntries" SET "EntryType" = 'Adjustment' WHERE "Id" = '<erroneous-entry-id>';`. Don't hard-delete ledger rows.
4. Re-run the diagnose query and confirm no `(TransactionId, 'Payment')` group has more than one row.
5. Redeploy. The migration now applies cleanly.

## Prevent
- The `quickstart.md` pre-deploy check queries for duplicates before every Dev/prod deploy of this slice; run it in the release checklist so the failure is caught before the rollout, not during it.
