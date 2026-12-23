using System.ComponentModel;
using System.Security.Claims;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Documents;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace HOAManagementCompany.Features.AiConnections;

/// <summary>
/// The MCP tools (034 US2). Each one is a thin call to <see cref="DocumentKnowledgeService"/> as the token's
/// person: the service decides what they may read, and arguments can only narrow it.
/// </summary>
[McpServerToolType]
public sealed class KnowledgeTools(DocumentKnowledgeService knowledge)
{
    [McpServerTool(Name = "catalog", Title = "List documents", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists the association documents you can read: citation number, community, title, category, effective date, page count and a short summary. Start here when you don't know what exists.")]
    public Task<string> CatalogAsync(ClaimsPrincipal user,
        [Description("Only this community: its name or part of it. Leave out for all of them.")] string? community = null,
        [Description(Categories)] string? category = null, CancellationToken ct = default) =>
        RunAsync(async () => KnowledgeText.Catalog(await knowledge.CatalogAsync(UserId(user), KnowledgeClient.Mcp, community, Category(category), ct: ct)));

    [McpServerTool(Name = "search", Title = "Search inside documents", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Searches the text of every page you can read and returns the best pages as [D12 p.3] with a snippet. Matches words and their other forms, so use the words a governing document would use.")]
    public Task<string> SearchAsync(ClaimsPrincipal user,
        [Description("The words to look for, for example \"fence height\".")] string query,
        [Description("Only this community: its name or part of it. Leave out for all of them.")] string? community = null,
        [Description(Categories)] string? category = null,
        [Description("How many pages to return, 1 to 25.")] int limit = DocumentKnowledgeService.DefaultSearchLimit, CancellationToken ct = default) =>
        RunAsync(async () => KnowledgeText.Search(await knowledge.SearchAsync(UserId(user), KnowledgeClient.Mcp, query, community, Category(category), limit, ct: ct)));

    [McpServerTool(Name = "read_document", Title = "Read a document", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Reads pages of one document, at most 15 per call. Read the page before relying on a search snippet.")]
    public Task<string> ReadDocumentAsync(ClaimsPrincipal user,
        [Description("The document's citation number, such as D12.")] string documentId,
        [Description("Pages, such as \"3-5,9\". Leave out to start at page 1.")] string? pages = null, CancellationToken ct = default) =>
        RunAsync(async () => KnowledgeText.Document(await knowledge.ReadAsync(UserId(user), KnowledgeClient.Mcp, documentId, pages, ct)));

    private const string Categories =
        "Only this category: Governing, Rules, Minutes, Budgets, Financials, Insurance, Contracts or Forms. Leave out for all of them.";

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    private static DocumentCategory? Category(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return Enum.TryParse<DocumentCategory>(value.Trim(), true, out var category) && Enum.IsDefined(category)
            ? category
            : throw new McpException($"Unknown category. Use one of: {string.Join(", ", Enum.GetNames<DocumentCategory>())}.");
    }

    /// <summary>Expected refusals are worded for people, so the AI gets the message. Anything else stays generic.</summary>
    private static async Task<string> RunAsync(Func<Task<string>> call)
    {
        try
        {
            return await call();
        }
        catch (DomainException ex)
        {
            throw new McpException(ex.Message);
        }
    }
}
