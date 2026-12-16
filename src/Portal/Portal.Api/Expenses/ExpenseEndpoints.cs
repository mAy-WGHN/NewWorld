using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Core;
using Portal.Core.ChangeCounts;
using Portal.Core.Expenses;
using Portal.Core.Logbook;
using Portal.Core.Xlsx;
using Portal.Infrastructure;
using Portal.Infrastructure.Expenses;
using Shared.Authorization;

namespace Portal.Api.Expenses;

public sealed record ExpenseOptionDto(Guid Id, string Name, bool Active, int SortOrder);

/// <summary>What the form offers: the active kinds of expense and currencies, and today's date (the latest day an expense may have).</summary>
public sealed record ExpenseFormDto(DateOnly Today, IReadOnlyList<ExpenseOptionDto> Categories, IReadOnlyList<ExpenseOptionDto> Currencies);

/// <summary>The lists for the maintenance, inactive entries included.</summary>
public sealed record ExpenseListsDto(IReadOnlyList<ExpenseOptionDto> Categories, IReadOnlyList<ExpenseOptionDto> Currencies);

public sealed record ExpenseEntryDto(Guid Id, DateOnly Date, string Description, Guid CategoryId, string Category, decimal Amount, Guid CurrencyId, string Currency, DateTimeOffset CreatedAt);

public sealed record ExpenseTotalDto(string Currency, decimal Total, int Count);

/// <summary>The statement of one month: the entries (newest day last) and the sums per currency.</summary>
public sealed record ExpenseMonthDto(string Month, string MonthName, IReadOnlyList<ExpenseEntryDto> Items, IReadOnlyList<ExpenseTotalDto> Totals);

/// <summary>One person in the statistic; the cost center is kept by the Head Office and seen only here (the accounting), never by the person.</summary>
public sealed record ExpensePersonDto(Guid EmployeeId, string Name, string PersonnelNumber, string? CostCenter, int Count, IReadOnlyList<ExpenseTotalDto> Totals);

/// <summary>A person who may enter expenses with the cost center the Head Office keeps for them (maintenance under Verwalten).</summary>
public sealed record ExpenseCostCenterDto(Guid EmployeeId, string Name, string PersonnelNumber, string? CostCenter);

public sealed record UpdateCostCenterRequest(string? CostCenter);

/// <summary>The statistic of a month: every person with expenses and the sums per currency, and the sums of all.</summary>
public sealed record ExpenseStatisticsDto(string Month, string MonthName, IReadOnlyList<ExpensePersonDto> People, IReadOnlyList<ExpenseTotalDto> Totals);

public sealed record CreateExpenseRequest(DateOnly? Date, string? Description, Guid? CategoryId, decimal? Amount, Guid? CurrencyId);

public sealed record CreateExpenseOptionRequest(string? Name);

/// <summary>Renaming and/or (de)activating; what is left out stays.</summary>
public sealed record UpdateExpenseOptionRequest(string? Name, bool? Active);

/// <summary>
/// The Spesenabrechnung (decision 68). People with <c>expense:submit</c> (not everybody: relief staff, district leaders …) enter their expenses; each person sees and
/// exports only their own, the month is added up per currency and available as a PDF. The kinds of expense and the currencies are lists the Head Office maintains under
/// Verwalten (<c>expense:manage-lists</c>; entries are only deactivated). Class 2 for the content (descriptions), so nothing of it goes on the bus.
/// </summary>
public static class ExpenseEndpoints
{
    public static WebApplication MapExpenseEndpoints(this WebApplication app)
    {
        var submit = AppPolicies.Privilege(PortalPrivileges.ExpenseSubmit);
        var manage = AppPolicies.Privilege(PortalPrivileges.ExpenseManageLists);
        var read = AppPolicies.Privilege(PortalPrivileges.ExpenseReadStatistics);

        app.MapGet("/api/expenses/form", async (PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var active = await db.ExpenseOptions.AsNoTracking().Where(o => o.IsActive).ToListAsync(ct);
                return Answer.Ok(new ExpenseFormDto(Today(options, clock), Options(active, ExpenseOptionKind.Category), Options(active, ExpenseOptionKind.Currency)));
            })
            .RequireAuthorization(submit);

        app.MapGet("/api/expenses", async (string? month, ClaimsPrincipal user, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var first = ParseMonth(month, options, clock);
                return Answer.Ok(await MonthAsync(first, Me(user), db, ct));
            })
            .RequireAuthorization(submit);

        app.MapPost("/api/expenses", async (CreateExpenseRequest request, ClaimsPrincipal user, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var problems = ExpenseRules.Validate(request.Date, Today(options, clock), request.Description, request.CategoryId, request.Amount, request.CurrencyId)
                    .Select(p => new ApiError(p.Field, p.Message)).ToList();
                if (problems.Count > 0)
                {
                    throw ApiException.Validation(problems);
                }

                // only active entries of the right list can be chosen
                var category = await db.ExpenseOptions.AsNoTracking().FirstOrDefaultAsync(o => o.Id == request.CategoryId && o.Kind == ExpenseOptionKind.Category && o.IsActive, ct)
                    ?? throw ApiException.Validation("categoryId", "Diese Art der Ausgabe gibt es nicht (mehr). Bitte eine andere wählen.");
                var currency = await db.ExpenseOptions.AsNoTracking().FirstOrDefaultAsync(o => o.Id == request.CurrencyId && o.Kind == ExpenseOptionKind.Currency && o.IsActive, ct)
                    ?? throw ApiException.Validation("currencyId", "Diese Währung gibt es nicht (mehr). Bitte eine andere wählen.");

                var entry = new ExpenseEntryRecord
                {
                    EmployeeId = Me(user),
                    Date = request.Date!.Value,
                    Description = request.Description!.Trim(),
                    CategoryId = category.Id,
                    Amount = request.Amount!.Value,
                    CurrencyId = currency.Id,
                    CreatedAt = clock.GetUtcNow(),
                };
                db.ExpenseEntries.Add(entry);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new ExpenseEntryDto(entry.Id, entry.Date, entry.Description, category.Id, category.Name, entry.Amount, currency.Id, currency.Name, entry.CreatedAt));
            })
            .RequireAuthorization(submit);

        // Only the own entries; somebody else's entry is "not found", never "forbidden".
        app.MapDelete("/api/expenses/{id:guid}", async (Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
            {
                var me = Me(user);
                var entry = await db.ExpenseEntries.FirstOrDefaultAsync(e => e.Id == id && e.EmployeeId == me, ct) ?? throw ApiException.NotFound();
                db.ExpenseEntries.Remove(entry);
                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(submit);

        app.MapGet("/api/expenses/report", async (string? month, ClaimsPrincipal user, PortalDbContext db, LogbookOptions options, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                var first = ParseMonth(month, options, clock);
                var me = Me(user);
                var statement = await MonthAsync(first, me, db, ct);
                var person = await db.People.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => new { p.Name, p.PersonnelNumber }).FirstOrDefaultAsync(ct);
                var order = (await db.ExpenseOptions.AsNoTracking().Where(o => o.Kind == ExpenseOptionKind.Currency).OrderBy(o => o.SortOrder).ThenBy(o => o.Name).ToListAsync(ct)).Select(o => o.Name).ToList();
                var lines = statement.Items.Select(i => new ExpenseLine(i.Id, i.Date, i.Description, i.Category, i.Amount, i.Currency)).ToList();
                var bytes = ExpenseReport.Build(first, person?.Name ?? string.Empty, person?.PersonnelNumber ?? string.Empty, clock.GetUtcNow(), lines, order);
                var fileName = $"spesenabrechnung-{ExpenseRules.FormatMonth(first)}.pdf";
                http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = fileName, FileName = fileName }.ToString();
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.File(bytes, "application/pdf");
            })
            .RequireAuthorization(submit);

        // ------------------------------------------------------------------ the statistic (Statistik > Spesen, for the finance and payroll accounting)
        app.MapGet("/api/expenses/statistics", async (string? month, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var first = ParseMonth(month, options, clock);
                var next = first.AddMonths(1);
                var rows = await db.ExpenseEntries.AsNoTracking().Where(e => e.Date >= first && e.Date < next).ToListAsync(ct);
                var ids = rows.Select(e => e.EmployeeId).Distinct().ToList();
                var people = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, ct);
                var lists = await db.ExpenseOptions.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
                var costCenters = await db.ExpenseCostCenters.AsNoTracking().Where(c => ids.Contains(c.EmployeeId)).ToDictionaryAsync(c => c.EmployeeId, c => c.CostCenter, ct);
                var order = CurrencyOrder(lists.Values);
                var entries = rows.Select(e => (
                    e.EmployeeId,
                    people.TryGetValue(e.EmployeeId, out var p) ? p.Name : string.Empty,
                    people.TryGetValue(e.EmployeeId, out var q) ? q.PersonnelNumber : string.Empty,
                    Line(e, lists))).ToList();
                var perPerson = ExpenseRules.PerPerson(entries, order);
                return Answer.Ok(new ExpenseStatisticsDto(
                    ExpenseRules.FormatMonth(first), ExpenseReport.MonthName(first),
                    [.. perPerson.Select(r => new ExpensePersonDto(r.EmployeeId, r.Name, r.PersonnelNumber, costCenters.GetValueOrDefault(r.EmployeeId), r.Count, [.. r.Totals.Select(t => new ExpenseTotalDto(t.Currency, t.Total, t.Count))]))],
                    [.. ExpenseRules.Totals(entries.Select(x => x.Item4), order).Select(t => new ExpenseTotalDto(t.Currency, t.Total, t.Count))]));
            })
            .RequireAuthorization(read);

        app.MapGet("/api/expenses/statistics/{employeeId:guid}/report", async (Guid employeeId, string? month, PortalDbContext db, LogbookOptions options, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                var first = ParseMonth(month, options, clock);
                var s = await StatementAsync(employeeId, first, db, ct);
                var bytes = ExpenseReport.Build(first, s.Name, s.PersonnelNumber, clock.GetUtcNow(), s.Lines, s.CurrencyOrder, s.CostCenter);
                return File(http, bytes, "application/pdf", $"spesenabrechnung-{FileKey(s.PersonnelNumber)}-{ExpenseRules.FormatMonth(first)}.pdf");
            })
            .RequireAuthorization(read);

        app.MapGet("/api/expenses/statistics/{employeeId:guid}/export", async (Guid employeeId, string? month, PortalDbContext db, LogbookOptions options, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                var first = ParseMonth(month, options, clock);
                var s = await StatementAsync(employeeId, first, db, ct);
                var bytes = ExpenseWorkbook.Build(first, s.Name, s.PersonnelNumber, clock.GetUtcNow(), s.Lines, s.CategoryOrder, s.CurrencyOrder, s.CostCenter);
                return File(http, bytes, SimpleXlsx.ContentType, $"spesenabrechnung-{FileKey(s.PersonnelNumber)}-{ExpenseRules.FormatMonth(first)}.xlsx");
            })
            .RequireAuthorization(read);

        // ------------------------------------------------------------------ the lists (Verwalten)
        app.MapGet("/api/expense-lists", async (PortalDbContext db, CancellationToken ct) =>
            {
                var all = await db.ExpenseOptions.AsNoTracking().ToListAsync(ct);
                return Answer.Ok(new ExpenseListsDto(Options(all, ExpenseOptionKind.Category), Options(all, ExpenseOptionKind.Currency)));
            })
            .RequireAuthorization(manage);

        app.MapPost("/api/expense-lists/{kind}", async (string kind, CreateExpenseOptionRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var which = KindOf(kind);
                var name = CleanName(request.Name, which);
                await EnsureUniqueAsync(db, which, name, except: null, ct);
                var last = await db.ExpenseOptions.Where(o => o.Kind == which).MaxAsync(o => (int?)o.SortOrder, ct) ?? 0;
                var option = new ExpenseOptionRecord { Kind = which, Name = name, SortOrder = last + 1 };
                db.ExpenseOptions.Add(option);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new ExpenseOptionDto(option.Id, option.Name, option.IsActive, option.SortOrder));
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/expense-lists/{kind}/{id:guid}", async (string kind, Guid id, UpdateExpenseOptionRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var which = KindOf(kind);
                var option = await db.ExpenseOptions.FirstOrDefaultAsync(o => o.Id == id && o.Kind == which, ct) ?? throw ApiException.NotFound();
                if (request.Name is not null)
                {
                    var name = CleanName(request.Name, which);
                    await EnsureUniqueAsync(db, which, name, except: id, ct);
                    option.Name = name;
                }

                if (request.Active is { } active)
                {
                    option.IsActive = active;
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(new ExpenseOptionDto(option.Id, option.Name, option.IsActive, option.SortOrder));
            })
            .RequireAuthorization(manage);

        // ------------------------------------------------------------------ the cost centers (Verwalten): only for the accounting's statistic, never shown to the person
        app.MapGet("/api/expense-cost-centers", async (IPermissionCache permissions, PortalDbContext db, CancellationToken ct) =>
            {
                var holders = HoldersOfSubmit(permissions);
                var people = await db.People.AsNoTracking().Where(p => holders.Contains(p.EmployeeId)).Select(p => new { p.EmployeeId, p.Name, p.PersonnelNumber }).ToListAsync(ct);
                var costCenters = await db.ExpenseCostCenters.AsNoTracking().Where(c => holders.Contains(c.EmployeeId)).ToDictionaryAsync(c => c.EmployeeId, c => c.CostCenter, ct);
                return Answer.Ok(people.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.PersonnelNumber, StringComparer.Ordinal)
                    .Select(p => new ExpenseCostCenterDto(p.EmployeeId, p.Name, p.PersonnelNumber, costCenters.GetValueOrDefault(p.EmployeeId))).ToList());
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/expense-cost-centers/{employeeId:guid}", async (Guid employeeId, UpdateCostCenterRequest request, IPermissionCache permissions, PortalDbContext db, CancellationToken ct) =>
            {
                var person = await db.People.AsNoTracking().Where(p => p.EmployeeId == employeeId).Select(p => new { p.Name, p.PersonnelNumber }).FirstOrDefaultAsync(ct);
                if (person is null || !HoldersOfSubmit(permissions).Contains(employeeId))
                {
                    throw ApiException.NotFound(); // only people who may enter expenses have a cost center
                }

                if (ExpenseRules.CleanCostCenter(request.CostCenter, out var clean) is { } problem)
                {
                    var validator = new Validator();
                    validator.Add(problem.Field, problem.Message);
                    validator.ThrowIfInvalid();
                }

                var record = await db.ExpenseCostCenters.FirstOrDefaultAsync(c => c.EmployeeId == employeeId, ct);
                if (clean is null)
                {
                    if (record is not null)
                    {
                        db.ExpenseCostCenters.Remove(record);
                    }
                }
                else if (record is null)
                {
                    db.ExpenseCostCenters.Add(new ExpenseCostCenterRecord { EmployeeId = employeeId, CostCenter = clean });
                }
                else
                {
                    record.CostCenter = clean;
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(new ExpenseCostCenterDto(employeeId, person.Name, person.PersonnelNumber, clean));
            })
            .RequireAuthorization(manage);

        return app;
    }

    private static HashSet<Guid> HoldersOfSubmit(IPermissionCache permissions) =>
        [.. permissions.All().Where(s => s.Privileges.ContainsKey(PortalPrivileges.ExpenseSubmit)).Select(s => s.EmployeeId)];

    private static IResult File(HttpContext http, byte[] bytes, string contentType, string fileName)
    {
        http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = fileName, FileName = fileName }.ToString();
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.File(bytes, contentType);
    }

    /// <summary>Only letters and digits of the personnel number for a file name; "mitarbeiter" when there is none.</summary>
    private static string FileKey(string personnelNumber)
    {
        var key = new string([.. personnelNumber.Where(char.IsAsciiLetterOrDigit)]);
        return key.Length == 0 ? "mitarbeiter" : key;
    }

    private static IReadOnlyList<string> CurrencyOrder(IEnumerable<ExpenseOptionRecord> all) =>
        [.. all.Where(o => o.Kind == ExpenseOptionKind.Currency).OrderBy(o => o.SortOrder).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(o => o.Name)];

    private static ExpenseLine Line(ExpenseEntryRecord e, Dictionary<Guid, ExpenseOptionRecord> options) =>
        new(e.Id, e.Date, e.Description, options.TryGetValue(e.CategoryId, out var c) ? c.Name : string.Empty, e.Amount, options.TryGetValue(e.CurrencyId, out var u) ? u.Name : string.Empty);

    private sealed record Statement(string Name, string PersonnelNumber, IReadOnlyList<ExpenseLine> Lines, IReadOnlyList<string> CategoryOrder, IReadOnlyList<string> CurrencyOrder, string? CostCenter);

    /// <summary>The month of any person for the accounting; a person who is unknown and has no expenses is "not found".</summary>
    private static async Task<Statement> StatementAsync(Guid employeeId, DateOnly first, PortalDbContext db, CancellationToken ct)
    {
        var next = first.AddMonths(1);
        var rows = await db.ExpenseEntries.AsNoTracking().Where(e => e.EmployeeId == employeeId && e.Date >= first && e.Date < next).ToListAsync(ct);
        var person = await db.People.AsNoTracking().Where(p => p.EmployeeId == employeeId).Select(p => new { p.Name, p.PersonnelNumber }).FirstOrDefaultAsync(ct);
        if (person is null && rows.Count == 0)
        {
            throw ApiException.NotFound();
        }

        var options = await db.ExpenseOptions.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        var categories = options.Values.Where(o => o.Kind == ExpenseOptionKind.Category).OrderBy(o => o.SortOrder).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(o => o.Name).ToList();
        return new Statement(person?.Name ?? string.Empty, person?.PersonnelNumber ?? string.Empty, [.. rows.Select(e => Line(e, options))], categories, CurrencyOrder(options.Values), await db.ExpenseCostCenters.AsNoTracking().Where(c => c.EmployeeId == employeeId).Select(c => c.CostCenter).FirstOrDefaultAsync(ct));
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static DateOnly Today(LogbookOptions options, TimeProvider clock) => ChangeCountRules.DayOf(clock.GetUtcNow(), options.Zone);

    private static DateOnly ParseMonth(string? month, LogbookOptions options, TimeProvider clock) =>
        ExpenseRules.ParseMonth(month, Today(options, clock)) ?? throw ApiException.Validation("month", "Bitte einen Monat im Format JJJJ-MM angeben, der schon begonnen hat.");

    private static IReadOnlyList<ExpenseOptionDto> Options(IEnumerable<ExpenseOptionRecord> all, ExpenseOptionKind kind) =>
        [.. all.Where(o => o.Kind == kind).OrderBy(o => o.SortOrder).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(o => new ExpenseOptionDto(o.Id, o.Name, o.IsActive, o.SortOrder))];

    private static ExpenseOptionKind KindOf(string kind) => kind switch
    {
        ExpenseRules.CategoryKind => ExpenseOptionKind.Category,
        ExpenseRules.CurrencyKind => ExpenseOptionKind.Currency,
        _ => throw ApiException.NotFound(),
    };

    /// <summary>A trimmed name; a currency is written in capitals (EUR, CHF). Empty or too long is refused.</summary>
    private static string CleanName(string? name, ExpenseOptionKind kind)
    {
        var validator = new Validator();
        validator.RequiredText("name", name, ExpenseRules.MaxNameLength);
        validator.ThrowIfInvalid();
        var trimmed = name!.Trim();
        return kind == ExpenseOptionKind.Currency ? trimmed.ToUpperInvariant() : trimmed;
    }

    private static async Task EnsureUniqueAsync(PortalDbContext db, ExpenseOptionKind kind, string name, Guid? except, CancellationToken ct)
    {
        // a short list: compared in memory, case-insensitive (deactivated entries count)
        var names = await db.ExpenseOptions.AsNoTracking().Where(o => o.Kind == kind && o.Id != except).Select(o => o.Name).ToListAsync(ct);
        if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("Diesen Namen gibt es in der Liste schon.");
        }
    }

    private static async Task<ExpenseMonthDto> MonthAsync(DateOnly first, Guid employee, PortalDbContext db, CancellationToken ct)
    {
        var next = first.AddMonths(1);
        var rows = await db.ExpenseEntries.AsNoTracking().Where(e => e.EmployeeId == employee && e.Date >= first && e.Date < next).OrderBy(e => e.Date).ThenBy(e => e.CreatedAt).ToListAsync(ct);
        var options = await db.ExpenseOptions.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        var items = rows.Select(e => new ExpenseEntryDto(
            e.Id, e.Date, e.Description, e.CategoryId, options.TryGetValue(e.CategoryId, out var c) ? c.Name : string.Empty, e.Amount, e.CurrencyId, options.TryGetValue(e.CurrencyId, out var u) ? u.Name : string.Empty, e.CreatedAt)).ToList();
        var order = options.Values.Where(o => o.Kind == ExpenseOptionKind.Currency).OrderBy(o => o.SortOrder).ThenBy(o => o.Name).Select(o => o.Name).ToList();
        var totals = ExpenseRules.Totals(items.Select(i => new ExpenseLine(i.Id, i.Date, i.Description, i.Category, i.Amount, i.Currency)), order);
        return new ExpenseMonthDto(ExpenseRules.FormatMonth(first), ExpenseReport.MonthName(first), items, [.. totals.Select(t => new ExpenseTotalDto(t.Currency, t.Total, t.Count))]);
    }
}
