using BcIntegration.Core.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BcIntegration.Api.Tests;

/// <summary>A BC failure is 503 for the caller and leaves its reason code in the log.</summary>
public sealed class BcUnavailableFilterTests
{
    private sealed class Lines : ILogger<BcUnavailableFilter>
    {
        public List<(LogLevel Level, string Text)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    public static TheoryData<Exception, LogLevel, string> Failures => new()
    {
        { new BcTransientFailureException("Timeout"), LogLevel.Warning, "Timeout" },
        { new BcTechnicalFailureException("BcSoapFault"), LogLevel.Error, "BcSoapFault" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task The_reason_is_logged_and_the_caller_gets_503(Exception failure, LogLevel level, string reason)
    {
        var log = new Lines();

        var result = await new BcUnavailableFilter(log).InvokeAsync(
            EndpointFilterInvocationContext.Create(new DefaultHttpContext()), _ => throw failure);

        result.ShouldBeAssignableTo<IStatusCodeHttpResult>()!.StatusCode.ShouldBe(503);
        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(level);
        entry.Text.ShouldContain(reason);
    }
}
