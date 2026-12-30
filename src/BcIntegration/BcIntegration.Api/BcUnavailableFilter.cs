using BcIntegration.Core.Errors;
using Shared.Infrastructure.Diagnostics;

namespace BcIntegration.Api;

/// <summary>A BC failure becomes 503 `BcUnavailable`; the content-free reason code is logged so operations can see why.</summary>
public sealed partial class BcUnavailableFilter(ILogger<BcUnavailableFilter> logger) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (BcTransientFailureException ex)
        {
            LogUnavailable(LogLevel.Warning, SafeExceptionHandler.Route(context.HttpContext), ex.Reason);
        }
        catch (BcTechnicalFailureException ex)
        {
            LogUnavailable(LogLevel.Error, SafeExceptionHandler.Route(context.HttpContext), ex.Reason);
        }

        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable");
    }

    [LoggerMessage(Message = "BC unavailable at {Route}: {Reason}")]
    private partial void LogUnavailable(LogLevel level, string route, string reason);
}
