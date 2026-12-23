using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;

namespace HOAManagementCompany.Features.Documents;

/// <summary>
/// The document tools as an AI sees them: names, descriptions and text results. The MCP server (034) and the
/// portal chat (035) both call this, so they can't drift apart. Refusals are DomainExceptions worded for the AI.
/// </summary>
public sealed class KnowledgeToolbox(DocumentKnowledgeService knowledge)
{
    public const string Catalog = "catalog";
    public const string CatalogDescription = "Lists the association documents you can read: citation number, community, title, category, effective date, page count and a short summary. Start here when you don't know what exists.";
    public const string Search = "search";
    public const string SearchDescription = "Searches the text of every page you can read and returns the best pages as [D12 p.3] with a snippet. Matches words and their other forms, so use the words a governing document would use.";
    public const string ReadDocument = "read_document";
    public const string ReadDocumentDescription = "Reads pages of one document, at most 15 per call. Read the page before relying on a search snippet.";

    public const string WhoIsResponsible = "who_is_responsible";
    public const string WhoIsResponsibleDescription = "Looks up who maintains, pays for and insures something, in a list that the association's board has checked. Returns the best rows with their sources. Use it first for questions like \"who repairs the roof\".";

    public const string ItemArgument = "The thing asked about, for example \"roof\" or \"street lights\".";
    public const string CommunityArgument = "Only this community: its name or part of it. Leave out for all of them.";
    public const string CategoryArgument = "Only this category: Governing, Rules, Minutes, Budgets, Financials, Insurance, Contracts or Forms. Leave out for all of them.";
    public const string QueryArgument = "The words to look for, for example \"fence height\".";
    public const string LimitArgument = "How many pages to return, 1 to 25.";
    public const string DocumentIdArgument = "The document's citation number, such as D12.";
    public const string PagesArgument = "Pages, such as \"3-5,9\". Leave out to start at page 1.";

    public async Task<string> CatalogAsync(string userId, KnowledgeClient client, string? community, string? category, CancellationToken ct) =>
        KnowledgeText.Catalog(await knowledge.CatalogAsync(userId, client, community, ParseCategory(category), ct: ct));

    public async Task<string> SearchAsync(string userId, KnowledgeClient client, string? query, string? community, string? category, int limit, CancellationToken ct) =>
        KnowledgeText.Search(await knowledge.SearchAsync(userId, client, query, community, ParseCategory(category), limit, ct: ct));

    public async Task<string> ReadAsync(string userId, KnowledgeClient client, string documentId, string? pages, CancellationToken ct) =>
        KnowledgeText.Document(await knowledge.ReadAsync(userId, client, documentId, pages, ct));

    public async Task<string> WhoIsResponsibleAsync(string userId, KnowledgeClient client, string? item, string? community, CancellationToken ct) =>
        KnowledgeText.Responsibility(await knowledge.WhoIsResponsibleAsync(userId, client, item, community, ct), !string.IsNullOrWhiteSpace(community));

    private static DocumentCategory? ParseCategory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return Enum.TryParse<DocumentCategory>(value.Trim(), true, out var category) && Enum.IsDefined(category)
            ? category
            : throw new DomainException("INVALID_CATEGORY",
                $"Unknown category. Use one of: {string.Join(", ", Enum.GetNames<DocumentCategory>())}.", StatusCodes.Status422UnprocessableEntity);
    }
}
