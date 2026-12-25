using System.Text.Json;
using FastEndpoints;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.DocumentChat;

public sealed class ChatCommunityRequest
{
    public Guid CommunityId { get; set; }
}

/// <summary>GET /communities/{communityId}/document-chat — whether this person can ask here, and what is left.</summary>
public class ChatStateEndpoint(ChatAccess access) : Endpoint<ChatCommunityRequest, ChatState>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/document-chat");
        Description(x => x.WithName("DocumentChatState").WithTags("DocumentChat").RequireRateLimiting("document-reads"));
    }

    public override async Task HandleAsync(ChatCommunityRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(await access.StateAsync(User, req.CommunityId, ct), ct);
    }
}

public sealed class OwnerChatRequest
{
    public Guid CommunityId { get; set; }
    public bool Enabled { get; set; }
}

/// <summary>PUT /communities/{communityId}/document-chat/owners — whether owners may ask too (US3).</summary>
public class OwnerChatEndpoint(ChatAccess access, ICommunityScopeResolver scope, ApplicationDbContext db, ILogger<OwnerChatEndpoint> logger)
    : Endpoint<OwnerChatRequest, ChatState>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/document-chat/owners");
        Description(x => x.WithName("DocumentChatOwners").WithTags("DocumentChat").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(OwnerChatRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await db.Communities.Where(c => c.Id == req.CommunityId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.OwnerChatEnabled, req.Enabled), ct);
        logger.LogInformation("OwnerChatChanged {CommunityId} {UserId} {Enabled}", req.CommunityId,
            User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, req.Enabled);
        await SendOkAsync(await access.StateAsync(User, req.CommunityId, ct), ct);
    }
}

public sealed class AskRequest
{
    public Guid CommunityId { get; set; }
    public string? Question { get; set; }
    public List<ChatTurn>? History { get; set; }
}

/// <summary>
/// POST /communities/{communityId}/document-chat — asks a question. A refusal is an ordinary JSON error. Otherwise
/// the answer is a text/event-stream of <see cref="ChatEvent"/>s that ends with "done" or "problem".
/// </summary>
public class AskEndpoint(ChatAccess access, DocumentChatService chat, ApplicationDbContext db, IOptions<DocumentChatOptions> options)
    : Endpoint<AskRequest>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public override void Configure()
    {
        Post("/communities/{communityId}/document-chat");
        Description(x => x.WithName("DocumentChatAsk").WithTags("DocumentChat").RequireRateLimiting("document-reads"));
    }

    public override async Task HandleAsync(AskRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var question = req.Question?.Trim() ?? string.Empty;
        if (question.Length == 0)
            throw new DomainException("QUESTION_REQUIRED", "Type a question first.", StatusCodes.Status422UnprocessableEntity);
        if (question.Length > options.Value.MaxQuestionCharacters)
            throw new DomainException("QUESTION_TOO_LONG", $"Keep the question under {options.Value.MaxQuestionCharacters:N0} characters.", StatusCodes.Status422UnprocessableEntity);
        // The API refuses empty messages, so a turn that never got an answer is left out.
        var history = (req.History ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Question) && !string.IsNullOrWhiteSpace(t.Answer)).ToList();

        var (usage, left) = await access.TakeAsync(User, req.CommunityId, ct);
        var community = await db.Communities.Where(c => c.Id == req.CommunityId)
            .Select(c => c.CommunityName == "" ? c.LegalName : c.CommunityName).SingleAsync(ct);

        HttpContext.MarkResponseStart();
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        HttpContext.Response.ContentType = "text/event-stream";
        HttpContext.Response.Headers["X-Accel-Buffering"] = "no";
        await using var events = chat.AnswerAsync(usage, left, community, question, history, ct).GetAsyncEnumerator(ct);
        try
        {
            while (await NextAsync(events, ct))
            {
                var item = events.Current;
                await SendAsync($"event: {item.Name}\ndata: {JsonSerializer.Serialize(item, item.GetType(), Json)}\n\n", ct);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // The person stopped it or left. The service has recorded that, and nobody is listening.
        }
    }

    /// <summary>
    /// Waits for the next event. Cloudflare drops a response that is silent for about 100 seconds, and the AI
    /// can think for longer than that, so an SSE comment goes out meanwhile. The browser skips it.
    /// </summary>
    private async Task<bool> NextAsync(IAsyncEnumerator<ChatEvent> events, CancellationToken ct)
    {
        var next = events.MoveNextAsync().AsTask();
        while (true)
        {
            try
            {
                return await next.WaitAsync(TimeSpan.FromSeconds(options.Value.KeepAliveSeconds));
            }
            // An event that arrives just as the time runs out is returned on the next turn.
            catch (TimeoutException) when (!next.IsFaulted)
            {
                try
                {
                    await SendAsync(": waiting\n\n", ct);
                }
                catch (Exception)
                {
                    // The person has gone. The answer notices too, and must finish before it can be disposed.
                    return await next;
                }
            }
        }
    }

    private async Task SendAsync(string text, CancellationToken ct)
    {
        await HttpContext.Response.WriteAsync(text, ct);
        await HttpContext.Response.Body.FlushAsync(ct);
    }
}
