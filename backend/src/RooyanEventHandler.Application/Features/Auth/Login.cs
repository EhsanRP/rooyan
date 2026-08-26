using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Features.Auth;

/// <summary>Platform admin login (spec §13 AuthController).</summary>
public sealed record LoginCommand : IQuery<LoginResult>
{
    /// <summary>Username.</summary>
    public string Username { get; init; } = string.Empty;

    /// <summary>Plaintext password (never logged — LoggingBehavior only logs type names).</summary>
    public string Password { get; init; } = string.Empty;
}

/// <summary>Token pair result.</summary>
public sealed record LoginResult(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>Validates login shape.</summary>
public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    /// <summary>Builds the rule set.</summary>
    public LoginValidator()
    {
        RuleFor(x => x.Username).NotEmpty();
        RuleFor(x => x.Password).NotEmpty().MinimumLength(6);
    }
}

/// <summary>
/// Verifies credentials with the Identity PasswordHasher, issues a short-lived
/// JWT and a rotating opaque refresh token (hash stored server-side, spec §5.8).
/// </summary>
public sealed class LoginHandler(
    IAppDbContext db,
    IPasswordHasher hasher,
    IDateTime now,
    IConfiguration configuration,
    ILogger<LoginHandler> logger) : IRequestHandler<LoginCommand, LoginResult>
{
    /// <inheritdoc />
    public async Task<LoginResult> Handle(LoginCommand request, CancellationToken ct)
    {
        var admin = await db.PlatformAdminUsers
            .FirstOrDefaultAsync(u => u.Username == request.Username && u.IsActive && u.DeletedAt == null, ct);

        // Constant-ish behavior for unknown users to avoid user enumeration.
        if (admin is null || !hasher.Verify(admin.PasswordHash, request.Password))
        {
            logger.LogWarning("Failed platform login for {Username}", request.Username);
            throw new UnauthorizedException("Invalid username or password.");
        }

        var jwtSection = configuration.GetSection("Auth:Jwt");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSection["Key"]!));
        var lifetimeMinutes = int.TryParse(jwtSection["LifetimeMinutes"], out var lm) ? lm : 60;
        var expiresAt = now.UtcNow.AddMinutes(lifetimeMinutes);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new Claim(ClaimTypes.Name, admin.Username),
            new Claim("scope", "platform")
        };

        var token = new JwtSecurityToken(
            issuer: jwtSection["Issuer"],
            audience: jwtSection["Audience"],
            claims: claims,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        // Rotating refresh token: random 64 bytes, only hash persisted.
        var refreshPlain = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64));
        db.RefreshTokens.Add(new RefreshToken
        {
            PlatformAdminUserId = admin.Id,
            TokenHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(refreshPlain))),
            ExpiresAt = now.UtcNow.AddDays(14)
        });

        AuditWriter.Add(db, now.UtcNow, null, Domain.Enums.ActorType.PlatformAdminUser, admin.Id.ToString(),
            "Auth.Login", "PlatformAdminUser", admin.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new LoginResult(
            AccessToken: new JwtSecurityTokenHandler().WriteToken(token),
            RefreshToken: refreshPlain,
            ExpiresAt: expiresAt);
    }
}
