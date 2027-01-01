using FastEndpoints;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Board.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.AiConnections;

public sealed class AiConnectionListRequest
{
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed record AiConnectionListResponse(
    bool Enabled, string? ServerUrl, IReadOnlyList<AiConnectionDto> Items, int Total, int Limit, int Offset);

/// <summary>GET /ai-connections — the address to connect to, and the caller's own connected apps (034 US3).</summary>
public class AiConnectionListEndpoint(AiConnectionService connections, IOptions<AiConnectionOptions> options)
    : Endpoint<AiConnectionListRequest, AiConnectionListResponse>
{
    public override void Configure()
    {
        Get("/ai-connections");
        Description(x => x.WithName("AiConnectionList").WithTags("AiConnections").RequireRateLimiting("document-reads"));
    }

    public override async Task HandleAsync(AiConnectionListRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var limit = Math.Clamp(req.Limit ?? 50, 1, 100);
        var offset = Math.Max(0, req.Offset ?? 0);
        var (items, total) = await connections.ListAsync(LibraryService.UserId(User), limit, offset, ct);
        var enabled = options.Value.Enabled;
        await SendOkAsync(new AiConnectionListResponse(enabled, enabled ? options.Value.Resource : null, items, total, limit, offset), ct);
    }
}

public sealed class AiConnectionRequest
{
    public Guid Id { get; set; }
}

/// <summary>DELETE /ai-connections/{id} — ends one of the caller's connections at once.</summary>
public class AiConnectionDeleteEndpoint(AiConnectionService connections) : Endpoint<AiConnectionRequest>
{
    public override void Configure()
    {
        Delete("/ai-connections/{id}");
        Description(x => x.WithName("AiConnectionDelete").WithTags("AiConnections").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(AiConnectionRequest req, CancellationToken ct)
    {
        if (!await connections.DisconnectAsync(LibraryService.UserId(User), req.Id, ct))
            throw new DomainException("CONNECTION_NOT_FOUND", "That connection doesn't exist or has already ended.", StatusCodes.Status404NotFound);
        await SendNoContentAsync(ct);
    }
}

/// <summary>POST /ai-connections/requests/check — what the consent page shows before the person decides (034 US1-S3, S6).</summary>
public class AccessRequestCheckEndpoint(AiConnectionService connections) : Endpoint<AccessRequest, AccessPreview>
{
    public override void Configure()
    {
        Post("/ai-connections/requests/check");
        Description(x => x.WithName("AiAccessCheck").WithTags("AiConnections").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(AccessRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(await connections.PreviewAsync(LibraryService.UserId(User), req, ct), ct);
    }
}

public sealed class AccessAnswerRequest : AccessRequest
{
    public bool Allow { get; set; }
}

public sealed record AccessAnswerResponse(string RedirectUrl);

/// <summary>POST /ai-connections/requests/answer — allow or don't; returns the address to send the person back to.</summary>
public class AccessRequestAnswerEndpoint(AiConnectionService connections) : Endpoint<AccessAnswerRequest, AccessAnswerResponse>
{
    public override void Configure()
    {
        Post("/ai-connections/requests/answer");
        Description(x => x.WithName("AiAccessAnswer").WithTags("AiConnections").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(AccessAnswerRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(new AccessAnswerResponse(await connections.AnswerAsync(User, LibraryService.UserId(User), req, req.Allow, ct)), ct);
    }
}
