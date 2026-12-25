using System.Net;
using System.Text;
using System.Text.Json;

namespace HOAManagementCompany.Tests.Integration.DocumentChat;

/// <summary>
/// Plays the Claude API over HTTP: each request gets the next scripted reply as a real event stream. It
/// keeps what it was sent, so tests can check exactly what the AI would have seen.
/// </summary>
public sealed class FakeClaude : HttpMessageHandler
{
    private readonly Queue<Func<CancellationToken, HttpResponseMessage>> _replies = new();
    private int _calls;

    public List<JsonElement> Requests { get; } = [];
    /// <summary>Completes when a request that was left hanging is dropped by the caller.</summary>
    public TaskCompletionSource Dropped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Used when nothing is scripted.</summary>
    public string Default { get; set; } = "It closes at dusk [D1 p.1].";

    public FakeClaude Says(string text, string stopReason = "end_turn") => Script(_ => Stream(Text(text), stopReason));

    public FakeClaude Uses(params (string Tool, object Input)[] calls) => Script(_ => Stream(events =>
    {
        // A reasoning block comes first, as it does for real, and has to come back unchanged.
        events("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "thinking", thinking = "", signature = "" } });
        events("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "signature_delta", signature = "signed" } });
        events("content_block_stop", new { type = "content_block_stop", index = 0 });
        for (var i = 0; i < calls.Length; i++)
        {
            events("content_block_start", new { type = "content_block_start", index = i + 1, content_block = new { type = "tool_use", id = $"toolu_{++_calls}", name = calls[i].Tool, input = new { }, caller = new { type = "direct" } } });
            events("content_block_delta", new { type = "content_block_delta", index = i + 1, delta = new { type = "input_json_delta", partial_json = JsonSerializer.Serialize(calls[i].Input) } });
            events("content_block_stop", new { type = "content_block_stop", index = i + 1 });
        }
    }, "tool_use"));

    /// <summary>The first model writes a little, starts a lookup and declines. Another takes over and asks for its own.</summary>
    public FakeClaude HandsOver(string to, string tool, object input) => Script(_ => Stream(events =>
    {
        void Block(int index, object block, object? delta = null)
        {
            events("content_block_start", new { type = "content_block_start", index, content_block = block });
            if (delta is not null)
                events("content_block_delta", new { type = "content_block_delta", index, delta });
            events("content_block_stop", new { type = "content_block_stop", index });
        }
        Block(0, new { type = "thinking", thinking = "", signature = "" }, new { type = "signature_delta", signature = "declined" });
        Block(1, new { type = "text", text = "" }, new { type = "text_delta", text = "Let me look." });
        Block(2, new { type = "tool_use", id = "toolu_declined", name = tool, input = new { }, caller = new { type = "direct" } }, new { type = "input_json_delta", partial_json = JsonSerializer.Serialize(input) });
        Block(3, new { type = "fallback", from = new { model = "claude-opus-5-5" }, to = new { model = to }, trigger = new { type = "refusal", category = (string?)null } });
        Block(4, new { type = "thinking", thinking = "", signature = "" }, new { type = "signature_delta", signature = "kept" });
        Block(5, new { type = "tool_use", id = "toolu_kept", name = tool, input = new { }, caller = new { type = "direct" } }, new { type = "input_json_delta", partial_json = JsonSerializer.Serialize(input) });
    }, "tool_use", new
    {
        output_tokens = 20,
        iterations = new object[]
        {
            new { type = "message", model = "claude-opus-5-5", input_tokens = 100, output_tokens = 7, cache_read_input_tokens = 50, cache_creation_input_tokens = 10, cache_creation = (object?)null },
            new { type = "fallback_message", model = to, input_tokens = 110, output_tokens = 20, cache_read_input_tokens = 0, cache_creation_input_tokens = 0, cache_creation = (object?)null },
        },
    }));

    /// <summary>Refuses the request itself, so nothing is produced. 400 isn't retried by the SDK.</summary>
    public FakeClaude Fails() => Script(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
    {
        Content = new StringContent("""{"type":"error","error":{"type":"invalid_request_error","message":"no"}}""", Encoding.UTF8, "application/json"),
    });

    /// <summary>Writes the start of an answer and then nothing more until the caller goes away.</summary>
    public FakeClaude Hangs(string text = "The gazebo") => Script(ct =>
    {
        var body = new StringBuilder();
        Start(Append(body));
        Append(body)("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } });
        Append(body)("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text } });
        ct.Register(() => Dropped.TrySetResult());
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new HangingStream(Encoding.UTF8.GetBytes(body.ToString()), Dropped)) { Headers = { ContentType = new("text/event-stream") } } };
    });

    /// <summary>All text the AI received in the latest request's messages.</summary>
    public string LastMessages => Requests[^1].GetProperty("messages").GetRawText();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
        Func<CancellationToken, HttpResponseMessage>? reply;
        lock (_replies)
        {
            Requests.Add(body);
            _replies.TryDequeue(out reply);
        }
        return reply is null ? Stream(Text(Default), "end_turn") : reply(ct);
    }

    private FakeClaude Script(Func<CancellationToken, HttpResponseMessage> reply)
    {
        lock (_replies)
            _replies.Enqueue(reply);
        return this;
    }

    // Two deltas, so a test can see that text arrives in pieces.
    private static Action<Action<string, object>> Text(string text) => events =>
    {
        events("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } });
        foreach (var piece in new[] { text[..(text.Length / 2)], text[(text.Length / 2)..] })
            events("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = piece } });
        events("content_block_stop", new { type = "content_block_stop", index = 0 });
    };

    private static HttpResponseMessage Stream(Action<Action<string, object>> content, string stopReason, object? usage = null)
    {
        var body = new StringBuilder();
        var events = Append(body);
        Start(events);
        content(events);
        events("message_delta", new { type = "message_delta", delta = new { stop_reason = stopReason, stop_sequence = (string?)null }, usage = usage ?? new { output_tokens = 20 } });
        events("message_stop", new { type = "message_stop" });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToString(), Encoding.UTF8, "text/event-stream") };
    }

    private static void Start(Action<string, object> events) => events("message_start", new
    {
        type = "message_start",
        message = new
        {
            id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-5", content = Array.Empty<object>(),
            stop_reason = (string?)null, stop_sequence = (string?)null,
            usage = new { input_tokens = 100, output_tokens = 1, cache_read_input_tokens = 50, cache_creation_input_tokens = 10 },
        },
    });

    private static Action<string, object> Append(StringBuilder body) =>
        (type, data) => body.Append($"event: {type}\ndata: {JsonSerializer.Serialize(data)}\n\n");

    private sealed class HangingStream(byte[] start, TaskCompletionSource dropped) : Stream
    {
        private int _position;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_position == start.Length)
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException) { dropped.TrySetResult(); throw; }
            }
            var count = Math.Min(buffer.Length, start.Length - _position);
            start.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { dropped.TrySetResult(); base.Dispose(disposing); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
