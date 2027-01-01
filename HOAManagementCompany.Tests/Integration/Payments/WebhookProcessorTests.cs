using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Stripe;
using Xunit;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>
/// Exercises the full Stripe webhook lifecycle directly against <see cref="WebhookProcessor"/>:
/// ACH settlement, failures/returns, cumulative refunds, and disputes. Each handler appends
/// compensating ledger entries (never mutates) and is idempotent (FR-014, FR-017).
/// </summary>
public class WebhookProcessorTests(TestDatabaseFixture fixture) : PaymentTestBase(fixture)
{
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private async Task<PaymentTransaction> SeedTransactionAsync(
        ApplicationDbContext db, TransactionStatus status, PaymentMethod method,
        decimal gross = 250m, string? chargeId = null)
    {
        var ownerId = await db.Owners.Where(o => o.PropertyId == PropertyId).Select(o => o.Id).FirstAsync();
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            PropertyId = PropertyId,
            OwnerId = ownerId,
            StripePaymentIntentId = $"pi_test_{Guid.NewGuid():N}",
            StripeChargeId = chargeId ?? $"ch_test_{Guid.NewGuid():N}",
            GrossAmount = gross,
            FeeAmount = 0m,
            Total = gross,
            Status = status,
            PaymentMethod = method,
        };
        db.PaymentTransactions.Add(txn);
        await db.SaveChangesAsync();
        return txn;
    }

    // Build events by serialising anonymous objects — avoids brace-counting hazards of raw-string JSON.
    private static Event Evt(string type, object dataObject) => EventUtility.ParseEvent(
        JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}",
            @object = "event",
            type,
            // Match the SDK's pinned API version so ParseEvent's compatibility check passes, and include
            // `request` (null is fine) — Stripe's EventConverter dereferences both unconditionally.
            api_version = StripeConfiguration.ApiVersion,
            request = (string?)null,
            data = new { @object = dataObject },
        }));

    // amount_received defaults to the seeded 250.00 total so the 018 amount cross-check matches.
    private static Event SucceededEvent(string intentId, string chargeId, long amountReceived = 25000) => Evt(
        "payment_intent.succeeded",
        new { id = intentId, @object = "payment_intent", latest_charge = chargeId, amount_received = amountReceived });

    private static Event FailedEvent(string intentId, string code) => Evt(
        "payment_intent.payment_failed",
        new { id = intentId, @object = "payment_intent", last_payment_error = new { code, message = "declined" } });

    private static Event RefundEvent(string chargeId, long amountRefundedCents) => Evt(
        "charge.refunded",
        new { id = chargeId, @object = "charge", amount_refunded = amountRefundedCents });

    private static Event DisputeCreatedEvent(string chargeId) => Evt(
        "charge.dispute.created",
        new { id = $"dp_{Guid.NewGuid():N}", @object = "dispute", charge = chargeId, status = "warning_needs_response" });

    private static Event DisputeClosedEvent(string chargeId, string status) => Evt(
        "charge.dispute.closed",
        new { id = $"dp_{Guid.NewGuid():N}", @object = "dispute", charge = chargeId, status });

    [Fact]
    public async Task PaymentIntentSucceeded_PendingAch_SettlesWithLedgerAndReceipt()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Pending, PaymentMethod.Ach);

        await processor.ProcessAsync(SucceededEvent(txn.StripePaymentIntentId!, txn.StripeChargeId!));

        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Succeeded, txn.Status);
        Assert.True(await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Payment));
        Assert.True(await db.Receipts.AnyAsync(r => r.TransactionId == txn.Id));
    }

    [Fact]
    public async Task PaymentIntentSucceeded_Idempotent_NoDuplicateLedger()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Pending, PaymentMethod.Ach);

        await processor.ProcessAsync(SucceededEvent(txn.StripePaymentIntentId!, txn.StripeChargeId!));
        await processor.ProcessAsync(SucceededEvent(txn.StripePaymentIntentId!, txn.StripeChargeId!));

        var paymentEntries = await db.LedgerEntries
            .CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Payment);
        Assert.Equal(1, paymentEntries);
    }

    [Fact]
    public async Task PaymentIntentFailed_PendingCard_MarksFailed()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Pending, PaymentMethod.Card);

        await processor.ProcessAsync(FailedEvent(txn.StripePaymentIntentId!, "card_declined"));

        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Failed, txn.Status);
        Assert.Equal("card_declined", txn.FailureCode);
    }

    [Fact]
    public async Task PaymentIntentFailed_SettledAch_ReturnsWithReversalAndNsf()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Succeeded, PaymentMethod.Ach);

        await processor.ProcessAsync(FailedEvent(txn.StripePaymentIntentId!, "R01"));

        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Returned, txn.Status);
        Assert.Equal("R01", txn.ReturnCode);
        Assert.True(await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Reversal));
        Assert.True(await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.ReturnedPaymentFee));
    }

    [Fact]
    public async Task ChargeRefunded_CumulativeDeltas_PartialThenFull()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Succeeded, PaymentMethod.Card, gross: 250m);

        await processor.ProcessAsync(RefundEvent(txn.StripeChargeId!, 10000));   // $100 cumulative
        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.PartiallyRefunded, txn.Status);
        Assert.Equal(100m, txn.CumulativeRefundedAmount);

        await processor.ProcessAsync(RefundEvent(txn.StripeChargeId!, 25000));   // $250 cumulative
        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Refunded, txn.Status);
        Assert.Equal(250m, txn.CumulativeRefundedAmount);

        var refundEntries = await db.LedgerEntries
            .CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Refund);
        Assert.Equal(2, refundEntries);   // $100 + $150 deltas

        // Idempotent: a repeat of the same cumulative amount adds nothing.
        await processor.ProcessAsync(RefundEvent(txn.StripeChargeId!, 25000));
        Assert.Equal(2, await db.LedgerEntries.CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Refund));
    }

    // FR-004d: the card fee was never credited to the owner's ledger, so a full refund that also
    // returns the fee restores only the principal.
    [Fact]
    public async Task ChargeRefunded_FullRefundIncludingCardFee_RestoresOnlyThePrincipal()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Succeeded, PaymentMethod.Card, gross: 100m);
        txn.FeeAmount = 3m;
        txn.Total = 103m;
        await db.SaveChangesAsync();

        await processor.ProcessAsync(RefundEvent(txn.StripeChargeId!, 10300));   // $103 cumulative = full total

        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Refunded, txn.Status);
        Assert.Equal(103m, txn.CumulativeRefundedAmount);
        var restored = await db.LedgerEntries
            .Where(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Refund)
            .SumAsync(e => e.ChargeAmount);
        Assert.Equal(100m, restored);
    }

    // FR-016: charge.refund.updated carries a Refund object, not a Charge; it is logged, never failed.
    [Fact]
    public async Task ChargeRefundUpdated_IsIgnoredWithoutError()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Succeeded, PaymentMethod.Card, gross: 100m);

        var ex = await Record.ExceptionAsync(() => processor.ProcessAsync(Evt("charge.refund.updated",
            new { id = $"re_{Guid.NewGuid():N}", @object = "refund", charge = txn.StripeChargeId, amount = 1000, status = "succeeded" })));

        Assert.Null(ex);
        Assert.False(await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Refund));
    }

    [Fact]
    public async Task Dispute_CreatedThenWon_RestoresFunds()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Succeeded, PaymentMethod.Card);

        await processor.ProcessAsync(DisputeCreatedEvent(txn.StripeChargeId!));
        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Disputed, txn.Status);
        Assert.True(await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Chargeback));

        await processor.ProcessAsync(DisputeClosedEvent(txn.StripeChargeId!, "won"));
        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.Succeeded, txn.Status);
    }

    [Fact]
    public async Task Dispute_Lost_MarksDisputeLostWithNsf()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var txn = await SeedTransactionAsync(db, TransactionStatus.Disputed, PaymentMethod.Card);

        await processor.ProcessAsync(DisputeClosedEvent(txn.StripeChargeId!, "lost"));
        await db.Entry(txn).ReloadAsync();
        Assert.Equal(TransactionStatus.DisputeLost, txn.Status);
        Assert.True(await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.ReturnedPaymentFee));
    }

    [Fact]
    public async Task UnknownEventType_IsIgnored()
    {
        using var scope = Services.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        var evt = Evt("customer.created", new { id = "cus_x", @object = "customer" });
        await processor.ProcessAsync(evt);   // must not throw
    }

    [Fact]
    public async Task UnknownTransactionReference_IsIgnored()
    {
        using var scope = Services.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
        await processor.ProcessAsync(SucceededEvent($"pi_test_{Guid.NewGuid():N}", $"ch_test_{Guid.NewGuid():N}"));
    }

    // The webhook request and the hourly sweep retrying the same event, at once: the second waits for the
    // first and finds nothing left to do.
    [Theory]
    [InlineData("refund", LedgerEntryType.Refund)]
    [InlineData("dispute", LedgerEntryType.Chargeback)]
    public async Task SameEventProcessedTwiceAtOnce_WritesOneLedgerEntry(string kind, LedgerEntryType entryType)
    {
        for (var round = 0; round < 5; round++)
        {
            var chargeId = $"ch_test_{Guid.NewGuid():N}";
            Guid txnId;
            using (var scope = Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var txn = new PaymentTransaction
                {
                    Id = Guid.NewGuid(), PropertyId = PropertyId,
                    OwnerId = await db.Owners.Where(o => o.PropertyId == PropertyId).Select(o => o.Id).FirstAsync(),
                    StripeChargeId = chargeId, GrossAmount = 100m, Total = 100m,
                    Status = TransactionStatus.Succeeded, PaymentMethod = PaymentMethod.Card,
                };
                db.PaymentTransactions.Add(txn);
                await db.SaveChangesAsync();
                txnId = txn.Id;
            }
            var evt = kind == "refund" ? RefundEvent(chargeId, 4000) : DisputeCreatedEvent(chargeId);

            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                using var scope = Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<WebhookProcessor>().ProcessAsync(evt);
            })));

            using var verify = Services.CreateScope();
            var entry = Assert.Single(await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .LedgerEntries.Where(e => e.TransactionId == txnId).ToListAsync());
            Assert.Equal(entryType, entry.EntryType);
        }
    }
}
