using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.Navigation;
using Shared.Authorization;

namespace Portal.Api.Navigation;

public sealed record HiddenAreasRequest(List<string>? Paths);

/// <summary>
/// Which areas of the portal are hidden for everybody. Everybody who is signed in reads the list (the frontend hides the entries); changing it needs
/// <c>navigation:manage</c>. This only hides: it is no protection, the services keep deciding who may do what.
/// </summary>
public static partial class NavigationEndpoints
{
    [GeneratedRegex("^[a-z0-9][a-z0-9/-]{0,98}$")]
    private static partial Regex PathRegex();

    public static WebApplication MapNavigationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/navigation/hidden", async (PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(await db.HiddenAreas.AsNoTracking().OrderBy(a => a.Path).Select(a => a.Path).ToListAsync(ct)))
            .RequireAuthorization();

        app.MapPut("/api/navigation/hidden", async (HiddenAreasRequest request, ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var paths = (request.Paths ?? []).Select(p => p.Trim()).Distinct(StringComparer.Ordinal).ToList();
                if (paths.Any(p => !PathRegex().IsMatch(p)))
                {
                    throw ApiException.Validation("paths", "Ein Bereich hat einen ungültigen Namen.");
                }

                if (paths.Any(p => p.StartsWith("admin/navigation", StringComparison.Ordinal)))
                {
                    throw ApiException.Validation("paths", "Diese Einstellung kann nicht ausgeblendet werden, sonst käme niemand mehr hin.");
                }

                var existing = await db.HiddenAreas.ToListAsync(ct);
                db.HiddenAreas.RemoveRange(existing.Where(e => !paths.Contains(e.Path)));
                var now = clock.GetUtcNow();
                var me = Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : (Guid?)null;
                db.HiddenAreas.AddRange(paths.Where(p => existing.All(e => e.Path != p)).Select(p => new HiddenAreaRecord { Path = p, HiddenAt = now, HiddenBy = me }));
                await db.SaveChangesAsync(ct);
                return Answer.Ok(paths.Order(StringComparer.Ordinal).ToList());
            })
            .RequireAuthorization(AppPolicies.Privilege(PortalPrivileges.NavigationManage));

        return app;
    }
}
