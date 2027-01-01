using FastEndpoints;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Posts;

// 040 US1, US2 (specs/040-community-publishing/contracts/posts.md). Every route needs ManagePosts in the
// community. A post of another community, or a removed one, gets the same 403 as a community the caller can't reach.

/// <summary>GET /communities/{communityId}/posts — one page of announcements and events, with counts for the filters.</summary>
public class PostsListEndpoint(PostService posts, ICommunityScopeResolver scope, TimeProvider clock, ILogger<PostsListEndpoint> logger)
    : Endpoint<PostsQuery, PostsResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/posts");
        Description(x => x.WithName("CommunityPosts").WithTags("Community posts"));
    }

    public override async Task HandleAsync(PostsQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Read, ct), ct))
            return;
        var page = await posts.ListAsync(req, ct);
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/posts", clock.GetUtcNow());
        await SendOkAsync(page, ct);
    }
}

/// <summary>GET /communities/{communityId}/posts/options — what the forms need before there is a post.</summary>
public class PostOptionsEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<PostRoute, PostOptionsDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/posts/options");
        Description(x => x.WithName("CommunityPostOptions").WithTags("Community posts"));
    }

    public override async Task HandleAsync(PostRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await posts.OptionsAsync(req.CommunityId, ct), ct);
    }
}

public class AnnouncementDetailEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<PostRoute, AnnouncementDetailDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/posts/announcements/{postId}");
        Description(x => x.WithName("CommunityAnnouncement").WithTags("Community posts"));
    }

    public override async Task HandleAsync(PostRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await posts.GetAnnouncementAsync(req.CommunityId, req.PostId, ct), ct);
    }
}

public class AnnouncementAddEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<AnnouncementInput, AnnouncementDetailDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/posts/announcements");
        Description(x => x.WithName("AddAnnouncement").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(AnnouncementInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendAsync(await posts.SaveAnnouncementAsync(User, req, isNew: true, ct), StatusCodes.Status201Created, ct);
    }
}

public class AnnouncementEditEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<AnnouncementInput, AnnouncementDetailDto>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/posts/announcements/{postId}");
        Description(x => x.WithName("EditAnnouncement").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(AnnouncementInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await posts.SaveAnnouncementAsync(User, req, isNew: false, ct), ct);
    }
}

public class AnnouncementRemoveEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<PostRoute, PostRemovedDto>
{
    public override void Configure()
    {
        Delete("/communities/{communityId}/posts/announcements/{postId}");
        Description(x => x.WithName("RemoveAnnouncement").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(PostRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await posts.RemoveAnnouncementAsync(User, req.CommunityId, req.PostId, ct), ct);
    }
}

public class EventDetailEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<PostRoute, EventDetailDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/posts/events/{postId}");
        Description(x => x.WithName("CommunityEvent").WithTags("Community posts"));
    }

    public override async Task HandleAsync(PostRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await posts.GetEventAsync(req.CommunityId, req.PostId, ct), ct);
    }
}

public class EventAddEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<EventInput, EventDetailDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/posts/events");
        Description(x => x.WithName("AddEvent").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(EventInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendAsync(await posts.SaveEventAsync(User, req, isNew: true, ct), StatusCodes.Status201Created, ct);
    }
}

public class EventEditEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<EventInput, EventDetailDto>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/posts/events/{postId}");
        Description(x => x.WithName("EditEvent").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(EventInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await posts.SaveEventAsync(User, req, isNew: false, ct), ct);
    }
}

public class EventRemoveEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<PostRoute, PostRemovedDto>
{
    public override void Configure()
    {
        Delete("/communities/{communityId}/posts/events/{postId}");
        Description(x => x.WithName("RemoveEvent").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(PostRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await posts.RemoveEventAsync(User, req.CommunityId, req.PostId, ct), ct);
    }
}

/// <summary>POST /communities/{communityId}/posts/{postId}/emails — sends waiting emails of a post for a few seconds, and says how many are left.</summary>
public class PostMailEndpoint(PostService posts, ICommunityScopeResolver scope) : Endpoint<PostRoute, PostMailProgressDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/posts/{postId}/emails");
        Description(x => x.WithName("SendPostEmails").WithTags("Community posts").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(PostRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await posts.SendMailAsync(req.CommunityId, req.PostId, ct), ct);
    }
}

public sealed class GoingQuery
{
    public Guid CommunityId { get; set; }
    public Guid PostId { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

/// <summary>GET /communities/{communityId}/posts/events/{postId}/going — who is coming, by name and home.</summary>
public class EventGoingEndpoint(PostService posts, ICommunityScopeResolver scope, TimeProvider clock, ILogger<EventGoingEndpoint> logger)
    : Endpoint<GoingQuery, GoingResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/posts/events/{postId}/going");
        Description(x => x.WithName("EventGoing").WithTags("Community posts"));
    }

    public override async Task HandleAsync(GoingQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManagePosts, ScopeOperation.Read, ct), ct))
            return;
        var page = await posts.GoingAsync(req.CommunityId, req.PostId, req.Limit, req.Offset, ct);
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/posts/going", clock.GetUtcNow());
        await SendOkAsync(page, ct);
    }
}
