using System.Security.Claims;

namespace Shared.Authorization;

/// <summary>Who is signed in and what that person reaches: the one place every service reads both from.</summary>
public static class CurrentPerson
{
    /// <summary>The signed-in person, or <c>null</c> for an anonymous caller or a calling service.</summary>
    public static Guid? EmployeeId(this ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : null;

    /// <summary>Like <see cref="EmployeeId"/> for endpoints that require a signed-in person; <see cref="Guid.Empty"/> matches nobody.</summary>
    public static Guid EmployeeIdOrEmpty(this ClaimsPrincipal user) => user.EmployeeId() ?? Guid.Empty;

    /// <summary>The reach of a privilege as the local permission copy knows it, or <c>null</c> without the privilege.</summary>
    public static PrivilegeReach? ReachOf(this IPermissionCache cache, Guid employeeId, string privilege) =>
        employeeId != Guid.Empty && cache.TryGet(employeeId, out var snapshot) && snapshot is not null && snapshot.Privileges.TryGetValue(privilege, out var reach)
            ? reach
            : null;
}
