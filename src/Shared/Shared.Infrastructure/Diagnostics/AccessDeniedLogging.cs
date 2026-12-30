using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shared.Authorization;

namespace Shared.Infrastructure.Diagnostics;

/// <summary>
/// Logs every refused call (401, 403) with method, route pattern and, if signed in, the employee id. Nothing else of the request.
/// </summary>
public sealed partial class AccessDeniedLogger(RequestDelegate next, ILogger<AccessDeniedLogger> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // Taken before the call: the exception handler clears the endpoint.
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)";
        await next(context);

        var status = context.Response.StatusCode;
        if (status is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden))
        {
            return;
        }

        var employeeId = Guid.TryParse(context.User.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : (Guid?)null;
        LogDenied(
            status == StatusCodes.Status403Forbidden ? LogLevel.Warning : LogLevel.Information,
            status, context.Request.Method, route, employeeId);
    }

    [LoggerMessage(Message = "Refused {Status} at {Method} {Route} (employee {EmployeeId})")]
    private partial void LogDenied(LogLevel level, int status, string method, string route, Guid? employeeId);
}

public static class AccessDeniedLogging
{
    /// <summary>Must be first in the pipeline, so it sees the final status.</summary>
    public static IApplicationBuilder UseAccessDeniedLogging(this IApplicationBuilder app) => app.UseMiddleware<AccessDeniedLogger>();
}
