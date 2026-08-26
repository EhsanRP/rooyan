using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Infrastructure.Security;

/// <summary>
/// Issues internal API credentials for tenants (spec §4). The plaintext secret
/// exists only in the return value of <see cref="IssueAsync"/> — the DB stores
/// its PBKDF2 hash. Rotation deactivates previous credentials.
/// </summary>
public sealed class CredentialIssuer(IAppDbContext db, IPasswordHasher hasher, IDateTime now)
    : ICredentialIssuer
{
    /// <inheritdoc />
    public async Task<(string ClientId, string Secret)> IssueAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        // Deactivate old credentials on re-issue (rotation semantics).
        var existing = await db.BotCredentials
            .Where(c => c.BotInstanceId == botInstanceId && c.IsActive && c.DeletedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var cred in existing)
        {
            cred.IsActive = false;
            cred.LastRotatedAt = now.UtcNow;
        }

        var clientId = $"bot_{botInstanceId:N}_{RandomNumberGenerator.GetInt32(100000, 999999)}";
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        db.BotCredentials.Add(new BotCredential
        {
            BotInstanceId = botInstanceId,
            ClientId = clientId,
            SecretHash = hasher.Hash(secret),
            IsActive = true,
            LastRotatedAt = now.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken);

        return (clientId, secret);
    }
}
