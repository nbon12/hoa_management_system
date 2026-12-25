using System.Net;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Seed;
using Microsoft.Extensions.Options;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Documents;

/// <summary>US2-S3/S6 — the request sent to the Claude API and how each kind of answer is handled, over a fake wire.</summary>
public class ClaudeDocumentConverterTests
{
    private readonly Wire _wire = new();

    private ClaudeDocumentConverter Create(string? key = "sk-ant-test", bool enabled = true)
    {
        var anthropic = Options.Create(new AnthropicOptions { ApiKey = key });
        return new ClaudeDocumentConverter(Options.Create(new DocumentKnowledgeOptions { AiConversionEnabled = enabled }), anthropic,
            new AnthropicClientFactory(anthropic, _wire));
    }

    [Theory]
    [InlineData("sk-ant-test", true, true)]
    [InlineData("sk-ant-test", false, false)]
    [InlineData("unset", true, false)]
    [InlineData("", true, false)]
    [InlineData(null, true, false)]
    public void IsAvailable_NeedsTheSwitchAndAKey(string? key, bool enabled, bool expected) =>
        Assert.Equal(expected, Create(key, enabled).IsAvailable);

    [Fact]
    public async Task ConvertPages_SendsThePdf_AndReturnsPagesInOrder()
    {
        _wire.Answer(JsonSerializer.Serialize(new { pages = new[] { new { page = 2, markdown = "two" }, new { page = 1, markdown = "# one" } } }));
        var pdf = SyntheticDocument.RenderPdf(["a", "b"]);

        var pages = await Create().ConvertPagesAsync(pdf, 2, default);

        Assert.Equal(["# one", "two"], pages);
        var body = _wire.Requests.Single().Body;
        Assert.Equal("claude-opus-5-5", body.GetProperty("model").GetString());
        Assert.True(body.GetProperty("stream").GetBoolean());
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
        Assert.Equal("json_schema", body.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.False(body.TryGetProperty("thinking", out _));
        var source = body.GetProperty("messages")[0].GetProperty("content")[0].GetProperty("source");
        Assert.Equal(("base64", "application/pdf", Convert.ToBase64String(pdf)),
            (source.GetProperty("type").GetString(), source.GetProperty("media_type").GetString(), source.GetProperty("data").GetString()));
        Assert.Contains("server-side-fallback-2026-07-01", _wire.Requests.Single().Beta);
        Assert.Contains("Authorization=Bearer sk-ant-test", _wire.Requests.Single().Headers);
    }

    // The model stopped partway and the fallback model finished: the answer spans two text blocks.
    [Fact]
    public async Task AnAnswerFinishedByTheFallbackModel_IsReadWhole()
    {
        _wire.AnswerInBlocks(["""{"pages":[{"page":1,"markdown":"first""", """ and second half"}]}"""]);

        Assert.Equal(["first and second half"], await Create().ConvertPagesAsync([1], 1, default));
    }

    [Fact]
    public async Task ASkippedPage_IsAFailureToRetry_NotAnEmptyPage()
    {
        _wire.Answer("""{"pages":[{"page":1,"markdown":"one"}]}""");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Create().ConvertPagesAsync([1], 2, default));
    }

    // 036 US1-S1: what is sent for drafting rows, and that every field of the answer comes back.
    [Fact]
    public async Task DraftResponsibilities_SendsThePagesAndTheAssociations_AndReadsTheRows()
    {
        _wire.Answer("""
            {"rows":[{"item":"Roofs","aliases":["shingles"],"maintains":"Community","maintains_association":"Juniper Flats","pays":"Owner","pays_association":"",
            "insures":"Unknown","insures_association":"","conflict":true,"notes":"Section 3.1 and 6.1 differ.","sources":[{"page":4,"section":"3.1","quote":"repairs the roofs"}]}]}
            """);

        var rows = await Create().DraftResponsibilitiesAsync("Covenants", [new KnowledgePage(4, "The Association repairs the roofs.")],
            ["Juniper Flats", "Juniper Master"], ["Windows"], default);

        var row = Assert.Single(rows);
        Assert.Equal(("Roofs", ResponsibleParty.Community, "Juniper Flats", ResponsibleParty.Owner, null, ResponsibleParty.Unknown, true, "Section 3.1 and 6.1 differ."),
            (row.Item, row.Maintains, row.MaintainsAssociation, row.Pays, row.PaysAssociation, row.Insures, row.Conflict, row.Notes));
        Assert.Equal(new DraftedSource(4, "3.1", "repairs the roofs"), Assert.Single(row.Sources));
        var body = _wire.Requests.Single().Body;
        var sent = body.GetProperty("messages")[0].GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains("Associations: Juniper Flats; Juniper Master. The document belongs to Juniper Flats.", sent);
        Assert.Contains("Already listed: Windows", sent);
        Assert.Contains("<!-- page 4 -->\nThe Association repairs the roofs.", sent);
        Assert.Contains("Never guess", body.GetProperty("system").GetRawText());
        Assert.Equal("medium", body.GetProperty("output_config").GetProperty("effort").GetString());
    }

    [Fact]
    public async Task ARefusal_IsFinal()
    {
        _wire.Answer("", "refusal");

        await Assert.ThrowsAsync<ConversionFailedException>(() => Create().ConvertPagesAsync([1], 1, default));
    }

    [Theory]
    [InlineData("max_tokens")]
    [InlineData("schema_enforcement_failed")]
    public async Task ACutOffAnswer_IsRetried_NotParsed(string reason)
    {
        _wire.Answer("""{"pages":[{"page":1,"markdown":"half"}]}""", reason);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Create().ConvertPagesAsync([1], 1, default));
    }

    [Fact]
    public async Task Draft_ParsesTheDetails_AndDropsWhatItCannotRead()
    {
        _wire.Answer("""{"title":"Bylaws","summary":"S.","category":"Governing","authority":"Bylaws","effective_date":"2019-02-30","visibility":"Owner"}""");

        var draft = await Create().DraftAsync([new KnowledgePage(1, "Text of page one")], default);

        Assert.Equal(new DocumentDraft("Bylaws", "S.", DocumentCategory.Governing, DocumentAuthority.Bylaws, null, DocumentVisibility.Owner), draft);
        Assert.Contains("Text of page one", _wire.Requests.Single().Body.GetProperty("messages")[0].ToString());
    }

    /// <summary>Answers every request with one streamed message.</summary>
    private sealed class Wire : HttpMessageHandler, IHttpClientFactory
    {
        private string _stream = string.Empty;
        public List<(JsonElement Body, string Beta, string Headers)> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        public void Answer(string text, string stopReason = "end_turn") => AnswerInBlocks([text], stopReason);

        /// <summary>Between two text blocks comes the marker the API sends when another model takes over.</summary>
        public void AnswerInBlocks(string[] texts, string stopReason = "end_turn")
        {
            var stream = new StringBuilder();
            void Event(string type, object data) => stream.Append($"event: {type}\ndata: {JsonSerializer.Serialize(data)}\n\n");
            Event("message_start", new { type = "message_start", message = new { id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-5",
                content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = 10, output_tokens = 1 } } });
            var index = 0;
            foreach (var text in texts)
            {
                if (index > 0)
                {
                    Event("content_block_start", new { type = "content_block_start", index, content_block = new { type = "fallback",
                        from = new { model = "claude-opus-5-5" }, to = new { model = "claude-opus-4-8" } } });
                    Event("content_block_stop", new { type = "content_block_stop", index = index++ });
                }
                Event("content_block_start", new { type = "content_block_start", index, content_block = new { type = "text", text = "" } });
                Event("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "text_delta", text } });
                Event("content_block_stop", new { type = "content_block_stop", index = index++ });
            }
            Event("message_delta", new { type = "message_delta", delta = new { stop_reason = stopReason, stop_sequence = (string?)null }, usage = new { output_tokens = 5 } });
            Event("message_stop", new { type = "message_stop" });
            _stream = stream.ToString();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone(),
                request.Headers.TryGetValues("anthropic-beta", out var beta) ? string.Join(',', beta) : string.Empty,
                string.Join(";", request.Headers.Select(h => h.Key + "=" + string.Join(",", h.Value)))));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_stream, Encoding.UTF8, "text/event-stream") };
        }
    }
}
