using System.Data.Common;
using System.Net;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Company;

/// <summary>
/// 030 T134 — US7-S4: two Company Administrators revoke each other at the same moment. The rule
/// runs under the company lock, so exactly one wins and one live grant is left.
/// </summary>
public class CompanyAdminConcurrencyTests(TestDatabaseFixture fixture) : CompanyTestBase(fixture)
{
    private readonly BeforeTakingTheLock _beforeLock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_beforeLock));
    }

    // US7-S4
    [Fact]
    public async Task TwoAdministratorsRevokingEachOther_ExactlyOneWins_EveryTime()
    {
        for (var round = 0; round < 20; round++)
        {
            var companyId = await CreateCompanyAsync();
            var (aId, _) = await CreateCompanyAdminAsync(companyId);
            var (bId, _) = await CreateCompanyAdminAsync(companyId);
            // Minted tokens, so 20 rounds don't trip the sign-in rate limit.
            using var a = ClientWithToken(MintToken(aId));
            using var b = ClientWithToken(MintToken(bId));

            // "At the same moment" means both callers were still administrators when they were let in, so
            // hold each request at the lock until the other gets there. Lining up only the sends isn't
            // enough: on a busy machine one can finish before the other is authorized, which is a plain
            // 403 (#386).
            _beforeLock.WaitForBoth();
            var results = await Task.WhenAll(
                a.PostAsync($"/api/v1/company/administrators/{bId}/revoke", null),
                b.PostAsync($"/api/v1/company/administrators/{aId}/revoke", null));
            Assert.True(_beforeLock.BothArrived, $"round {round}: the two requests didn't meet at the lock");

            var statuses = results.Select(r => r.StatusCode).OrderBy(s => (int)s).ToList();
            Assert.True(statuses.SequenceEqual([HttpStatusCode.OK, (HttpStatusCode)422]), $"round {round}: {string.Join(", ", statuses)}");
            var refused = results.Single(r => r.StatusCode == (HttpStatusCode)422);
            Assert.Equal("LAST_COMPANY_ADMIN", (await JsonAsync(refused)).GetProperty("code").GetString());
            Assert.Equal(1, await WithDbAsync(db => db.CompanyAdministratorGrants.CountAsync(g => g.CompanyId == companyId && g.RevokedAt == null)));
        }
    }

    // US7-S4 with a third administrator: A's revoke of B commits while B's revoke of A waits for the
    // company lock. A's grant still counts toward the rule, so B is refused for having lost their own.
    [Fact]
    public async Task ARevokerWhoseOwnGrantIsRevokedWhileWaitingForTheLock_IsForbidden_AndTheTargetKeepsTheirs()
    {
        var companyId = await CreateCompanyAsync();
        var (aId, _) = await CreateCompanyAdminAsync(companyId);
        var (bId, _) = await CreateCompanyAdminAsync(companyId);
        await CreateCompanyAdminAsync(companyId);
        using var b = ClientWithToken(MintToken(bId));
        _beforeLock.Once = () => WithDbAsync(db => db.CompanyAdministratorGrants.Where(g => g.UserId == bId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, Clock.UtcNow).SetProperty(g => g.RevokedByUserId, aId)));

        var res = await b.PostAsync($"/api/v1/company/administrators/{aId}/revoke", null);

        Assert.Null(_beforeLock.Once);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("FORBIDDEN", (await JsonAsync(res)).GetProperty("code").GetString());
        Assert.Null(await WithDbAsync(db => db.CompanyAdministratorGrants.Where(g => g.UserId == aId).Select(g => g.RevokedAt).SingleAsync()));
        Assert.Equal(2, await WithDbAsync(db => db.CompanyAdministratorGrants.CountAsync(g => g.CompanyId == companyId && g.RevokedAt == null)));
        Assert.DoesNotContain(LogSink.Events, e => e.MessageTemplate.Text.StartsWith("CompanyAdminChange"));
    }

    /// <summary>
    /// Just before an advisory lock is taken: runs <see cref="Once"/> if armed, and after
    /// <see cref="WaitForBoth"/> holds the first request until a second one arrives.
    /// </summary>
    private sealed class BeforeTakingTheLock : DbCommandInterceptor
    {
        private Func<Task>? _once;
        private int _arrivals;
        private volatile TaskCompletionSource? _both;

        public Func<Task>? Once { get => Volatile.Read(ref _once); set => Volatile.Write(ref _once, value); }

        public bool BothArrived => _both is { Task.IsCompletedSuccessfully: true };

        public void WaitForBoth()
        {
            _arrivals = 0;
            _both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_advisory_xact_lock"))
            {
                if (Interlocked.Exchange(ref _once, null) is { } run) await run();
                if (_both is { } both)
                {
                    if (Interlocked.Increment(ref _arrivals) >= 2) both.TrySetResult();
                    await both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
                }
            }
            return await base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
