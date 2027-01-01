using System.Linq.Expressions;
using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Balances;

/// <param name="LastPayment">The newest payment that wasn't undone.</param>
/// <param name="OldestUnpaid">The date of the oldest charge that isn't paid in full.</param>
public sealed record BalanceRow(Guid HomeId, string Address, string OwnerName, bool Retired, decimal Balance, DateOnly? LastPayment, DateOnly? OldestUnpaid);

public sealed record BalanceCounts(int Owes, int Paid, int Credit, int All);

public sealed record BalancesResponse(IReadOnlyList<BalanceRow> Items, int Total, int Limit, int Offset, BalanceCounts Counts, decimal TotalOwed);

/// <param name="Source">automatic, online or person.</param>
/// <param name="EnteredBy">The person's name when they entered it; null unless the source is a person.</param>
public sealed record EntryDto(
    Guid Id, DateOnly Date, string Description, string Type, decimal Charge, decimal Payment, decimal Balance, string Source,
    string? EnteredBy, string? Reason, Guid? Undoes, Guid? UndoneBy, bool CanUndo);

public sealed record HomeLedgerResponse(
    Guid HomeId, string Address, string OwnerName, bool Retired, decimal Balance, NextDues? NextDues, bool CanWrite,
    IReadOnlyList<EntryDto> Items, int Total, int Limit, int Offset);

// <!-- REPOWISE:START domain=balances -->
// What the homes of one community owe, and each home's ledger, for its managers, board and accountants
// (039 US3). The caller has authorized the request. Every query is scoped by CommunityId.
// <!-- REPOWISE:END -->
public sealed class BalancesService(
    ApplicationDbContext db, ICommunityScopeResolver scope, LedgerService ledger, PaymentConfigService configs, DuesCalendar dues)
{
    private static readonly TransactionStatus[] MoneyGone =
        [TransactionStatus.Returned, TransactionStatus.Refunded, TransactionStatus.Disputed, TransactionStatus.DisputeLost];

    private sealed class Row
    {
        public required Domain.Entities.Property Home { get; init; }
        public Owner? Owner { get; init; }
        public decimal Balance { get; init; }
    }

    private static readonly Expression<Func<Row, bool>> Owes = r => r.Balance > 0m;
    private static readonly Expression<Func<Row, bool>> Paid = r => r.Balance == 0m;
    private static readonly Expression<Func<Row, bool>> Credit = r => r.Balance < 0m;
    private static readonly Expression<Func<Row, bool>> All = r => true;

    public async Task<BalancesResponse> ListAsync(BalancesQuery q, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim().ToLowerInvariant();
        if (search is { Length: > 100 })
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("search", "Search can be at most 100 characters."));
        var filter = q.Filter switch
        {
            null or "" or "owes" => Owes,
            "paid" => Paid,
            "credit" => Credit,
            "all" => All,
            _ => throw CompanyErrors.Validation(new CompanyErrors.FieldError("filter", "filter must be owes, paid, credit or all.")),
        };
        if (q.Sort is not (null or "" or "balance" or "home"))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("sort", "sort must be balance or home."));
        if (q.Dir is not (null or "" or "asc" or "desc"))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("dir", "dir must be asc or desc."));
        var (limit, offset) = Paging.Normalize(q.Limit, q.Offset);

        var rows = Rows(q.CommunityId);
        var (counts, totalOwed) = await SummaryAsync(q.CommunityId, ct);

        var matches = rows.Where(filter);
        if (search is not null)
            matches = matches.Where(r => r.Home.Address.ToLower().Contains(search)
                || (r.Owner!.FirstName + " " + r.Owner.LastName).ToLower().Contains(search)
                || r.Owner.OwnerName2!.ToLower().Contains(search));
        Expression<Func<Row, string>> address = r => EF.Functions.Collate(r.Home.Address, "natural_sort");
        var ordered = (q.Sort == "home", q.Dir == "asc") switch
        {
            (true, true) => matches.OrderBy(address),
            (true, false) => matches.OrderByDescending(address),
            (false, true) => matches.OrderBy(r => r.Balance).ThenBy(address),
            (false, false) => matches.OrderByDescending(r => r.Balance).ThenBy(address),
        };
        var total = await matches.CountAsync(ct);
        var page = await ordered.ThenBy(r => r.Home.Id).Skip(offset).Take(limit).ToListAsync(ct);

        var ids = page.Select(r => r.Home.Id).ToList();
        // Without the ones that were undone, refunded in full or taken back by the bank.
        var lastPayments = await KeptPayments().Where(e => ids.Contains(e.PropertyId))
            .GroupBy(e => e.PropertyId).Select(g => new { g.Key, Date = g.Max(e => e.EntryDate) }).ToDictionaryAsync(x => x.Key, x => x.Date, ct);
        var unpaid = await UnpaidAsync(q.CommunityId, page.Where(r => r.Balance > 0m).Select(r => r.Home.Id).ToList(), ct);

        return new BalancesResponse(page.Select(r => new BalanceRow(r.Home.Id, r.Home.Address, OwnerName(r.Owner), IsRetired(r.Home), r.Balance,
                lastPayments.TryGetValue(r.Home.Id, out var paid) ? paid : null, unpaid.GetValueOrDefault(r.Home.Id) is [var oldest, ..] ? oldest.Date : null)).ToList(),
            total, limit, offset, counts, totalOwed);
    }

    /// <summary>How many homes owe, are paid up and are in credit, and what is owed in total. Always the whole community.</summary>
    public async Task<(BalanceCounts Counts, decimal TotalOwed)> SummaryAsync(Guid communityId, CancellationToken ct)
    {
        var balances = await Rows(communityId).Select(r => r.Balance).ToListAsync(ct);
        return (new BalanceCounts(balances.Count(b => b > 0m), balances.Count(b => b == 0m), balances.Count(b => b < 0m), balances.Count),
            balances.Where(b => b > 0m).Sum());
    }

    /// <summary>Payments that weren't undone, refunded in full, disputed or taken back by the bank.</summary>
    public IQueryable<LedgerEntry> KeptPayments() => db.LedgerEntries.Where(e => e.EntryType == LedgerEntryType.Payment
        && (e.Transaction == null || !MoneyGone.Contains(e.Transaction.Status)) && !db.LedgerEntries.Any(u => u.UndoesEntryId == e.Id));

    /// <summary>
    /// The charges of every home that owes money that aren't paid in full, oldest first. A home that isn't in the answer
    /// has none: its balance is zero or less, so its payments cover every charge.
    /// </summary>
    public async Task<Dictionary<Guid, IReadOnlyList<OpenCharge>>> UnpaidAsync(Guid communityId, CancellationToken ct) =>
        await UnpaidAsync(communityId, await Rows(communityId).Where(Owes).Select(r => r.Home.Id).ToListAsync(ct), ct);

    /// <summary>Null when it isn't a home of this community.</summary>
    public async Task<HomeLedgerResponse?> LedgerAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, int? askedLimit, int? askedOffset, CancellationToken ct)
    {
        var home = await db.Properties.AsNoTracking().Include(p => p.Owner).FirstOrDefaultAsync(p => p.Id == homeId && p.CommunityId == communityId, ct);
        if (home is null) return null;

        var (limit, offset) = Paging.Normalize(askedLimit, askedOffset);
        var canWrite = await scope.DecideAsync(user, communityId, CommunityCapability.ManageCharges, ScopeOperation.Write, ct) == ScopeDecision.Allowed;
        var entries = db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == homeId);
        var page = await entries.OrderByDescending(e => e.Sequence).Skip(offset).Take(limit)
            .Select(e => new { Entry = e, UndoneBy = db.LedgerEntries.Where(u => u.UndoesEntryId == e.Id).Select(u => (Guid?)u.Id).FirstOrDefault() })
            .ToListAsync(ct);

        return new HomeLedgerResponse(homeId, home.Address, OwnerName(home.Owner), IsRetired(home), await ledger.GetCurrentBalanceAsync(homeId, ct),
            await dues.NextAsync(homeId, ct), canWrite, page.Select(x => Map(x.Entry, x.UndoneBy, canWrite)).ToList(), await entries.CountAsync(ct), limit, offset);
    }

    /// <summary>An entry that a person or the job made, that isn't an undo, and that wasn't undone (US4-AS9).</summary>
    public static bool MayUndo(LedgerEntry e, Guid? undoneBy) => e.TransactionId is null && e.UndoesEntryId is null && undoneBy is null;

    private static EntryDto Map(LedgerEntry e, Guid? undoneBy, bool canWrite)
    {
        var source = e.EnteredByUserId is not null ? "person" : e.TransactionId is not null ? "online" : "automatic";
        return new EntryDto(e.Id, e.EntryDate, e.Description, e.EntryType.ToString(), e.ChargeAmount, e.PaymentAmount, e.RunningBalance, source,
            e.EnteredByName, e.Reason, e.UndoesEntryId, undoneBy, canWrite && MayUndo(e, undoneBy));
    }

    private async Task<Dictionary<Guid, IReadOnlyList<OpenCharge>>> UnpaidAsync(Guid communityId, List<Guid> homes, CancellationToken ct)
    {
        if (homes.Count == 0) return [];
        var order = AllocationService.ParseOrder(await configs.GetForCommunityAsync(communityId, ct));
        var entries = await db.LedgerEntries.AsNoTracking().Where(e => homes.Contains(e.PropertyId)).OrderBy(e => e.Sequence)
            .Select(e => new { e.PropertyId, Line = new LedgerLine(e.Id, e.EntryType, e.EntryDate, e.ChargeAmount, e.PaymentAmount, e.DuesMonth, e.UndoesEntryId) })
            .ToListAsync(ct);
        return entries.GroupBy(e => e.PropertyId, e => e.Line)
            .ToDictionary(g => g.Key, g => OpenCharges.Of(g.ToList(), order).Unpaid);
    }

    /// <summary>Current homes, and retired ones that still have a balance.</summary>
    private IQueryable<Row> Rows(Guid communityId) => db.Properties.AsNoTracking().Where(p => p.CommunityId == communityId)
        .Select(p => new Row
        {
            Home = p,
            Owner = p.Owner,
            Balance = db.LedgerEntries.Where(e => e.PropertyId == p.Id).OrderByDescending(e => e.Sequence).Select(e => e.RunningBalance).FirstOrDefault(),
        })
        .Where(r => r.Home.Status != PropertyStatuses.Retired || r.Balance != 0m);

    private static bool IsRetired(Domain.Entities.Property home) => home.Status == PropertyStatuses.Retired;

    private static string OwnerName(Owner? owner) => owner is null ? string.Empty : HomeRules.OwnerName(owner.FirstName, owner.LastName);
}
