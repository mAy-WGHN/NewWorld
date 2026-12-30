using Access.Core.People;

namespace Access.Core.Login;

public enum LoginStatus
{
    Unknown = 0,
    Success = 1,

    /// <summary>Unknown person, wrong PIN or empty input: deliberately indistinguishable.</summary>
    InvalidCredentials = 2,

    /// <summary>Too many failures; see <see cref="LoginResult.LockedUntil"/>.</summary>
    Locked = 3,

    /// <summary>BC cannot be asked and no usable stored PIN exists.</summary>
    Unavailable = 4,
}

public sealed record LoginResult(LoginStatus Status, Guid? EmployeeId = null, DateTimeOffset? LockedUntil = null)
{
    public static readonly LoginResult InvalidCredentials = new(LoginStatus.InvalidCredentials);
    public static readonly LoginResult Unavailable = new(LoginStatus.Unavailable);

    public static LoginResult Success(Guid employeeId) => new(LoginStatus.Success, employeeId);
}

/// <summary>
/// Login with personnel number and BC PIN. BC compares the PIN; after every success a salted hash and (with key) the encrypted PIN
/// are stored, so an outage of BC does not lock everybody out: the last verified PIN is accepted for a limited time. Failures are
/// throttled per account and per client. Only active people can log in, and people who have left only if the role for former employees holds a privilege. The PIN is never logged and never leaves this service
/// except towards BC Integration.
/// </summary>
public sealed class LoginService(
    IPersonDirectory directory,
    IBcLoginGateway bc,
    ICredentialStore credentials,
    PinHasher hasher,
    PinProtector protector,
    LoginThrottle throttle,
    TimeProvider time,
    LoginOptions options,
    TimeZoneInfo zone,
    ILoginAudit audit)
{
    /// <param name="personnelNumber">Personalnummer.</param>
    /// <param name="pin">The BC PIN; never logged.</param>
    /// <param name="clientKey">Identifies the caller (e.g. IP address) for the per-client limit.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<LoginResult> LoginAsync(string personnelNumber, string pin, string clientKey, CancellationToken cancellationToken)
    {
        var number = personnelNumber.Trim();
        var accountKey = "account:" + number;
        var clientThrottleKey = "client:" + clientKey;

        // Counted before anything is checked: whatever returns without taking the attempt back is a failure.
        if (throttle.TryAcquire(accountKey, options.MaxFailuresPerAccount, out var until) is not { } accountAttempt)
        {
            audit.LoginLocked(account: true);
            return new LoginResult(LoginStatus.Locked, LockedUntil: until);
        }

        if (throttle.TryAcquire(clientThrottleKey, options.MaxFailuresPerClient, out until) is not { } clientAttempt)
        {
            throttle.Release(accountKey, accountAttempt);
            audit.LoginLocked(account: false);
            return new LoginResult(LoginStatus.Locked, LockedUntil: until);
        }

        var attempt = new Attempt(accountKey, accountAttempt, clientThrottleKey, clientAttempt);

        var person = number.Length == 0 || string.IsNullOrWhiteSpace(pin) ? null : await directory.FindByPersonnelNumberAsync(number, cancellationToken);
        if (person is null || (!person.IsActiveAt(time.GetUtcNow(), zone) && !await directory.FormerEmployeesMayLoginAsync(cancellationToken)))
        {
            return Refuse(person?.EmployeeId);
        }

        BcPinResult answer;
        try
        {
            answer = await bc.VerifyAsync(number, pin, cancellationToken);
        }
        catch (BcLoginUnavailableException)
        {
            return await OfflineAsync(person, pin, attempt, cancellationToken);
        }

        if (!answer.Authenticated)
        {
            return Refuse(person.EmployeeId);
        }

        await StoreAsync(person.EmployeeId, pin, cancellationToken);
        return Succeed(person.EmployeeId, attempt);
    }

    private async Task<LoginResult> OfflineAsync(Person person, string pin, Attempt attempt, CancellationToken cancellationToken)
    {
        var stored = options.OfflineValidity > TimeSpan.Zero ? await credentials.GetAsync(person.EmployeeId, cancellationToken) : null;
        if (stored is null || time.GetUtcNow() - stored.VerifiedAt >= options.OfflineValidity)
        {
            // nothing was checked, so this is not a failed attempt
            throttle.Release(attempt.AccountKey, attempt.Account);
            throttle.Release(attempt.ClientKey, attempt.Client);
            audit.LoginUnavailable(person.EmployeeId);
            return LoginResult.Unavailable;
        }

        if (!PinHasher.Verify(pin, stored.PinHash))
        {
            return Refuse(person.EmployeeId);
        }

        audit.OfflineLogin(person.EmployeeId);
        return Succeed(person.EmployeeId, attempt);
    }

    private LoginResult Refuse(Guid? employeeId)
    {
        audit.LoginRefused(employeeId);
        return LoginResult.InvalidCredentials;
    }

    private async Task StoreAsync(Guid employeeId, string pin, CancellationToken cancellationToken)
    {
        var existing = await credentials.GetAsync(employeeId, cancellationToken);
        var samePin = existing is not null && PinHasher.Verify(pin, existing.PinHash);

        // Hashing is deliberately expensive: only redo it if the PIN changed in BC or the hash is outdated.
        var hash = samePin && !hasher.NeedsRehash(existing!.PinHash) ? existing.PinHash : hasher.Hash(pin);
        var encrypted = protector.IsConfigured
            ? (samePin && existing!.EncryptedPin is { } e && protector.Unprotect(e) == pin ? e : protector.Protect(pin))
            : null;
        await credentials.SaveAsync(employeeId, new StoredCredential(hash, encrypted, time.GetUtcNow()), cancellationToken);
    }

    /// <summary>Forgets the account's failures; the client's other failures stay, only this attempt is taken back.</summary>
    private LoginResult Succeed(Guid employeeId, Attempt attempt)
    {
        throttle.RecordSuccess(attempt.AccountKey);
        throttle.Release(attempt.ClientKey, attempt.Client);
        return LoginResult.Success(employeeId);
    }

    private sealed record Attempt(string AccountKey, DateTimeOffset Account, string ClientKey, DateTimeOffset Client);
}
