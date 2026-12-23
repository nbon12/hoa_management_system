// <!-- REPOWISE:START domain=configuration -->
// The remote MCP server and its OAuth endpoints (034). Bound from "AiConnections" and validated at
// startup. PublicBaseUrl is this API's own public origin: tokens are bound to "{PublicBaseUrl}/mcp" and
// the discovery documents are built from it, never from the request's Host header.
// <!-- REPOWISE:END -->

using FluentValidation;

namespace HOAManagementCompany.Infrastructure.Configuration;

public sealed class AiConnectionOptions
{
    public const string SectionName = "AiConnections";

    /// <summary>
    /// Kill switch. Off: /mcp and the OAuth endpoints answer 404 and the portal page says so. Off by default,
    /// because the feature can't work until the environment knows its own public address.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>This API's public origin, for example https://api-dev.nekohoa.com.</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 60;
    public int CodeSeconds { get; set; } = 120;

    public string Issuer => PublicBaseUrl.TrimEnd('/');
    public string Resource => $"{Issuer}/mcp";
    public string ResourceMetadataUrl => $"{Issuer}/.well-known/oauth-protected-resource/mcp";
}

public sealed class AiConnectionOptionsValidator : AbstractValidator<AiConnectionOptions>
{
    public AiConnectionOptionsValidator()
    {
        RuleFor(x => x.PublicBaseUrl).Must(BeAnOrigin).When(x => x.Enabled)
            .WithMessage("AiConnections:PublicBaseUrl must be this API's public origin, such as https://api.example.com (http only for localhost), or set AiConnections:Enabled to false.");
        RuleFor(x => x.AccessTokenMinutes).InclusiveBetween(5, 24 * 60)
            .WithMessage("AiConnections:AccessTokenMinutes must be between 5 and 1440.");
        RuleFor(x => x.RefreshTokenDays).InclusiveBetween(1, 365)
            .WithMessage("AiConnections:RefreshTokenDays must be between 1 and 365.");
        RuleFor(x => x.CodeSeconds).InclusiveBetween(30, 600)
            .WithMessage("AiConnections:CodeSeconds must be between 30 and 600.");
    }

    private static bool BeAnOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        && uri.PathAndQuery == "/" && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0;
}
