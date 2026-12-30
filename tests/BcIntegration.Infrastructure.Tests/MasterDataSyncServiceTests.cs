using BcIntegration.Core.MasterData;
using BcIntegration.Infrastructure.MasterData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;
using Shared.Testing;
using Microsoft.EntityFrameworkCore;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>The background service around the comparison: one round at start, none while another instance holds the lock.</summary>
public sealed class MasterDataSyncServiceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class Lock(bool free) : IDistributedLock, IAsyncDisposable
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<IAsyncDisposable?> TryAcquireAsync(string name, CancellationToken cancellationToken)
        {
            Asked.TrySetResult();
            return ValueTask.FromResult<IAsyncDisposable?>(free ? this : null);
        }

        public ValueTask DisposeAsync()
        {
            Released.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    public async Task The_first_round_runs_at_start_unless_another_instance_holds_the_lock(bool free, int events)
    {
        var cs = await BcDatabase.CreateAsync(postgres);
        await using var bc = BcTestHost.Start("master-data", connectionString: cs);
        var held = new Lock(free);
        using var service = new MasterDataSyncService(
            bc.Services.GetRequiredService<IServiceScopeFactory>(), held, TimeProvider.System,
            Options.Create(new MasterDataSyncOptions { Interval = TimeSpan.FromHours(1) }), NullLogger<MasterDataSyncService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await (free ? held.Released : held.Asked).Task.WaitAsync(TimeSpan.FromSeconds(30));
        await service.StopAsync(CancellationToken.None);

        await using var db = BcDatabase.Open(cs);
        (await db.Set<OutboxMessage>().CountAsync()).ShouldBe(events);
    }
}
