namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// ASP.NET Identity PasswordHasher wrapper (spec §23): platform admin
/// passwords and bot credential secrets. Verification uses the hasher's Verify.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>Hashes a plaintext secret.</summary>
    /// <param name="plain">Plaintext secret.</param>
    /// <returns>Hash string safe to store.</returns>
    string Hash(string plain);

    /// <summary>Verifies plaintext against a stored hash.</summary>
    /// <param name="hash">Stored hash.</param>
    /// <param name="plain">Candidate plaintext.</param>
    /// <returns>True when the secret matches.</returns>
    bool Verify(string hash, string plain);
}

/// <summary>
/// Symmetric protection for secrets at rest (bot tokens) via ASP.NET DataProtection (spec §23).
/// </summary>
public interface ISecretProtector
{
    /// <summary>Encrypts a plaintext secret for storage.</summary>
    /// <param name="plain">Plaintext.</param>
    /// <returns>Ciphertext string.</returns>
    string Protect(string plain);

    /// <summary>Decrypts a stored secret. Only the backend ever calls this.</summary>
    /// <param name="protectedText">Ciphertext from storage.</param>
    /// <returns>Original plaintext.</returns>
    string Unprotect(string protectedText);
}

/// <summary>
/// Issues internal API credentials for a bot instance (spec §4): returns the
/// plaintext client secret exactly once; only the hash is persisted.
/// </summary>
public interface ICredentialIssuer
{
    /// <summary>
    /// Creates (or rotates) the active credential of a tenant and returns the
    /// plaintext pair to be handed to the deployed bot process.
    /// </summary>
    /// <param name="botInstanceId">Tenant id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>ClientId + one-time plaintext Secret.</returns>
    Task<(string ClientId, string Secret)> IssueAsync(Guid botInstanceId, CancellationToken cancellationToken = default);
}
