using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shared.Infrastructure.Persistence;

namespace Shared.Infrastructure.Tests;

/// <summary>The frame of the periodic work: when a round runs, the lock between instances, and that an error does not end the service.</summary>
public sealed class PeriodicServiceTests
{
    private sealed class Lock(bool free) : IDistributedLock, IAsyncDisposable
    {
        public int Released { get; private set; }

        public ValueTask<IAsyncDisposable?> TryAcquireAsync(string name, CancellationToken cancellationToken) => ValueTask.FromResult<IAsyncDisposable?>(free ? this : null);

        public ValueTask DisposeAsync()
        {
            Released++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Rounds(IServiceProvider services, TimeProvider time, IDistributedLock? locks, bool atStart, bool fails)
        : PeriodicService(services.GetRequiredService<IServiceScopeFactory>(), time, NullLogger.Instance, locks)
    {
        private readonly bool _locked = locks is not null;

        public int Count;

        protected override string Work => "Test work";

        protected override TimeSpan Period => TimeSpan.FromHours(1);

        protected override string? Lock => _locked ? "test" : null;

        protected override bool RunsAtStart => atStart;

        protected override Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            return fails ? throw new InvalidOperationException("boom") : Task.CompletedTask;
        }
    }

    private static readonly ServiceProvider Services = new ServiceCollection().BuildServiceProvider();

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task The_first_round_runs_at_start_only_where_asked_for(bool atStart, int rounds)
    {
        using var service = new Rounds(Services, new FakeTimeProvider(), locks: null, atStart, fails: false);

        await service.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        await service.StopAsync(CancellationToken.None);

        service.Count.ShouldBe(rounds);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task A_round_needs_the_lock_and_gives_it_back(bool free, int expected)
    {
        var held = new Lock(free);
        using var service = new Rounds(Services, new FakeTimeProvider(), held, atStart: false, fails: false);

        await service.RunOnceAsync(CancellationToken.None);

        (service.Count, held.Released).ShouldBe((expected, expected));
    }

    [Fact]
    public async Task A_failing_round_releases_the_lock_and_the_next_one_still_runs()
    {
        var held = new Lock(free: true);
        using var service = new Rounds(Services, new FakeTimeProvider(), held, atStart: false, fails: true);

        await service.RunOnceAsync(CancellationToken.None);
        await service.RunOnceAsync(CancellationToken.None);

        (service.Count, held.Released).ShouldBe((2, 2));
    }
}
