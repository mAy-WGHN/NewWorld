namespace BcIntegration.Api;

/// <summary>App roles of callers (service-to-service only; BC Integration has no endpoints for frontends).</summary>
public static class BcIntegrationRoles
{
    /// <summary>Release of an employee's data erasure (for now triggered manually by an operator).</summary>
    public const string EmployeeErasureRequest = "BcIntegration.EmployeeErasure.Request";

    /// <summary>Check of personnel number and PIN for the login (called by Access only).</summary>
    public const string PinVerify = "BcIntegration.Pin.Verify";

    /// <summary>Reading the raw time stamps of a person (monthly overview; called by Workforce once its endpoint exists).</summary>
    public const string TimeEntriesRead = "BcIntegration.TimeEntries.Read";

    /// <summary>Reading vacation accounts and absence requests of a person (BC leads these data; called by Workforce).</summary>
    public const string VacationRead = "BcIntegration.Vacation.Read";

    /// <summary>Stamping for a person (status, stamp, comment): writes time records in BC. Called by Workforce only.</summary>
    public const string TimeClockUse = "BcIntegration.TimeClock.Use";

    /// <summary>Own vacation account and requests, and filing a request. Callers: Workforce.</summary>
    public const string VacationUse = "BcIntegration.Vacation.Use";

    public static readonly IReadOnlyList<string> All = [EmployeeErasureRequest, PinVerify, TimeEntriesRead, VacationRead, TimeClockUse, VacationUse];
}
