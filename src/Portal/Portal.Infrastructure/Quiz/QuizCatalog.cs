using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portal.Core;
using Portal.Core.Quiz;
using Shared.Infrastructure.Authorization;

namespace Portal.Infrastructure.Quiz;

/// <summary>The privileges of the Portal as Access gets them: the fixed ones and one <c>quiz-&lt;segment&gt;:manage</c> for every segment (decision 51).</summary>
public static class PortalCatalog
{
    public static async Task<IReadOnlyList<CatalogPrivilege>> BuildAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var list = PortalPrivileges.Catalog.Select(p => new CatalogPrivilege(p.Key, p.Scopable, p.Description)).ToList();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        var segments = await db.QuizSegments.AsNoTracking().OrderBy(s => s.Key).ToListAsync(cancellationToken);
        list.AddRange(segments.Select(s => new CatalogPrivilege(QuizSegmentRules.ManagePrivilege(s.Key), false, QuizSegmentRules.ManageDescription(s.Name))));
        return list;
    }
}

/// <summary>Tells Access about the privileges again after a segment was added or renamed. Without Access (local tests) there is nothing to do.</summary>
public interface IQuizCatalog
{
    Task RefreshAsync(CancellationToken cancellationToken);
}

public sealed class QuizCatalog(IServiceProvider services) : IQuizCatalog
{
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (services.GetService<CatalogRegistrationService>() is { } registration)
        {
            await registration.RegisterOnceAsync(cancellationToken); // if Access is away, the next start registers again
        }
    }
}
