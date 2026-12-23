using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Storage;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>US2-S1, S2, S10, US3 and US4 through the HTTP API.</summary>
public class LibraryEndpointTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    // A blank page encrypted with a user password.
    private const string EncryptedPdf =
        "JVBERi0xLjMKJeLjz9MKMSAwIG9iago8PAovUHJvZHVjZXIgPGM1MmM2ZWEyZjY+Cj4+CmVuZG9iagoyIDAgb2JqCjw8Ci9UeXBlIC9QYWdlcwovQ291bnQgMQovS2lkcyBbIDQgMCBSIF0KPj4KZW5kb2JqCjMgMCBvYmoKPDwKL1R5cGUgL0NhdGFsb2cKL1BhZ2VzIDIgMCBSCj4+CmVuZG9iago0IDAgb2JqCjw8Ci9UeXBlIC9QYWdlCi9SZXNvdXJjZXMgPDwKPj4KL01lZGlhQm94IFsgMC4wIDAuMCA3MiA3MiBdCi9QYXJlbnQgMiAwIFIKPj4KZW5kb2JqCjUgMCBvYmoKPDwKL1YgMQovUiAyCi9MZW5ndGggNDAKL1AgNDI5NDk2NzI5MgovRmlsdGVyIC9TdGFuZGFyZAovTyA8ZTVhOGQyNjg3YmQ5ZDBjZmY5NDZiN2FjNTVmNTEwODFkY2YwZDExNjU1NGM0YmZjYjBhNWU0NDZmNjllYTQ4YT4KL1UgPGE4OWVmZTY2MzFlYWMzMzg2NmRmYzhmMDU2YWJjOTU2MzAwNjQ0OTI3NWIyNThmZGZlZDI1ZDI0NjhkN2FjMmY+Cj4+CmVuZG9iagp4cmVmCjAgNgowMDAwMDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwMTUgMDAwMDAgbiAKMDAwMDAwMDA1OSAwMDAwMCBuIAowMDAwMDAwMTE4IDAwMDAwIG4gCjAwMDAwMDAxNjcgMDAwMDAgbiAKMDAwMDAwMDI1OSAwMDAwMCBuIAp0cmFpbGVyCjw8Ci9TaXplIDYKL1Jvb3QgMyAwIFIKL0luZm8gMSAwIFIKL0lEIFsgPGQ1NWE0Nzc5Njk3NGU1YTI3ZjkyMTBiZGQ1MDUyNWM2PiA8ZDU1YTQ3Nzk2OTc0ZTVhMjdmOTIxMGJkZDUwNTI1YzY+IF0KL0VuY3J5cHQgNSAwIFIKPj4Kc3RhcnR4cmVmCjQ3MwolJUVPRgo=";

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        [new("Documents:MaxFileBytes", "1048576"), new("Documents:MaxPages", "10")];

    private async Task<(Guid Company, Guid Community, HttpClient Client, string UserId)> StaffAsync(CommunityRole role = CommunityRole.BoardMember)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company);
        var (userId, email) = await CreateStaffAsync(community, role);
        return (company, community, await ClientForAsync(email), userId);
    }

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, Guid community, Guid id, object body) =>
        client.PatchAsJsonAsync(Library(community, $"/{id}"), body);

    private static string? FieldOf(JsonElement body) => body.GetProperty("errors")[0].GetProperty("field").GetString();

    // ── US2 ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Upload_DefaultsToBoardAndDraft_AndWaitsForConversion()
    {
        var (_, community, client, userId) = await StaffAsync();

        var id = await UploadedIdAsync(await UploadAsync(client, community, NumberedPdf(2), "pool_rules-2020.pdf"));

        var document = await ReloadAsync(id);
        Assert.Equal((DocumentVisibility.Board, DocumentReviewStatus.Draft, DocumentConversionStatus.Pending),
            (document.Visibility, document.ReviewStatus, document.ConversionStatus));
        Assert.Equal(("pool rules 2020", 2, userId), (document.Name, document.PageCount, document.CreatedByUserId));
        Assert.True(document.ReferenceNumber > 0);
        var file = await client.GetAsync(Library(community, $"/{id}/file"));
        Assert.Equal("application/pdf", file.Content.Headers.ContentType?.MediaType);
        Assert.True(PdfFile.LooksLikePdf(await file.Content.ReadAsByteArrayAsync()));
    }

    public static TheoryData<string, string, string> BadFiles() => new()
    {
        { "text", "UNUSABLE_FILE", "Only PDF files" },
        { "damaged", "UNUSABLE_FILE", "damaged" },
        { "encrypted", "UNUSABLE_FILE", "password-protected" },
        { "large", "FILE_TOO_LARGE", "at most 1 MB" },
        { "long", "TOO_MANY_PAGES", "11 pages" },
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task UnusableFile_IsRefusedWithTheReason_AndNothingIsStored(string kind, string code, string reason)
    {
        var (_, community, client, _) = await StaffAsync();
        var bytes = kind switch
        {
            "text" => "just text"u8.ToArray(),
            "damaged" => "%PDF-1.7 and nothing else"u8.ToArray(),
            "encrypted" => Convert.FromBase64String(EncryptedPdf),
            "large" => [.. "%PDF-"u8, .. new byte[1_100_000]],
            _ => NumberedPdf(11),
        };

        var res = await UploadAsync(client, community, bytes);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var body = await JsonAsync(res);
        Assert.Equal(code, Code(body));
        Assert.Contains(reason, body.GetProperty("message").GetString());
        Assert.False(await WithDbAsync(db => db.HoaDocuments.AnyAsync(d => d.CommunityId == community)));
    }

    public static TheoryData<string, string, string> Endpoints() => new()
    {
        { "GET", "library", "" }, { "POST", "library", "" }, { "GET", "library/{id}", "" }, { "PATCH", "library/{id}", "{\"title\":\"x\"}" },
        { "DELETE", "library/{id}", "" }, { "GET", "library/{id}/file", "" }, { "GET", "library/{id}/pages", "" },
        { "PUT", "library/{id}/pages/1", "{\"markdown\":\"x\",\"version\":1}" }, { "PUT", "library/{id}/review", "{\"reviewed\":true}" },
        { "POST", "library/{id}/conversion", "{}" }, { "POST", "library/{id}/conversion/steps", "" },
        { "GET", "library-words", "" }, { "POST", "library-words", "{\"terms\":[\"a\",\"b\"]}" }, { "DELETE", "library-words/{id}", "" },
    };

    // US2-S10.
    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task ManagementEndpoints_RefuseEveryoneElse(string method, string path, string json)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "page");
        var (_, resident) = await CreateResidentAsync(await CreatePropertyAsync(community));
        var (_, accountant) = await CreateStaffAsync(community, CommunityRole.Accountant);
        var (_, otherBoard) = await CreateStaffAsync(await CreateCommunityInAsync(company), CommunityRole.BoardMember);

        foreach (var email in new[] { resident, accountant, otherBoard })
        {
            using var client = await ClientForAsync(email);
            using var req = new HttpRequestMessage(new HttpMethod(method),
                $"/api/v1/communities/{community}/{path.Replace("{id}", document.Id.ToString())}");
            if (json.Length > 0) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            else if (method == "POST" && path == "library")
                req.Content = new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "a.pdf" } };

            var res = await client.SendAsync(req);

            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Equal("FORBIDDEN", Code(await JsonAsync(res)));
        }
        Assert.True(await WithDbAsync(db => db.HoaDocuments.AnyAsync(d => d.Id == document.Id)));
    }

    [Fact]
    public async Task ArchivedCommunity_CanBeReadByTheCompany_ButNotChanged()
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company, CommunityStatus.Archived);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "page");
        using var client = await ClientForAsync((await CreateCompanyAdminAsync(company)).Email);

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync(Library(community, $"/{document.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PatchAsync(client, community, document.Id, new { title = "x" })).StatusCode);
    }

    // ── US3 ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EditingAPage_ChangesSearch_AndKeepsTheEarlierText()
    {
        var (_, community, client, userId) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "The gazebbo is closed.");

        var res = await client.PutAsJsonAsync(Library(community, $"/{document.Id}/pages/1"), new { markdown = "The gazebo is closed.", version = 1 });

        var page = await JsonAsync(res);
        Assert.Equal(2, page.GetProperty("version").GetInt32());
        Assert.Equal("Board Tester", page.GetProperty("editedBy").GetString());
        Assert.Single((await KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Portal, "gazebo"))).Items);
        Assert.Empty((await KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Portal, "gazebbo"))).Items);
        var history = await WithDbAsync(db => db.DocumentPageRevisions.SingleAsync(r => r.DocumentId == document.Id));
        Assert.Equal(("The gazebbo is closed.", userId, 1, Clock.UtcNow),
            (history.PreviousMarkdown, history.EditedByUserId, history.Version, history.EditedAt));
    }

    [Fact]
    public async Task StaleEdit_Is409_AndOverwritesNothing()
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "original");
        var url = Library(community, $"/{document.Id}/pages/1");
        (await client.PutAsJsonAsync(url, new { markdown = "theirs", version = 1 })).EnsureSuccessStatusCode();

        var res = await client.PutAsJsonAsync(url, new { markdown = "mine", version = 1 });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("PAGE_CHANGED", Code(await JsonAsync(res)));
        Assert.Equal("theirs", await WithDbAsync(db => db.DocumentPages.Where(p => p.DocumentId == document.Id).Select(p => p.Markdown).SingleAsync()));
        Assert.Equal(1, await WithDbAsync(db => db.DocumentPageRevisions.CountAsync(r => r.DocumentId == document.Id)));
    }

    [Fact]
    public async Task Review_RecordsWhoAndWhen_AndCanBeReopened()
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "page");
        var url = Library(community, $"/{document.Id}/review");

        var reviewed = await JsonAsync(await client.PutAsJsonAsync(url, new { reviewed = true }));
        Assert.Equal("Reviewed", reviewed.GetProperty("document").GetProperty("reviewStatus").GetString());
        Assert.Equal("Board Tester", reviewed.GetProperty("reviewedBy").GetString());
        Assert.Equal(Clock.UtcNow, reviewed.GetProperty("reviewedAt").GetDateTimeOffset());

        var reopened = await JsonAsync(await client.PutAsJsonAsync(url, new { reviewed = false }));
        Assert.Equal("Draft", reopened.GetProperty("document").GetProperty("reviewStatus").GetString());
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("reviewedAt").ValueKind);
    }

    [Fact]
    public async Task UnconvertedDocument_CannotBeMarkedReviewed()
    {
        var (_, community, client, _) = await StaffAsync();
        var id = await UploadedIdAsync(await UploadAsync(client, community, NumberedPdf(1)));

        var res = await client.PutAsJsonAsync(Library(community, $"/{id}/review"), new { reviewed = true });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("NOT_CONVERTED", Code(await JsonAsync(res)));
        Assert.Equal(DocumentReviewStatus.Draft, (await ReloadAsync(id)).ReviewStatus);
    }

    // US3-S5, on both ways in.
    [Fact]
    public async Task BoardMember_CannotChooseManagerVisibility()
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "page");

        var patch = await PatchAsync(client, community, document.Id, new { visibility = "Manager" });
        var upload = await UploadAsync(client, community, NumberedPdf(1), visibility: "Manager");

        foreach (var res in new[] { patch, upload })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            Assert.Equal("visibility", FieldOf(await JsonAsync(res)));
        }
        Assert.Equal(DocumentVisibility.Board, (await ReloadAsync(document.Id)).Visibility);
    }

    [Fact]
    public async Task ManagerDocument_IsInvisibleToTheBoardMember_Everywhere()
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Manager, "page");

        var list = await JsonAsync(await client.GetAsync(Library(community)));
        Assert.Equal((0, 0), (list.GetProperty("total").GetInt32(), list.GetProperty("counts").GetProperty("all").GetInt32()));
        foreach (var path in new[] { "", "/pages", "/file" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Library(community, $"/{document.Id}{path}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Library(community, $"/{document.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Library(community, $"/{document.Id}/conversion/steps"), null)).StatusCode);
    }

    // US3's Independent Test and US3-S7.
    [Fact]
    public async Task Residents_SeeADocument_OnlyOnceItIsOpenedToOwners()
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "The gazebbo.");
        var (residentId, email) = await CreateResidentAsync(await CreatePropertyAsync(community));
        using var resident = await ClientForAsync(email);

        async Task<(int Listed, HttpStatusCode Link, int Dashboard)> ResidentViewAsync()
        {
            var list = await JsonAsync(await resident.GetAsync("/api/v1/community/documents"));
            var link = await resident.GetAsync($"/api/v1/community/documents/{document.Id}/download");
            var dashboard = await JsonAsync(await resident.GetAsync("/api/v1/dashboard"));
            return (list.GetProperty("totalCount").GetInt32(), link.StatusCode, dashboard.GetProperty("documentCount").GetInt32());
        }

        Assert.Equal((0, HttpStatusCode.NotFound, 0), await ResidentViewAsync());

        (await client.PutAsJsonAsync(Library(community, $"/{document.Id}/pages/1"), new { markdown = "The gazebo.", version = 1 })).EnsureSuccessStatusCode();
        (await PatchAsync(client, community, document.Id, new { visibility = "Owner" })).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(Library(community, $"/{document.Id}/review"), new { reviewed = true })).EnsureSuccessStatusCode();

        Assert.Equal((1, HttpStatusCode.OK, 1), await ResidentViewAsync());
        var hit = Assert.Single((await KnowledgeAsync(k => k.SearchAsync(residentId, KnowledgeClient.Portal, "gazebo"))).Items);
        Assert.Equal(DocumentReviewStatus.Reviewed, hit.ReviewStatus);
    }

    [Fact]
    public async Task Patch_ChangesTheDetails_ClearsSuggestions_AndLogsOnlyFieldNames()
    {
        var (_, community, client, _) = await StaffAsync();
        var older = await AddDocumentAsync(community, DocumentVisibility.Board, "old");
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "new");
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.SuggestedVisibility, DocumentVisibility.Owner).SetProperty(d => d.SuggestedCategory, DocumentCategory.Rules)));

        var body = await JsonAsync(await PatchAsync(client, community, document.Id, new
        {
            title = "Velociraptor policy", category = "Rules", authority = "Bylaws", effectiveDate = "2020-02-03", summary = "New summary.",
            supersedesDocumentId = older.Id, visibility = "Board",
        }));

        var dto = body.GetProperty("document");
        Assert.Equal(("Velociraptor policy", "Rules", "Bylaws", "2020-02-03"), (dto.GetProperty("title").GetString(),
            dto.GetProperty("category").GetString(), dto.GetProperty("authority").GetString(), dto.GetProperty("effectiveDate").GetString()));
        Assert.Equal("New summary.", body.GetProperty("summary").GetString());
        Assert.Equal(older.ReferenceNumber, body.GetProperty("supersedes").GetProperty("number").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("suggestedVisibility").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("suggestedCategory").ValueKind);
        Assert.Contains(LogSink.Events, e => e.MessageTemplate.Text.StartsWith("LibraryChange") && e.RenderMessage().Contains("Title,Category,Authority"));
        Assert.DoesNotContain(LogSink.Events, e => e.RenderMessage().Contains("Velociraptor"));

        var cleared = await JsonAsync(await PatchAsync(client, community, document.Id, new { summary = (string?)null, supersedesDocumentId = (string?)null }));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("summary").ValueKind);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("supersedes").ValueKind);
        Assert.Equal("Velociraptor policy", cleared.GetProperty("document").GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("{\"title\":\"  \"}", "title")]
    [InlineData("{\"category\":\"Nope\"}", "category")]
    [InlineData("{\"category\":\"1\"}", "category")]
    [InlineData("{\"authority\":\"Nope\"}", "authority")]
    [InlineData("{\"visibility\":\"Everyone\"}", "visibility")]
    [InlineData("{\"supersedesDocumentId\":\"11111111-1111-1111-1111-111111111111\"}", "supersedesDocumentId")]
    public async Task InvalidPatch_NamesTheField_AndChangesNothing(string json, string field)
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "page");

        var res = await client.PatchAsync(Library(community, $"/{document.Id}"), new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(field, FieldOf(await JsonAsync(res)));
        Assert.Equal(document.Name, (await ReloadAsync(document.Id)).Name);
    }

    [Fact]
    public async Task Delete_RemovesPagesAndFile()
    {
        var (_, community, client, _) = await StaffAsync();
        var id = await UploadedIdAsync(await UploadAsync(client, community, NumberedPdf(1)));
        while (await StepAsync(id) == ConversionStepOutcome.Progress) { }
        var key = (await ReloadAsync(id)).StorageKey;

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Library(community, $"/{id}"))).StatusCode);

        Assert.False(await WithDbAsync(db => db.DocumentPages.AnyAsync(p => p.DocumentId == id)));
        using var scope = NewScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<IDocumentStorage>().ExistsAsync(key));
    }

    [Fact]
    public async Task StartingOver_QueuesEveryPage_AndDropsTheReview()
    {
        var (_, community, client, _) = await StaffAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "page");
        (await client.PutAsJsonAsync(Library(community, $"/{document.Id}/review"), new { reviewed = true })).EnsureSuccessStatusCode();

        // Without startOver a converted document is left alone.
        (await client.PostAsJsonAsync(Library(community, $"/{document.Id}/conversion"), new { startOver = false })).EnsureSuccessStatusCode();
        Assert.Equal(DocumentReviewStatus.Reviewed, (await ReloadAsync(document.Id)).ReviewStatus);
        (await client.PostAsJsonAsync(Library(community, $"/{document.Id}/conversion"), new { startOver = true })).EnsureSuccessStatusCode();

        var after = await ReloadAsync(document.Id);
        Assert.Equal((DocumentConversionStatus.Pending, DocumentReviewStatus.Draft), (after.ConversionStatus, after.ReviewStatus));
        var dto = (await JsonAsync(await client.GetAsync(Library(community, $"/{document.Id}")))).GetProperty("document");
        Assert.Equal((1, 0), (dto.GetProperty("pageCount").GetInt32(), dto.GetProperty("pagesConverted").GetInt32()));
        // Still readable and searchable until the new text replaces it.
        Assert.Equal("page", await WithDbAsync(db => db.DocumentPages.Where(p => p.DocumentId == document.Id).Select(p => p.Markdown).SingleAsync()));
    }

    // A person's own choice of kind stays; one that only followed from the category follows it again.
    [Fact]
    public async Task ChangingTheCategory_MovesOnlyADefaultKind()
    {
        var (_, community, client, _) = await StaffAsync();
        var id = await UploadedIdAsync(await UploadAsync(client, community, NumberedPdf(1)));
        async Task<DocumentAuthority> SaveAsync(object patch)
        {
            (await client.PatchAsJsonAsync(Library(community, $"/{id}"), patch)).EnsureSuccessStatusCode();
            return (await ReloadAsync(id)).Authority;
        }

        Assert.Equal(DocumentAuthority.Rules, await SaveAsync(new { category = "Rules" }));
        Assert.Equal(DocumentAuthority.Other, await SaveAsync(new { category = "Governing" }));
        Assert.Equal(DocumentAuthority.Bylaws, await SaveAsync(new { authority = "Bylaws" }));
        Assert.Equal(DocumentAuthority.Bylaws, await SaveAsync(new { category = "Rules" }));
    }

    [Fact]
    public async Task List_FiltersPagesAndCounts()
    {
        var (_, community, client, _) = await StaffAsync(CommunityRole.CommunityManager);
        for (var i = 0; i < 3; i++)
            await AddDocumentAsync(community, DocumentVisibility.Manager, $"page {i}");
        var failed = await AddDocumentAsync(community, DocumentVisibility.Board);
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == failed.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Failed)));

        var all = await JsonAsync(await client.GetAsync(Library(community, "?limit=2&offset=2")));
        var onlyFailed = await JsonAsync(await client.GetAsync(Library(community, "?filter=failed")));

        Assert.Equal((4, 2), (all.GetProperty("total").GetInt32(), all.GetProperty("items").GetArrayLength()));
        var counts = all.GetProperty("counts");
        Assert.Equal((4, 3, 1), (counts.GetProperty("all").GetInt32(), counts.GetProperty("needsReview").GetInt32(), counts.GetProperty("failed").GetInt32()));
        Assert.Equal(failed.Id, Assert.Single(onlyFailed.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(["Owner", "Board", "Manager"], all.GetProperty("allowedVisibilities").EnumerateArray().Select(v => v.GetString()));
    }

    // ── US4 ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task WordGroup_WidensSearch_UntilItIsDeleted()
    {
        var (_, community, client, userId) = await StaffAsync();
        await AddDocumentAsync(community, DocumentVisibility.Board, "The natatorium opens in May.");
        Task<KnowledgeSearchResult> Search() => KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Portal, "pool"));
        Assert.Empty((await Search()).Items);

        var created = await client.PostAsJsonAsync($"/api/v1/communities/{community}/library-words", new { terms = new[] { "Pool", " natatorium " } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Single((await Search()).Items);

        var listed = await JsonAsync(await client.GetAsync($"/api/v1/communities/{community}/library-words"));
        var group = Assert.Single(listed.GetProperty("items").EnumerateArray());
        Assert.Equal(["pool", "natatorium"], group.GetProperty("terms").EnumerateArray().Select(t => t.GetString()));
        await client.DeleteAsync($"/api/v1/communities/{community}/library-words/{group.GetProperty("id").GetGuid()}");
        Assert.Empty((await Search()).Items);
    }

    [Theory]
    [InlineData("pool")]
    [InlineData("pool,Pool, pool ")]
    [InlineData(",!!")]
    public async Task WordGroup_NeedsTwoDifferentWords(string words)
    {
        var (_, community, client, _) = await StaffAsync();

        var res = await client.PostAsJsonAsync($"/api/v1/communities/{community}/library-words", new { terms = words.Split(',') });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("terms", FieldOf(await JsonAsync(res)));
    }
}
