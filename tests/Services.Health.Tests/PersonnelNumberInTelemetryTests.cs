using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Services.Health.Tests;

/// <summary>The internal calls to BC Integration carry the personnel number in the path: neither logs nor traces repeat it.</summary>
public sealed class PersonnelNumberInTelemetryTests
{
    private const string Number = "73519";

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        // Scopes are written by neither sink (console and OpenTelemetry leave them out).
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue($"{formatter(state, exception)} {exception}"); // the sinks write the exception too
    }

    [Theory]
    [InlineData(200)]
    [InlineData(500)] // retried: the resilience handler logs every attempt
    [InlineData(0)] // nothing listens: the attempts end with an exception
    public async Task Logs_and_traces_of_a_call_between_services_hide_the_personnel_number(int answer)
    {
        using var logs = new Lines();
        var activities = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "System.Net.Http" or "Microsoft.AspNetCore",
            ActivityStopped = activities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        var builder = WebApplication.CreateBuilder();
        builder.AddServiceDefaults();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Services.AddHttpClient("bc-integration");
        await using var app = builder.Build();
        app.MapGet("/internal/employees/{personnelNumber}/time-clock", () => Results.StatusCode(answer));
        await app.StartAsync();

        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("bc-integration");
        var target = answer == 0 ? "http://127.0.0.1:1" : app.Urls.Single();
        var call = () => client.GetAsync(new Uri($"{target}/internal/employees/{Number}/time-clock"));
        if (answer == 0)
        {
            await Should.ThrowAsync<HttpRequestException>(call);
        }
        else
        {
            using var response = await call();
            ((int)response.StatusCode).ShouldBe(answer);
        }

        await app.StopAsync();

        logs.Entries.ShouldContain(l => l.Contains("/internal/employees/*/time-clock"));
        if (answer != 200)
        {
            logs.Entries.ShouldContain(l => l.Contains("Attempt", StringComparison.OrdinalIgnoreCase));
        }
        logs.Entries.ShouldAllBe(l => !l.Contains(Number));
        var tags = activities.SelectMany(a => a.TagObjects.Concat(a.Events.SelectMany(e => e.Tags))
            .Select(t => $"{a.Source.Name} {t.Key}={t.Value}").Append(a.DisplayName).Append($"{a.StatusDescription}")).ToList();
        tags.ShouldNotBeEmpty();
        tags.ShouldAllBe(t => !t.Contains(Number));
    }
}
