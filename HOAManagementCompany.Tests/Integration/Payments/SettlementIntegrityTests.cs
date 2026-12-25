using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Jobs;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Features.Payments.Settlement;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Stripe;
using Xunit;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>
/// 018 Sub-spec B, Payments Integrity. US1: a deferred settlement credits the ledger exactly once
/// (atomic commit, crash replay, concurrency). US2: idempotency keys are isolated per property.
/// US3: a provider amount that differs from the server total writes no credit and is queued for
/// review. Plus the review-queue endpoints (FR-B5 surface).
/// </summary>
public class SettlementIntegrityTests(TestDatabaseFixture fixture) : PaymentTestBase(fixture)
{
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid SecondPropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private const string OperatorSecretValue = "test-scheduler-secret";

    private async Task<PaymentTransaction> SeedPendingAchAsync(decimal total = 250m, Guid? propertyId = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var pid = propertyId ?? PropertyId;
        var ownerId = await db.Owners.Where(o => o.PropertyId == pid).Select(o => o.Id).FirstAsync();
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            PropertyId = pid,
            OwnerId = ownerId,
            StripePaymentIntentId = $"pi_test_{Guid.NewGuid():N}",
            StripeChargeId = $"ch_test_{Guid.NewGuid():N}",
            GrossAmount = total,
            Total = total,
            Status = TransactionStatus.Pending,
            PaymentMethod = PaymentMethod.Ach,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-7),
        };
        db.PaymentTransactions.Add(txn);
        await db.SaveChangesAsync();
        return txn;
    }

    private static Event SucceededEvent(PaymentTransaction txn, long amountReceived) => EventUtility.ParseEvent(
        JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}",
            @object = "event",
            type = "payment_intent.succeeded",
            api_version = StripeConfiguration.ApiVersion,
            request = (string?)null,
            data = new
            {
                @object = new
                {
                    id = txn.StripePaymentIntentId,
                    @object = "payment_intent",
                    latest_charge = txn.StripeChargeId,
                    amount_received = amountReceived,
                },
            },
        }));

    private async Task ProcessWebhookAsync(Event evt)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WebhookProcessor>().ProcessAsync(evt);
    }

    private async Task<int> ReconcileAsync()
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ReconciliationService>().ResolvePendingAchAsync();
    }

    private void StripeReportsSucceeded(PaymentTransaction txn, long amountReceived) =>
        Stripe.SetOutcome(txn.StripePaymentIntentId!, new StripePaymentIntentResult(
            txn.StripePaymentIntentId!, "secret", "succeeded", amountReceived, "usd", "us_bank_account",
            txn.StripeChargeId, null, null, null));

    private async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> f)
    {
        using var scope = Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<int> PaymentCreditsAsync(Guid txnId) => WithDbAsync(db =>
        db.LedgerEntries.CountAsync(e => e.TransactionId == txnId && e.EntryType == LedgerEntryType.Payment));

    private Task<int> LedgerRowsAsync(Guid txnId) => WithDbAsync(db =>
        db.LedgerEntries.CountAsync(e => e.TransactionId == txnId));

    private Task<TransactionStatus> StatusAsync(Guid txnId) => WithDbAsync(db =>
        db.PaymentTransactions.Where(t => t.Id == txnId).Select(t => t.Status).FirstAsync());

    private Task<bool> HasReceiptAsync(Guid txnId) => WithDbAsync(db =>
        db.Receipts.AnyAsync(r => r.TransactionId == txnId));

    // ── US1: credit each settled payment exactly once ─────────────────────────

    [Fact]
    public async Task US1_1_Settlement_CommitsStatusCreditAndReceiptTogether()
    {
        var txn = await SeedPendingAchAsync();

        await ProcessWebhookAsync(SucceededEvent(txn, 25000));

        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.True(await HasReceiptAsync(txn.Id));
    }

    [Fact]
    public async Task US1_1_FailureInsideSettlement_RollsBackCreditAndStatus()
    {
        // A receipt insert that fails after the ledger credit was written inside the settlement:
        // the whole unit rolls back, so no credit exists without its status change (FR-B1).
        var txn = await SeedPendingAchAsync();
        var trigger = $"fail_receipt_{txn.Id:N}";
        await WithDbAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync($"""
                CREATE FUNCTION {trigger}() RETURNS trigger AS $$
                BEGIN
                  IF NEW."TransactionId" = '{txn.Id}' THEN RAISE EXCEPTION 'simulated crash'; END IF;
                  RETURN NEW;
                END $$ LANGUAGE plpgsql;
                CREATE TRIGGER {trigger} BEFORE INSERT ON "Receipts" FOR EACH ROW EXECUTE FUNCTION {trigger}();
                """);
            return 0;
        });
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => ProcessWebhookAsync(SucceededEvent(txn, 25000)));

            Assert.Equal(TransactionStatus.Pending, await StatusAsync(txn.Id));
            Assert.Equal(0, await LedgerRowsAsync(txn.Id));
            Assert.False(await HasReceiptAsync(txn.Id));
        }
        finally
        {
            await WithDbAsync(async db =>
            {
                await db.Database.ExecuteSqlRawAsync(
                    $"DROP TRIGGER IF EXISTS {trigger} ON \"Receipts\"; DROP FUNCTION IF EXISTS {trigger}();");
                return 0;
            });
        }

        // Once the fault clears, a redelivery settles it normally, exactly once.
        await ProcessWebhookAsync(SucceededEvent(txn, 25000));
        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
    }

    [Fact]
    public async Task US1_1_FailureInsideSettlement_ViaWebhookEndpoint_LeavesNoHalfSettlement()
    {
        // The endpoint saves the inbox error with the same DbContext after a failed settlement; the
        // rolled-back credit and status must not ride along on that save.
        var txn = await SeedPendingAchAsync();
        var trigger = $"fail_receipt_{txn.Id:N}";
        await WithDbAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync($"""
                CREATE FUNCTION {trigger}() RETURNS trigger AS $$
                BEGIN
                  IF NEW."TransactionId" = '{txn.Id}' THEN RAISE EXCEPTION 'simulated crash'; END IF;
                  RETURN NEW;
                END $$ LANGUAGE plpgsql;
                CREATE TRIGGER {trigger} BEFORE INSERT ON "Receipts" FOR EACH ROW EXECUTE FUNCTION {trigger}();
                """);
            return 0;
        });
        var eventId = $"evt_{Guid.NewGuid():N}";
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/stripe")
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = eventId, @object = "event", type = "payment_intent.succeeded",
                    api_version = StripeConfiguration.ApiVersion, request = (string?)null,
                    data = new { @object = new { id = txn.StripePaymentIntentId, @object = "payment_intent", latest_charge = txn.StripeChargeId, amount_received = 25000L } },
                }), System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("Stripe-Signature", "t=1,v1=ok");
            var res = await CreateClient().SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, res.StatusCode);   // acked; reconcile retries it
            Assert.Equal(TransactionStatus.Pending, await StatusAsync(txn.Id));
            Assert.Equal(0, await LedgerRowsAsync(txn.Id));
            Assert.False(await HasReceiptAsync(txn.Id));
            var inbox = await WithDbAsync(db => db.WebhookEventInbox.AsNoTracking().FirstAsync(w => w.StripeEventId == eventId));
            Assert.Equal(WebhookProcessingStatus.Received, inbox.Status);
            Assert.NotNull(inbox.LastError);
        }
        finally
        {
            await WithDbAsync(async db =>
            {
                await db.Database.ExecuteSqlRawAsync(
                    $"DROP TRIGGER IF EXISTS {trigger} ON \"Receipts\"; DROP FUNCTION IF EXISTS {trigger}();");
                return 0;
            });
        }
    }

    [Theory]
    [InlineData("redelivery")]
    [InlineData("reconciliation")]
    public async Task US1_2_InterruptedAfterCredit_Reprocessed_CreatesNoSecondCredit(string reprocessBy)
    {
        // The pre-fix half state: the credit committed, the status flip did not.
        var txn = await SeedPendingAchAsync();
        using (var scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LedgerService>().AddPaymentAsync(
                txn.PropertyId, txn.Id, txn.GrossAmount, "Online Payment – ACH – interrupted");
        }

        if (reprocessBy == "redelivery")
            await ProcessWebhookAsync(SucceededEvent(txn, 25000));
        else
        {
            StripeReportsSucceeded(txn, 25000);
            await ReconcileAsync();
        }

        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.True(await HasReceiptAsync(txn.Id));
        // The collapse keeps the settlement references fetched for this event.
        Assert.NotNull(await WithDbAsync(db => db.PaymentTransactions
            .Where(t => t.Id == txn.Id).Select(t => t.StripeBalanceTransactionId).FirstAsync()));
    }

    [Fact]
    public async Task FR_B2_DisputeWon_ReCreditsAsCredit_NotASecondPayment()
    {
        var txn = await SeedPendingAchAsync();
        await ProcessWebhookAsync(SucceededEvent(txn, 25000));
        await ProcessWebhookAsync(EventUtility.ParseEvent(JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "charge.dispute.created",
            api_version = StripeConfiguration.ApiVersion, request = (string?)null,
            data = new { @object = new { id = $"dp_{Guid.NewGuid():N}", @object = "dispute", charge = txn.StripeChargeId, status = "needs_response" } },
        })));
        await ProcessWebhookAsync(EventUtility.ParseEvent(JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "charge.dispute.closed",
            api_version = StripeConfiguration.ApiVersion, request = (string?)null,
            data = new { @object = new { id = $"dp_{Guid.NewGuid():N}", @object = "dispute", charge = txn.StripeChargeId, status = "won" } },
        })));

        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.Equal(1, await WithDbAsync(db =>
            db.LedgerEntries.CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Credit)));
    }

    [Fact]
    public async Task US1_2_InterruptedAfterCredit_WithMismatchedAmount_IsFinishedNotHeld()
    {
        // A credited-but-Pending row is already settled; the amount check must not hold it.
        var txn = await SeedPendingAchAsync();
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<LedgerService>().AddPaymentAsync(
                txn.PropertyId, txn.Id, txn.GrossAmount, "Online Payment – ACH – interrupted");

        await ProcessWebhookAsync(SucceededEvent(txn, 24999));

        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.False(await WithDbAsync(db => db.SettlementReviewQueue.AnyAsync(i => i.TransactionId == txn.Id)));
    }

    [Fact]
    public async Task US1_2_ConcurrentReplaysOfAHalfSettledRow_FinishItOnce()
    {
        var txn = await SeedPendingAchAsync();
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<LedgerService>().AddPaymentAsync(
                txn.PropertyId, txn.Id, txn.GrossAmount, "Online Payment – ACH – interrupted");

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => ProcessWebhookAsync(SucceededEvent(txn, 25000)))));

        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.Equal(1, await WithDbAsync(db => db.Receipts.CountAsync(r => r.TransactionId == txn.Id)));
    }

    [Fact]
    public async Task US1_3_ConcurrentWebhookAndReconciliation_ResultInOneCredit()
    {
        var txn = await SeedPendingAchAsync();
        StripeReportsSucceeded(txn, 25000);

        var settlers = new List<Task>();
        for (var i = 0; i < 3; i++)
        {
            settlers.Add(Task.Run(() => ProcessWebhookAsync(SucceededEvent(txn, 25000))));
            settlers.Add(Task.Run(ReconcileAsync));
        }
        await Task.WhenAll(settlers);

        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
    }

    [Fact]
    public async Task FR_B2_SecondPaymentCreditForSameTransaction_IsRejectedByTheDatabase()
    {
        var txn = await SeedPendingAchAsync();
        using var scope = Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<LedgerService>();
        await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, 250m, "first");

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => ledger.AddPaymentAsync(txn.PropertyId, txn.Id, 250m, "second"));
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
        Assert.Equal(PaymentIndexNames.SettlementCredit, pg.ConstraintName);
    }

    [Fact]
    public async Task FR_B2_CompensatingEntriesForTheSameTransaction_AreStillAllowed()
    {
        var txn = await SeedPendingAchAsync();
        using var scope = Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<LedgerService>();
        await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, 250m, "settlement");
        await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, 50m, LedgerEntryType.Refund, "partial refund 1");
        await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, 25m, LedgerEntryType.Refund, "partial refund 2");
        await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, 175m, LedgerEntryType.Chargeback, "chargeback");
        await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, 175m, "dispute won", entryType: LedgerEntryType.Credit);

        Assert.Equal(5, await LedgerRowsAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
    }

    // ── US2: isolate idempotency keys per tenant ──────────────────────────────

    private async Task<HttpClient> ResidentClientAsync(string email)
    {
        var client = CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Password1!" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!["token"]!.ToString()!);
        return client;
    }

    private async Task EnsureOwnerAsync(Guid propertyId) => await WithDbAsync(async db =>
    {
        if (!await db.Owners.AnyAsync(o => o.PropertyId == propertyId))
        {
            db.Owners.Add(new Owner { Id = Guid.NewGuid(), PropertyId = propertyId, FirstName = "Second", LastName = "Resident", Email = "resident2@nekohoa.dev" });
            await db.SaveChangesAsync();
        }
        return 0;
    });

    private static async Task<HttpResponseMessage> ConfirmAsync(HttpClient client, string key)
    {
        var intentRes = await client.PostAsJsonAsync("/api/v1/payments/intent", new { amount = 120m, method = "card" });
        Assert.Equal(HttpStatusCode.OK, intentRes.StatusCode);
        var intentId = JsonDocument.Parse(await intentRes.Content.ReadAsStringAsync())
            .RootElement.GetProperty("paymentIntentId").GetString();
        return await ConfirmIntentAsync(client, intentId!, key);
    }

    private static Task<HttpResponseMessage> ConfirmIntentAsync(HttpClient client, string intentId, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/one-time/confirm")
        {
            Content = JsonContent.Create(new { paymentIntentId = intentId }),
        };
        request.Headers.Add(IdempotencyService.HeaderName, key);
        return client.SendAsync(request);
    }

    private static async Task<string> TransactionIdAsync(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("transactionId").GetString()!;

    [Fact]
    public async Task US2_1_SameKeyFromTwoProperties_BothProcessIndependently()
    {
        await EnsureOwnerAsync(SecondPropertyId);
        var first = await ResidentClientAsync("resident@nekohoa.dev");
        var second = await ResidentClientAsync("resident2@nekohoa.dev");
        var key = $"idem_shared_{Guid.NewGuid():N}";

        var a = await ConfirmAsync(first, key);
        var b = await ConfirmAsync(second, key);

        Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        Assert.Equal(HttpStatusCode.OK, b.StatusCode);
        var idA = Guid.Parse(await TransactionIdAsync(a));
        var idB = Guid.Parse(await TransactionIdAsync(b));
        Assert.NotEqual(idA, idB);
        var rows = await WithDbAsync(db => db.PaymentTransactions.Where(t => t.IdempotencyKey == key)
            .Select(t => t.PropertyId).ToListAsync());
        Assert.Equal(new[] { PropertyId, SecondPropertyId }.OrderBy(x => x), rows.OrderBy(x => x));
    }

    [Fact]
    public async Task US2_1_SameKeyFromTwoProperties_ReachesStripeNamespacedPerProperty()
    {
        // Stripe's idempotency key space is account-wide, so the forwarded key carries the property.
        await EnsureOwnerAsync(SecondPropertyId);
        var first = await ResidentClientAsync("resident@nekohoa.dev");
        var second = await ResidentClientAsync("resident2@nekohoa.dev");
        var key = $"idem_intent_{Guid.NewGuid():N}";

        foreach (var client in new[] { first, second })
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/intent")
            {
                Content = JsonContent.Create(new { amount = 120m, method = "card" }),
            };
            request.Headers.Add(IdempotencyService.HeaderName, key);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        }

        var forwarded = Stripe.CreatedIntents.Where(i => i.IdempotencyKey?.EndsWith(key) == true)
            .Select(i => i.IdempotencyKey).ToList();
        Assert.Equal(new[] { $"{PropertyId:N}:{key}", $"{SecondPropertyId:N}:{key}" }, forwarded);
    }

    [Fact]
    public async Task US2_2_ConcurrentSameKeySameProperty_ReturnsTheOriginalTransaction_NotAServerError()
    {
        var client = await ResidentClientAsync("resident@nekohoa.dev");
        var intentRes = await client.PostAsJsonAsync("/api/v1/payments/intent", new { amount = 130m, method = "card" });
        var intentId = JsonDocument.Parse(await intentRes.Content.ReadAsStringAsync())
            .RootElement.GetProperty("paymentIntentId").GetString()!;
        var key = $"idem_race_{Guid.NewGuid():N}";

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ConfirmIntentAsync(client, intentId, key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var ids = new HashSet<string>();
        foreach (var r in responses) ids.Add(await TransactionIdAsync(r));
        Assert.Single(ids);
        Assert.Equal(1, await WithDbAsync(db => db.PaymentTransactions.CountAsync(t => t.IdempotencyKey == key)));
    }

    // ── US3: cross-check the settled amount ───────────────────────────────────

    [Theory]
    [InlineData(24999)]   // one cent short
    [InlineData(25001)]   // one cent over
    [InlineData(0)]       // provider reports nothing received
    public async Task US3_1_AmountMismatch_WritesNoCredit_AndRecordsForReview(long providerCents)
    {
        var txn = await SeedPendingAchAsync(250m);

        await ProcessWebhookAsync(SucceededEvent(txn, providerCents));
        await ProcessWebhookAsync(SucceededEvent(txn, providerCents));   // redelivery queues it once

        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
        Assert.Equal(TransactionStatus.Pending, await StatusAsync(txn.Id));
        var items = await WithDbAsync(db => db.SettlementReviewQueue.Where(i => i.TransactionId == txn.Id).ToListAsync());
        var item = Assert.Single(items);
        Assert.Equal(SettlementReviewStatus.Open, item.Status);
        Assert.Equal(250m, item.ExpectedAmount);
        Assert.Equal(providerCents / 100m, item.ProviderAmount);
        Assert.Equal(txn.PropertyId, item.PropertyId);
    }

    [Fact]
    public async Task US3_1_AmountMismatch_ViaReconciliation_AlsoBlocksTheCredit()
    {
        var txn = await SeedPendingAchAsync(175m);
        StripeReportsSucceeded(txn, 17400);

        await ReconcileAsync();

        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
        Assert.True(await WithDbAsync(db => db.SettlementReviewQueue.AnyAsync(i => i.TransactionId == txn.Id)));

        // Held for an operator now: later sweeps leave it alone and don't count it as resolved,
        // even if Stripe would now report a matching amount.
        StripeReportsSucceeded(txn, 17500);
        using (var scope = Services.CreateScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tracked = await db.PaymentTransactions.FirstAsync(t => t.Id == txn.Id);
            Assert.Equal(SettlementOutcome.HeldForReview,
                await processor.SettleSucceededAsync(tracked, txn.StripeChargeId, 17400));
        }
        await ReconcileAsync();
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
        Assert.Equal(TransactionStatus.Pending, await StatusAsync(txn.Id));
    }

    [Theory]
    [InlineData(250.00, 25000L, true)]
    [InlineData(250.00, 24999L, false)]
    [InlineData(0.01, 1L, true)]
    [InlineData(19.995, 2000L, true)]   // rounds like intent creation (away from zero)
    [InlineData(100.10, 10010L, true)]
    public void SettlementAmounts_ExactMinorUnitEquality(decimal expected, long provider, bool matches) =>
        Assert.Equal(matches, SettlementAmounts.Matches(expected, provider));

    // ── FR-B5 surface: the review endpoints ───────────────────────────────────

    private async Task<SettlementReviewItem> SeedReviewItemAsync()
    {
        var txn = await SeedPendingAchAsync(250m);
        await ProcessWebhookAsync(SucceededEvent(txn, 24000));
        return await WithDbAsync(db => db.SettlementReviewQueue.FirstAsync(i => i.TransactionId == txn.Id));
    }

    private HttpRequestMessage OperatorRequest(HttpMethod method, string url, object? body = null, string? secret = OperatorSecretValue)
    {
        var request = new HttpRequestMessage(method, url);
        if (secret is not null) request.Headers.Add(OperatorSecret.HeaderName, secret);
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    public async Task ReviewEndpoints_WithoutTheOperatorSecret_Return401(string? secret)
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();

        var list = await client.SendAsync(OperatorRequest(HttpMethod.Get, "/api/v1/payments/settlement-review", secret: secret));
        var resolve = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "x" }, secret));
        // An invalid body must not leak validation detail ahead of the secret check.
        var emptyNote = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "" }, secret));
        var dismiss = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/dismiss", new { resolutionNote = "x" }, secret));

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, resolve.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, emptyNote.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, dismiss.StatusCode);
        Assert.Equal(SettlementReviewStatus.Open,
            await WithDbAsync(db => db.SettlementReviewQueue.Where(i => i.Id == item.Id).Select(i => i.Status).FirstAsync()));
    }

    [Fact]
    public async Task ReviewEndpoints_ResidentBearerTokenAlone_IsRejected()
    {
        var item = await SeedReviewItemAsync();
        var resident = await ResidentClientAsync("resident@nekohoa.dev");

        var res = await resident.PostAsJsonAsync($"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "mine" });

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task ListOpen_IsPaginated_AndNoStore()
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();

        var res = await client.SendAsync(OperatorRequest(HttpMethod.Get, "/api/v1/payments/settlement-review?limit=500&offset=0"));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(ListSettlementReviewEndpoint.MaxLimit, body.GetProperty("limit").GetInt32());
        Assert.Equal(0, body.GetProperty("offset").GetInt32());
        Assert.True(body.GetProperty("total").GetInt32() >= 1);
        var ids = body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(item.Id, ids);
        Assert.All(body.GetProperty("items").EnumerateArray(), i => Assert.Equal("open", i.GetProperty("status").GetString()));

        var page = JsonDocument.Parse(await (await client.SendAsync(OperatorRequest(HttpMethod.Get,
            "/api/v1/payments/settlement-review?limit=1&offset=0"))).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("resolve", SettlementReviewStatus.Resolved)]
    [InlineData("dismiss", SettlementReviewStatus.Dismissed)]
    public async Task Close_SetsStatusOnce_ThenConflicts(string action, SettlementReviewStatus expected)
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();
        var operatorId = Guid.NewGuid();
        var url = $"/api/v1/payments/settlement-review/{item.Id}/{action}";

        var res = await client.SendAsync(OperatorRequest(HttpMethod.Post, url,
            new { resolvedByUserId = operatorId, resolutionNote = "Checked with Stripe dashboard" }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(expected.ToString().ToLowerInvariant(), body.GetProperty("status").GetString());
        var stored = await WithDbAsync(db => db.SettlementReviewQueue.AsNoTracking().FirstAsync(i => i.Id == item.Id));
        Assert.Equal(expected, stored.Status);
        Assert.NotNull(stored.ResolvedAt);
        Assert.Null(stored.ResolvedByUserId);   // a body-supplied id is ignored: the secret names no person
        Assert.Equal("Checked with Stripe dashboard", stored.ResolutionNote);

        var again = await client.SendAsync(OperatorRequest(HttpMethod.Post, url, new { resolutionNote = "again" }));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("ALREADY_CLOSED",
            JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Dismiss_BenignMismatch_SettlesTheHeldPaymentOnce()
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();

        var res = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/dismiss", new { resolutionNote = "Stripe fee display only" }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(item.TransactionId));
        Assert.Equal(1, await PaymentCreditsAsync(item.TransactionId));
        Assert.True(await HasReceiptAsync(item.TransactionId));
        Assert.Equal(250m, await WithDbAsync(db => db.LedgerEntries
            .Where(e => e.TransactionId == item.TransactionId).Select(e => e.PaymentAmount).FirstAsync()));
    }

    [Fact]
    public async Task Resolve_ClosesTheHeldPaymentAsFailed_WithNoCredit()
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();

        var res = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "Refunded at Stripe" }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(TransactionStatus.Failed, await StatusAsync(item.TransactionId));
        Assert.Equal(0, await LedgerRowsAsync(item.TransactionId));
        Assert.Equal("settlement_review_resolved", await WithDbAsync(db => db.PaymentTransactions
            .Where(t => t.Id == item.TransactionId).Select(t => t.FailureCode).FirstAsync()));
    }

    [Fact]
    public async Task RefundOrDisputeOfAHeldPayment_DoesNotChargeTheOwner()
    {
        // The held payment was never credited, so its refund or chargeback takes nothing back.
        var item = await SeedReviewItemAsync();
        var txn = await WithDbAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == item.TransactionId));

        await ProcessWebhookAsync(EventUtility.ParseEvent(JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "charge.refunded",
            api_version = StripeConfiguration.ApiVersion, request = (string?)null,
            data = new { @object = new { id = txn.StripeChargeId, @object = "charge", amount_refunded = 24000L } },
        })));
        await ProcessWebhookAsync(EventUtility.ParseEvent(JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "charge.dispute.created",
            api_version = StripeConfiguration.ApiVersion, request = (string?)null,
            data = new { @object = new { id = $"dp_{Guid.NewGuid():N}", @object = "dispute", charge = txn.StripeChargeId, status = "needs_response" } },
        })));

        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
        Assert.Equal(TransactionStatus.Disputed, await StatusAsync(txn.Id));   // recorded, but no chargeback
        Assert.Equal(240m, await WithDbAsync(db => db.PaymentTransactions
            .Where(t => t.Id == txn.Id).Select(t => t.CumulativeRefundedAmount).FirstAsync()));
    }

    private Event DisputeEvent(string type, string chargeId, string status) => EventUtility.ParseEvent(JsonSerializer.Serialize(new
    {
        id = $"evt_{Guid.NewGuid():N}", @object = "event", type,
        api_version = StripeConfiguration.ApiVersion, request = (string?)null,
        data = new { @object = new { id = $"dp_{Guid.NewGuid():N}", @object = "dispute", charge = chargeId, status } },
    }));

    [Fact]
    public async Task DisputeWonOnAHeldPayment_KeepsItHeld_ThenDismissCreditsItOnce()
    {
        var item = await SeedReviewItemAsync();
        var txn = await WithDbAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == item.TransactionId));

        await ProcessWebhookAsync(DisputeEvent("charge.dispute.created", txn.StripeChargeId!, "needs_response"));
        Assert.Equal(TransactionStatus.Disputed, await StatusAsync(txn.Id));
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));

        // While the dispute is open, a dismiss can't credit the owner.
        var client = CreateClient();
        var early = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/dismiss", new { resolutionNote = "benign" }));
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));

        await ProcessWebhookAsync(DisputeEvent("charge.dispute.closed", txn.StripeChargeId!, "won"));
        Assert.Equal(TransactionStatus.Pending, await StatusAsync(txn.Id));   // held again, nothing restored
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));

        var res = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/dismiss", new { resolutionNote = "benign" }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(TransactionStatus.Succeeded, await StatusAsync(txn.Id));
        Assert.Equal(1, await PaymentCreditsAsync(txn.Id));
        Assert.Equal(1, await LedgerRowsAsync(txn.Id));   // no second credit from the won dispute
    }

    [Fact]
    public async Task OpenReviewItem_BlocksALaterMatchingSettlement_UntilDismissed()
    {
        var item = await SeedReviewItemAsync();
        var txn = await WithDbAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == item.TransactionId));

        await ProcessWebhookAsync(SucceededEvent(txn, 25000));   // now matching, but the item is open

        Assert.Equal(TransactionStatus.Pending, await StatusAsync(txn.Id));
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
    }

    [Fact]
    public async Task DisputeWonAfterResolve_KeepsThePaymentClosed()
    {
        var item = await SeedReviewItemAsync();
        var txn = await WithDbAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == item.TransactionId));
        await ProcessWebhookAsync(DisputeEvent("charge.dispute.created", txn.StripeChargeId!, "needs_response"));
        var res = await CreateClient().SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "handled at Stripe" }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        await ProcessWebhookAsync(DisputeEvent("charge.dispute.closed", txn.StripeChargeId!, "won"));

        Assert.Equal(TransactionStatus.Failed, await StatusAsync(txn.Id));
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
    }

    [Fact]
    public async Task Settlement_StoresTheEventsChargeId_WhenItDiffersFromConfirm()
    {
        var txn = await SeedPendingAchAsync();
        var newCharge = $"ch_test_{Guid.NewGuid():N}";
        await ProcessWebhookAsync(EventUtility.ParseEvent(JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "payment_intent.succeeded",
            api_version = StripeConfiguration.ApiVersion, request = (string?)null,
            data = new { @object = new { id = txn.StripePaymentIntentId, @object = "payment_intent", latest_charge = newCharge, amount_received = 25000L } },
        })));

        Assert.Equal(newCharge, await WithDbAsync(db =>
            db.PaymentTransactions.Where(t => t.Id == txn.Id).Select(t => t.StripeChargeId).FirstAsync()));
    }

    [Fact]
    public async Task DisputeLostOnAHeldPayment_ClosesItWithNoLedgerEntryOrFee()
    {
        var item = await SeedReviewItemAsync();
        var txn = await WithDbAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == item.TransactionId));

        await ProcessWebhookAsync(DisputeEvent("charge.dispute.created", txn.StripeChargeId!, "needs_response"));
        await ProcessWebhookAsync(DisputeEvent("charge.dispute.closed", txn.StripeChargeId!, "lost"));

        Assert.Equal(TransactionStatus.DisputeLost, await StatusAsync(txn.Id));
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));
    }

    [Fact]
    public async Task Dismiss_WhenThePaymentIsNoLongerPending_Is409_AndRecordsNothing_ButResolveCloses()
    {
        var item = await SeedReviewItemAsync();
        var txn = await WithDbAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == item.TransactionId));
        await ProcessWebhookAsync(EventUtility.ParseEvent(JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "charge.refunded",
            api_version = StripeConfiguration.ApiVersion, request = (string?)null,
            data = new { @object = new { id = txn.StripeChargeId, @object = "charge", amount_refunded = 10000L } },
        })));
        var client = CreateClient();

        var dismiss = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/dismiss", new { resolutionNote = "credit it" }));
        Assert.Equal(HttpStatusCode.Conflict, dismiss.StatusCode);
        Assert.Equal("PAYMENT_NOT_PENDING",
            JsonDocument.Parse(await dismiss.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        Assert.Equal(SettlementReviewStatus.Open, await WithDbAsync(db =>
            db.SettlementReviewQueue.Where(i => i.Id == item.Id).Select(i => i.Status).FirstAsync()));
        Assert.Equal(0, await LedgerRowsAsync(txn.Id));

        var resolve = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "refunded" }));
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        Assert.Equal(TransactionStatus.PartiallyRefunded, await StatusAsync(txn.Id));
    }

    [Fact]
    public async Task Close_ConcurrentResolveAndDismiss_ExactlyOneWins()
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => client.SendAsync(OperatorRequest(
            HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/{(i % 2 == 0 ? "resolve" : "dismiss")}",
            new { resolutionNote = $"attempt {i}" }))));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var winner = results.Single(r => r.StatusCode == HttpStatusCode.OK);
        var body = JsonDocument.Parse(await winner.Content.ReadAsStringAsync()).RootElement;
        var stored = await WithDbAsync(db => db.SettlementReviewQueue.AsNoTracking().FirstAsync(i => i.Id == item.Id));
        Assert.Equal(body.GetProperty("resolutionNote").GetString(), stored.ResolutionNote);
        Assert.Equal(body.GetProperty("status").GetString(), stored.Status.ToString().ToLowerInvariant());
    }

    [Fact]
    public async Task Close_UnknownItem_Returns404_AndMissingNote_Returns422()
    {
        var item = await SeedReviewItemAsync();
        var client = CreateClient();

        var missing = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{Guid.NewGuid()}/resolve", new { resolutionNote = "x" }));
        var noNote = await client.SendAsync(OperatorRequest(HttpMethod.Post,
            $"/api/v1/payments/settlement-review/{item.Id}/resolve", new { resolutionNote = "" }));

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(422, (int)noNote.StatusCode);
    }
}
