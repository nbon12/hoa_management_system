using System.Net;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>
/// What a scheduled draft records for each charge outcome (US2 scenarios 5 and 6, US3 scenario 6): an
/// ACH debit still processing is Pending until its webhook or the reconcile sweep decides it, and a
/// declined draft alerts the opted-in owner exactly once. Everything runs through the real endpoints.
/// </summary>
public class RecurringDraftOutcomeTests(TestDatabaseFixture fixture) : AlertTestBase(fixture)
{
    // A home and draft day no other test uses, so other mandates never join this sweep.
    private static Guid HomeId(int home) => Guid.Parse($"cccccccc-0000-0000-0000-000000000{home}");
    private static readonly Guid PropertyId = HomeId(276);
    private const string DraftDate = "2026-07-23";

    private async Task SeedMandateAsync(PaymentMethod method, string vaultedId, bool optedIn, int home = 276)
    {
        var propertyId = HomeId(home);
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!await db.Properties.AnyAsync(p => p.Id == propertyId))
        {
            db.Properties.Add(new HOAManagementCompany.Domain.Entities.Property
            {
                Id = propertyId, CommunityId = TestDataSeeder.SakuraCommunityId,
                AccountNumber = $"R0{home}L0{home}", Address = $"{home} Draft Way",
                City = "San Jose", State = "CA", Zip = "95101", Lot = $"A{home}", Section = "1",
                FiscalYear = 2026, YearBuilt = 2005, Status = "active",
                MonthlyAssessment = 250m, AnnualAssessment = 3000m,
                AssessmentDueDay = 1, LateFeeAmount = 50m, LateFeeGraceDays = 15, FinanceChargeRate = 0.015m,
            });
            db.Owners.Add(new Owner
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, FirstName = "Dana", LastName = "Draft",
                Email = "draft-outcome@nekohoa.dev", Phone = "408-555-0276",
                MailingToProperty = true, VotingRights = true, StripeCustomerId = "cus_outcome_test",
            });
            await db.SaveChangesAsync();
        }

        await db.OutboxMessages.ExecuteDeleteAsync();
        await db.LedgerEntries.Where(e => e.PropertyId == propertyId).ExecuteDeleteAsync();
        await db.DraftEntries.Where(d => d.PropertyId == propertyId).ExecuteDeleteAsync();
        await db.PaymentTransactions.Where(t => t.PropertyId == propertyId).ExecuteDeleteAsync();
        await db.RecurringPayments.Where(r => r.PropertyId == propertyId).ExecuteDeleteAsync();
        var owner = await db.Owners.SingleAsync(o => o.PropertyId == propertyId);
        owner.AlertSmsOptIn = owner.AlertEmailOptIn = optedIn;
        owner.AlertPhone = "+19195550276";
        db.RecurringPayments.Add(new RecurringPayment
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, AmountType = RecurringAmountType.Fixed,
            FixedAmount = 100m, Method = method, DraftDay = 23, Status = "active",
            VaultedPaymentMethodId = vaultedId,
            MethodFunding = method == PaymentMethod.Card ? CardFunding.Debit : null,
        });
        await db.SaveChangesAsync();
        BackdateSchedules();
    }

    private async Task<bool> HasTransactionAsync(Guid propertyId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .PaymentTransactions.AnyAsync(t => t.PropertyId == propertyId);
    }

    private async Task RemoveScheduleAsync(Guid propertyId)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .RecurringPayments.Where(r => r.PropertyId == propertyId).ExecuteDeleteAsync();
    }

    /// <summary>Makes the next draft against <paramref name="vaultedId"/> end in <paramref name="status"/>.</summary>
    private string SetCharge(string vaultedId, string status, string? failureCode = null, string? methodType = null)
    {
        var intentId = $"pi_test_{Guid.NewGuid():N}";
        Stripe.SetOffSessionOutcome(vaultedId, new StripePaymentIntentResult(
            intentId, "secret", status, 0, "usd", methodType, status is "processing" or "succeeded" ? $"ch_{intentId}" : null,
            null, null, null, failureCode, failureCode is null ? null : "declined"));
        return intentId;
    }

    private async Task<JsonElement> RunJobAsync(string job, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/jobs/{job}");
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-secret");
        var res = await Client.SendAsync(req);
        Assert.Equal(expected, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
    }

    private async Task PostWebhookAsync(string type, object intent)
    {
        var json = JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type,
            api_version = global::Stripe.StripeConfiguration.ApiVersion,
            request = (string?)null,
            data = new { @object = intent },
        });
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Stripe-Signature", "valid");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);
    }

    private Task PostFailedAsync(string intentId, string code) => PostWebhookAsync("payment_intent.payment_failed",
        new { id = intentId, @object = "payment_intent", last_payment_error = new { code, message = "declined" } });

    private sealed record Recorded(
        PaymentTransaction Transaction, DraftEntry Draft, List<LedgerEntry> Ledger, int Receipts, List<OutboxMessage> Alerts);

    private async Task<Recorded> ReadAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var txn = await db.PaymentTransactions.AsNoTracking().SingleAsync(t => t.PropertyId == PropertyId);
        return new Recorded(
            txn,
            await db.DraftEntries.AsNoTracking().SingleAsync(d => d.TransactionId == txn.Id),
            await db.LedgerEntries.AsNoTracking().Where(e => e.TransactionId == txn.Id).OrderBy(e => e.Sequence).ToListAsync(),
            await db.Receipts.CountAsync(r => r.TransactionId == txn.Id),
            await db.OutboxMessages.AsNoTracking()
                .Where(m => m.TransactionId == txn.Id && (m.Kind == "sms_alert" || m.Kind == "email_alert")).ToListAsync());
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(sql);
    }

    /// <summary>Backdates a transaction past the window reconcile waits before asking Stripe.</summary>
    private async Task AgeAsync(string intentId)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().PaymentTransactions
            .Where(t => t.StripePaymentIntentId == intentId)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.CreatedAt, DateTimeOffset.UtcNow.AddDays(-7)));
    }

    private async Task<string> ArrangePendingAchDraftAsync(string vaultedId, bool optedIn = false)
    {
        await SeedMandateAsync(PaymentMethod.Ach, vaultedId, optedIn);
        var intentId = SetCharge(vaultedId, "processing");
        await RunJobAsync($"run-drafts?date={DraftDate}");
        return intentId;
    }

    [Fact]
    public async Task RunDrafts_AchProcessing_RecordsPendingThenWebhookSettles()
    {
        await SeedMandateAsync(PaymentMethod.Ach, "pm_ach_settles", optedIn: true);
        var intentId = SetCharge("pm_ach_settles", "processing");

        var run = await RunJobAsync($"run-drafts?date={DraftDate}");
        Assert.Equal(1, run.GetProperty("pending").GetInt32());
        Assert.Equal(0, run.GetProperty("charged").GetInt32());
        Assert.Equal(0, run.GetProperty("failed").GetInt32());

        var submitted = await ReadAsync();
        Assert.Equal(TransactionStatus.Pending, submitted.Transaction.Status);
        Assert.Equal(DraftStatus.Scheduled, submitted.Draft.Status);
        Assert.Empty(submitted.Ledger);
        Assert.Equal(0, submitted.Receipts);
        Assert.Empty(submitted.Alerts);

        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 10000L,
        });

        var settled = await ReadAsync();
        Assert.Equal(TransactionStatus.Succeeded, settled.Transaction.Status);
        Assert.Equal(DraftStatus.Paid, settled.Draft.Status);
        var credit = Assert.Single(settled.Ledger);
        Assert.Equal(LedgerEntryType.Payment, credit.EntryType);
        Assert.Equal(100m, credit.PaymentAmount);
        Assert.StartsWith("Auto-Pay – ACH", credit.Description);
        Assert.Equal(1, settled.Receipts);
        Assert.Empty(settled.Alerts);

        // Exactly one email in all: the receipt, sent on settlement and not when the draft was submitted.
        var receipt = Assert.Single(Email.Sent);
        Assert.Contains("receipt for your $100.00 payment", receipt.Subject);
        Assert.Contains("automatic payment", receipt.Body);
    }

    [Fact]
    public async Task RunDrafts_AchStillProcessing_SamePeriodRerun_DoesNotChargeAgain()
    {
        await ArrangePendingAchDraftAsync("pm_ach_rerun");

        var rerun = await RunJobAsync($"run-drafts?date={DraftDate}");

        Assert.Equal(1, rerun.GetProperty("skipped").GetInt32());
        Assert.Single(Stripe.OffSessionCharges);
        Assert.Equal(TransactionStatus.Pending, (await ReadAsync()).Transaction.Status);
    }

    [Fact]
    public async Task PendingAchDraft_FailedWebhook_MarksDraftFailedAndAlertsOnce()
    {
        var intentId = await ArrangePendingAchDraftAsync("pm_ach_fails", optedIn: true);

        await PostFailedAsync(intentId, "R01");
        await PostFailedAsync(intentId, "R01");   // a second event for the same failure

        var failed = await ReadAsync();
        Assert.Equal(TransactionStatus.Failed, failed.Transaction.Status);
        Assert.Equal("R01", failed.Transaction.FailureCode);
        Assert.Equal(DraftStatus.Failed, failed.Draft.Status);
        Assert.Empty(failed.Ledger);
        Assert.Equal(["email_alert", "sms_alert"], failed.Alerts.Select(a => a.Kind).Order());
        Assert.Single(Sms.Sent);
        Assert.Single(Email.Sent);
    }

    [Fact]
    public async Task SettledAchDraft_ReturnedByBank_MarksDraftFailedAndReversesCredit()
    {
        var intentId = await ArrangePendingAchDraftAsync("pm_ach_returns", optedIn: true);
        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 10000L,
        });

        await PostFailedAsync(intentId, "insufficient_funds");

        var returned = await ReadAsync();
        Assert.Equal(TransactionStatus.Returned, returned.Transaction.Status);
        Assert.Equal("insufficient_funds", returned.Transaction.ReturnCode);   // Stripe's own code, longer than R01
        Assert.Equal(DraftStatus.Failed, returned.Draft.Status);
        Assert.Equal(100m, returned.Ledger.Single(e => e.EntryType == LedgerEntryType.Reversal).ChargeAmount);
        Assert.Equal(2, returned.Alerts.Count);
    }

    // Recording the return fails after its reversal is written: nothing of it may be saved with the webhook's
    // error, and the retry records it once.
    [Fact]
    public async Task AchReturn_FailsPartway_LeavesNothingBehind_AndTheRetryRecordsItOnce()
    {
        var intentId = await ArrangePendingAchDraftAsync("pm_ach_partway", optedIn: true);
        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 10000L,
        });

        await ExecuteSqlAsync("""
            CREATE FUNCTION fail_draft_alert() RETURNS trigger AS $$
            BEGIN
              IF NEW."Kind" = 'sms_alert' THEN RAISE EXCEPTION 'simulated crash'; END IF;
              RETURN NEW;
            END $$ LANGUAGE plpgsql;
            CREATE TRIGGER fail_draft_alert BEFORE INSERT ON "OutboxMessages" FOR EACH ROW EXECUTE FUNCTION fail_draft_alert();
            """);
        try
        {
            await PostFailedAsync(intentId, "R01");
        }
        finally
        {
            await ExecuteSqlAsync("DROP TRIGGER fail_draft_alert ON \"OutboxMessages\"; DROP FUNCTION fail_draft_alert();");
        }

        var untouched = await ReadAsync();
        Assert.Equal(TransactionStatus.Succeeded, untouched.Transaction.Status);
        Assert.Equal(DraftStatus.Paid, untouched.Draft.Status);
        Assert.Single(untouched.Ledger);
        Assert.Empty(untouched.Alerts);
        using (var scope = Services.CreateScope())   // the attempt counts although its work was rolled back
            Assert.Equal(1, (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .WebhookEventInbox.SingleAsync(w => w.Status == WebhookProcessingStatus.Received)).Attempts);

        await ExecuteSqlAsync("UPDATE \"WebhookEventInbox\" SET \"ReceivedAt\" = \"ReceivedAt\" - interval '1 hour' WHERE \"Status\" = 'Received'");
        await RunJobAsync("reconcile");   // retries the webhook it kept

        var returned = await ReadAsync();
        Assert.Equal(TransactionStatus.Returned, returned.Transaction.Status);
        Assert.Single(returned.Ledger, e => e.EntryType == LedgerEntryType.Reversal);
        Assert.Equal(["email_alert", "sms_alert"], returned.Alerts.Select(a => a.Kind).Order());
        Assert.Single(Sms.Sent);
    }

    // Stripe is down for one schedule: the run reports failure so the scheduler retries, the retry charges
    // that schedule, and the one that already drafted isn't charged again.
    [Fact]
    public async Task RunDrafts_StripeUnreachableForOneSchedule_DraftsTheRestAndTheRetryDraftsIt()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_up", optedIn: true);
        await SeedMandateAsync(PaymentMethod.Card, "pm_down", optedIn: true, home: 277);
        Stripe.Unreachable.Add("pm_down");

        var first = await RunJobAsync($"run-drafts?date={DraftDate}", HttpStatusCode.ServiceUnavailable);
        Assert.Equal(1, first.GetProperty("errors").GetInt32());
        Assert.Equal(1, first.GetProperty("charged").GetInt32());
        Assert.Equal(TransactionStatus.Succeeded, (await ReadAsync()).Transaction.Status);
        Assert.False(await HasTransactionAsync(HomeId(277)));   // nothing recorded for the other one,
        Assert.Empty(Sms.Sent);                                 // and it isn't reported as declined

        Stripe.Unreachable.Clear();
        var retry = await RunJobAsync($"run-drafts?date={DraftDate}");
        Assert.Equal(0, retry.GetProperty("errors").GetInt32());
        Assert.Equal(1, retry.GetProperty("charged").GetInt32());
        Assert.Equal(1, retry.GetProperty("skipped").GetInt32());
        // Stripe had stored the error under the first key, so the retry needed the next one.
        Assert.EndsWith(":2026-07:2", Stripe.OffSessionCharges[^1].IdempotencyKey);
        Assert.Equal(["pm_up", "pm_down"], Stripe.OffSessionCharges.Select(c => c.PaymentMethodId));
        Assert.True(await HasTransactionAsync(HomeId(277)));
        await RemoveScheduleAsync(HomeId(277));   // so it doesn't join the other tests' runs
    }

    // The first attempt charged at Stripe but its answer was lost. The next run, even after Stripe has
    // forgotten the idempotency key, records that charge at its own amount instead of charging again.
    [Fact]
    public async Task RunDrafts_LostAnswer_NextRunRecordsTheChargeThatWentThrough()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_lost", optedIn: true);
        SetCharge("pm_lost", "succeeded", methodType: "us_bank_account");   // what was charged
        Stripe.LoseAnswer.Add("pm_lost");

        var first = await RunJobAsync($"run-drafts?date={DraftDate}", HttpStatusCode.ServiceUnavailable);
        Assert.Equal(1, first.GetProperty("errors").GetInt32());
        Assert.False(await HasTransactionAsync(PropertyId));
        await ExecuteSqlAsync("UPDATE \"RecurringPayments\" SET \"FixedAmount\" = 120 WHERE \"VaultedPaymentMethodId\" = 'pm_lost'");

        var second = await RunJobAsync($"run-drafts?date={DraftDate}");

        Assert.Equal(1, second.GetProperty("charged").GetInt32());
        Assert.Single(Stripe.OffSessionCharges);
        Assert.All(Stripe.LookedFrom, d => Assert.Equal(new DateOnly(2026, 7, 1), d));   // the draft day can move
        var recorded = await ReadAsync();
        Assert.Equal(TransactionStatus.Succeeded, recorded.Transaction.Status);
        Assert.Equal(100m, recorded.Transaction.Total);
        Assert.Equal(PaymentMethod.Ach, recorded.Transaction.PaymentMethod);   // not the schedule's method now
        Assert.Equal(100m, Assert.Single(recorded.Ledger).PaymentAmount);
        Assert.Null(recorded.Transaction.CardFunding);
        Assert.Contains("Total charged: $100.00", Assert.Single(Email.Sent).Body);
        Assert.Contains("Payment method: ACH", Email.Sent[0].Body);   // not the card on the schedule
    }

    // Nobody looks for the lost charge again, because auto-pay was turned off or the balance was paid by
    // hand. Stripe's success event still gets it recorded, by the sweep and only once.
    [Fact]
    public async Task LostAnswer_ThenAutoPayTurnedOff_TheSweepRecordsTheCharge()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_lost_off", optedIn: false);
        var intentId = SetCharge("pm_lost_off", "succeeded");
        Stripe.LoseAnswer.Add("pm_lost_off");
        await RunJobAsync($"run-drafts?date={DraftDate}", HttpStatusCode.ServiceUnavailable);
        await ExecuteSqlAsync("UPDATE \"RecurringPayments\" SET \"Status\" = 'inactive' WHERE \"VaultedPaymentMethodId\" = 'pm_lost_off'");

        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 10000L,
            created = new DateTimeOffset(2026, 7, 23, 14, 41, 5, TimeSpan.Zero).ToUnixTimeSeconds(),
            metadata = Stripe.OffSessionCharges[^1].Metadata,
        });
        // The resident noticed first, and the manager refunded part of it in Stripe.
        await PostWebhookAsync("charge.refunded", new
        {
            id = $"ch_{intentId}", @object = "charge", amount_refunded = 3000L, metadata = Stripe.OffSessionCharges[^1].Metadata,
        });
        Assert.False(await HasTransactionAsync(PropertyId));   // the draft job could still be saving it
        await ExecuteSqlAsync("UPDATE \"WebhookEventInbox\" SET \"ReceivedAt\" = \"ReceivedAt\" - interval '1 hour' WHERE \"Status\" = 'Received'");

        await RunJobAsync("reconcile");
        await RunJobAsync("reconcile");

        var recorded = await ReadAsync();
        Assert.Equal(TransactionStatus.PartiallyRefunded, recorded.Transaction.Status);
        Assert.Equal(30m, recorded.Transaction.CumulativeRefundedAmount);
        Assert.NotNull(recorded.Transaction.StripeBalanceTransactionId);   // FR-037, like any settled payment
        Assert.Equal(intentId, recorded.Transaction.StripePaymentIntentId);
        Assert.Equal(DraftStatus.Paid, recorded.Draft.Status);
        Assert.Equal([LedgerEntryType.Payment, LedgerEntryType.Refund], recorded.Ledger.Select(e => e.EntryType));
        Assert.Equal(new DateOnly(2026, 7, 23), recorded.Ledger[0].EntryDate);
        Assert.Single(Email.Sent);
        using var scope = Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .WebhookEventInbox.AnyAsync(w => w.Status == WebhookProcessingStatus.Received));
    }

    // The bank takes the money back before the lost charge is recorded: the owner must not keep the credit.
    [Fact]
    public async Task LostAnswer_ThenDisputed_TheSweepRecordsTheChargeAndTheChargeback()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_lost_dispute", optedIn: false);
        var intentId = SetCharge("pm_lost_dispute", "succeeded");
        Stripe.LoseAnswer.Add("pm_lost_dispute");
        await RunJobAsync($"run-drafts?date={DraftDate}", HttpStatusCode.ServiceUnavailable);

        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 10000L,
            created = new DateTimeOffset(2026, 7, 23, 14, 41, 5, TimeSpan.Zero).ToUnixTimeSeconds(),
            metadata = Stripe.OffSessionCharges[^1].Metadata,
        });
        await PostWebhookAsync("charge.dispute.created", new
        {
            id = "dp_lost", @object = "dispute", charge = $"ch_{intentId}", payment_intent = intentId, status = "needs_response",
        });
        await ExecuteSqlAsync("UPDATE \"WebhookEventInbox\" SET \"ReceivedAt\" = \"ReceivedAt\" - interval '1 hour' WHERE \"Status\" = 'Received'");

        await RunJobAsync("reconcile");

        var recorded = await ReadAsync();
        Assert.Equal(TransactionStatus.Disputed, recorded.Transaction.Status);
        Assert.Equal([LedgerEntryType.Payment, LedgerEntryType.Chargeback], recorded.Ledger.Select(e => e.EntryType));
    }

    [Fact]
    public async Task LostAnswer_ThenBalancePaidByHand_NextRunStillRecordsTheCharge()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_lost_paid", optedIn: false);
        Stripe.LoseAnswer.Add("pm_lost_paid");
        await RunJobAsync($"run-drafts?date={DraftDate}", HttpStatusCode.ServiceUnavailable);
        await ExecuteSqlAsync("UPDATE \"RecurringPayments\" SET \"FixedAmount\" = 0 WHERE \"VaultedPaymentMethodId\" = 'pm_lost_paid'");

        await RunJobAsync($"run-drafts?date={DraftDate}");

        Assert.Equal(100m, (await ReadAsync()).Transaction.Total);
        Assert.Single(Stripe.OffSessionCharges);
    }

    // The saved method is gone at Stripe: that's an answer, so it's recorded and alerted, not retried.
    [Fact]
    public async Task RunDrafts_StripeRefusesTheCharge_RecordsFailureAndAlerts()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_detached", optedIn: true);
        Stripe.Refused.Add("pm_detached");

        var run = await RunJobAsync($"run-drafts?date={DraftDate}");   // 200: nothing for the scheduler to retry
        Assert.Equal(1, run.GetProperty("failed").GetInt32());
        Assert.Equal(0, run.GetProperty("errors").GetInt32());

        var failed = await ReadAsync();
        Assert.Equal(TransactionStatus.Failed, failed.Transaction.Status);
        Assert.Equal("resource_missing", failed.Transaction.FailureCode);
        Assert.Null(failed.Transaction.StripePaymentIntentId);
        Assert.Equal(DraftStatus.Failed, failed.Draft.Status);
        Assert.Equal(2, failed.Alerts.Count);
        Assert.Single(Sms.Sent);
    }

    // The same for a customer Stripe no longer knows, unless nothing was owed: then nothing failed.
    [Theory]
    [InlineData(100, 1, 2)]
    [InlineData(0, 0, 0)]
    public async Task RunDrafts_CustomerGoneAtStripe_FailsOnlyIfSomethingWasOwed(int amount, int failures, int alerts)
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_no_customer", optedIn: true);
        await ExecuteSqlAsync($"UPDATE \"RecurringPayments\" SET \"FixedAmount\" = {amount} WHERE \"VaultedPaymentMethodId\" = 'pm_no_customer'");
        Stripe.Refused.Add("cus_outcome_test");

        var run = await RunJobAsync($"run-drafts?date={DraftDate}");

        Assert.Equal(failures, run.GetProperty("failed").GetInt32());
        Assert.Equal(1 - failures, run.GetProperty("skipped").GetInt32());
        Assert.Equal(failures == 1, await HasTransactionAsync(PropertyId));
        Assert.Equal(alerts, Sms.Sent.Count + Email.Sent.Count);
    }

    // Enrolled between the day's last run and its retry: the page said next month, so that is when it drafts.
    [Theory]
    [InlineData("22:40", 1)]
    [InlineData("22:43", 0)]
    public async Task RunDrafts_ScheduleSavedAfterTheLastRun_IsNotChargedThatDay(string savedAt, int charged)
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_late", optedIn: false);
        await ExecuteSqlAsync($"UPDATE \"RecurringPayments\" SET \"UpdatedAt\" = '{DraftDate}T{savedAt}:00Z' WHERE \"VaultedPaymentMethodId\" = 'pm_late'");

        var retry = await RunJobAsync($"run-drafts?date={DraftDate}");

        Assert.Equal(charged, retry.GetProperty("charged").GetInt32());
        Assert.Equal(charged, Stripe.OffSessionCharges.Count);
    }

    // FR-033: one payment Stripe can't answer for doesn't stop the sweep from settling the others.
    [Fact]
    public async Task Reconcile_StripeUnreachableForOnePayment_SettlesTheOthers()
    {
        var intentId = await ArrangePendingAchDraftAsync("pm_ach_sweep");
        await AgeAsync(intentId);
        var stuckIntent = $"pi_test_{Guid.NewGuid():N}";
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var settling = await db.PaymentTransactions.AsNoTracking().SingleAsync(t => t.StripePaymentIntentId == intentId);
            db.PaymentTransactions.Add(new PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = PropertyId, OwnerId = settling.OwnerId,
                StripePaymentIntentId = stuckIntent, GrossAmount = 5m, Total = 5m,
                Status = TransactionStatus.Pending, PaymentMethod = PaymentMethod.Ach,
                CreatedAt = settling.CreatedAt.AddDays(-1),
            });
            await db.SaveChangesAsync();
        }
        Stripe.Unreachable.Add(stuckIntent);
        Stripe.SetOutcome(intentId, new StripePaymentIntentResult(
            intentId, "secret", "succeeded", 10000, "usd", "us_bank_account", $"ch_{intentId}", null, null, null));

        await RunJobAsync("reconcile");

        using var verify = Services.CreateScope();
        var statuses = await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>().PaymentTransactions
            .Where(t => t.PropertyId == PropertyId)
            .ToDictionaryAsync(t => t.StripePaymentIntentId!, t => t.Status);
        Assert.Equal(TransactionStatus.Succeeded, statuses[intentId]);
        Assert.Equal(TransactionStatus.Pending, statuses[stuckIntent]);
    }

    // The failure webhook never arrived: the sweep must leave the same records and alert behind.
    [Fact]
    public async Task Reconcile_AchDraftFailedAtStripe_MarksDraftFailedAndAlerts()
    {
        var intentId = await ArrangePendingAchDraftAsync("pm_ach_missed", optedIn: true);
        await AgeAsync(intentId);
        Stripe.SetOutcome(intentId, new StripePaymentIntentResult(
            intentId, "secret", "requires_payment_method", 0, "usd", "us_bank_account", $"ch_{intentId}",
            null, null, null, FailureCode: "R02", FailureMessage: "closed"));

        await RunJobAsync("reconcile");

        var failed = await ReadAsync();
        Assert.Equal(TransactionStatus.Failed, failed.Transaction.Status);
        Assert.Equal("R02", failed.Transaction.FailureCode);
        Assert.Equal(DraftStatus.Failed, failed.Draft.Status);
        Assert.Empty(failed.Ledger);
        Assert.All(failed.Alerts, a => Assert.Equal(OutboxStatus.Sent, a.Status));
        Assert.Contains("bank account is closed", Assert.Single(Sms.Sent).Body);
        Assert.Single(Email.Sent);
    }

    // The webhook lands between the sweep's read and its write: whatever the webhook decided stands.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconcileFailure_AfterAConcurrentWebhook_ChangesNothing(bool webhookSettled)
    {
        var intentId = await ArrangePendingAchDraftAsync($"pm_ach_race_{webhookSettled}", optedIn: true);
        using var sweep = Services.CreateScope();
        var stale = await sweep.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .PaymentTransactions.SingleAsync(t => t.StripePaymentIntentId == intentId);
        Assert.Equal(TransactionStatus.Pending, stale.Status);

        if (webhookSettled)
            await PostWebhookAsync("payment_intent.succeeded", new
            {
                id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 10000L,
            });
        else
            await PostFailedAsync(intentId, "R01");
        var decided = await ReadAsync();

        var changed = await sweep.ServiceProvider.GetRequiredService<WebhookProcessor>()
            .FailAsync(stale, "R02", "closed", pendingOnly: true);

        Assert.False(changed);
        var after = await ReadAsync();
        Assert.Equal(webhookSettled ? TransactionStatus.Succeeded : TransactionStatus.Failed, after.Transaction.Status);
        Assert.Equal(webhookSettled ? DraftStatus.Paid : DraftStatus.Failed, after.Draft.Status);
        Assert.Equal(webhookSettled ? 0 : 2, after.Alerts.Count);
        Assert.Equal(decided.Ledger.Count, after.Ledger.Count);
        Assert.Equal(decided.Transaction.FailureCode, after.Transaction.FailureCode);
    }

    // 018 FR-B5: a draft held for review and then refunded in full never settles, so it isn't left Scheduled.
    [Fact]
    public async Task HeldAchDraft_RefundedInFull_MarksDraftFailed()
    {
        var intentId = await ArrangePendingAchDraftAsync("pm_ach_held");
        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 9900L,
        });
        Assert.Equal(DraftStatus.Scheduled, (await ReadAsync()).Draft.Status);

        await PostWebhookAsync("charge.refunded", new { id = $"ch_{intentId}", @object = "charge", amount_refunded = 10000L });

        var refunded = await ReadAsync();
        Assert.Equal(TransactionStatus.Refunded, refunded.Transaction.Status);
        Assert.Equal(DraftStatus.Failed, refunded.Draft.Status);
        Assert.Empty(refunded.Ledger);
    }

    // A card rarely stays processing, but when its webhook is missed the sweep still settles it.
    [Fact]
    public async Task Reconcile_CardDraftLeftProcessing_SettlesAsCard()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_card_slow", optedIn: false);
        var intentId = SetCharge("pm_card_slow", "processing");
        await RunJobAsync($"run-drafts?date={DraftDate}");
        await AgeAsync(intentId);
        Stripe.SetOutcome(intentId, new StripePaymentIntentResult(
            intentId, "secret", "succeeded", 10000, "usd", "card", $"ch_{intentId}", CardFunding.Debit, "visa", "4242"));

        await RunJobAsync("reconcile");

        var settled = await ReadAsync();
        Assert.Equal(TransactionStatus.Succeeded, settled.Transaction.Status);
        Assert.Equal(DraftStatus.Paid, settled.Draft.Status);
        Assert.StartsWith("Auto-Pay – Card", Assert.Single(settled.Ledger).Description);
        using var scope = Services.CreateScope();
        var receipt = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Receipts.SingleAsync(x => x.TransactionId == settled.Transaction.Id);
        Assert.StartsWith("Card", receipt.MaskedMethod);
    }

    [Fact]
    public async Task RunDrafts_DeclinedCharge_OptedInOwner_EnqueuesAndDispatchesAlert()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_card_declined", optedIn: true);
        var intentId = SetCharge("pm_card_declined", "requires_payment_method", "card_declined");

        var run = await RunJobAsync($"run-drafts?date={DraftDate}");
        Assert.Equal(1, run.GetProperty("failed").GetInt32());
        Assert.Equal("payment failed: card_declined", (await RequestSpanAsync("/jobs/run-drafts")).StatusDescription);   // FR-026

        var failed = await ReadAsync();
        Assert.Equal(TransactionStatus.Failed, failed.Transaction.Status);
        Assert.Equal(DraftStatus.Failed, failed.Draft.Status);
        Assert.Equal(["email_alert", "sms_alert"], failed.Alerts.Select(a => a.Kind).Order());
        Assert.All(failed.Alerts, a => Assert.Equal(OutboxStatus.Sent, a.Status));
        Assert.Equal("+19195550276", Assert.Single(Sms.Sent).Target);
        Assert.Contains("on Jul 23, 2026", Sms.Sent[0].Body);
        // US3 scenarios 1 and 2: both alerts carry the failed amount, the date and the auto-pay link.
        Assert.Contains("$100.00", Sms.Sent[0].Body);
        Assert.Contains("/app/payments/recurring", Sms.Sent[0].Body);
        Assert.Equal("draft-outcome@nekohoa.dev", Assert.Single(Email.Sent).Target);
        Assert.Contains("$100.00", Email.Sent[0].Body);
        Assert.Contains("on Jul 23, 2026", Email.Sent[0].Body);
        Assert.Contains("/app/payments/recurring", Email.Sent[0].Body);

        // Stripe also reports the decline by webhook; the owner isn't told twice.
        await PostFailedAsync(intentId, "card_declined");
        Assert.Equal(2, (await ReadAsync()).Alerts.Count);
        Assert.Single(Sms.Sent);
    }

    // FR-007f: a paid draft gets a receipt like any other payment, whatever the alert opt-in says.
    [Fact]
    public async Task RunDrafts_CardPaid_NoOptIn_IssuesOneReceiptAndEmailsIt()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_card_paid", optedIn: false);

        await RunJobAsync($"run-drafts?date={DraftDate}");
        await RunJobAsync($"run-drafts?date={DraftDate}");   // a retried job run

        var paid = await ReadAsync();
        Assert.Equal(TransactionStatus.Succeeded, paid.Transaction.Status);
        Assert.Equal(1, paid.Receipts);
        var email = Assert.Single(Email.Sent);
        Assert.Equal("draft-outcome@nekohoa.dev", email.Target);
        Assert.Contains("Payment method: Visa •• 4242", email.Body);
        Assert.Contains("Total charged: $100.00", email.Body);
        Assert.Contains("Date: July 23, 2026", email.Body);   // the draft's day, as on the statement
        Assert.Equal(new DateOnly(2026, 7, 23), Assert.Single(paid.Ledger).EntryDate);
        Assert.Empty(Sms.Sent);
    }

    [Fact]
    public async Task RunDrafts_DeclinedCharge_NoOptIn_SendsNothing()
    {
        await SeedMandateAsync(PaymentMethod.Card, "pm_card_quiet", optedIn: false);
        SetCharge("pm_card_quiet", "requires_payment_method", "card_declined");

        await RunJobAsync($"run-drafts?date={DraftDate}");

        var failed = await ReadAsync();
        Assert.Equal(TransactionStatus.Failed, failed.Transaction.Status);
        Assert.Empty(failed.Alerts);
        Assert.Empty(Sms.Sent);
        Assert.Empty(Email.Sent);
    }
}
