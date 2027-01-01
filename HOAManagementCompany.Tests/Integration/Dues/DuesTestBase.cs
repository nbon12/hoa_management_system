using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Homes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HOAManagementCompany.Tests.Integration.Dues;

/// <summary>
/// 039: a community whose homes are charged. The clock stands in 2024, because the job charges every community
/// in the shared test database: homes of other tests start paying dues on the day they were really added, so a
/// run in 2024 never touches them.
/// </summary>
public abstract class DuesTestBase : HomesTestBase
{
    protected DuesTestBase(TestDatabaseFixture fixture) : base(fixture) => Clock.UtcNow = new DateTimeOffset(2024, 1, 1, 11, 11, 0, TimeSpan.Zero);

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        [.. base.ExtraConfiguration(), new("Jobs:SchedulerSharedSecret", "test-scheduler-secret")];

    /// <summary>A day in 2024 at the time of the day's first run.</summary>
    protected void SetDay(int month, int day) => Clock.UtcNow = new DateTimeOffset(2024, month, day, 11, 11, 0, TimeSpan.Zero);

    protected static DateOnly Day(int month, int day) => new(2024, month, day);

    /// <summary>A community that has been Active since long before 2024.</summary>
    protected async Task<Setup> DuesSetupAsync()
    {
        var s = await SetupAsync();
        await SetActivatedAsync(s.CommunityId, new DateTimeOffset(2023, 1, 1, 12, 0, 0, TimeSpan.Zero));
        return s;
    }

    protected Task SetActivatedAsync(Guid communityId, DateTimeOffset at) => WithDbAsync(db =>
        db.Communities.Where(c => c.Id == communityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.ActivatedAt, at)));

    /// <summary>A home that is charged from January 2024 on.</summary>
    protected async Task<Guid> DuesHomeAsync(Guid communityId, decimal dues = 185m, int dueDay = 1, DateOnly? from = null, string? address = null)
    {
        var id = await CreatePropertyAsync(communityId, address);
        await WithDbAsync(db => db.Properties.Where(p => p.Id == id).ExecuteUpdateAsync(u => u
            .SetProperty(p => p.MonthlyAssessment, dues).SetProperty(p => p.AssessmentDueDay, dueDay)
            .SetProperty(p => p.DuesFrom, from ?? Day(1, 1))));
        return id;
    }

    protected Task<HttpResponseMessage> PostDuesAsync(string? secret = "test-scheduler-secret")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/jobs/post-dues");
        if (secret is not null) request.Headers.Add("X-Scheduler-Secret", secret);
        return CreateClient().SendAsync(request);
    }

    protected async Task<JsonElement> RunAsync()
    {
        var res = await PostDuesAsync();
        res.EnsureSuccessStatusCode();
        return await JsonAsync(res);
    }

    /// <summary>A home's ledger in order.</summary>
    protected Task<List<LedgerEntry>> LedgerAsync(Guid home) =>
        WithDbAsync(db => db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == home).OrderBy(e => e.Sequence).ToListAsync());

    protected async Task<string[]> DescriptionsAsync(Guid home) => (await LedgerAsync(home)).Select(e => e.Description).ToArray();

    protected async Task<T> WithServiceAsync<TService, T>(Func<TService, Task<T>> f) where TService : notnull
    {
        using var scope = NewScope();
        return await f(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>Pays with the in-memory Stripe, which settles at once.</summary>
    protected static async Task PayAsync(HttpClient resident, decimal amount)
    {
        var intent = await resident.PostAsJsonAsync("/api/v1/payments/intent", new { amount, method = "card" });
        intent.EnsureSuccessStatusCode();
        (await resident.PostAsJsonAsync("/api/v1/payments/one-time/confirm",
            new { paymentIntentId = (await JsonAsync(intent)).GetProperty("paymentIntentId").GetString() })).EnsureSuccessStatusCode();
    }

    protected static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        var res = await client.GetAsync($"/api/v1/{path}");
        res.EnsureSuccessStatusCode();
        return await JsonAsync(res);
    }

    protected Task AddAsync(Guid home, LedgerEntryType type, decimal charge = 0m, decimal payment = 0m, Guid? undoes = null, Guid? transaction = null) =>
        WithServiceAsync<LedgerService, LedgerEntry>(ledger => ledger.AppendAsync(new LedgerEntry
        {
            PropertyId = home, EntryDate = DateOnly.FromDateTime(Clock.UtcNow.UtcDateTime), Description = type.ToString(), EntryType = type,
            ChargeAmount = charge, PaymentAmount = payment, UndoesEntryId = undoes, TransactionId = transaction,
        }));

    protected async Task<string[]> FeesAsync(Guid home) =>
        (await LedgerAsync(home)).Where(e => e.EntryType == LedgerEntryType.LateFee).Select(e => e.Description).ToArray();
}
