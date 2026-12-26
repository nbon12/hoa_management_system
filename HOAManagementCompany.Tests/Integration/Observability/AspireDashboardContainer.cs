using System.Text;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace HOAManagementCompany.Tests.Integration.Observability;

/// <summary>
/// Spec 005 / US1: the local Aspire Dashboard exactly as <c>docker-compose.yaml</c> defines it.
/// The image (tag + digest) and environment are read from the compose file's
/// <c>aspire-dashboard</c> service, so an image bump or config change there is what these
/// tests exercise. One container is shared by the whole test run.
/// </summary>
public static class AspireDashboardContainer
{
    public const int UiPort = 18888;
    public const int OtlpHttpPort = 18890;

    private static readonly Lazy<Task<IContainer>> Shared = new(StartAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    public static Task<IContainer> GetAsync() => Shared.Value;

    public static async Task<Uri> UiBaseAsync()
    {
        var c = await GetAsync();
        return new Uri($"http://{c.Hostname}:{c.GetMappedPublicPort(UiPort)}");
    }

    public static async Task<Uri> OtlpBaseAsync()
    {
        var c = await GetAsync();
        return new Uri($"http://{c.Hostname}:{c.GetMappedPublicPort(OtlpHttpPort)}");
    }

    /// <summary>The <c>aspire-dashboard</c> service block from the repo's compose file.</summary>
    public static (string Image, IReadOnlyDictionary<string, string> Environment) ComposeService()
    {
        var lines = File.ReadAllLines(FindComposeFile());
        var start = Array.FindIndex(lines, l => l == "  aspire-dashboard:");
        if (start < 0) throw new InvalidOperationException("aspire-dashboard service not found in docker-compose.yaml");

        string? image = null;
        var env = new Dictionary<string, string>();
        var inEnv = false;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            // The next top-level service (two-space indent) ends the block.
            if (Regex.IsMatch(line, @"^  \S")) break;
            var trimmed = line.Trim();
            if (trimmed.StartsWith('#') || trimmed.Length == 0) continue;

            if (line.StartsWith("    ") && !line.StartsWith("      "))
            {
                inEnv = trimmed == "environment:";
                if (trimmed.StartsWith("image:")) image = trimmed["image:".Length..].Trim();
                continue;
            }

            if (inEnv)
            {
                var m = Regex.Match(trimmed, @"^([A-Z0-9_]+):\s*""?([^""]*)""?$");
                if (m.Success) env[m.Groups[1].Value] = m.Groups[2].Value;
            }
        }

        return (image ?? throw new InvalidOperationException("aspire-dashboard has no image"), env);
    }

    private static string FindComposeFile()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "docker-compose.yaml");
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("docker-compose.yaml not found above the test output directory");
    }

    private static async Task<IContainer> StartAsync()
    {
        var (image, env) = ComposeService();
        // Testcontainers 3 can't parse "name:tag@digest"; the digest alone is the exact pin.
        var at = image.IndexOf('@');
        if (at > 0)
        {
            var name = image[..at];
            var colon = name.LastIndexOf(':');
            if (colon > name.LastIndexOf('/')) name = name[..colon];
            image = name + image[at..];
        }

        var container = new ContainerBuilder()
            .WithImage(image)
            .WithEnvironment(env)
            .WithPortBinding(UiPort, true)
            .WithPortBinding(OtlpHttpPort, true)
            // The image is chiseled (no shell), so wait from the host over HTTP, not in-container.
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilHttpRequestIsSucceeded(r => r.ForPort(UiPort).ForPath("/").ForStatusCodeMatching(_ => true))
                .UntilHttpRequestIsSucceeded(r => r.ForPort(OtlpHttpPort).ForPath("/").ForStatusCodeMatching(_ => true)))
            .Build();
        // A dashboard that never opens its UI or OTLP port fails the run instead of hanging it.
        using var startup = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await container.StartAsync(startup.Token);
        return container;
    }
}

/// <summary>
/// Minimal hand-rolled OTLP protobuf encoding (opentelemetry-proto v1) — just enough to send
/// a real span and read an <c>Export*ServiceResponse</c>, without adding a package.
/// </summary>
public static class OtlpProto
{
    public static byte[] TraceRequest(string serviceName, string spanName, byte[] traceId, byte[] spanId)
    {
        var now = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000);
        var span = Concat(
            Bytes(1, traceId), Bytes(2, spanId), Str(5, spanName), Varint(6, 3 /* CLIENT */),
            Fixed64(7, now - 5_000_000), Fixed64(8, now));
        var scopeSpans = Concat(Bytes(1, Str(1, "neko-hoa-smoke")), Bytes(2, span));
        var resourceSpans = Concat(Bytes(1, Resource(serviceName)), Bytes(2, scopeSpans));
        return Bytes(1, resourceSpans);
    }

    /// <summary>Reads <c>partial_success.rejected_*</c> (field 1.1) from an export response; 0 when absent.</summary>
    public static long RejectedCount(byte[] response)
    {
        var pos = 0;
        while (pos < response.Length)
        {
            var (tag, wire) = ReadTag(response, ref pos);
            if (tag == 1 && wire == 2)
            {
                var len = (int)ReadVarint(response, ref pos);
                var end = pos + len;
                while (pos < end)
                {
                    var (inner, innerWire) = ReadTag(response, ref pos);
                    if (inner == 1 && innerWire == 0) return (long)ReadVarint(response, ref pos);
                    Skip(response, ref pos, innerWire);
                }
                return 0;
            }
            Skip(response, ref pos, wire);
        }
        return 0;
    }

    private static byte[] Resource(string serviceName) =>
        Bytes(1, Concat(Str(1, "service.name"), Bytes(2, Str(1, serviceName))));

    private static byte[] Str(int field, string value) => Bytes(field, Encoding.UTF8.GetBytes(value));

    private static byte[] Bytes(int field, byte[] value) => Concat(VarintRaw((ulong)((field << 3) | 2)), VarintRaw((ulong)value.Length), value);

    private static byte[] Varint(int field, ulong value) => Concat(VarintRaw((ulong)(field << 3)), VarintRaw(value));

    private static byte[] Fixed64(int field, ulong value) => Concat(VarintRaw((ulong)((field << 3) | 1)), BitConverter.GetBytes(value));

    private static byte[] VarintRaw(ulong value)
    {
        var bytes = new List<byte>();
        do
        {
            var b = (byte)(value & 0x7f);
            value >>= 7;
            bytes.Add(value != 0 ? (byte)(b | 0x80) : b);
        } while (value != 0);
        return bytes.ToArray();
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static (int Tag, int Wire) ReadTag(byte[] buf, ref int pos)
    {
        var key = ReadVarint(buf, ref pos);
        return ((int)(key >> 3), (int)(key & 7));
    }

    private static ulong ReadVarint(byte[] buf, ref int pos)
    {
        ulong result = 0;
        for (var shift = 0; ; shift += 7)
        {
            var b = buf[pos++];
            result |= (ulong)(b & 0x7f) << shift;
            if ((b & 0x80) == 0) return result;
        }
    }

    private static void Skip(byte[] buf, ref int pos, int wire)
    {
        switch (wire)
        {
            case 0: ReadVarint(buf, ref pos); break;
            case 1: pos += 8; break;
            case 2: pos += (int)ReadVarint(buf, ref pos); break;
            case 5: pos += 4; break;
            default: throw new InvalidOperationException($"unsupported wire type {wire}");
        }
    }
}
