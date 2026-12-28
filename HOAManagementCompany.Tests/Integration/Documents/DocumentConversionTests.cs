using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Seed;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

    [Theory]
    [InlineData("bylaws-2019.pdf", "bylaws 2019")]
    [InlineData("pool__rules - final_v2.pdf", "pool rules final v2")]
    public async Task ATitleFromTheFileName_IsReadable_AndGivesWayToTheDraft(string fileName, string derived)
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(1), fileName);
        Assert.Equal(derived, (await ReloadAsync(id)).Name);

        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        Assert.Equal("Drafted title", (await ReloadAsync(id)).Name);
    }

    // The review page stays editable while the AI drafts.
    [Fact]
    public async Task DetailsSavedDuringTheDraft_AreKept()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(1));
        Converter.DuringDraft = async _ => (await client.PatchAsJsonAsync(Library(community, $"/{id}"),
            new { title = "Typed meanwhile", summary = "Written meanwhile.", effectiveDate = "2020-02-02" })).EnsureSuccessStatusCode();

        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        var document = await ReloadAsync(id);
        Assert.Equal(("Typed meanwhile", "Written meanwhile.", new DateOnly(2020, 2, 2)), (document.Name, document.Summary, document.EffectiveDate));
        Assert.Equal((DocumentConversionStatus.Converted, 1, DocumentAuthority.Resolution), (document.ConversionStatus, document.PageCount, document.Authority));
    }

    // US2-S3 "where nobody has set them": an authority a person chose is not replaced by the drafted one.
    [Fact]
    public async Task AnAuthoritySomeoneChose_IsNotReplacedByTheDraft()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(1));
        (await client.PatchAsJsonAsync(Library(community, $"/{id}"), new { authority = "Bylaws" })).EnsureSuccessStatusCode();
        Assert.Equal(DocumentAuthority.Bylaws, (await ReloadAsync(id)).Authority);

        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        var document = await ReloadAsync(id);
        Assert.Equal((DocumentConversionStatus.Converted, DocumentAuthority.Bylaws), (document.ConversionStatus, document.Authority));
    }

    [Fact]
    public async Task AnAuthorityChosenDuringTheDraft_IsKept()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(1));
        Converter.DuringDraft = async _ => (await client.PatchAsJsonAsync(Library(community, $"/{id}"),
            new { authority = "Bylaws" })).EnsureSuccessStatusCode();

        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        var document = await ReloadAsync(id);
        Assert.Equal((DocumentConversionStatus.Converted, DocumentAuthority.Bylaws), (document.ConversionStatus, document.Authority));
    }

    [Fact]
    public async Task ADocumentDeletedDuringTheDraft_StaysDeleted()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(1));
        Converter.DuringDraft = async _ => (await client.DeleteAsync(Library(community, $"/{id}"))).EnsureSuccessStatusCode();

        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
        Assert.Equal(ConversionStepOutcome.NotQueued, await StepAsync(id));

        Assert.False(await WithDbAsync(db => db.HoaDocuments.AnyAsync(d => d.Id == id)));
    }

    // Starting over gives new text new versions, so an old editor can't overwrite it or take the credit for it.
    [Fact]
    public async Task StartingOver_NeverReusesAPageVersion()
    {
        var (client, community, id) = await UploadedAsync(NumberedPdf(2));
        async Task ConvertAsync() { while (await StepAsync(id) == ConversionStepOutcome.Progress) { } }
        Task<HttpResponseMessage> SaveAsync(string text, int version) =>
            client.PutAsJsonAsync(Library(community, $"/{id}/pages/1"), new { markdown = text, version });
        await ConvertAsync();
        (await SaveAsync("First correction", 1)).EnsureSuccessStatusCode();

        (await client.PostAsJsonAsync(Library(community, $"/{id}/conversion"), new { startOver = true })).EnsureSuccessStatusCode();
        await ConvertAsync();

        foreach (var stale in new[] { 1, 2 })
            Assert.Equal(HttpStatusCode.Conflict, (await SaveAsync("From an old editor", stale)).StatusCode);
        var page = (await JsonAsync(await client.GetAsync(Library(community, $"/{id}/pages")))).GetProperty("items")[0];
        Assert.Equal((3, "converted source page 1"), (page.GetProperty("version").GetInt32(), page.GetProperty("markdown").GetString()));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, page.GetProperty("editedAt").ValueKind);
        (await SaveAsync("Second correction", 3)).EnsureSuccessStatusCode();
        Assert.Equal([1, 3], await WithDbAsync(db => db.DocumentPageRevisions.Where(r => r.DocumentId == id).OrderBy(r => r.Version).Select(r => r.Version).ToListAsync()));
    }

    // The same edge case while the new conversion waits or runs: a save that succeeded would be overwritten unseen.
    [Fact]
    public async Task StartingOver_RefusesASaveToTextThatIsAboutToBeReplaced()
    {
        var (client, community, id) = await StartedOverAsync(NumberedPdf(1), "First correction");
        async Task RefusedAsync()
        {
            var response = await client.PutAsJsonAsync(Library(community, $"/{id}/pages/1"), new { markdown = "From an old editor", version = 2 });
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("PAGE_CHANGED", (await JsonAsync(response)).GetProperty("code").GetString());
        }
        await RefusedAsync();
        Converter.Gate = new TaskCompletionSource();
        var step = StepAsync(id);
        await Converter.Entered.Task;
        // The fixture's first conversion entered already, so wait until this step holds the lease.
        while ((await ReloadAsync(id)).ConversionLeaseUntil is null)
            await Task.Delay(20);
        await RefusedAsync();
        Converter.Gate.SetResult();
        Assert.Equal(ConversionStepOutcome.Progress, await step);

        Assert.Equal((1, "converted source page 1"), (await PagesAsync(id))[0]);
        Assert.Equal([1], await WithDbAsync(db => db.DocumentPageRevisions.Where(r => r.DocumentId == id).Select(r => r.Version).ToListAsync()));
    }

    // Documents from before 033 have no page count; the review screen needs one even when conversion can't finish.
    [Fact]
    public async Task AFailedConversion_StillSavesHowManyPagesThePdfHas()
    {
        var (_, _, id) = await UploadedAsync(Pdf("", "", ""));
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == id).ExecuteUpdateAsync(s => s.SetProperty(d => d.PageCount, (int?)null)));
        Converter.IsAvailable = false;

        Assert.Equal(ConversionStepOutcome.Failed, await StepAsync(id));

        Assert.Equal(3, (await ReloadAsync(id)).PageCount);
    }

    private async Task<(HttpClient Client, Guid Community, Guid Document)> StartedOverAsync(byte[] pdf, string correction)
    {
        var (client, community, id) = await UploadedAsync(pdf);
        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }
        (await client.PutAsJsonAsync(Library(community, $"/{id}/pages/1"), new { markdown = correction, version = 1 })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(Library(community, $"/{id}/conversion"), new { startOver = true })).EnsureSuccessStatusCode();
        return (client, community, id);
    }

    [Theory]
    [InlineData(false, "Converting scans needs AI conversion")]
    [InlineData(true, "declined")]
    public async Task StartingOver_KeepsTheEarlierText_WhenTheNewConversionFails(bool aiAvailable, string reason)
    {
        var (_, _, id) = await StartedOverAsync(Pdf("", ""), "A person's correction");
        Converter.IsAvailable = aiAvailable;
        Converter.Failure = new ConversionFailedException("The AI service declined to convert this document.");

        Assert.Equal(ConversionStepOutcome.Failed, await StepAsync(id));

        Assert.Equal((1, "A person's correction"), (await PagesAsync(id))[0]);
        Assert.Equal(2, (await PagesAsync(id)).Count);
        var document = await ReloadAsync(id);
        Assert.Equal((DocumentConversionStatus.Converted, "Drafted summary."), (document.ConversionStatus, document.Summary));
        Assert.Contains(reason, document.ConversionError);
    }

    [Fact]
    public async Task StartingOverWithoutAi_KeepsTheTextOfScannedPages()
    {
        var (_, _, id) = await StartedOverAsync(Pdf("", "two"), "Typed from the scan");
        Converter.IsAvailable = false;

        Assert.Equal(ConversionStepOutcome.Done, await StepAsync(id));

        Assert.Equal([(1, "Typed from the scan"), (2, "two")], await PagesAsync(id));
    }

    [Fact]
    public async Task StartingOver_RedraftsADraftedSummary_ButKeepsAWrittenOne()
    {
        var (client, community, id) = await StartedOverAsync(NumberedPdf(1), "x");
        Converter.Draft = Converter.Draft! with { Summary = "Drafted again." };
        async Task<string?> ConvertAsync()
        {
            while (await StepAsync(id) == ConversionStepOutcome.Progress) { }
            return (await ReloadAsync(id)).Summary;
        }
        Assert.Equal("Drafted again.", await ConvertAsync());
        (await client.PatchAsJsonAsync(Library(community, $"/{id}"), new { summary = "Written by a person." })).EnsureSuccessStatusCode();

        (await client.PostAsJsonAsync(Library(community, $"/{id}/conversion"), new { startOver = true })).EnsureSuccessStatusCode();

        Assert.Equal("Written by a person.", await ConvertAsync());
    }

    // Documents from before this feature all have the kind "Something else", whatever their category.
    [Fact]
    public async Task ADocumentFromBefore_GetsTheDraftedKind()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(1));
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Category, DocumentCategory.Rules).SetProperty(d => d.Authority, DocumentAuthority.Other)
            .SetProperty(d => d.OriginalFileName, (string?)null)));

        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }

        Assert.Equal(DocumentAuthority.Resolution, (await ReloadAsync(id)).Authority);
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
        foreach (var minutes in new[] { 2, 10, 50 })
        {
            Assert.Equal(ConversionStepOutcome.Busy, await StepAsync(id));
            // Asking sooner changes nothing, so an outage can't use up the attempts.
            Clock.UtcNow = Clock.UtcNow.AddMinutes(minutes).AddSeconds(-1);
            var calls = Converter.PageCalls.Count;
            Assert.Equal(ConversionStepOutcome.Busy, await StepAsync(id));
            Assert.Equal(calls, Converter.PageCalls.Count);
            Clock.UtcNow = Clock.UtcNow.AddSeconds(1);
        }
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
        for (var i = 0; i < 5 && (await ReloadAsync(id)).ConversionStatus != DocumentConversionStatus.Converted; i++)
        {
            await StepAsync(id);
            Clock.UtcNow = Clock.UtcNow.AddHours(1);
        }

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

    // Switched off halfway: the unread rest of a scan must not pass for blank pages.
    [Fact]
    public async Task AiSwitchedOffPartway_FailsAScan_InsteadOfStoringEmptyPages()
    {
        var (_, _, id) = await UploadedAsync(Pdf("one", "two", "three", "four", "", ""));
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
        Converter.IsAvailable = false;

        Assert.Equal(ConversionStepOutcome.Failed, await StepAsync(id));

        Assert.Contains("scanned pages", (await ReloadAsync(id)).ConversionError);
        Assert.Equal(4, (await PagesAsync(id)).Count);
    }

    [Fact]
    public async Task WithoutAi_PagesWithoutText_AreNamed()
    {
        Converter.IsAvailable = false;
        var (client, community, id) = await UploadedAsync(Pdf("one", "", "three", ""));

        Assert.Equal(ConversionStepOutcome.Done, await StepAsync(id));

        var detail = await JsonAsync(await client.GetAsync(Library(community, $"/{id}")));
        Assert.Equal([2, 4], detail.GetProperty("emptyPages").EnumerateArray().Select(p => p.GetInt32()));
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

    // Cloud Run would end the request anyway; this way the document is free at once and no attempt is used up.
    [Fact]
    public async Task TheQueue_StopsAStepAtItsDeadline_AndLetsGoOfTheDocument()
    {
        var (_, _, id) = await UploadedAsync(NumberedPdf(1));
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id != id && d.ConversionStatus != DocumentConversionStatus.Converted)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.NotRequested)));
        Converter.Gate = new TaskCompletionSource();
        using var scope = NewScope();
        var conversion = scope.ServiceProvider.GetRequiredService<DocumentConversionService>();

        var steps = await conversion.RunQueueAsync(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(0, steps);
        var document = await ReloadAsync(id);
        Assert.Equal((DocumentConversionStatus.Converting, 0), (document.ConversionStatus, document.ConversionAttempts));
        Assert.Null(document.ConversionLeaseUntil);
        Assert.Null(document.ConversionRetryAt);
        Converter.Gate.SetResult();
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));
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

/// <summary>A drafting call that runs past the step's time limit, with the shortest limit there is (10 seconds).</summary>
public class DocumentDraftTimeoutTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        [new("Documents:StepLeaseSeconds", "30"), new("Documents:MaxStepAttempts", "1")];

    [Fact]
    public async Task ATimeoutWhileDrafting_DoesNotFailAConvertedDocument()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (_, email) = await CreateManagerAsync(community);
        using var client = await ClientForAsync(email);
        var id = await UploadedIdAsync(await UploadAsync(client, community, NumberedPdf(1)));
        Converter.DuringDraft = ct => Task.Delay(Timeout.Infinite, ct);
        Assert.Equal(ConversionStepOutcome.Progress, await StepAsync(id));

        Assert.Equal(ConversionStepOutcome.Done, await StepAsync(id));

        Assert.Equal(DocumentConversionStatus.Converted, (await ReloadAsync(id)).ConversionStatus);
    }
}
