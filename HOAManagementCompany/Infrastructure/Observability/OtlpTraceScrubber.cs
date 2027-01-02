using System.Text;

namespace HOAManagementCompany.Infrastructure.Observability;

/// <summary>
/// Applies the FR-009 scrubbing policy to an OTLP trace payload from a browser before it is passed on
/// (005 FR-031). It copies the protobuf field by field and changes only attribute values, so trace ids, span
/// ids and everything it doesn't know go through as they came. It needs six message types of the OTLP schema
/// and their field numbers, which never change, so it has no dependency on generated classes.
/// </summary>
/// <remarks>
/// The value of a sensitive key is redacted. An address (<c>http.url</c>, <c>location.href</c>, …) loses its
/// query and fragment, because those can hold an email address or the token of a link.
/// </remarks>
public sealed class OtlpTraceScrubber(ScrubbingPolicy policy)
{
    private enum Message { Opaque, Request, ResourceSpans, Resource, ScopeSpans, Scope, Span, Event, Link, KeyValue, AnyValue, Array, KeyValues }

    /// <summary>More than any real attribute is nested. A payload can't run the server out of stack.</summary>
    private const int MaxDepth = 32;

    private static readonly string[] AddressKeys = ["url", "uri", "href", "target", "path", "referer", "referrer", "location"];

    /// <summary>The message in a field, for the fields that can lead to an attribute (opentelemetry-proto, trace/v1).</summary>
    private static Message Child(Message parent, uint field) => (parent, field) switch
    {
        (Message.Request, 1) => Message.ResourceSpans,
        (Message.ResourceSpans, 1) => Message.Resource,
        (Message.ResourceSpans, 2) => Message.ScopeSpans,
        (Message.Resource, 1) => Message.KeyValue,
        (Message.ScopeSpans, 1) => Message.Scope,
        (Message.ScopeSpans, 2) => Message.Span,
        (Message.Scope, 3) => Message.KeyValue,
        (Message.Span, 9) => Message.KeyValue,
        (Message.Span, 11) => Message.Event,
        (Message.Span, 13) => Message.Link,
        (Message.Event, 3) => Message.KeyValue,
        (Message.Link, 4) => Message.KeyValue,
        (Message.AnyValue, 5) => Message.Array,
        (Message.AnyValue, 6) => Message.KeyValues,
        (Message.Array, 1) => Message.AnyValue,
        (Message.KeyValues, 1) => Message.KeyValue,
        _ => Message.Opaque,
    };

    /// <exception cref="InvalidDataException">The payload isn't a well-formed protobuf message.</exception>
    public byte[] Scrub(ReadOnlySpan<byte> payload) => Copy(payload, Message.Request, isAddress: false, depth: 0);

    private byte[] Copy(ReadOnlySpan<byte> message, Message type, bool isAddress, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Nested too deeply.");
        if (type == Message.KeyValue) return CopyKeyValue(message, depth);

        using var output = new MemoryStream(message.Length);
        while (!message.IsEmpty)
        {
            var field = ReadField(ref message, out var raw, out var content);
            var child = Child(type, field);
            if (child != Message.Opaque && content is not null)
                WriteField(output, field, Copy(content, child, isAddress, depth + 1));
            else if (type == Message.AnyValue && field == 1 && isAddress && content is not null)
                WriteField(output, field, Encoding.UTF8.GetBytes(WithoutQueryAndFragment(Encoding.UTF8.GetString(content))));
            else
                output.Write(raw);
        }
        return output.ToArray();
    }

    // KeyValue { string key = 1; AnyValue value = 2; }
    private byte[] CopyKeyValue(ReadOnlySpan<byte> message, int depth)
    {
        var key = string.Empty;
        for (var rest = message; !rest.IsEmpty;)
            if (ReadField(ref rest, out _, out var content) == 1 && content is not null) key = Encoding.UTF8.GetString(content);

        var sensitive = policy.IsSensitive(key) || key is "url.query" or "url.fragment";
        var isAddress = AddressKeys.Any(k => key.Contains(k, StringComparison.OrdinalIgnoreCase));

        using var output = new MemoryStream(message.Length);
        while (!message.IsEmpty)
        {
            var field = ReadField(ref message, out var raw, out var content);
            if (field != 2) output.Write(raw);
            else if (!sensitive && content is not null) WriteField(output, 2, Copy(content, Message.AnyValue, isAddress, depth + 1));
        }
        if (sensitive)
        {
            using var redacted = new MemoryStream();
            WriteField(redacted, 1, Encoding.UTF8.GetBytes(ScrubbingPolicy.Redacted));
            WriteField(output, 2, redacted.ToArray());
        }
        return output.ToArray();
    }

    private static string WithoutQueryAndFragment(string address)
    {
        var end = address.IndexOfAny(['?', '#']);
        return end < 0 ? address : address[..end];
    }

    /// <summary>Takes the next field off <paramref name="message"/>: all its bytes, and the content if it has a length.</summary>
    private static uint ReadField(ref ReadOnlySpan<byte> message, out ReadOnlySpan<byte> raw, out byte[]? content)
    {
        var start = message;
        var tag = ReadVarint(ref message);
        content = null;
        switch (tag & 7)
        {
            case 0: ReadVarint(ref message); break;
            case 1: Take(ref message, 8); break;
            case 2: content = Take(ref message, ReadVarint(ref message)).ToArray(); break;
            case 5: Take(ref message, 4); break;
            default: throw new InvalidDataException("Unknown wire type.");
        }
        raw = start[..(start.Length - message.Length)];
        return (uint)(tag >> 3);
    }

    private static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> message, ulong length)
    {
        if (length > (ulong)message.Length) throw new InvalidDataException("Cut off.");
        var taken = message[..(int)length];
        message = message[(int)length..];
        return taken;
    }

    private static ulong ReadVarint(ref ReadOnlySpan<byte> message)
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var b = Take(ref message, 1)[0];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("A number is too long.");
    }

    private static void WriteField(MemoryStream output, uint field, byte[] content)
    {
        WriteVarint(output, field << 3 | 2);
        WriteVarint(output, (uint)content.Length);
        output.Write(content);
    }

    private static void WriteVarint(MemoryStream output, uint value)
    {
        for (; value >= 0x80; value >>= 7) output.WriteByte((byte)(value | 0x80));
        output.WriteByte((byte)value);
    }
}
