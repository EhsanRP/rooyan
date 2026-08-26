using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Api.Security;

/// <summary>Options for the bot-credential authentication scheme.</summary>
public sealed class BotCredentialOptions : AuthenticationSchemeOptions;

/// <summary>
/// Authenticates customer-bot processes via internal API credentials
/// (spec §4/§23): headers <c>X-Client-Id</c> / <c>X-Client-Secret</c>.
/// The Telegram token NEVER authenticates here.
///
/// On success the principal carries:
/// - <see cref="BotCredentialClaims.BotInstanceId"/> — resolved server-side;
/// - optional acting identity from <c>X-Actor-Type</c>/<c>X-Actor-Telegram-Id</c>;
///   when the bot claims an ADMIN actor, an active BotAdmin row must exist,
///   otherwise the request falls back to a plain user actor.
/// </summary>
public sealed class BotCredentialAuthenticationHandler(
    IOptionsMonitor<BotCredentialOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IAppDbContext db,
    IPasswordHasher hasher)
    : AuthenticationHandler<BotCredentialOptions>(options, logger, encoder)
{
    /// <summary>Scheme name registered in Program.cs.</summary>
    public const string SchemeName = "BotCredential";

    private readonly ILogger _authLog = logger.CreateLogger("BotCredentialAuth");

    /// <inheritdoc />
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Client-Id", out var clientId) ||
            !Request.Headers.TryGetValue("X-Client-Secret", out var clientSecret))
        {
            _authLog.LogWarning("Bot auth FAILED: missing credential headers on {Method} {Path}",
                Request.Method, Request.Path);
            return AuthenticateResult.NoResult();
        }

        var credential = await db.BotCredentials
            .FirstOrDefaultAsync(c => c.ClientId == clientId.ToString() && c.IsActive && c.DeletedAt == null);

        if (credential is null)
        {
            // Say WHICH id was attempted (never the secret) — makes stale-config
            // issues like purged tenants instantly diagnosable.
            _authLog.LogWarning(
                "Bot auth FAILED: unknown or inactive ClientId '{ClientId}' on {Method} {Path}",
                clientId, Request.Method, Request.Path);
            return AuthenticateResult.Fail("Unknown or inactive client id.");
        }

        if (!hasher.Verify(credential.SecretHash, clientSecret.ToString()))
        {
            _authLog.LogWarning(
                "Bot auth FAILED: secret mismatch for ClientId '{ClientId}' on {Method} {Path}",
                clientId, Request.Method, Request.Path);
            return AuthenticateResult.Fail("Invalid client secret.");
        }

        // Resolve acting Telegram identity (who the bot acts on behalf of).
        Request.Headers.TryGetValue("X-Actor-Telegram-Id", out var actorTg);
        Request.Headers.TryGetValue("X-Actor-Type", out var actorTypeRaw);
        long.TryParse(actorTg.ToString(), out var telegramUserId);

        var actorType = ActorType.BotUser;
        string? adminRowId = null;

        if (telegramUserId != 0 &&
            Enum.TryParse<ActorType>(actorTypeRaw.ToString(), ignoreCase: true, out var claimed) &&
            claimed == ActorType.BotAdmin)
        {
            // Server-side verification of admin claims (spec §23). The admin
            // ROW id becomes ActorId — handlers parse it as a Guid for audit.
            var adminRow = await db.BotAdmins.FirstOrDefaultAsync(a =>
                a.BotInstanceId == credential.BotInstanceId &&
                a.TelegramUserId == telegramUserId &&
                a.IsActive && a.DeletedAt == null);

            if (adminRow is not null)
            {
                actorType = ActorType.BotAdmin;
                adminRowId = adminRow.Id.ToString();
            }
            else
            {
                actorType = ActorType.BotUser;
            }
        }

        var claims = new List<Claim>
        {
            new(BotCredentialClaims.BotInstanceId, credential.BotInstanceId.ToString()),
            new("scope", "bot")
        };

        if (adminRowId is not null)
        {
            claims.Add(new Claim(BotCredentialClaims.AdminId, adminRowId));
        }

        if (telegramUserId != 0)
        {
            claims.Add(new Claim(BotCredentialClaims.TelegramUserId, telegramUserId.ToString()));
            claims.Add(new Claim(BotCredentialClaims.ActorType, actorType.ToString()));
        }
        else
        {
            // Service-level call without an acting user (e.g. worker-ish ops).
            claims.Add(new Claim(BotCredentialClaims.ActorType, ActorType.System.ToString()));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);

        return AuthenticateResult.Success(ticket);
    }
}

/// <summary>Claim type constants used across the API.</summary>
public static class BotCredentialClaims
{
    /// <summary>Tenant id claim resolved from the credential.</summary>
    public const string BotInstanceId = "bot_instance_id";

    /// <summary>Acting Telegram user id claim.</summary>
    public const string TelegramUserId = "actor_telegram_id";

    /// <summary>Verified acting actor-type claim.</summary>
    public const string ActorType = "actor_type";

    /// <summary>BotAdmin ROW id — the Guid handlers use for audit fields.</summary>
    public const string AdminId = "actor_admin_id";
}

/// <summary>
/// HTTP-context-backed implementation of <see cref="ICurrentContext"/> reading
/// claims placed by authentication handlers. Never trusts body-supplied tenant ids.
/// </summary>
public sealed class HttpContextCurrentContext(IHttpContextAccessor accessor) : ICurrentContext
{
    private HttpContext? Http => accessor.HttpContext;

    /// <inheritdoc />
    public bool IsPlatformScope =>
        Http?.User.HasClaim("scope", "platform") ?? false;

    /// <inheritdoc />
    public Guid? BotInstanceId =>
        Guid.TryParse(Http?.User.FindFirstValue(BotCredentialClaims.BotInstanceId), out var id) ? id : null;

    /// <inheritdoc />
    public ActorType ActorType =>
        Enum.TryParse<ActorType>(Http?.User.FindFirstValue(BotCredentialClaims.ActorType), out var t)
            ? t
            : ActorType.System;

    /// <inheritdoc />
    public string? ActorId =>
        ActorType switch
        {
            ActorType.PlatformAdminUser => Http?.User.FindFirstValue(ClaimTypes.NameIdentifier),
            ActorType.BotAdmin => Http?.User.FindFirstValue(BotCredentialClaims.AdminId),
            ActorType.BotUser => Http?.User.FindFirstValue(BotCredentialClaims.TelegramUserId),
            _ => null
        };

    /// <inheritdoc />
    public long? TelegramUserId =>
        long.TryParse(Http?.User.FindFirstValue(BotCredentialClaims.TelegramUserId), out var id) ? id : null;
}


