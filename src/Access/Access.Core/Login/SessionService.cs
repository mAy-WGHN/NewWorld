using System.Security.Cryptography;
using System.Text;
using Access.Core.People;

namespace Access.Core.Login;

public enum RefreshStatus
{
    Unknown = 0,
    Refreshed = 1,
    Rejected = 2,
}

public sealed record RefreshResult(RefreshStatus Status, Guid? EmployeeId = null, string? NewToken = null)
{
    public static readonly RefreshResult Rejected = new(RefreshStatus.Rejected);
}

/// <summary>
/// Refresh tokens: random, stored only as SHA-256 hash, single use with rotation. Presenting a used token again (theft or replay)
/// revokes all sessions of that person. A person who has left (end of the exit date) cannot refresh any more.
/// </summary>
public sealed class SessionService(IRefreshTokenStore store, IPersonDirectory directory, TimeProvider time, LoginOptions options, TimeZoneInfo zone, ILoginAudit audit)
{
    public async Task<string> StartAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var (token, entry) = NewToken(employeeId);
        await store.AddAsync(entry, cancellationToken);
        return token;
    }

    public async Task<RefreshResult> RefreshAsync(string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || await store.FindByHashAsync(Hash(token), cancellationToken) is not { } entry)
        {
            return RefreshResult.Rejected;
        }

        if (entry.Used)
        {
            return await ReusedAsync(entry.EmployeeId, cancellationToken);
        }

        if (entry.ExpiresAt <= time.GetUtcNow())
        {
            return RefreshResult.Rejected;
        }

        if (await directory.FindAsync(entry.EmployeeId, cancellationToken) is not { } person
            || (!person.IsActiveAt(time.GetUtcNow(), zone) && !await directory.FormerEmployeesMayLoginAsync(cancellationToken)))
        {
            await store.RevokeAllAsync(entry.EmployeeId, cancellationToken);
            return RefreshResult.Rejected;
        }

        var (successor, successorEntry) = NewToken(entry.EmployeeId);
        if (!await store.TryRotateAsync(entry.Id, successorEntry, cancellationToken))
        {
            // somebody else used this token at the same moment: treated like any second use
            return await ReusedAsync(entry.EmployeeId, cancellationToken);
        }

        return new RefreshResult(RefreshStatus.Refreshed, entry.EmployeeId, successor);
    }

    private async Task<RefreshResult> ReusedAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await store.RevokeAllAsync(employeeId, cancellationToken);
        audit.RefreshTokenReused(employeeId);
        return RefreshResult.Rejected;
    }

    private (string Token, RefreshTokenEntry Entry) NewToken(Guid employeeId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();
        return (token, new RefreshTokenEntry(Guid.CreateVersion7(now), employeeId, Hash(token), now + options.RefreshTokenLifetime, Used: false));
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
