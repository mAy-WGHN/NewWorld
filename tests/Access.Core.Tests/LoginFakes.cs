using Access.Core.Login;
using Access.Core.People;

namespace Access.Core.Tests;

internal sealed class FakeDirectory(IEnumerable<Person> people) : IPersonDirectory
{
    private readonly List<Person> _people = [.. people];

    /// <summary>Whether the role for former employees holds a privilege (then they may still log in).</summary>
    public bool FormerEmployeesMayLogin { get; set; }

    public Task<bool> FormerEmployeesMayLoginAsync(CancellationToken cancellationToken) => Task.FromResult(FormerEmployeesMayLogin);

    public Task<Person?> FindByPersonnelNumberAsync(string personnelNumber, CancellationToken cancellationToken) =>
        Task.FromResult(_people.FirstOrDefault(p => p.PersonnelNumber == personnelNumber));

    public Task<Person?> FindAsync(Guid employeeId, CancellationToken cancellationToken) =>
        Task.FromResult(_people.FirstOrDefault(p => p.EmployeeId == employeeId));
}

internal sealed class FakeBc : IBcLoginGateway
{
    public Dictionary<string, string> Pins { get; } = [];
    public bool Down { get; set; }
    public List<(string Number, string Pin)> Calls { get; } = [];

    /// <summary>Set to keep answers open, so that attempts overlap.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<BcPinResult> VerifyAsync(string personnelNumber, string pin, CancellationToken cancellationToken)
    {
        Calls.Add((personnelNumber, pin));
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        return Down
            ? throw new BcLoginUnavailableException()
            : new BcPinResult(Pins.TryGetValue(personnelNumber, out var expected) && expected == pin);
    }
}

internal sealed class FakeCredentials : ICredentialStore
{
    public Dictionary<Guid, StoredCredential> Rows { get; } = [];

    public Task<StoredCredential?> GetAsync(Guid employeeId, CancellationToken cancellationToken) => Task.FromResult(Rows.GetValueOrDefault(employeeId));

    public Task SaveAsync(Guid employeeId, StoredCredential credential, CancellationToken cancellationToken)
    {
        Rows[employeeId] = credential;
        return Task.CompletedTask;
    }
}

internal sealed class FakeRefreshTokens : IRefreshTokenStore
{
    public List<RefreshTokenEntry> Rows { get; } = [];

    public Task AddAsync(RefreshTokenEntry entry, CancellationToken cancellationToken)
    {
        Rows.Add(entry);
        return Task.CompletedTask;
    }

    /// <summary>Set to let several callers read a token before any of them writes.</summary>
    public TaskCompletionSource? LookupGate { get; set; }

    public async Task<RefreshTokenEntry?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken)
    {
        var found = Rows.FirstOrDefault(r => r.TokenHash == tokenHash);
        if (LookupGate is { } gate)
        {
            await gate.Task;
        }

        return found;
    }

    public Task<bool> TryRotateAsync(Guid usedId, RefreshTokenEntry successor, CancellationToken cancellationToken)
    {
        var index = Rows.FindIndex(r => r.Id == usedId && !r.Used);
        if (index < 0)
        {
            return Task.FromResult(false);
        }

        Rows[index] = Rows[index] with { Used = true };
        Rows.Add(successor);
        return Task.FromResult(true);
    }

    public Task RevokeAllAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        Rows.RemoveAll(r => r.EmployeeId == employeeId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeAudit : ILoginAudit
{
    public List<string> Events { get; } = [];

    public void LoginRefused(Guid? employeeId) => Events.Add($"refused {employeeId}");

    public void LoginLocked(bool account) => Events.Add(account ? "locked account" : "locked client");

    public void OfflineLogin(Guid employeeId) => Events.Add($"offline {employeeId}");

    public void LoginUnavailable(Guid employeeId) => Events.Add($"unavailable {employeeId}");

    public void RefreshTokenReused(Guid employeeId) => Events.Add($"reused {employeeId}");
}
