using System.ComponentModel;
using System.Security.Claims;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Documents;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace HOAManagementCompany.Features.AiConnections;

/// <summary>
/// The MCP tools (034 US2). Each one is a thin call to <see cref="KnowledgeToolbox"/> as the token's
/// person: the service decides what they may read, and arguments can only narrow it.
/// </summary>
[McpServerToolType]
public sealed class KnowledgeTools(KnowledgeToolbox toolbox)
{
    [McpServerTool(Name = KnowledgeToolbox.Catalog, Title = "List documents", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(KnowledgeToolbox.CatalogDescription)]
    public Task<string> CatalogAsync(ClaimsPrincipal user,
        [Description(KnowledgeToolbox.CommunityArgument)] string? community = null,
        [Description(KnowledgeToolbox.CategoryArgument)] string? category = null, CancellationToken ct = default) =>
        RunAsync(() => toolbox.CatalogAsync(UserId(user), KnowledgeClient.Mcp, community, category, ct));

    [McpServerTool(Name = KnowledgeToolbox.Search, Title = "Search inside documents", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(KnowledgeToolbox.SearchDescription)]
    public Task<string> SearchAsync(ClaimsPrincipal user,
        [Description(KnowledgeToolbox.QueryArgument)] string query,
        [Description(KnowledgeToolbox.CommunityArgument)] string? community = null,
        [Description(KnowledgeToolbox.CategoryArgument)] string? category = null,
        [Description(KnowledgeToolbox.LimitArgument)] int limit = DocumentKnowledgeService.DefaultSearchLimit, CancellationToken ct = default) =>
        RunAsync(() => toolbox.SearchAsync(UserId(user), KnowledgeClient.Mcp, query, community, category, limit, ct));

    [McpServerTool(Name = KnowledgeToolbox.ReadDocument, Title = "Read a document", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(KnowledgeToolbox.ReadDocumentDescription)]
    public Task<string> ReadDocumentAsync(ClaimsPrincipal user,
        [Description(KnowledgeToolbox.DocumentIdArgument)] string documentId,
        [Description(KnowledgeToolbox.PagesArgument)] string? pages = null, CancellationToken ct = default) =>
        RunAsync(() => toolbox.ReadAsync(UserId(user), KnowledgeClient.Mcp, documentId, pages, ct));

    [McpServerTool(Name = KnowledgeToolbox.WhoIsResponsible, Title = "Who's responsible", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(KnowledgeToolbox.WhoIsResponsibleDescription)]
    public Task<string> WhoIsResponsibleAsync(ClaimsPrincipal user,
        [Description(KnowledgeToolbox.ItemArgument)] string item,
        [Description(KnowledgeToolbox.CommunityArgument)] string? community = null, CancellationToken ct = default) =>
        RunAsync(() => toolbox.WhoIsResponsibleAsync(UserId(user), KnowledgeClient.Mcp, item, community, ct));

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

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
