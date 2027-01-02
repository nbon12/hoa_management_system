using System.Text;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>Builds OTLP trace payloads as a browser sends them (opentelemetry-proto, trace/v1).</summary>
public static class Otlp
{
    /// <summary>One field with a length: a string, bytes or a message made of <paramref name="parts"/>.</summary>
    public static byte[] Field(int number, params byte[][] parts)
    {
        var content = parts.SelectMany(p => p).ToArray();
        return [.. Varint(number << 3 | 2), .. Varint(content.Length), .. content];
    }

    public static byte[] Text(int number, string text) => Field(number, Encoding.UTF8.GetBytes(text));

    public static byte[] KeyValue(string key, byte[] anyValue) => [.. Text(1, key), .. Field(2, anyValue)];

    /// <summary>A span attribute (Span.attributes = 9) with a text value.</summary>
    public static byte[] Attribute(string key, string value) => Field(9, KeyValue(key, Text(1, value)));

    public static byte[] Span(byte[] traceId, byte[] spanId, string name, params byte[][] fields) =>
        [.. Field(1, traceId), .. Field(2, spanId), .. Text(5, name), .. StartTime, .. fields.SelectMany(f => f)];

    /// <summary>ExportTraceServiceRequest → ResourceSpans → ScopeSpans → Span.</summary>
    public static byte[] Request(byte[] span, byte[]? resource = null, byte[]? scope = null) => Field(1,
        Field(1, resource ?? []), Field(2, Field(1, scope ?? []), Field(2, span)));

    // start_time_unix_nano = 7, a fixed64.
    private static readonly byte[] StartTime = [7 << 3 | 1, 1, 2, 3, 4, 5, 6, 7, 8];

    private static byte[] Varint(int value)
    {
        var bytes = new List<byte>();
        for (; value >= 0x80; value >>= 7) bytes.Add((byte)(value | 0x80));
        bytes.Add((byte)value);
        return [.. bytes];
    }
}
