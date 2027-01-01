using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HOAManagementCompany.Features.AiConnections;

/// <summary>The query an AI client sends the person to the consent page with.</summary>
public class AccessRequest
{
    public string? ClientId { get; set; }
    public string? RedirectUri { get; set; }
    public string? ResponseType { get; set; }
    public string? CodeChallenge { get; set; }
    public string? CodeChallengeMethod { get; set; }
    public string? Scope { get; set; }
    public string? Resource { get; set; }
    public string? State { get; set; }
}

public sealed record AccessPreview(string ClientName, string SentTo, bool IsLocalApp, IReadOnlyList<AccessCommunity> Communities);

public sealed record AccessCommunity(string Name, string Level);

public sealed record AiConnectionDto(Guid Id, string Name, string? Host, DateTimeOffset ConnectedAt, DateTimeOffset? LastUsedAt);

public sealed record IssuedTokens(string AccessToken, int ExpiresIn, string RefreshToken);

// <!-- REPOWISE:START domain=ai-connections -->
// The portal as an OAuth 2.1 authorization server for its own MCP endpoint (034). One approval makes one
// AiConnection with one authorization code; exchanging it activates the connection. Refresh tokens
// rotate on every use. Replaying a used code or refresh token means it leaked, so it ends the connection,
// except within RaceWindow, when it is two workers of the same client. Access tokens are short JWTs that
// name the connection; IsLiveAsync checks it on every /mcp request, so disconnecting works at once.
// <!-- REPOWISE:END -->
public sealed class AiConnectionService(
    ApplicationDbContext db,
    OAuthClients clients,
    DocumentScopeResolver scopes,
    IOptions<AiConnectionOptions> options,
    IConfiguration config,
    TimeProvider clock,
    ILogger<AiConnectionService> logger)
{
    public const string Scope = "documents:read";
    public const string ConnectionClaim = "cid";
    private static readonly TimeSpan RaceWindow = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LastUsedPrecision = TimeSpan.FromMinutes(5);

    private AiConnectionOptions Options => options.Value;

    // ── Consent ─────────────────────────────────────────────────────────────

    public async Task<AccessPreview> PreviewAsync(string userId, AccessRequest request, CancellationToken ct)
    {
        var client = await ValidateAsync(request, ct);
        var redirect = new Uri(request.RedirectUri!);
        var scope = await scopes.ResolveAsync(userId, ct);
        return new AccessPreview(client.Name, redirect.IdnHost, OAuthClients.IsLoopback(redirect),
            scope.Communities.Select(c => new AccessCommunity(c.Name, c.Level.ToString())).ToList());
    }

    /// <summary>Records the person's answer and returns the address that carries it back to the client.</summary>
    public async Task<string> AnswerAsync(ClaimsPrincipal caller, string userId, AccessRequest request, bool allow, CancellationToken ct)
    {
        var client = await ValidateAsync(request, ct);
        if (!allow)
            return ReturnTo(request, "error", "access_denied");
        if ((await scopes.ResolveAsync(userId, ct)).Communities.Count == 0)
            throw new DomainException("NOTHING_TO_SHARE", "Your account can't read any association's documents yet, so there is nothing to connect.",
                StatusCodes.Status409Conflict);

        var now = clock.GetUtcNow();
        // Approvals whose client never came back for its code.
        await db.AiConnections.Where(c => c.UserId == userId && c.ActivatedAt == null && c.CreatedAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);

        var code = NewSecret();
        var connection = new AiConnection
        {
            Id = Guid.NewGuid(), UserId = userId, ClientId = client.ClientId, ClientName = client.Name, RedirectUri = request.RedirectUri!,
            CodeChallenge = request.CodeChallenge!, CreatedAt = now, ExpiresAt = now.AddSeconds(Options.CodeSeconds),
        };
        connection.Secrets.Add(NewRow(connection.Id, AiSecretKind.AuthorizationCode, code, connection.ExpiresAt));
        db.AiConnections.Add(connection);
        await db.SaveChangesAsync(ct);
        // 042 FR-009: a password changed while this was being saved has to end this connection too.
        if (!await SessionStamp.IsCurrentAsync(db, caller, ct))
        {
            connection.RevokedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            throw SessionStamp.Ended();
        }
        Log("approved", connection);
        return ReturnTo(request, "code", code);
    }

    private async Task<OAuthClient> ValidateAsync(AccessRequest request, CancellationToken ct)
    {
        var client = await clients.FindAsync(request.ClientId, ct)
                     ?? throw Unusable("INVALID_CLIENT", "This app couldn't be identified. Start again from the app.");
        if (!OAuthClients.RedirectMatches(client, request.RedirectUri))
            throw Unusable("INVALID_REDIRECT", "This request would send your access to an address the app hasn't registered.");
        if (request.ResponseType != "code" || request.CodeChallengeMethod != "S256" || request.CodeChallenge is not { Length: 43 })
            throw Unusable("INVALID_REQUEST", "This app's request is missing a security check that NekoHOA requires.");
        if (!string.IsNullOrEmpty(request.Resource) && !IsThisResource(request.Resource))
            throw Unusable("INVALID_TARGET", "This request is for a different service.");
        if (request.State is { Length: > 4000 })
            throw Unusable("INVALID_REQUEST", "This app's request is too long.");
        var asked = (request.Scope ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (asked.Length > 0 && !asked.Contains(Scope))
            throw Unusable("INVALID_SCOPE", "This app asked for access that NekoHOA doesn't offer.");
        return client;
    }

    private static DomainException Unusable(string code, string message) => new(code, message, StatusCodes.Status422UnprocessableEntity);

    public bool IsThisResource(string? resource) =>
        string.Equals(resource?.TrimEnd('/'), Options.Resource, StringComparison.OrdinalIgnoreCase);

    private string ReturnTo(AccessRequest request, string name, string value)
    {
        var query = new Dictionary<string, string?> { [name] = value, ["iss"] = Options.Issuer };
        if (!string.IsNullOrEmpty(request.State))
            query["state"] = request.State;
        return QueryHelpers.AddQueryString(request.RedirectUri!, query);
    }

    // ── Tokens ──────────────────────────────────────────────────────────────

    /// <summary>Exchanges an authorization code, or null for any reason the client must see as invalid_grant.</summary>
    public async Task<IssuedTokens?> ExchangeCodeAsync(string? code, string? clientId, string? redirectUri, string? verifier, CancellationToken ct)
    {
        var secret = await FindAsync(AiSecretKind.AuthorizationCode, code, ct);
        if (secret is null || secret.Connection.ClientId != clientId
                           || (redirectUri is not null && redirectUri != secret.Connection.RedirectUri))
            return null;
        if (await IsSpentAsync(secret, ct) || !VerifierMatches(verifier, secret.Connection.CodeChallenge))
            return null;
        secret.Connection.ActivatedAt = clock.GetUtcNow();
        return await IssueAsync(secret, "connected", ct);
    }

    public async Task<IssuedTokens?> RefreshAsync(string? refreshToken, string? clientId, CancellationToken ct)
    {
        var secret = await FindAsync(AiSecretKind.RefreshToken, refreshToken, ct);
        if (secret is null || secret.Connection.ClientId != clientId || await IsSpentAsync(secret, ct))
            return null;
        return await IssueAsync(secret, null, ct);
    }

    private Task<AiConnectionSecret?> FindAsync(AiSecretKind kind, string? raw, CancellationToken ct)
    {
        if (raw is null || !IsSealed(raw))
            return Task.FromResult<AiConnectionSecret?>(null);
        var hash = AuthCrypto.Hash(raw);
        return db.AiConnectionSecrets.Include(s => s.Connection).FirstOrDefaultAsync(s => s.Hash == hash && s.Kind == kind, ct);
    }

    private async Task<bool> IsSpentAsync(AiConnectionSecret secret, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (secret.UsedAt is { } usedAt)
        {
            // A client's workers can race to refresh; nobody legitimately sends a code twice.
            if ((secret.Kind == AiSecretKind.AuthorizationCode || now - usedAt > RaceWindow) && secret.Connection.RevokedAt is null)
            {
                secret.Connection.RevokedAt = now;
                await db.SaveChangesAsync(ct);
                Log("ended-by-replay", secret.Connection);
            }
            return true;
        }
        return secret.Connection.RevokedAt is not null || secret.ExpiresAt <= now;
    }

    private async Task<IssuedTokens?> IssueAsync(AiConnectionSecret spent, string? action, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var connection = spent.Connection;
        var refresh = NewSecret();
        // Before the exchange: a failure after it would cost the client the only copy of its new token.
        await db.AiConnectionSecrets.Where(s => s.ConnectionId == connection.Id && s.ExpiresAt < now).ExecuteDeleteAsync(ct);
        spent.UsedAt = now;
        connection.ExpiresAt = now.AddDays(Options.RefreshTokenDays);
        db.AiConnectionSecrets.Add(NewRow(connection.Id, AiSecretKind.RefreshToken, refresh, connection.ExpiresAt));
        try
        {
            // One statement batch in one transaction: the old secret is spent only if the new one is stored.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return null; // another request spent this secret first
        }
        if (action is not null)
            Log(action, connection);
        return new IssuedTokens(AccessToken(connection, now), Options.AccessTokenMinutes * 60, refresh);
    }

    private string AccessToken(AiConnection connection, DateTimeOffset now) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            Options.Issuer, Options.Resource,
            [
                new Claim(ClaimTypes.NameIdentifier, connection.UserId),
                new Claim(ConnectionClaim, connection.Id.ToString()),
                new Claim("scope", Scope),
            ],
            null, now.AddMinutes(Options.AccessTokenMinutes).UtcDateTime,
            new SigningCredentials(AccessTokenKey(config), SecurityAlgorithms.HmacSha256)));

    public static SymmetricSecurityKey AccessTokenKey(IConfiguration config) => new(AiTokenKeys.Derive(config, "access-token"));

    /// <summary>True while the connection a token names is live and belongs to the token's person. Notes the use.</summary>
    public async Task<bool> IsLiveAsync(string? userId, string? connectionId, CancellationToken ct)
    {
        if (userId is null || !Guid.TryParse(connectionId, out var id))
            return false;
        var now = clock.GetUtcNow();
        var connection = await db.AiConnections.AsNoTracking()
            .Where(c => c.Id == id && c.UserId == userId && c.ActivatedAt != null && c.RevokedAt == null)
            .Select(c => new { c.LastUsedAt }).FirstOrDefaultAsync(ct);
        if (connection is null)
            return false;
        if (connection.LastUsedAt is null || now - connection.LastUsedAt > LastUsedPrecision)
            await db.AiConnections.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), ct);
        return true;
    }

    // ── The person's own list ───────────────────────────────────────────────

    public async Task<(IReadOnlyList<AiConnectionDto> Items, int Total)> ListAsync(string userId, int limit, int offset, CancellationToken ct)
    {
        var live = Live(userId);
        var rows = await live.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id).Skip(offset).Take(limit)
            .Select(c => new { c.Id, c.ClientName, c.RedirectUri, c.CreatedAt, c.LastUsedAt }).ToListAsync(ct);
        return (rows.Select(c =>
        {
            var redirect = new Uri(c.RedirectUri);
            return new AiConnectionDto(c.Id, c.ClientName, OAuthClients.IsLoopback(redirect) ? null : redirect.IdnHost, c.CreatedAt, c.LastUsedAt);
        }).ToList(), await live.CountAsync(ct));
    }

    /// <summary>False when the person has no such live connection.</summary>
    public async Task<bool> DisconnectAsync(string userId, Guid id, CancellationToken ct)
    {
        var connection = await Live(userId).AsTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (connection is null)
            return false;
        connection.RevokedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        Log("disconnected", connection);
        return true;
    }

    private IQueryable<AiConnection> Live(string userId)
    {
        var now = clock.GetUtcNow();
        return db.AiConnections.AsNoTracking().Where(c => c.UserId == userId && c.ActivatedAt != null && c.RevokedAt == null && c.ExpiresAt > now);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 256 random bits and a seal over them. The seal lets a made-up secret be refused without a query, which
    /// is why /oauth/token needs no rate limit that a stranger could use up for everyone.
    /// </summary>
    private string NewSecret()
    {
        var random = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return $"{random}.{Seal(random)}";
    }

    private bool IsSealed(string raw) =>
        raw.Length <= 200 && raw.Split('.') is [var random, var seal] && AuthCrypto.HashesEqual(Seal(random), seal);

    private string Seal(string random) =>
        WebEncoders.Base64UrlEncode(HMACSHA256.HashData(AiTokenKeys.Derive(config, "secret-seal"), Encoding.UTF8.GetBytes(random)));

    private static AiConnectionSecret NewRow(Guid connectionId, AiSecretKind kind, string raw, DateTimeOffset expiresAt) => new()
    {
        Id = Guid.NewGuid(), ConnectionId = connectionId, Kind = kind, Hash = AuthCrypto.Hash(raw), ExpiresAt = expiresAt,
    };

    private static bool VerifierMatches(string? verifier, string challenge) =>
        verifier is { Length: >= 43 and <= 128 }
        && AuthCrypto.HashesEqual(WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), challenge);

    private void Log(string action, AiConnection connection) =>
        logger.LogInformation("AiConnection: User={UserId} Action={Action} Connection={ConnectionId} SentTo={Host} At={UtcNow:o}",
            connection.UserId, action, connection.Id, new Uri(connection.RedirectUri).IdnHost, clock.GetUtcNow());
}
