using System.Security.Cryptography;

namespace RooyanEventHandler.Application.Common;

/// <summary>Generates URL-safe deep-link tokens for events (spec §11.1 step 4).</summary>
public static class DeepLink
{
    /// <summary>
    /// Produces a cryptographically random, URL-safe token
    /// (16 bytes → 22 base64url chars) — unique enough per tenant.
    /// </summary>
    /// <returns>The token string.</returns>
    public static string GenerateToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))
                   .TrimEnd('=')
                   .Replace('+', '-')
                   .Replace('/', '_');
}
