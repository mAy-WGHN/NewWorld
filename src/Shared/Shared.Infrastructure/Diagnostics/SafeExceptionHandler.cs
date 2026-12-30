using System.Data.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Shared.Infrastructure.Diagnostics;

/// <summary>Database conflicts that are the caller's to retry, not an internal error.</summary>
public static class DatabaseConflicts
{
    private const string UniqueViolation = "23505";

    /// <summary>A duplicate (unique constraint) or a row that somebody else changed in the meantime.</summary>
    public static bool IsConflict(Exception exception) =>
        exception is DbUpdateConcurrencyException
        || exception is DbException { SqlState: UniqueViolation }
        || exception is DbUpdateException { InnerException: DbException { SqlState: UniqueViolation } };
}

/// <summary>
/// The error handling of every service without its own answer format: problem details with a fixed title, no exception text in the
/// answer or the log. Conflicts are 409, an unreadable request keeps its status, everything else is 500 and logged once.
/// </summary>
public sealed partial class SafeExceptionHandler(ILogger<SafeExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            BadHttpRequestException bad => (bad.StatusCode, "InvalidRequest"),
            _ when DatabaseConflicts.IsConflict(exception) => (StatusCodes.Status409Conflict, "Conflict"),
            _ => (StatusCodes.Status500InternalServerError, "InternalError"),
        };

        var route = Route(httpContext);
        if (status == StatusCodes.Status409Conflict)
        {
            LogConflict(httpContext.Request.Method, route);
        }
        else if (status == StatusCodes.Status500InternalServerError)
        {
            var details = ExceptionDetails.Describe(exception);
            LogUnexpected(httpContext.Request.Method, route, details);
        }

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = status, Title = title }, options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }

    /// <summary>The route pattern, never the path: paths can carry personnel numbers and ids.</summary>
    public static string Route(HttpContext context) =>
        (context.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? context.GetEndpoint()) is RouteEndpoint route
            ? route.RoutePattern.RawText ?? "(unnamed)"
            : "(no route)";

    [LoggerMessage(Level = LogLevel.Error, Message = "Unexpected error at {Method} {Route}: {Details}")]
    private partial void LogUnexpected(string method, string route, string details);

    [LoggerMessage(Level = LogLevel.Information, Message = "Conflict at {Method} {Route}")]
    private partial void LogConflict(string method, string route);
}

public static class SafeExceptionHandling
{
    /// <summary>Use together with <see cref="UseSafeExceptionHandling"/>.</summary>
    public static IServiceCollection AddSafeExceptionHandling(this IServiceCollection services)
    {
        services.AddExceptionHandler<SafeExceptionHandler>();
        return services;
    }

    /// <summary>
    /// Without <c>AddProblemDetails</c>, which would add a trace id to every error answer of the service; the handler writes the answer
    /// itself, so the fallback pipeline stays empty.
    /// </summary>
    public static IApplicationBuilder UseSafeExceptionHandling(this IApplicationBuilder app) => app.UseExceptionHandler(_ => { });
}
