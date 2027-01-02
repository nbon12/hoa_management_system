using HOAManagementCompany.Infrastructure.Observability;
using HOAManagementCompany.Tests.Fixtures;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Observability;

/// <summary>005 FR-031: the FR-009 policy on browser telemetry, wherever OTLP can hold an attribute.</summary>
public class OtlpTraceScrubberTests
{
    private static readonly OtlpTraceScrubber Scrubber = new(new ScrubbingPolicy(new ObservabilityOptions().ScrubbedKeys));
    private static readonly byte[] TraceId = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], SpanId = [1, 2, 3, 4, 5, 6, 7, 8];

    private static byte[] Span(params byte[][] fields) => Otlp.Span(TraceId, SpanId, "span", fields);

    [Theory]
    [InlineData("http.method", "GET", "GET")]
    [InlineData("user.full_name", "Dana Payer", "[REDACTED]")]
    [InlineData("accessToken", "eyJ", "[REDACTED]")]
    [InlineData("url.query", "email=dana@example.com", "[REDACTED]")]
    [InlineData("http.url", "https://api.example.com/homes?search=dana@example.com", "https://api.example.com/homes")]
    [InlineData("location.href", "https://app.example.com/reset-password#t=secret", "https://app.example.com/reset-password")]
    [InlineData("http.target", "/homes", "/homes")]
    public void SpanAttribute(string key, string sent, string forwarded) =>
        Assert.Equal(Otlp.Request(Span(Otlp.Attribute(key, forwarded))), Scrubber.Scrub(Otlp.Request(Span(Otlp.Attribute(key, sent)))));

    [Fact]
    public void AttributesOfEventsLinksResourceAndScope()
    {
        static byte[] Payload(string email) => Otlp.Request(
            Span(Otlp.Field(11, Otlp.Text(2, "event"), Otlp.Field(3, Otlp.KeyValue("email", Otlp.Text(1, email)))),
                Otlp.Field(13, Otlp.Field(1, TraceId), Otlp.Field(4, Otlp.KeyValue("email", Otlp.Text(1, email))))),
            resource: Otlp.Field(1, Otlp.KeyValue("email", Otlp.Text(1, email))),
            scope: Otlp.Field(3, Otlp.KeyValue("email", Otlp.Text(1, email))));

        Assert.Equal(Payload("[REDACTED]"), Scrubber.Scrub(Payload("dana@example.com")));
    }

    [Fact]
    public void NestedValues()
    {
        // AnyValue: a list (5) of addresses, and a map (6) with a sensitive key.
        static byte[] Payload(string address, string email) => Otlp.Request(Span(
            Otlp.Field(9, Otlp.KeyValue("urls", Otlp.Field(5, Otlp.Field(1, Otlp.Text(1, address))))),
            Otlp.Field(9, Otlp.KeyValue("form", Otlp.Field(6, Otlp.Field(1, Otlp.KeyValue("email", Otlp.Text(1, email))))))));

        Assert.Equal(Payload("/a", "[REDACTED]"), Scrubber.Scrub(Payload("/a?token=1", "dana@example.com")));
    }

    [Fact]
    public void AValueOfAnotherTypeUnderASensitiveKey_IsRedacted()
    {
        // accountNumber as an int (AnyValue.int_value = 3).
        var sent = Otlp.Request(Span(Otlp.Field(9, Otlp.KeyValue("accountNumber", [3 << 3, 0x95, 0x9A, 0xEF, 0x3A]))));

        Assert.Equal(Otlp.Request(Span(Otlp.Attribute("accountNumber", "[REDACTED]"))), Scrubber.Scrub(sent));
    }

    [Fact]
    public void WhatItDoesNotKnow_IsCopied()
    {
        byte[] unknown = [.. Otlp.Text(99, "later"), 98 << 3 & 0x7F | 0x80, 98 >> 4, 5];   // field 99, and field 98 as a number
        var payload = Otlp.Request(Span(unknown));

        Assert.Equal(payload, Scrubber.Scrub(payload));
    }

    [Theory]
    [InlineData(new byte[] { 0x0a, 0x05, 0x01 })]                                                 // cut off
    [InlineData(new byte[] { 0x0b })]                                                             // a group, which OTLP has none of
    [InlineData(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01 })] // an endless number
    public void Malformed_Throws(byte[] payload) => Assert.Throws<InvalidDataException>(() => Scrubber.Scrub(payload));

    [Fact]
    public void NestedTooDeeply_Throws()
    {
        var value = Otlp.Text(1, "x");
        for (var i = 0; i < 200; i++) value = Otlp.Field(5, Otlp.Field(1, value));

        Assert.Throws<InvalidDataException>(() => Scrubber.Scrub(Otlp.Request(Span(Otlp.Field(9, Otlp.KeyValue("deep", value))))));
    }
}
