using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Time registration through the SOAP codeunit <c>Zeiterfassung</c> (BC object "WGHN Time Reg Webservice"), like the HR tool.</summary>
public sealed partial class BcClient : IBcTimeClock
{
    private const string TimeClockCodeunit = "Zeiterfassung";

    /// <summary>BC books local time, so "today" is the day in Germany.</summary>
    private static readonly TimeZoneInfo BcTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    public async Task<(BcClockDay? Day, BcClockRejection? Rejection)> GetDayAsync(string personnelNumber, CancellationToken cancellationToken)
    {
        var today = Today();
        var statusCall = await CallTimeClockAsync("GetStatus", cancellationToken, ("employeeNo", personnelNumber), ("queryDate", today));
        if (statusCall.Rejection is { } refused)
        {
            return (null, refused);
        }

        var status = Parse<ClockStatusDto>(statusCall.Value);
        if (!status.Success)
        {
            return (null, Rejection(status.Message));
        }

        var entriesCall = await CallTimeClockAsync("GetTimeEntries", cancellationToken, ("employeeNo", personnelNumber), ("queryDate", today));
        if (entriesCall.Rejection is { } entriesRefused)
        {
            return (null, entriesRefused);
        }

        var entries = Parse<ClockEntriesDto>(entriesCall.Value);
        if (!entries.Success)
        {
            return (null, Rejection(entries.Message));
        }

        return (new BcClockDay(
            IsTrue(status.IsLoggedIn), IsTrue(status.IsTravelActive), IsTrue(status.HasWorkToday),
            [.. (entries.Entries ?? []).Select(e => new BcClockEntry(e.EntryTime ?? string.Empty, Blank(e.ExitTime), e.WorkLocation ?? string.Empty, e.IsTravelTime, e.IsOpen))]), null);
    }

    public async Task<BcClockRejection?> StampAsync(string personnelNumber, BcStampDirection direction, CancellationToken cancellationToken)
    {
        if (direction is BcStampDirection.Unknown || !Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        // Success is a plain greeting text; refusals are SOAP faults (AL Error).
        var call = await CallTimeClockAsync("RegisterTime", cancellationToken, ("employeeNo", personnelNumber), ("direction", direction.ToString()));
        return call.Rejection;
    }

    public async Task<BcClockRejection?> CommentAsync(string personnelNumber, string comment, CancellationToken cancellationToken)
    {
        var call = await CallTimeClockAsync("AddComment", cancellationToken, ("employeeNo", personnelNumber), ("entryDate", Today()), ("comment", comment));
        if (call.Rejection is { } refused)
        {
            return refused;
        }

        var answer = Parse<ClockAnswerDto>(call.Value);
        return answer.Success ? null : Rejection(answer.Message);
    }

    private string Today() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), BcTimeZone).DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>One SOAP call. The password parameter is sent empty: BC then does not check it (the person is already authenticated by us).</summary>
    private Task<(string Value, BcClockRejection? Rejection)> CallTimeClockAsync(
        string function, CancellationToken cancellationToken, params (string Name, string Value)[] parameters) =>
        CallCodeunitAsync(TimeClockCodeunit, function, cancellationToken, [.. parameters, ("password", string.Empty)]);

    private async Task<(string Value, BcClockRejection? Rejection)> CallCodeunitAsync(
        string codeunit, string function, CancellationToken cancellationToken, params (string Name, string Value)[] parameters)
    {
        var ns = $"urn:microsoft-dynamics-schemas/codeunit/{codeunit}";
        var body = string.Concat(parameters.Select(p => $"<{p.Item1}>{SecurityElement.Escape(p.Item2)}</{p.Item1}>"));
        var envelope =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
            + "<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body>"
            + $"<{function} xmlns=\"{ns}\">{body}</{function}></soap:Body></soap:Envelope>";

        using var request = new HttpRequestMessage(HttpMethod.Post, SoapUrl(codeunit)) { Content = new StringContent(envelope, Encoding.UTF8, "text/xml") };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{ns}:{function}\"");
        request.Options.Set(BcRateLimitingHandler.PriorityKey, BcPriority.High);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutRejectedException or BrokenCircuitException or HttpRequestException
                                       || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new BcTransientFailureException(ex is TimeoutRejectedException or TaskCanceledException ? "Timeout" : ex.GetType().Name);
        }

        using (response)
        {
            var (value, fault) = ReadSoap(await response.Content.ReadAsStringAsync(cancellationToken));

            // A refusal of BC is a fault with HTTP 500: it must be told apart from an outage before the status is judged.
            if (fault is not null && Rejection(fault, unknown: null) is { } rejection)
            {
                return (string.Empty, rejection);
            }

            if (!response.IsSuccessStatusCode)
            {
                var error = BcErrorClassifier.Classify((int)response.StatusCode, null);
                if (error.Kind == BcErrorKind.Transient)
                {
                    throw new BcTransientFailureException($"Http{(int)response.StatusCode}");
                }

                throw new BcTechnicalFailureException($"Http{(int)response.StatusCode}");
            }

            return fault is null && !string.IsNullOrWhiteSpace(value)
                ? (value, null)
                : throw new BcTechnicalFailureException(fault is null ? "BcEmptyResponse" : "BcSoapFault");
        }
    }

    private static (string? Value, string? Fault) ReadSoap(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var document = XDocument.Load(reader);
            var fault = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "faultstring")?.Value;
            return (document.Descendants().FirstOrDefault(e => e.Name.LocalName == "return_value")?.Value, fault);
        }
        catch (XmlException)
        {
            return (null, null);
        }
    }

    private static BcClockRejection Rejection(string? message) =>
        Rejection(message, unknown: null) ?? throw new BcTechnicalFailureException("BcUnknownRefusal");

    private static BcClockRejection? Rejection(string? message, BcClockRejection? unknown) => message switch
    {
        null => unknown,
        _ when message.Contains("PERMISSION_ERROR", StringComparison.Ordinal) => BcClockRejection.NotAllowed,
        _ when message.Contains("EMPLOYEE_ERROR", StringComparison.Ordinal) => BcClockRejection.UnknownPerson,
        _ when message.Contains("CONFIG_ERROR", StringComparison.Ordinal) => BcClockRejection.NoWorkLocation,
        _ when message.Contains("DATABASE_ERROR", StringComparison.Ordinal) => BcClockRejection.NotPossible,
        _ => unknown,
    };

    private static T Parse<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? throw new BcTechnicalFailureException("BcEmptyResponse");
        }
        catch (JsonException)
        {
            throw new BcTechnicalFailureException("BcInvalidResponse");
        }
    }

    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private sealed record ClockStatusDto(bool Success, string? Message, string? IsLoggedIn, string? IsTravelActive, string? HasWorkToday);

    private sealed record ClockEntriesDto(bool Success, string? Message, List<ClockEntryDto>? Entries);

    private sealed record ClockEntryDto(string? EntryTime, string? ExitTime, string? WorkLocation, bool IsTravelTime, bool IsOpen);

    private sealed record ClockAnswerDto(bool Success, string? Message);
}
