using System.Net;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Seed;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>US2-S3…S9: conversion in resumable steps. The default step is four pages.</summary>
public class DocumentConversionTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
    [
        // Other tests' leases in the shared database must not use up the limit.
        new("Documents:MaxConcurrentConversions", "50"),
    ];

    private async Task<(HttpClient Client, Guid Community, Guid Document)> UploadedAsync(byte[] pdf, string fileName = "resolution_2021.pdf", string? title = null)
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (_, email) = await CreateManagerAsync(community);
        var client = await ClientForAsync(email);
        return (client, community, await UploadedIdAsync(await UploadAsync(client, community, pdf, fileName, title: title)));
    }

    private Task<List<(int Number, string Text)>> PagesAsync(Guid id) => WithDbAsync(async db =>
        (await db.DocumentPages.Where(p => p.DocumentId == id).OrderBy(p => p.PageNumber).ToListAsync())
        .Select(p => (p.PageNumber, p.Markdown)).ToList());

    [Fact]
    public async Task Steps_ConvertEveryPageOnce_ThenDraftTheDetails()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(9));
        var outcomes = new List<string?>();
        var progress = new List<int>();
        do
        {
            var body = await JsonAsync(await client.PostAsync(Library(community, $"/{id}/conversion/steps"), null));
            outcomes.Add(body.GetProperty("outcome").GetString());
            progress.Add(body.GetProperty("document").GetProperty("pagesConverted").GetInt32());
        } while (outcomes[^1] == "Progress" && outcomes.Count < 10);

        Assert.Equal(["Progress", "Progress", "Progress", "Done"], outcomes);
        Assert.Equal([4, 8, 9, 9], progress);
        Assert.Equal([4, 4, 1], Converter.PageCalls);
        Assert.Equal(Enumerable.Range(1, 9).Select(n => (n, $"converted source page {n}")), await PagesAsync(id));
        var document = await ReloadAsync(id);
        Assert.Equal((DocumentConversionStatus.Converted, DocumentReviewStatus.Draft, 9), (document.ConversionStatus, document.ReviewStatus, document.PageCount));
        Assert.Equal(("Drafted title", "Drafted summary.", DocumentAuthority.Resolution, new DateOnly(2021, 5, 4)),
            (document.Name, document.Summary, document.Authority, document.EffectiveDate));
        // US2-S8: suggested, never applied.
        Assert.Equal((DocumentVisibility.Board, DocumentVisibility.Owner), (document.Visibility, document.SuggestedVisibility));
        Assert.Equal((DocumentCategory.Governing, DocumentCategory.Rules), (document.Category, document.SuggestedCategory));
    }

    [Fact]
    public async Task ATitleSomeoneTyped_IsNotReplacedByTheDraft()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(1), title: "My own title");
        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        Assert.Equal("My own title", (await ReloadAsync(id)).Name);
    }

    [Fact]
    public async Task InterruptedConversion_ResumesAtTheFirstMissingPage()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(6));
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
        // The next step dies without letting go of its lease.
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionLeaseUntil, Clock.UtcNow.AddMinutes(4))));
        Assert.Equal(ConversionStepOutcome.Busy, await StepAsync(id));

        Clock.UtcNow = Clock.UtcNow.AddMinutes(5);
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
        Assert.Equal(ConversionStepOutcome.Done, await StepAsync(id));

        Assert.Equal([4, 2], Converter.PageCalls);
        Assert.Equal(6, (await PagesAsync(id)).Count);
    }

    [Fact]
    public async Task TwoStepsAtOnce_OnlyOneDoesTheWork()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(2));
        Converter.Gate = new TaskCompletionSource();
        var first = StepAsync(id);
        await Converter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));

        var second = await StepAsync(id);
        Converter.Gate.SetResult();

        Assert.Equal(ConversionStepOutcome.Busy, second);
        Assert.Equal(ConversionStepOutcome.Progress, await first);
        Assert.Equal([2], Converter.PageCalls);
    }

    [Fact]
    public async Task RepeatedFailure_EndsFailed_WithAPlainReason_AndCanStartAgain()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(1));
        Converter.Failure = new HttpRequestException("secret detail");
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
        Assert.Equal(ConversionStepOutcome.Failed, await StepAsync(id));
        var failed = await ReloadAsync(id);
        Assert.Equal((DocumentConversionStatus.Failed, "The conversion failed several times. Try again later."), (failed.ConversionStatus, failed.ConversionError));
        Assert.DoesNotContain(LogSink.Events, e => e.RenderMessage().Contains("secret detail"));

        Converter.Failure = null;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Library(community, $"/{id}/conversion"), JsonBody("{}"))).StatusCode);
        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        Assert.Equal(DocumentConversionStatus.Converted, (await ReloadAsync(id)).ConversionStatus);
    }

    [Fact]
    public async Task DeclinedDocument_FailsAtOnce_WithTheReason()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(1));
        Converter.Failure = new ConversionFailedException("The AI service declined to convert this document.");

        Assert.Equal(ConversionStepOutcome.Failed, await StepAsync(id));
        Assert.Equal("The AI service declined to convert this document.", (await ReloadAsync(id)).ConversionError);
    }

    [Fact]
    public async Task MissingDetails_DoNotFailAConvertedDocument()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(1));
        Converter.DraftFailure = new HttpRequestException();
        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        var document = await ReloadAsync(id);
        Assert.Equal(DocumentConversionStatus.Converted, document.ConversionStatus);
        Assert.Null(document.Summary);
        Assert.Equal([1], Converter.PageCalls);
    }

    // US2-S7.
    [Fact]
    public async Task WithoutAi_TheTextLayerIsUsed()
    {
        Converter.IsAvailable = false;
        var (_, _, id) = await UploadedAsync(NumberedPdf(5));

        Assert.Equal(ConversionStepOutcome.Done, await StepAsync(id));

        Assert.Equal(Enumerable.Range(1, 5).Select(n => (n, $"source page {n}")), await PagesAsync(id));
        Assert.Empty(Converter.PageCalls);
        Assert.Equal(DocumentReviewStatus.Draft, (await ReloadAsync(id)).ReviewStatus);
    }

    [Fact]
    public async Task WithoutAi_AScanFails_AndSaysWhy()
    {
        Converter.IsAvailable = false;
        var (_, _, id) = await UploadedAsync(SyntheticDocument.ScanPdf());

        Assert.Equal(ConversionStepOutcome.Failed, await StepAsync(id));

        var document = await ReloadAsync(id);
        Assert.Equal(DocumentConversionStatus.Failed, document.ConversionStatus);
        Assert.Contains("Converting scans needs AI conversion", document.ConversionError);
        Assert.Empty(await PagesAsync(id));
    }

    // US2-S9.
    [Fact]
    public async Task HourlyJob_ContinuesWaitingDocuments_AndNeedsTheSecret()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(5));
        const string url = "/api/v1/documents/jobs/convert";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.PostAsync(url, null)).StatusCode);
        Assert.Equal(DocumentConversionStatus.Pending, (await ReloadAsync(id)).ConversionStatus);

        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-shared-secret-placeholder");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);

        Assert.Equal(DocumentConversionStatus.Converted, (await ReloadAsync(id)).ConversionStatus);
    }

    private static StringContent JsonBody(string json) => new(json, System.Text.Encoding.UTF8, "application/json");
}

/// <summary>FR-006: the per-deployment limit. Its own database, so other tests' leases don't count.</summary>
public class DocumentConversionLimitTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    private static string? _database;

    protected override string DatabaseConnectionString() =>
        _database ??= Task.Run(() => Fixture.CreateFreshDatabaseAsync()).GetAwaiter().GetResult();

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() => [new("Documents:MaxConcurrentConversions", "1")];

    [Fact]
    public async Task AtTheLimit_AnotherDocumentWaits()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var running = await AddDocumentAsync(community, DocumentVisibility.Board);
        var waiting = await AddDocumentAsync(community, DocumentVisibility.Board);
        await WithDbAsync(async db =>
        {
            await db.HoaDocuments.ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Pending));
            await db.HoaDocuments.Where(d => d.Id == running.Id).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Converting)
                .SetProperty(d => d.ConversionLeaseUntil, Clock.UtcNow.AddMinutes(1)));
        });

        Assert.Equal(ConversionStepOutcome.Busy, await StepAsync(waiting.Id));
        Assert.Equal(DocumentConversionStatus.Pending, (await ReloadAsync(waiting.Id)).ConversionStatus);
    }
}
