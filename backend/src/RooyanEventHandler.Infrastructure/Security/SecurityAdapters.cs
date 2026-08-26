using Microsoft.AspNetCore.DataProtection;
using RooyanEventHandler.Application.Abstractions;
using IdentityPasswordHasherOfT = Microsoft.AspNetCore.Identity.PasswordHasher<object>;

namespace RooyanEventHandler.Infrastructure.Security;

/// <summary>
/// Wraps ASP.NET Identity's PBKDF2 password hasher (v3 format) behind the
/// application-level <see cref="IPasswordHasher"/> abstraction (spec §23).
/// Used for platform-admin passwords AND bot-credential secrets.
/// </summary>
public sealed class IdentityPasswordHasher : IPasswordHasher
{
    private readonly IdentityPasswordHasherOfT _inner = new();

    /// <inheritdoc />
    public string Hash(string plain) => _inner.HashPassword(new object(), plain);

    /// <inheritdoc />
    public bool Verify(string hash, string plain)
        => _inner.VerifyHashedPassword(new object(), hash, plain) != Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed;
}

/// <summary>
/// Bot-token encryption at rest using ASP.NET DataProtection with a dedicated
/// purpose string; key material lives outside the database (spec §23).
/// </summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector =
        provider.CreateProtector("RooyanEventHandler.BotToken.v1");

    /// <inheritdoc />
    public string Protect(string plain) => _protector.Protect(plain);

    /// <inheritdoc />
    public string Unprotect(string protectedText) => _protector.Unprotect(protectedText);
}
