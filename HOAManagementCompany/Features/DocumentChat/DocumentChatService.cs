using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.DocumentChat;

/// <summary>One earlier question and its answer, as the browser kept them.</summary>
public sealed record ChatTurn(string Question, string Answer);

/// <summary>What the page is told while a question is answered. The names are the event names on the wire.</summary>
public abstract record ChatEvent(string Name);
/// <summary>The AI is looking something up. Text sent before this was a remark, not the answer.</summary>
public sealed record ChatLookup(string Tool, string? Detail) : ChatEvent("lookup");
public sealed record ChatText(string Text) : ChatEvent("text");
public sealed record ChatDone(int LeftToday, bool CutShort, bool HistoryShortened) : ChatEvent("done");
public sealed record ChatProblem(string Code, string Message) : ChatEvent("problem");

// <!-- REPOWISE:START domain=document-chat -->
// Answers one question with Claude (035 US1). The loop offers the same tools and rules as /mcp, run in
// process as the asking person, so the AI can never read more than they can. Tools and instructions come
// first and are the same for everyone, so they are cached; the person's document list and the conversation
// come after. Nothing said is stored or logged: the usage row has counts only, and failures log their type.
// Within one question the messages only ever grow, because the AI's reasoning is tied to what came before.
// <!-- REPOWISE:END -->
public sealed class DocumentChatService(
    ApplicationDbContext db, KnowledgeToolbox toolbox, DocumentKnowledgeService knowledge, AnthropicClientFactory clients,
    IOptions<DocumentChatOptions> options, TimeProvider clock, ILogger<DocumentChatService> logger)
{
    private const string PortalInstructions = """

        You are answering in the association's web portal, in a small panel.
        - Answer the question first, in one to three short paragraphs or a short list. Add detail only when it changes the answer.
        - Use plain words. Quote exact wording only when it matters.
        - Don't describe how you searched.
        - The first message lists the documents this person can read. Use catalog for their summaries.
        """;

    private const string NoMoreLookups = "No lookups are left for this question. Answer now from what you have, and say what you couldn't check.";

    public async IAsyncEnumerable<ChatEvent> AnswerAsync(DocumentChatUsage usage, int leftToday, string communityName,
        string question, IReadOnlyList<ChatTurn> history, [EnumeratorCancellation] CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeLimitSeconds));

        var recorded = false;
        usage.Outcome = DocumentChatOutcome.Stopped; // Unless something below says otherwise, the person left.
        var events = RunAsync(usage, leftToday, communityName, question, history, limit.Token).GetAsyncEnumerator(limit.Token);
        try
        {
            while (true)
            {
                ChatEvent next;
                try
                {
                    if (!await events.MoveNextAsync())
                        break;
                    next = events.Current;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    next = Problem(usage, ex);
                }
                if (next is ChatDone or ChatProblem)
                {
                    // First, because the page asks what is left as soon as it hears that this is over.
                    await RecordAsync(usage);
                    recorded = true;
                }
                yield return next;
                if (recorded)
                    break;
            }
        }
        finally
        {
            await events.DisposeAsync();
            if (!recorded)
            {
                if (ct.IsCancellationRequested && usage.Outcome == DocumentChatOutcome.Interrupted)
                    usage.Outcome = DocumentChatOutcome.Stopped;
                await RecordAsync(usage);
            }
        }
    }

    private async IAsyncEnumerable<ChatEvent> RunAsync(DocumentChatUsage usage, int leftToday, string communityName,
        string question, IReadOnlyList<ChatTurn> history, [EnumeratorCancellation] CancellationToken ct)
    {
        var userId = usage.UserId!;
        var client = clients.Create();
        var recent = Recent(history);
        var messages = await OpeningAsync(userId, communityName, question, recent, ct);

        while (true)
        {
            var aggregator = new BetaMessageContentAggregator();
            var counted = new Tokens(0, 0, 0, 0);
            await foreach (var streamed in client.Beta.Messages.CreateStreaming(Request(messages, usage.Lookups), ct).CollectAsync(aggregator).WithCancellation(ct))
            {
                // Once anything arrives the AI is working and billing, so the question counts whatever happens.
                usage.Outcome = DocumentChatOutcome.Interrupted;
                if (streamed.TryPickStart(out var start))
                {
                    usage.Model = start.Message.Model.Raw();
                    counted = Count(usage, counted, new Tokens(start.Message.Usage.InputTokens, start.Message.Usage.OutputTokens,
                        start.Message.Usage.CacheReadInputTokens ?? 0, start.Message.Usage.CacheCreationInputTokens ?? 0));
                }
                else if (streamed.TryPickContentBlockStart(out var block) && block.ContentBlock.TryPickBetaFallback(out var handover))
                    usage.Model = handover.To.Model.Raw();
                else if (streamed.TryPickDelta(out var end))
                    counted = Count(usage, counted, PerAttempt(end.Usage.Iterations) ?? new Tokens(end.Usage.InputTokens ?? counted.Input, end.Usage.OutputTokens,
                        end.Usage.CacheReadInputTokens ?? counted.CacheRead, end.Usage.CacheCreationInputTokens ?? counted.CacheWrite));
                if (streamed.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text) && text.Text.Length > 0)
                    yield return new ChatText(text.Text);
            }
            var message = aggregator.Message();

            var reason = message.StopReason?.Raw();
            if (reason == "refusal")
            {
                usage.Outcome = DocumentChatOutcome.Declined;
                yield return new ChatProblem("CHAT_DECLINED", "The AI declined to answer that. Try asking it another way.");
                yield break;
            }
            if (reason != "tool_use")
            {
                usage.Outcome = DocumentChatOutcome.Answered;
                yield return new ChatDone(leftToday, reason != "end_turn", recent.Count < history.Count);
                yield break;
            }

            // A model that declined partway leaves its unfinished work before the last handover. Only its text counts:
            // the API refuses its reasoning and its lookups if they come back.
            var handedOver = message.Content.ToList().FindLastIndex(b => b.TryPickFallback(out _));
            var kept = message.Content.Where((b, i) => i >= handedOver || b.TryPickText(out _) || b.TryPickFallback(out _)).ToList();
            var results = new List<BetaContentBlockParam>();
            foreach (var call in kept.Select(b => b.Value).OfType<BetaToolUseBlock>())
            {
                if (usage.Lookups >= options.Value.MaxLookups)
                {
                    results.Add(new BetaToolResultBlockParam { ToolUseID = call.ID, Content = NoMoreLookups, IsError = true });
                    continue;
                }
                usage.Lookups++;
                yield return new ChatLookup(call.Name, Detail(call));
                var (content, isError) = await RunToolAsync(userId, call, ct);
                results.Add(new BetaToolResultBlockParam { ToolUseID = call.ID, Content = content, IsError = isError });
            }
            if (results.Count == 0)
                throw new InvalidOperationException("The AI asked for a tool without naming one.");
            messages.Add(new BetaAssistantMessageParam { Content = kept.Select(b => new BetaContentBlockParam(b.Json)).ToList() });
            messages.Add(new BetaUserMessageParam { Content = results });
        }
    }

    private MessageCreateParams Request(List<BetaMessageParam> messages, int lookups) => new()
    {
        Model = options.Value.Model,
        MaxTokens = options.Value.MaxAnswerTokens,
        Betas = ["server-side-fallback-2026-07-01"],
        Fallbacks = new Default(),
        Tools = Tools,
        // With no lookups left the AI has to answer.
        ToolChoice = lookups < options.Value.MaxLookups ? new BetaToolChoiceAuto() : new BetaToolChoiceNone(),
        System = new List<BetaTextBlockParam>
        {
            new() { Text = KnowledgeText.Instructions + PortalInstructions, CacheControl = new BetaCacheControlEphemeral() },
        },
        // The conversation so far is cached too: each lookup sends it again.
        CacheControl = new BetaCacheControlEphemeral(),
        OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
        Messages = [.. messages],
    };

    private async Task<List<BetaMessageParam>> OpeningAsync(string userId, string communityName, string question,
        IReadOnlyList<ChatTurn> history, CancellationToken ct)
    {
        // The list is material from the association, so it goes with the person's message and not in the instructions.
        var catalog = KnowledgeText.Catalog(await knowledge.CatalogAsync(userId, KnowledgeClient.Chat, ct: ct), summaries: false);
        var context = string.Create(CultureInfo.InvariantCulture,
            $"Today is {clock.GetUtcNow():yyyy-MM-dd}. I'm asking in the portal of {communityName}.\n\n<documents>\n{catalog}</documents>");
        var questions = history.Select(t => t.Question).Append(question).ToList();
        var messages = new List<BetaMessageParam>
        {
            new BetaUserMessageParam
            {
                Content = new List<BetaContentBlockParam> { new BetaTextBlockParam { Text = context }, new BetaTextBlockParam { Text = questions[0] } },
            },
        };
        for (var i = 0; i < history.Count; i++)
        {
            messages.Add(new BetaAssistantMessageParam { Content = history[i].Answer });
            messages.Add(new BetaUserMessageParam { Content = questions[i + 1] });
        }
        return messages;
    }

    /// <summary>The latest turns that fit. A turn is kept whole or left out.</summary>
    private List<ChatTurn> Recent(IReadOnlyList<ChatTurn> history)
    {
        var kept = new List<ChatTurn>();
        var room = options.Value.MaxHistoryCharacters;
        foreach (var turn in history.Reverse())
        {
            room -= turn.Question.Length + turn.Answer.Length;
            if (room < 0)
                break;
            kept.Insert(0, turn);
        }
        return kept;
    }

    private async Task<(string Content, bool IsError)> RunToolAsync(string userId, BetaToolUseBlock call, CancellationToken ct)
    {
        const KnowledgeClient chat = KnowledgeClient.Chat;
        try
        {
            return (call.Name switch
            {
                KnowledgeToolbox.Catalog => await toolbox.CatalogAsync(userId, chat, Text(call, "community"), Text(call, "category"), ct),
                KnowledgeToolbox.Search => await toolbox.SearchAsync(userId, chat, Required(call, "query"), Text(call, "community"), Text(call, "category"),
                    call.Input.TryGetValue("limit", out var limit) && limit.ValueKind == JsonValueKind.Number && limit.TryGetInt32(out var n)
                        ? n : DocumentKnowledgeService.DefaultSearchLimit, ct),
                KnowledgeToolbox.WhoIsResponsible => await toolbox.WhoIsResponsibleAsync(userId, chat, Required(call, "item"), Text(call, "community"), ct),
                KnowledgeToolbox.ReadDocument => await toolbox.ReadAsync(userId, chat, Required(call, "documentId"), Text(call, "pages"), ct),
                _ => throw Invalid($"There is no tool named {call.Name}."),
            }, false);
        }
        catch (DomainException ex)
        {
            return (ex.Message, true);
        }
    }

    private static string? Text(BetaToolUseBlock call, string name) =>
        call.Input.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Required(BetaToolUseBlock call, string name) =>
        Text(call, name) is { Length: > 0 } value ? value : throw Invalid($"\"{name}\" is required.");

    private static DomainException Invalid(string message) => new("INVALID_TOOL_CALL", message, StatusCodes.Status422UnprocessableEntity);

    /// <summary>What the page shows about a lookup: the words searched for or the document being read.</summary>
    private static string? Detail(BetaToolUseBlock call) => call.Name switch
    {
        KnowledgeToolbox.Search => Text(call, "query"),
        KnowledgeToolbox.WhoIsResponsible => Text(call, "item"),
        KnowledgeToolbox.ReadDocument => Text(call, "documentId"),
        _ => null,
    };

    private readonly record struct Tokens(long Input, long Output, long CacheRead, long CacheWrite);

    /// <summary>
    /// Counts as the numbers arrive, so an answer that is cut off is recorded too. The API reports running
    /// totals for the call, so only what is new since the last report is added.
    /// </summary>
    private static Tokens Count(DocumentChatUsage usage, Tokens before, Tokens now)
    {
        usage.InputTokens += now.Input - before.Input;
        usage.OutputTokens += now.Output - before.Output;
        usage.CacheReadTokens += now.CacheRead - before.CacheRead;
        usage.CacheWriteTokens += now.CacheWrite - before.CacheWrite;
        return now;
    }

    /// <summary>What every attempt used, one that declined partway included: the top-level counts are the last attempt's only.</summary>
    private static Tokens? PerAttempt(IReadOnlyList<Iteration>? attempts)
    {
        var used = (attempts ?? []).Select(a => a.Value switch
        {
            BetaMessageIterationUsage m => new Tokens(m.InputTokens, m.OutputTokens, m.CacheReadInputTokens, m.CacheCreationInputTokens),
            BetaFallbackMessageIterationUsage f => new Tokens(f.InputTokens, f.OutputTokens, f.CacheReadInputTokens, f.CacheCreationInputTokens),
            _ => new Tokens(0, 0, 0, 0),
        }).ToList();
        return used.Count == 0 ? null : new Tokens(used.Sum(t => t.Input), used.Sum(t => t.Output), used.Sum(t => t.CacheRead), used.Sum(t => t.CacheWrite));
    }

    private ChatProblem Problem(DocumentChatUsage usage, Exception ex)
    {
        if (usage.Outcome != DocumentChatOutcome.Interrupted)
            usage.Outcome = DocumentChatOutcome.Failed;
        // The type only: a message could repeat what was asked.
        logger.LogWarning("DocumentChatFailed {CommunityId} {UsageId} {Outcome} {Error}", usage.CommunityId, usage.Id, usage.Outcome, ex.GetType().Name);
        return ex is OperationCanceledException
            ? new ChatProblem("CHAT_TIMEOUT", "That took too long. Try a narrower question.")
            : new ChatProblem("CHAT_FAILED", "The answer didn't come through. Try again.");
    }

    private async Task RecordAsync(DocumentChatUsage usage)
    {
        try
        {
            // Not the request's token: the person may already have left. A failed tool query can't block this either.
            await db.DocumentChatUsages.Where(u => u.Id == usage.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Outcome, usage.Outcome).SetProperty(u => u.Model, usage.Model).SetProperty(u => u.Lookups, usage.Lookups)
                .SetProperty(u => u.InputTokens, usage.InputTokens).SetProperty(u => u.OutputTokens, usage.OutputTokens)
                .SetProperty(u => u.CacheReadTokens, usage.CacheReadTokens).SetProperty(u => u.CacheWriteTokens, usage.CacheWriteTokens), CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The row stays Started, which counts, so the limits still hold.
            logger.LogError("DocumentChatUsageNotRecorded {UsageId} {Error}", usage.Id, ex.GetType().Name);
        }
        logger.LogInformation("DocumentChatQuestion {CommunityId} {UserId} {Outcome} {Lookups} {InputTokens} {CacheReadTokens} {CacheWriteTokens} {OutputTokens}",
            usage.CommunityId, usage.UserId, usage.Outcome, usage.Lookups, usage.InputTokens, usage.CacheReadTokens, usage.CacheWriteTokens, usage.OutputTokens);
    }

    private static readonly List<BetaToolUnion> Tools =
    [
        Tool(KnowledgeToolbox.Catalog, KnowledgeToolbox.CatalogDescription, [],
            ("community", "string", KnowledgeToolbox.CommunityArgument), ("category", "string", KnowledgeToolbox.CategoryArgument)),
        Tool(KnowledgeToolbox.Search, KnowledgeToolbox.SearchDescription, ["query"],
            ("query", "string", KnowledgeToolbox.QueryArgument), ("community", "string", KnowledgeToolbox.CommunityArgument),
            ("category", "string", KnowledgeToolbox.CategoryArgument), ("limit", "integer", KnowledgeToolbox.LimitArgument)),
        Tool(KnowledgeToolbox.WhoIsResponsible, KnowledgeToolbox.WhoIsResponsibleDescription, ["item"],
            ("item", "string", KnowledgeToolbox.ItemArgument), ("community", "string", KnowledgeToolbox.CommunityArgument)),
        Tool(KnowledgeToolbox.ReadDocument, KnowledgeToolbox.ReadDocumentDescription, ["documentId"],
            ("documentId", "string", KnowledgeToolbox.DocumentIdArgument), ("pages", "string", KnowledgeToolbox.PagesArgument)),
    ];

    private static BetaTool Tool(string name, string description, List<string> required, params (string Name, string Type, string Description)[] arguments) => new()
    {
        Name = name,
        Description = description,
        InputSchema = new()
        {
            Properties = arguments.ToDictionary(a => a.Name, a => JsonSerializer.SerializeToElement(new { type = a.Type, description = a.Description })),
            Required = required,
        },
    };
}
