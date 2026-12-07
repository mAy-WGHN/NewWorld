using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Core;
using Portal.Core.Faqs;
using Portal.Core.Logbook;
using Portal.Core.News;
using Portal.Infrastructure;
using Portal.Infrastructure.News;
using Shared.Authorization;

namespace Portal.Api.News;

/// <summary>A post of the courier as it is shown; <c>Read</c> is about the signed-in person, <c>CanEdit</c> whether they may change it.</summary>
public sealed record NewsPostDto(
    Guid Id, string Title, JsonNode? Content, string Scope, DateOnly PeriodStart, DateOnly PeriodEnd, bool Important, string Status, string AuthorName,
    DateTimeOffset? PublishedAt, DateTimeOffset UpdatedAt, bool Read, bool CanEdit);

/// <summary>The posts of one period (<c>Begun</c> false: the period lies in the future, nothing is shown yet).</summary>
public sealed record NewsPeriodDto(string Scope, DateOnly Start, DateOnly End, bool Begun, IReadOnlyList<NewsPostDto> Posts);

public sealed record NewsUnreadDto(int Day, int Week, int Month, int Total);

public sealed record SaveNewsRequest(string? Title, JsonNode? Content, string? Scope, DateOnly? Date, bool? Important);

/// <summary><c>Confirmed</c> must be true: the same question the screen asks ("Wirklich an alle freigeben?"). <c>Notify</c> tells everybody (without content).</summary>
public sealed record PublishNewsRequest(bool? Confirmed, bool? Notify);

public sealed record ReadNewsRequest(List<Guid>? Ids);

/// <summary>One person in the confirmation list of an important post: <c>AcknowledgedAt</c> is the "Verstanden", <c>ReadAt</c> when they only saw it (both null: neither).</summary>
public sealed record NewsAcknowledgementDto(Guid EmployeeId, string Name, string PersonnelNumber, string? Store, DateTimeOffset? AcknowledgedAt, DateTimeOffset? ReadAt);

/// <summary>An important post in the statistics: how many of the expected people have confirmed it.</summary>
public sealed record NewsStatisticItemDto(Guid Id, string Title, string Scope, DateOnly PeriodStart, DateOnly PeriodEnd, DateTimeOffset? PublishedAt, string AuthorName, int Total, int Acknowledged);

public sealed record NewsAcknowledgementsDto(Guid PostId, string Title, DateTimeOffset? PublishedAt, int Total, int Acknowledged, IReadOnlyList<NewsAcknowledgementDto> People);

/// <summary>
/// The courier (decision 55): posts of the Head Office for the day, the week or the month. Everybody with <c>news:read-own</c> reads what is released and whose period
/// has begun; <c>news:write</c> writes, changes and releases the own posts (a confirmation, no second person); <c>news:manage</c> may change and delete all.
/// </summary>
public static class NewsEndpoints
{
    public static WebApplication MapNewsEndpoints(this WebApplication app)
    {
        var read = AppPolicies.Privilege(PortalPrivileges.NewsReadOwn);
        var write = AppPolicies.Privilege(PortalPrivileges.NewsWrite);

        // ---- reading
        app.MapGet("/api/news", async (string? scope, DateOnly? date, ClaimsPrincipal user, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var kind = NewsPeriods.Parse(scope) ?? throw ApiException.Validation("scope", "Bitte Tag, Woche oder Monat angeben.");
                var today = Today(clock, options);
                var start = NewsPeriods.Start(kind, date ?? today);
                var end = NewsPeriods.End(kind, start);
                if (!NewsPeriods.HasBegun(start, today))
                {
                    return Answer.Ok(new NewsPeriodDto(kind.ToString().ToLowerInvariant(), start, end, false, []));
                }

                var me = Me(user);
                var rows = await db.NewsPosts.AsNoTracking().Where(p => p.Status == NewsStatus.Published && p.Scope == kind && p.PeriodStart == start).ToListAsync(ct);
                rows = [.. rows.OrderByDescending(p => p.Important).ThenByDescending(p => p.PublishedAt).ThenByDescending(p => p.CreatedAt)];
                var ids = rows.Select(p => p.Id).ToList();
                // For an important post "read" means confirmed ("Verstanden"): seeing it in the courier does not take the signal away.
                var reads = await db.NewsReads.AsNoTracking().Where(r => r.EmployeeId == me && ids.Contains(r.PostId)).Select(r => new { r.PostId, r.AcknowledgedAt }).ToListAsync(ct);
                var important = rows.Where(p => p.Important).Select(p => p.Id).ToHashSet();
                var seen = reads.Where(r => !important.Contains(r.PostId) || r.AcknowledgedAt is not null).Select(r => r.PostId).ToHashSet();
                var names = await NamesAsync(rows, db, ct);
                return Answer.Ok(new NewsPeriodDto(kind.ToString().ToLowerInvariant(), start, end, true, [.. rows.Select(p => ToDto(p, names, seen.Contains(p.Id), false))]));
            })
            .RequireAuthorization(read);

        // The unread posts of the periods that are running now (the marks in the navigation and on the start page).
        app.MapGet("/api/news/unread", async (ClaimsPrincipal user, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var today = Today(clock, options);
                var day = await UnreadAsync(db, me, NewsScope.Day, today, ct);
                var week = await UnreadAsync(db, me, NewsScope.Week, NewsPeriods.Start(NewsScope.Week, today), ct);
                var month = await UnreadAsync(db, me, NewsScope.Month, NewsPeriods.Start(NewsScope.Month, today), ct);
                return Answer.Ok(new NewsUnreadDto(day, week, month, day + week + month));
            })
            .RequireAuthorization(read);

        app.MapPost("/api/news/read", async (ReadNewsRequest request, ClaimsPrincipal user, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var ids = (request.Ids ?? []).Distinct().Take(200).ToList();
                var today = Today(clock, options);
                var shown = await db.NewsPosts.AsNoTracking().Where(p => ids.Contains(p.Id) && p.Status == NewsStatus.Published && p.PeriodStart <= today).Select(p => p.Id).ToListAsync(ct);
                var known = (await db.NewsReads.AsNoTracking().Where(r => r.EmployeeId == me && shown.Contains(r.PostId)).Select(r => r.PostId).ToListAsync(ct)).ToHashSet();
                foreach (var id in shown.Where(id => !known.Contains(id)))
                {
                    db.NewsReads.Add(new NewsReadRecord { PostId = id, EmployeeId = me, ReadAt = clock.GetUtcNow() });
                }

                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(read);

        // "Verstanden" on an important post: the confirmation that is tracked (seeing the post in the courier is not one).
        app.MapPost("/api/news/{id:guid}/acknowledge", async (Guid id, ClaimsPrincipal user, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var today = Today(clock, options);
                var post = await db.NewsPosts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.Status == NewsStatus.Published && p.PeriodStart <= today, ct) ?? throw ApiException.NotFound();
                if (!post.Important)
                {
                    throw ApiException.Conflict("Dieser Beitrag ist nicht als wichtig markiert, er muss nicht bestätigt werden.");
                }

                var now = clock.GetUtcNow();
                var row = await db.NewsReads.FirstOrDefaultAsync(r => r.PostId == id && r.EmployeeId == me, ct);
                if (row is null)
                {
                    db.NewsReads.Add(new NewsReadRecord { PostId = id, EmployeeId = me, ReadAt = now, AcknowledgedAt = now });
                }
                else if (row.AcknowledgedAt is null)
                {
                    row.AcknowledgedAt = now;
                }

                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(read);

        // ---- statistics: who confirmed the important posts (own privilege, like every statistic)
        var statistics = AppPolicies.Privilege(PortalPrivileges.NewsReadStatistics);

        // The released important posts, newest first, with how many have confirmed (the people behind the numbers come with the detail, loaded on demand).
        app.MapGet("/api/news/statistics", async (LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var today = Today(clock, options);
                var posts = await db.NewsPosts.AsNoTracking().Where(p => p.Important && p.Status == NewsStatus.Published).OrderByDescending(p => p.PublishedAt).Take(100).ToListAsync(ct);
                var ids = posts.Select(p => p.Id).ToList();
                var acknowledged = (await db.NewsReads.AsNoTracking().Where(r => ids.Contains(r.PostId) && r.AcknowledgedAt != null).Select(r => new { r.PostId, r.EmployeeId }).ToListAsync(ct))
                    .GroupBy(r => r.PostId).ToDictionary(g => g.Key, g => g.Select(r => r.EmployeeId).ToHashSet());
                var active = (await db.People.AsNoTracking().Where(p => (p.ExitDate == null || p.ExitDate >= today) && (p.EntryDate == null || p.EntryDate <= today)).Select(p => p.EmployeeId).ToListAsync(ct)).ToHashSet();
                var names = await NamesAsync(posts, db, ct);
                var items = posts.Select(p =>
                {
                    var done = acknowledged.GetValueOrDefault(p.Id) ?? [];
                    var expected = active.Where(e => e != p.PublishedBy).Concat(done.Where(e => e != p.PublishedBy)).ToHashSet();
                    return new NewsStatisticItemDto(
                        p.Id, p.Title, p.Scope.ToString().ToLowerInvariant(), p.PeriodStart, NewsPeriods.End(p.Scope, p.PeriodStart), p.PublishedAt, names.GetValueOrDefault(p.CreatedBy, string.Empty),
                        expected.Count, expected.Count(e => done.Contains(e)));
                });
                return Answer.Ok(items);
            })
            .RequireAuthorization(statistics);

        // Who confirmed one post and who has not: everybody who has not left and has started, except the one who released it (and those who confirmed and left since).
        app.MapGet("/api/news/{id:guid}/acknowledgements", async (Guid id, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var post = await db.NewsPosts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw ApiException.NotFound();
                if (!post.Important)
                {
                    throw ApiException.Conflict("Nur wichtige Beiträge werden bestätigt.");
                }

                if (post.Status != NewsStatus.Published)
                {
                    throw ApiException.Conflict("Der Beitrag ist noch nicht freigegeben.");
                }

                var today = Today(clock, options);
                var reads = await db.NewsReads.AsNoTracking().Where(r => r.PostId == id).ToDictionaryAsync(r => r.EmployeeId, ct);
                var people = await db.People.AsNoTracking()
                    .Where(p => p.EmployeeId != post.PublishedBy && ((p.ExitDate == null || p.ExitDate >= today) && (p.EntryDate == null || p.EntryDate <= today) || reads.Keys.Contains(p.EmployeeId)))
                    .ToListAsync(ct);
                var stores = await db.Stores.AsNoTracking().ToDictionaryAsync(s => s.StoreId, s => $"{s.StoreNumber} {s.Name}", ct);
                var items = people
                    .Select(p =>
                    {
                        reads.TryGetValue(p.EmployeeId, out var r);
                        return new NewsAcknowledgementDto(
                            p.EmployeeId, p.Name, p.PersonnelNumber, p.HomeStoreId is { } s ? stores.GetValueOrDefault(s) : null, r?.AcknowledgedAt, r?.ReadAt);
                    })
                    .OrderBy(i => i.AcknowledgedAt is not null).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                return Answer.Ok(new NewsAcknowledgementsDto(post.Id, post.Title, post.PublishedAt, items.Count, items.Count(i => i.AcknowledgedAt is not null), items));
            })
            .RequireAuthorization(statistics);

        // ---- writing
        app.MapGet("/api/news/mine", async (ClaimsPrincipal user, IPermissionCache cache, PortalDbContext db, CancellationToken ct) =>
            {
                var me = Me(user);
                var all = IsManager(me, cache);
                var rows = await db.NewsPosts.AsNoTracking().Where(p => all || p.CreatedBy == me).OrderByDescending(p => p.UpdatedAt).Take(200).ToListAsync(ct);
                var names = await NamesAsync(rows, db, ct);
                return Answer.Ok(rows.Select(p => ToDto(p, names, true, true)));
            })
            .RequireAuthorization(write);

        app.MapPost("/api/news", async (SaveNewsRequest request, ClaimsPrincipal user, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var (title, content, scope, start) = Valid(request, null, Today(clock, options));
                var now = clock.GetUtcNow();
                var row = new NewsPostRecord
                {
                    Title = title, ContentJson = content, Scope = scope, PeriodStart = start, Important = request.Important ?? false, Status = NewsStatus.Draft,
                    CreatedBy = me, CreatedAt = now, UpdatedAt = now,
                };
                db.NewsPosts.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created(ToDto(row, await NamesAsync([row], db, ct), true, true));
            })
            .RequireAuthorization(write);

        app.MapPut("/api/news/{id:guid}", async (Guid id, SaveNewsRequest request, ClaimsPrincipal user, IPermissionCache cache, LogbookOptions options, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await FindEditableAsync(id, user, cache, db, ct);
                var (title, content, scope, start) = Valid(request, row, Today(clock, options));
                row.Title = title;
                row.ContentJson = content;
                row.Scope = scope;
                row.PeriodStart = start;
                row.Important = request.Important ?? row.Important;
                row.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row, await NamesAsync([row], db, ct), true, true));
            })
            .RequireAuthorization(write);

        app.MapPost("/api/news/{id:guid}/publish", async (Guid id, PublishNewsRequest request, ClaimsPrincipal user, IPermissionCache cache, LogbookOptions options, NewsNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await FindEditableAsync(id, user, cache, db, ct);
                if (request.Confirmed != true)
                {
                    throw ApiException.Validation("confirmed", "Bitte bestätigen, dass der Beitrag an alle freigegeben werden soll.");
                }

                if (row.Status == NewsStatus.Published)
                {
                    throw ApiException.Conflict("Der Beitrag ist schon freigegeben.");
                }

                var today = Today(clock, options);
                if (NewsPeriods.IsOver(row.Scope, row.PeriodStart, today))
                {
                    throw ApiException.Validation("date", "Der Zeitraum des Beitrags liegt in der Vergangenheit.");
                }

                var notify = request.Notify == true;
                if (notify && !NewsPeriods.HasBegun(row.PeriodStart, today))
                {
                    throw ApiException.Validation("notify", "Benachrichtigen geht nur für Beiträge, die schon gelten. Der Zeitraum hat noch nicht begonnen.");
                }

                var now = clock.GetUtcNow();
                row.Status = NewsStatus.Published;
                row.PublishedBy = Me(user);
                row.PublishedAt = now;
                row.UpdatedAt = now;
                if (notify)
                {
                    await notifier.NotifyEveryoneAsync(row.Id, row.Important, today, Me(user), ct);
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row, await NamesAsync([row], db, ct), true, true));
            })
            .RequireAuthorization(write);

        app.MapPost("/api/news/{id:guid}/withdraw", async (Guid id, ClaimsPrincipal user, IPermissionCache cache, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await FindEditableAsync(id, user, cache, db, ct);
                if (row.Status != NewsStatus.Published)
                {
                    throw ApiException.Conflict("Der Beitrag ist nicht freigegeben.");
                }

                row.Status = NewsStatus.Draft;
                row.PublishedBy = null;
                row.PublishedAt = null;
                row.UpdatedAt = clock.GetUtcNow();
                await db.NewsReads.Where(r => r.PostId == row.Id).ExecuteDeleteAsync(ct); // freed again: everybody sees it as new when it is released once more
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row, await NamesAsync([row], db, ct), true, true));
            })
            .RequireAuthorization(write);

        app.MapDelete("/api/news/{id:guid}", async (Guid id, ClaimsPrincipal user, IPermissionCache cache, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await FindEditableAsync(id, user, cache, db, ct);
                await db.NewsReads.Where(r => r.PostId == row.Id).ExecuteDeleteAsync(ct);
                db.NewsPosts.Remove(row);
                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(write);

        return app;
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static DateOnly Today(TimeProvider clock, LogbookOptions options) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), options.Zone).DateTime);

    private static bool IsManager(Guid me, IPermissionCache cache) => cache.TryGet(me, out var snapshot) && snapshot is not null && snapshot.Has(PortalPrivileges.NewsManage);

    /// <summary>The post if the person may change it (their own, or any with <c>news:manage</c>): unknown = 404, somebody else's = 403.</summary>
    private static async Task<NewsPostRecord> FindEditableAsync(Guid id, ClaimsPrincipal user, IPermissionCache cache, PortalDbContext db, CancellationToken ct)
    {
        var row = await db.NewsPosts.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw ApiException.NotFound();
        var me = Me(user);
        if (row.CreatedBy != me && !IsManager(me, cache))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
        }

        return row;
    }

    /// <summary>Title, cleaned document, scope and the first day of the period. A period that is over is only refused if it is new or was changed.</summary>
    private static (string Title, string Content, NewsScope Scope, DateOnly Start) Valid(SaveNewsRequest request, NewsPostRecord? existing, DateOnly today)
    {
        var validator = new Validator();
        validator.RequiredText("title", request.Title, 200);
        var scope = NewsPeriods.Parse(request.Scope);
        if (scope is null)
        {
            validator.Add("scope", "Bitte Tag, Woche oder Monat wählen.");
        }

        string? json = null;
        if (FaqContent.TryClean(request.Content, out var error) is { } clean)
        {
            json = clean.ToJsonString();
        }
        else
        {
            validator.Add("content", error ?? "Bitte einen Text eingeben.");
        }

        validator.ThrowIfInvalid();
        var kind = scope!.Value;
        var start = NewsPeriods.Start(kind, request.Date ?? existing?.PeriodStart ?? today);
        var changed = existing is null || existing.Scope != kind || existing.PeriodStart != start;
        if (changed && NewsPeriods.IsOver(kind, start, today))
        {
            throw ApiException.Validation("date", "Der Zeitraum liegt in der Vergangenheit.");
        }

        return (request.Title!.Trim(), json!, kind, start);
    }

    private static async Task<int> UnreadAsync(PortalDbContext db, Guid me, NewsScope scope, DateOnly start, CancellationToken ct) =>
        await db.NewsPosts.AsNoTracking().CountAsync(p => p.Status == NewsStatus.Published && p.Scope == scope && p.PeriodStart == start && !db.NewsReads.Any(r => r.PostId == p.Id && r.EmployeeId == me), ct);

    private static async Task<Dictionary<Guid, string>> NamesAsync(IReadOnlyList<NewsPostRecord> rows, PortalDbContext db, CancellationToken ct)
    {
        var ids = rows.Select(p => p.CreatedBy).Distinct().ToList();
        return await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
    }

    private static NewsPostDto ToDto(NewsPostRecord p, IReadOnlyDictionary<Guid, string> names, bool read, bool canEdit) => new(
        p.Id, p.Title, JsonNode.Parse(p.ContentJson), p.Scope.ToString().ToLowerInvariant(), p.PeriodStart, NewsPeriods.End(p.Scope, p.PeriodStart), p.Important,
        p.Status.ToString().ToLowerInvariant(), names.GetValueOrDefault(p.CreatedBy, string.Empty), p.PublishedAt, p.UpdatedAt, read, canEdit);
}
