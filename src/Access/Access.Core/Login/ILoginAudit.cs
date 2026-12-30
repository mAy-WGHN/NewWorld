namespace Access.Core.Login;

/// <summary>Security relevant events of login and sessions. Only ids: never a PIN, token, name or personnel number.</summary>
public interface ILoginAudit
{
    /// <summary>Wrong credentials. <paramref name="employeeId"/> is null for an unknown personnel number or empty input.</summary>
    void LoginRefused(Guid? employeeId);

    /// <summary>Refused because of too many attempts: of the account (<c>true</c>) or of the client.</summary>
    void LoginLocked(bool account);

    /// <summary>BC could not be asked and the stored PIN was accepted.</summary>
    void OfflineLogin(Guid employeeId);

    /// <summary>BC could not be asked and there is no usable stored PIN.</summary>
    void LoginUnavailable(Guid employeeId);

    /// <summary>A refresh token was presented twice (theft or replay); all sessions of the person were ended.</summary>
    void RefreshTokenReused(Guid employeeId);
}
