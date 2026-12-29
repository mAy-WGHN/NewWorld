using System.Globalization;
using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;
using BcIntegration.Core.Vacation;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Own vacation through the SOAP codeunit <c>Zeiterfassung</c>, like the HR tool.</summary>
public sealed partial class BcClient : IBcVacationDesk
{
    public async Task<(BcOwnVacation? Vacation, BcVacationRefusal? Refusal)> GetOwnAsync(string personnelNumber, CancellationToken cancellationToken)
    {
        var balanceCall = await CallTimeClockAsync("GetVacationBalance", cancellationToken, ("employeeNo", personnelNumber));
        if (balanceCall.Rejection is { } refused)
        {
            return (null, AsVacation(refused));
        }

        var balance = Parse<OwnBalanceDto>(balanceCall.Value);
        if (!balance.Success)
        {
            return (null, VacationRefusal(balance.Message));
        }

        var requestsCall = await CallTimeClockAsync("GetMyVacationRequests", cancellationToken, ("employeeNo", personnelNumber));
        if (requestsCall.Rejection is { } requestsRefused)
        {
            return (null, AsVacation(requestsRefused));
        }

        // The list is a bare array; a refusal is an object with a message.
        if (!requestsCall.Value.TrimStart().StartsWith('['))
        {
            return (null, VacationRefusal(Parse<ClockAnswerDto>(requestsCall.Value).Message));
        }

        var requests = Parse<List<OwnRequestDto>>(requestsCall.Value)
            .Select(r => r is { DateFrom: { } from, DateTo: { } to, Status: { Length: > 0 } status }
                ? new BcOwnVacationRequest(from, to, r.Days, status, Blank(r.RejectionReason))
                : throw new BcTechnicalFailureException("BcInvalidResponse"));
        return (new BcOwnVacation(
            new BcVacationBalance(balance.VacationDays, balance.VacationCarried, balance.VacationCorrection, balance.VacationTaken, balance.VacationPending, balance.VacationRemaining),
            [.. requests]), null);
    }

    public async Task<BcVacationRefusal?> RequestAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var call = await CallTimeClockAsync("RequestVacation", cancellationToken,
            ("employeeNo", personnelNumber), ("startDate", Iso(from)), ("endDate", Iso(to)), ("vacationComment", string.Empty));
        if (call.Rejection is { } refused)
        {
            return AsVacation(refused);
        }

        var answer = Parse<ClockAnswerDto>(call.Value);
        return answer.Success ? null : VacationRefusal(answer.Message);
    }

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static BcVacationRefusal AsVacation(BcClockRejection rejection) =>
        rejection == BcClockRejection.UnknownPerson ? BcVacationRefusal.UnknownPerson : BcVacationRefusal.Refused;

    /// <summary>The vacation functions answer with German sentences instead of codes.</summary>
    private static BcVacationRefusal VacationRefusal(string? message) => message switch
    {
        null => BcVacationRefusal.Refused,
        _ when message.Contains("nicht gefunden", StringComparison.Ordinal) => BcVacationRefusal.UnknownPerson,
        _ when message.Contains("nicht aktiv", StringComparison.Ordinal) => BcVacationRefusal.NotActive,
        _ when message.Contains("Keine Arbeitstage", StringComparison.Ordinal) => BcVacationRefusal.NoWorkdays,
        _ when message.Contains("datum", StringComparison.OrdinalIgnoreCase) => BcVacationRefusal.InvalidPeriod,
        _ => BcVacationRefusal.Refused,
    };

    private sealed record OwnBalanceDto(
        bool Success, string? Message, decimal VacationDays, decimal VacationCarried, decimal VacationCorrection,
        decimal VacationTaken, decimal VacationPending, decimal VacationRemaining);

    private sealed record OwnRequestDto(DateOnly? DateFrom, DateOnly? DateTo, decimal Days, string? Status, string? RejectionReason);
}
