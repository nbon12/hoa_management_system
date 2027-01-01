using FastEndpoints;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Balances;

// 039 US3 and US4 (specs/039-assessments-and-charges/contracts/dues.md). Reading needs ViewAssociationData,
// and adding an entry ManageCharges. A home of another community gets the same 403 as a community the caller
// can't reach.

public sealed class BalancesQuery
{
    public Guid CommunityId { get; set; }
    public string? Search { get; set; }
    public string? Filter { get; set; }
    public string? Sort { get; set; }
    public string? Dir { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed class HomeLedgerQuery
{
    public Guid CommunityId { get; set; }
    public Guid HomeId { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

/// <summary>GET /communities/{communityId}/balances — what each home owes (default 25 a page, at most 100).</summary>
public class BalancesEndpoint(BalancesService balances, ICommunityScopeResolver scope, TimeProvider clock, ILogger<BalancesEndpoint> logger)
    : Endpoint<BalancesQuery, BalancesResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/balances");
        Description(x => x.WithName("CommunityBalances").WithTags("Balances"));
    }

    public override async Task HandleAsync(BalancesQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewAssociationData, ScopeOperation.Read, ct), ct))
            return;
        var page = await balances.ListAsync(req, ct);
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/balances", clock.GetUtcNow());
        await SendOkAsync(page, ct);
    }
}

/// <summary>GET /communities/{communityId}/balances/{homeId} — one home's ledger, newest first (default 25 a page, at most 100).</summary>
public class HomeLedgerEndpoint(BalancesService balances, ICommunityScopeResolver scope, TimeProvider clock, ILogger<HomeLedgerEndpoint> logger)
    : Endpoint<HomeLedgerQuery, HomeLedgerResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/balances/{homeId}");
        Description(x => x.WithName("HomeLedger").WithTags("Balances"));
    }

    public override async Task HandleAsync(HomeLedgerQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewAssociationData, ScopeOperation.Read, ct), ct))
            return;
        if (await balances.LedgerAsync(User, req.CommunityId, req.HomeId, req.Limit, req.Offset, ct) is not { } home)
        {
            await BoardHttp.ForbiddenAsync(HttpContext, ct);
            return;
        }
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/balances/home", clock.GetUtcNow());
        await SendOkAsync(home, ct);
    }
}

/// <summary>What the four ways to add an entry share: who may, the rate limit, and the answer.</summary>
public abstract class EntryEndpoint<TInput>(ICommunityScopeResolver scope) : Endpoint<TInput, EntryResult> where TInput : notnull
{
    protected abstract string Path { get; }
    protected abstract string OperationName { get; }
    protected abstract Task<EntryResult> AddAsync(Guid communityId, Guid homeId, TInput input, CancellationToken ct);

    public override void Configure()
    {
        Post("/communities/{communityId:guid}/balances/{homeId:guid}/" + Path);
        Description(x => x.WithName(OperationName).WithTags("Balances").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(TInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageCharges, ScopeOperation.Write, ct), ct))
            return;
        await SendAsync(await AddAsync(communityId, Route<Guid>("homeId"), req, ct), StatusCodes.Status201Created, ct);
    }
}

/// <summary>POST …/balances/{homeId}/charges</summary>
public class ChargeEndpoint(EntryService entries, ICommunityScopeResolver scope) : EntryEndpoint<AmountEntry>(scope)
{
    protected override string Path => "charges";
    protected override string OperationName => "AddCharge";
    protected override Task<EntryResult> AddAsync(Guid communityId, Guid homeId, AmountEntry input, CancellationToken ct) => entries.ChargeAsync(User, communityId, homeId, input, ct);
}

/// <summary>POST …/balances/{homeId}/credits</summary>
public class CreditEndpoint(EntryService entries, ICommunityScopeResolver scope) : EntryEndpoint<AmountEntry>(scope)
{
    protected override string Path => "credits";
    protected override string OperationName => "AddCredit";
    protected override Task<EntryResult> AddAsync(Guid communityId, Guid homeId, AmountEntry input, CancellationToken ct) => entries.CreditAsync(User, communityId, homeId, input, ct);
}

/// <summary>POST …/balances/{homeId}/checks</summary>
public class CheckEndpoint(EntryService entries, ICommunityScopeResolver scope) : EntryEndpoint<CheckEntry>(scope)
{
    protected override string Path => "checks";
    protected override string OperationName => "RecordCheck";
    protected override Task<EntryResult> AddAsync(Guid communityId, Guid homeId, CheckEntry input, CancellationToken ct) => entries.CheckAsync(User, communityId, homeId, input, ct);
}

/// <summary>POST …/balances/{homeId}/entries/{entryId}/undo</summary>
public class UndoEntryEndpoint(EntryService entries, ICommunityScopeResolver scope) : EntryEndpoint<UndoEntry>(scope)
{
    protected override string Path => "entries/{entryId:guid}/undo";
    protected override string OperationName => "UndoEntry";
    protected override Task<EntryResult> AddAsync(Guid communityId, Guid homeId, UndoEntry input, CancellationToken ct) => entries.UndoAsync(User, communityId, homeId, Route<Guid>("entryId"), input, ct);
}
