using System.Text.RegularExpressions;
using Microsoft.Extensions.Http.Logging;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// The internal calls to BC Integration name the person by personnel number in the path (<c>/internal/employees/{number}/…</c>). Logs and traces
/// show <c>*</c> instead; the call itself is unchanged.
/// </summary>
public static partial class InternalPathRedaction
{
    public static string Redact(string path) => PersonSegment().Replace(path, "$1*");

    /// <summary>Scheme, host and redacted path; never the query.</summary>
    public static string Redact(Uri? uri) => uri is null ? "" : uri.IsAbsoluteUri ? uri.GetLeftPart(UriPartial.Authority) + Redact(uri.AbsolutePath) : Redact(uri.OriginalString.Split('?')[0]);

    [GeneratedRegex("(/internal/employees/)[^/?]+(?=/)", RegexOptions.IgnoreCase)]
    private static partial Regex PersonSegment();
}

/// <summary>Replaces the request logging of <c>HttpClient</c>, which would write the whole path.</summary>
internal sealed partial class RedactingHttpClientLogger(ILoggerFactory factory) : IHttpClientLogger
{
    private readonly ILogger _logger = factory.CreateLogger("System.Net.Http.HttpClient");

    public object? LogRequestStart(HttpRequestMessage request) => null;

    public void LogRequestStop(object? context, HttpRequestMessage request, HttpResponseMessage response, TimeSpan elapsed)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            var target = InternalPathRedaction.Redact(request.RequestUri);
            LogStop(_logger, request.Method.Method, target, (int)response.StatusCode, (long)elapsed.TotalMilliseconds);
        }
    }

    public void LogRequestFailed(object? context, HttpRequestMessage request, HttpResponseMessage? response, Exception exception, TimeSpan elapsed)
    {
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            var target = InternalPathRedaction.Redact(request.RequestUri);
            LogFailed(_logger, request.Method.Method, target, exception.GetType().Name, (long)elapsed.TotalMilliseconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "HTTP {Method} {Target} answered {Status} in {Milliseconds} ms")]
    private static partial void LogStop(ILogger logger, string method, string target, int status, long milliseconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "HTTP {Method} {Target} failed ({ErrorType}) after {Milliseconds} ms")]
    private static partial void LogFailed(ILogger logger, string method, string target, string errorType, long milliseconds);
}
