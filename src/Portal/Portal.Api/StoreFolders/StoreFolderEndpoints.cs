using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.StoreFolders;
using Portal.Infrastructure;
using Portal.Infrastructure.Logbook;
using Portal.Infrastructure.StoreFolders;
using Shared.Authorization;

namespace Portal.Api.StoreFolders;

public sealed record StoreFolderDto(Guid StoreId, string Number, string Name, string Url, bool IsOwn);

public sealed record StoreFolderListDto(bool CanManage, IReadOnlyList<StoreFolderDto> Items);

/// <summary>A store in the management list: with its link, or without.</summary>
public sealed record StoreFolderAdminDto(Guid StoreId, string Number, string Name, string? Url);

public sealed record SaveStoreFolderRequest(string? Url);

/// <summary>
/// The folders of the stores in OneDrive/SharePoint: the portal keeps one share link per store and shows it to those who may see it; the folder itself and who may
/// edit it stay with the share setting there. Who sees which link: everybody the folder of the own main store; district and regional leaders (hierarchy of the
/// Berichtsheft) all; <c>storefolder:read</c> all (no limit) or the stores of its reach. Class 1. The link only leaves the service to those who may see it.
/// </summary>
public static class StoreFolderEndpoints
{
    public static WebApplication MapStoreFolderEndpoints(this WebApplication app)
    {
        var manage = AppPolicies.Privilege(PortalPrivileges.StoreFolderManage);

        app.MapGet("/api/store-folders", async (ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, CancellationToken ct) =>
            {
                var me = Me(user);
                var structure = await structures.LoadAsync(ct);
                var reach = access.ReachOf(user, PortalPrivileges.StoreFolderRead);
                var leader = structure.Districts.Any(d => d.LeaderIds.Contains(me)) || structure.Regions.Any(r => r.LeaderIds.Contains(me));
                var seeAll = leader || reach is { Unrestricted: true };
                var own = await db.People.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => p.HomeStoreId).FirstOrDefaultAsync(ct);
                var allowed = (reach?.StoreIds ?? new HashSet<Guid>()).Concat(own is { } home ? [home] : []).ToHashSet();

                var query = from f in db.StoreFolders.AsNoTracking()
                            join s in db.Stores.AsNoTracking() on f.StoreId equals s.StoreId
                            where s.IsActive
                            select new { s.StoreId, s.StoreNumber, s.Name, f.Url };
                var rows = (await query.ToListAsync(ct)).Where(r => seeAll || allowed.Contains(r.StoreId)).OrderBy(r => r.StoreNumber, StringComparer.Ordinal).ToList();
                return Answer.Ok(new StoreFolderListDto(
                    access.ReachOf(user, PortalPrivileges.StoreFolderManage) is not null,
                    [.. rows.Select(r => new StoreFolderDto(r.StoreId, r.StoreNumber, r.Name, r.Url, r.StoreId == own))]));
            })
            .RequireAuthorization();

        // For the page that maintains the links: the open stores in reach of the privilege, with or without a link.
        app.MapGet("/api/store-folders/admin", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.StoreFolderManage) ?? throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
                var links = await db.StoreFolders.AsNoTracking().ToDictionaryAsync(f => f.StoreId, f => f.Url, ct);
                var stores = (await db.Stores.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct)).Where(s => reach.Unrestricted || reach.StoreIds.Contains(s.StoreId));
                return Answer.Ok(stores.OrderBy(s => s.StoreNumber, StringComparer.Ordinal).Select(s => new StoreFolderAdminDto(s.StoreId, s.StoreNumber, s.Name, links.GetValueOrDefault(s.StoreId))));
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/store-folders/{storeId:guid}", async (Guid storeId, SaveStoreFolderRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                await EnsureStoreInReachAsync(storeId, user, access, db, ct);
                if (StoreFolderRules.UrlProblem(request.Url) is { } problem)
                {
                    throw ApiException.Validation("url", problem);
                }

                var row = await db.StoreFolders.FirstOrDefaultAsync(f => f.StoreId == storeId, ct);
                if (row is null)
                {
                    row = new StoreFolderRecord { StoreId = storeId, Url = request.Url!.Trim() };
                    db.StoreFolders.Add(row);
                }

                row.Url = request.Url!.Trim();
                row.ChangedAt = clock.GetUtcNow();
                row.ChangedBy = Me(user) is var me && me != Guid.Empty ? me : null;
                await db.SaveChangesAsync(ct);
                return Answer.Ok(new { storeId, url = row.Url });
            })
            .RequireAuthorization(manage);

        app.MapDelete("/api/store-folders/{storeId:guid}", async (Guid storeId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                await EnsureStoreInReachAsync(storeId, user, access, db, ct);
                await db.StoreFolders.Where(f => f.StoreId == storeId).ExecuteDeleteAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(manage);

        return app;
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    /// <summary>Unknown store = 404; known but outside the reach of the privilege = 403.</summary>
    private static async Task EnsureStoreInReachAsync(Guid storeId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        if (!await db.Stores.AnyAsync(s => s.StoreId == storeId, ct))
        {
            throw ApiException.NotFound();
        }

        var reach = access.ReachOf(user, PortalPrivileges.StoreFolderManage);
        if (reach is null || (!reach.Unrestricted && !reach.StoreIds.Contains(storeId)))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
        }
    }
}
