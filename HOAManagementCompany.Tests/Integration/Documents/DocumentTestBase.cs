using System.Net.Http.Headers;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Seed;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Company;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>Stands in for the Claude API: returns numbered text and counts what it was asked for.</summary>
public sealed class FakeConverter : IDocumentConverter
{
    public bool IsAvailable { get; set; } = true;
    public List<int> PageCalls { get; } = [];
    public int DraftCalls { get; private set; }
    public Exception? Failure { get; set; }
    public Exception? DraftFailure { get; set; }
    /// <summary>Fails the part that holds this page.</summary>
    public int? FailingPage { get; set; }
    /// <summary>Runs while the converter is "thinking" about the details.</summary>
    public Func<CancellationToken, Task>? DuringDraft { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public DocumentDraft? Draft { get; set; } = new("Drafted title", "Drafted summary.", DocumentCategory.Rules,
        DocumentAuthority.Resolution, new DateOnly(2021, 5, 4), DocumentVisibility.Owner);

    public async Task<IReadOnlyList<string>> ConvertPagesAsync(byte[] pdf, int pageCount, CancellationToken ct)
    {
        Entered.TrySetResult();
        if (Gate is not null)
            await Gate.Task.WaitAsync(ct);
        lock (PageCalls)
            PageCalls.Add(pageCount);
        if (Failure is not null)
            throw Failure;
        // Echo the text layer, so a test can tell which PDF page became which stored page.
        using var file = PdfFile.Open(pdf);
        return Enumerable.Range(1, pageCount).Select(n => $"converted {file.Text(n)}").ToList();
    }

    public async Task<DocumentDraft?> DraftAsync(IReadOnlyList<KnowledgePage> pages, CancellationToken ct)
    {
        DraftCalls++;
        if (DuringDraft is not null)
            await DuringDraft(ct);
        return DraftFailure is null ? Draft : throw DraftFailure;
    }

    /// <summary>What drafting the responsibility list proposes (036), and what it was given.</summary>
    public IReadOnlyList<DraftedResponsibility> Responsibilities { get; set; } = [];
    /// <summary>Runs while the AI is reading for the list.</summary>
    public Func<Task>? DuringResponsibilities { get; set; }

    private async Task<IReadOnlyList<DraftedResponsibility>> RespondAsync()
    {
        if (DuringResponsibilities is not null)
            await DuringResponsibilities();
        return Responsibilities;
    }

    public List<(IReadOnlyList<KnowledgePage> Pages, IReadOnlyList<string> Associations, IReadOnlyList<string> AlreadyListed)> ResponsibilityCalls { get; } = [];

    public Task<IReadOnlyList<DraftedResponsibility>> DraftResponsibilitiesAsync(string title, IReadOnlyList<KnowledgePage> pages,
        IReadOnlyList<string> associations, IReadOnlyList<string> alreadyListed, CancellationToken ct)
    {
        ResponsibilityCalls.Add((pages, associations, alreadyListed));
        if (DraftFailure is not null || pages.Any(p => p.PageNumber == FailingPage))
            throw DraftFailure ?? new InvalidOperationException("cut off");
        return RespondAsync();
    }
}

/// <summary>Shared harness for 033. Every helper creates its own rows, as in <see cref="CompanyTestBase"/>.</summary>
public abstract class DocumentTestBase(TestDatabaseFixture fixture) : CompanyTestBase(fixture)
{
    protected FakeConverter Converter { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.RemoveAll<IDocumentConverter>();
        services.AddSingleton<IDocumentConverter>(Converter);
    }

    protected Task<HoaDocument> AddDocumentAsync(Guid communityId, DocumentVisibility visibility, params string[] pages) =>
        AddDocumentAsync(communityId, visibility, null, DocumentCategory.Governing, pages);

    protected Task<HoaDocument> AddDocumentAsync(Guid communityId, DocumentVisibility visibility, string? title,
        DocumentCategory category, params string[] pages) => WithDbAsync(async db =>
    {
        var id = Guid.NewGuid();
        var document = new HoaDocument
        {
            Id = id, CommunityId = communityId, Name = title ?? $"{visibility} document", Category = category, Visibility = visibility,
            EffectiveDate = new DateOnly(2024, 1, 1), FileSizeLabel = "1 KB", StorageKey = $"tests/{id}.pdf", PageCount = pages.Length,
            ConversionStatus = DocumentConversionStatus.Converted, CreatedAt = Clock.UtcNow, Summary = $"Summary of {id:N}.",
        };
        db.HoaDocuments.Add(document);
        for (var i = 0; i < pages.Length; i++)
            db.DocumentPages.Add(new DocumentPage
            {
                Id = Guid.NewGuid(), DocumentId = id, CommunityId = communityId, PageNumber = i + 1, Markdown = pages[i],
            });
        await db.SaveChangesAsync();
        return document;
    });

    /// <summary>A row of the responsibility list (036) that the association takes care of, citing page 1 of a document.</summary>
    protected Task<ResponsibilityItem> AddRowAsync(Guid communityId, string item, HoaDocument? source,
        DocumentVisibility visibility = DocumentVisibility.Owner, ResponsibilityStatus status = ResponsibilityStatus.Accepted,
        Action<ResponsibilityItem>? change = null) => WithDbAsync(async db =>
    {
        var row = new ResponsibilityItem
        {
            Id = Guid.NewGuid(), CommunityId = communityId, Item = item, Maintains = ResponsibleParty.Community, MaintainsCommunityId = communityId,
            Pays = ResponsibleParty.Community, PaysCommunityId = communityId, Insures = ResponsibleParty.Unknown,
            Visibility = visibility, Status = status, CreatedAt = Clock.UtcNow,
            Confidence = status == ResponsibilityStatus.Accepted ? ResponsibilityConfidence.Confirmed : ResponsibilityConfidence.Documented,
        };
        if (source is not null)
            row.Sources.Add(new ResponsibilitySource { Id = Guid.NewGuid(), DocumentId = source.Id, PageNumber = 1, Section = "3.1" });
        change?.Invoke(row);
        db.ResponsibilityItems.Add(row);
        await db.SaveChangesAsync();
        return row;
    });

    protected Task<HoaDocument> ReloadAsync(Guid id) => WithDbAsync(async db => (await db.HoaDocuments.FindAsync(id))!);

    protected async Task<T> KnowledgeAsync<T>(Func<DocumentKnowledgeService, Task<T>> call)
    {
        using var scope = NewScope();
        return await call(scope.ServiceProvider.GetRequiredService<DocumentKnowledgeService>());
    }

    protected async Task<ConversionStepOutcome> StepAsync(Guid documentId)
    {
        using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<DocumentConversionService>().RunStepAsync(documentId);
    }

    protected static byte[] Pdf(params string[] pages) => SyntheticDocument.RenderPdf(pages);

    protected static byte[] NumberedPdf(int pages) => Pdf(Enumerable.Range(1, pages).Select(n => $"source page {n}").ToArray());

    protected static string Library(Guid communityId, string rest = "") => $"/api/v1/communities/{communityId}/library{rest}";

    protected static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid communityId, byte[] file,
        string fileName = "resolution_2021.pdf", string category = "Governing", string? visibility = null, string? title = null)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(content, "file", fileName);
        form.Add(new StringContent(category), "category");
        if (visibility is not null) form.Add(new StringContent(visibility), "visibility");
        if (title is not null) form.Add(new StringContent(title), "title");
        return await client.PostAsync(Library(communityId), form);
    }

    protected static async Task<Guid> UploadedIdAsync(HttpResponseMessage res)
    {
        Assert.Equal(System.Net.HttpStatusCode.Created, res.StatusCode);
        return (await JsonAsync(res)).GetProperty("id").GetGuid();
    }

    protected static string? Code(JsonElement body) => body.TryGetProperty("code", out var c) ? c.GetString() : null;
}
