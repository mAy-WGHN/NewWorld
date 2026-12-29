using System.Globalization;
using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>
/// Paid hours per day: <c>GetMonthPay</c> of the web service <c>WGHNPortalTime</c> (extension "WGHN Inventur API"). BC calculates,
/// nothing is calculated here.
/// </summary>
public sealed partial class BcClient : IBcPayMonthSource
{
    private const string PortalTimeCodeunit = "WGHNPortalTime";

    public async Task<(BcPayMonth? Month, BcPayRefusal? Refusal)> GetPayMonthAsync(string personnelNumber, DateOnly month, CancellationToken cancellationToken)
    {
        var call = await CallCodeunitAsync(PortalTimeCodeunit, "GetMonthPay", cancellationToken,
            ("employeeNo", personnelNumber), ("monthDate", month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        if (call.Rejection == BcClockRejection.UnknownPerson)
        {
            return (null, BcPayRefusal.UnknownPerson);
        }

        var answer = Parse<PayMonthDto>(call.Value);
        if (!answer.Success)
        {
            return answer.Message switch
            {
                { } m when m.Contains("NO_SALARY_PERIOD", StringComparison.Ordinal) => (null, BcPayRefusal.NoSalaryPeriod),
                { } m when m.Contains("EMPLOYEE_ERROR", StringComparison.Ordinal) => (null, BcPayRefusal.UnknownPerson),
                _ => throw new BcTechnicalFailureException("BcUnknownRefusal"),
            };
        }

        return answer is { From: { } from, To: { } to }
            ? (new BcPayMonth(from, to, [.. (answer.Days ?? []).Select(d => d with { AbsenceType = Blank(d.AbsenceType), Hint = Blank(d.Hint) })]), null)
            : throw new BcTechnicalFailureException("BcInvalidResponse");
    }

    private sealed record PayMonthDto(bool Success, string? Message, DateOnly? From, DateOnly? To, List<BcPayDay>? Days);
}
