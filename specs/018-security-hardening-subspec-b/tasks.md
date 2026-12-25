# Tasks: Sub-Spec B — Payment & Ledger Integrity

**Input**: `spec.md`, `plan.md`, `research.md`, `data-model.md`, `contracts/settlement-review.md`
**Umbrella tasks**: US6 (T074–T084, T094) in `specs/016-security-hardening/tasks.md`. This file replaces them for this slice.
**Status**: all tasks complete, 2026-12-25. Every check is an automated test.

## Phase 1: Schema (FR-B0, FR-B2, FR-B4, FR-B5)

- [x] B001 `SettlementReviewItem` entity and `SettlementReviewStatus` enum (`Domain/Entities/SettlementReviewItem.cs`, `Domain/Enums/SettlementReviewStatus.cs`)
- [x] B002 DbContext config: the `SettlementReviewQueue` table (unique `TransactionId`, plus `Status` and `PropertyId` indexes); the partial unique `IX_LedgerEntries_TransactionId_EntryType` on `Payment` rows; the per-property `IX_PaymentTransactions_PropertyId_IdempotencyKey` replacing the global key index; and index names in `PaymentIndexNames`
- [x] B003 Forward-only migration `20261225102914_AddPaymentsIntegrity`, with fail-loud and rollback notes in its doc comment (runbook `runbooks/ledger-dup-index-failure.md`)

## Phase 2: US1, credit each settled payment exactly once (P1, FR-B1/B2/B3)

- [x] B010 `WebhookProcessor.SettleSucceededAsync`: status flip, credit and receipt in one explicit transaction under the retrying execution strategy, with retry-safe discard of unsaved rows
- [x] B011 Catch the settlement-credit unique violation and collapse it to a no-op replay; a still-`Pending` stored row gets its status and receipt but no credit
- [x] B012 Reconciliation shares the same path (`ReconciliationService.ResolvePendingAchAsync` passes the provider amount)
- [x] B013 A won dispute re-credits as `LedgerEntryType.Credit`, so the `Payment` uniqueness holds (`LedgerService.AddPaymentAsync` gains `entryType`)
- [x] B014 Tests in `SettlementIntegrityTests`: `US1_1_Settlement_CommitsStatusCreditAndReceiptTogether`, `US1_1_FailureInsideSettlement_RollsBackCreditAndStatus`, `US1_2_InterruptedAfterCredit_Reprocessed_CreatesNoSecondCredit` (redelivery and reconciliation), `US1_3_ConcurrentWebhookAndReconciliation_ResultInOneCredit`, `FR_B2_SecondPaymentCreditForSameTransaction_IsRejectedByTheDatabase`, `FR_B2_CompensatingEntriesForTheSameTransaction_AreStillAllowed`

## Phase 3: US2, isolate idempotency keys per tenant (P2, FR-B4)

- [x] B020 `ConfirmPaymentEndpoint` collapses a unique violation on the per-property key index, or on the intent index, to the original transaction instead of a 500
- [x] B021 Tests: `US2_1_SameKeyFromTwoProperties_BothProcessIndependently`, `US2_2_ConcurrentSameKeySameProperty_ReturnsTheOriginalTransaction_NotAServerError`. The existing `OneTimePaymentTests.Confirm_SameIdempotencyKey_CollapsesToOriginalTransaction` stays green.

## Phase 4: US3, cross-check the settled amount (P3, FR-B5)

- [x] B030 `Settlement/SettlementAmounts.cs`: exact equality in integer minor units
- [x] B031 A mismatch writes no credit, leaves the transaction `Pending` and queues one review record
- [x] B032 Review endpoints, gated by the operator secret, `no-store`: `GET /payments/settlement-review`, `POST …/{id}/resolve`, `POST …/{id}/dismiss` (`Settlement/SettlementReviewEndpoints.cs`)
- [x] B032a Dismiss settles the held payment, resolve closes it as `Failed`; refunds and disputes of a held, never-credited payment write no ledger entry; the close is atomic; the secret is checked before the body is validated
- [x] B032b The close is one locked transaction; dismiss of a non-Pending payment is 409 `PAYMENT_NOT_PENDING`; disputes keep a held payment held; an existing credit wins over the amount check; concurrent half-state replays add one receipt
- [x] B033 Tests: `US3_1_AmountMismatch_WritesNoCredit_AndRecordsForReview` (−1¢, +1¢, 0), `US3_1_AmountMismatch_ViaReconciliation_AlsoBlocksTheCredit`, `SettlementAmounts_ExactMinorUnitEquality`, `ReviewEndpoints_WithoutTheOperatorSecret_Return401`, `ReviewEndpoints_ResidentBearerTokenAlone_IsRejected`, `ListOpen_IsPaginated_AndNoStore`, `Close_SetsStatusOnce_ThenConflicts`, `Close_ConcurrentResolveAndDismiss_ExactlyOneWins`, `Dismiss_BenignMismatch_SettlesTheHeldPaymentOnce`, `Resolve_ClosesTheHeldPaymentAsFailed_WithNoCredit`, `RefundOrDisputeOfAHeldPayment_DoesNotChargeTheOwner`, `Close_UnknownItem_Returns404_AndMissingNote_Returns422`, `DisputeWonOnAHeldPayment_KeepsItHeld_ThenDismissCreditsItOnce`, `DisputeLostOnAHeldPayment_ClosesItWithNoLedgerEntryOrFee`, `Dismiss_WhenThePaymentIsNoLongerPending_Is409_AndRecordsNothing_ButResolveCloses`, `US1_2_InterruptedAfterCredit_WithMismatchedAmount_IsFinishedNotHeld`, `US1_2_ConcurrentReplaysOfAHalfSettledRow_FinishItOnce`

## Phase 5: Regression and polish

- [x] B040 Existing webhook and reconcile tests report a matching `amount_received` (SC-B4: the card path and the existing ACH tests stay green)
- [x] B041 FR-B6: already met by 030's `ResidentAccess.RequireAsync` on every payment endpoint, so no change was needed (research, Implementation decisions)
- [x] B042 `docs/patch-notes.md` entry
