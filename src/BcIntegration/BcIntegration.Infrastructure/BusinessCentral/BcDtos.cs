using System.Text.Json.Serialization;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>OData collection page (<c>value</c> plus <c>@odata.nextLink</c> for pagination).</summary>
internal sealed record ODataPage<T>(
    [property: JsonPropertyName("value")] IReadOnlyList<T> Value,
    [property: JsonPropertyName("@odata.nextLink")] Uri? NextLink);

/// <summary>
/// Employee of the BC API. Standard API v2.0 fields: id, number, displayName, employmentDate, terminationDate,
/// lastModifiedDateTime. TODO(BC-Modell): storeNumber, positionCode, employmentType, contractedHoursPerWeek are assumed
/// fields of a custom API page; the standard API does not provide them.
/// </summary>
internal sealed record BcEmployeeDto(
    Guid Id,
    string Number,
    string DisplayName,
    DateOnly? EmploymentDate,
    DateOnly? TerminationDate,
    DateTimeOffset LastModifiedDateTime,
    string? StoreNumber,
    string? PositionCode,
    string? EmploymentType,
    decimal? ContractedHoursPerWeek);

/// <summary>LSC store. TODO(BC-Modell): all fields assumed (custom API page); opening hours not yet mapped.</summary>
internal sealed record BcStoreDto(
    Guid Id,
    string Number,
    string Name,
    string? Address,
    string? PostalCode,
    string? City,
    bool? Closed,
    DateTimeOffset LastModifiedDateTime);

/// <summary>Staff employee (extension page 50403 <c>staffEmployees</c>). Stamps are booked under <c>timeEntryId</c> if it is maintained, otherwise under <c>no</c>.</summary>
internal sealed record BcStaffEmployeeDto(string No, string? TimeEntryId);

/// <summary>Time stamp (extension page 50402 <c>timeEntries</c>). BC sends 0001-01-01 for an empty exit date.</summary>
internal sealed record BcTimeEntryDto(
    string WorkLocation,
    DateOnly EntryDate,
    TimeOnly EntryTime,
    DateOnly? ExitDate,
    TimeOnly? ExitTime,
    decimal NoOfHours,
    bool TravelTime,
    bool AutoClosed,
    string? EntryStatus,
    bool TestEntry);

/// <summary>Vacation account (planned extension page <c>vacationAccounts</c>).</summary>
internal sealed record BcVacationAccountDto(
    DateOnly ValidFrom,
    DateOnly ValidTo,
    decimal VacationDays,
    decimal CarriedForward,
    decimal Correction,
    decimal Taken,
    decimal Pending,
    decimal Remaining);

/// <summary>Absence entry (planned extension page <c>vacationRequests</c>). BC sends 0001-01-01 for empty dates and an empty string for no reason.</summary>
internal sealed record BcVacationRequestDto(
    string? AbsenceType,
    DateOnly DateFrom,
    DateOnly DateTo,
    decimal VacationDays,
    bool Confirmed,
    string? ApprovalStatus,
    string? RejectionReason,
    DateTimeOffset? RequestedDateTime);

/// <summary>Employee absence. TODO(BC-Modell): all fields assumed (custom API page with external ID and version).</summary>
internal sealed record BcAbsenceDto(
    Guid Id,
    [property: JsonPropertyName("@odata.etag")] string? ETag,
    Guid ExternalId,
    string EmployeeNumber,
    DateOnly FromDate,
    DateOnly? ToDate,
    string CauseOfAbsenceCode,
    string Status,
    long ExternalVersion);

/// <summary>Body of a write; same assumptions as <see cref="BcAbsenceDto"/>.</summary>
internal sealed record BcAbsenceWriteDto(
    Guid ExternalId,
    string EmployeeNumber,
    DateOnly FromDate,
    DateOnly? ToDate,
    string CauseOfAbsenceCode,
    string Status,
    long ExternalVersion);

/// <summary>BC error body <c>{"error":{"code":...,"message":...}}</c>. Only the code is read; the message may contain data.</summary>
internal sealed record BcErrorDto([property: JsonPropertyName("error")] BcErrorDetail? Error);

internal sealed record BcErrorDetail([property: JsonPropertyName("code")] string? Code);

/// <summary>JSON in <c>return_value</c> of <c>Zeiterfassung.GetStatus</c>; only these two fields are read (the answer has more, e.g. the status of the day).</summary>
internal sealed record BcGetStatusDto(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("employeeName")] string? EmployeeName);

internal sealed record BcPinVerifyResponse(bool Authenticated, string? EmployeeName);
