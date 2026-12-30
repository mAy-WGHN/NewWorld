using Microsoft.EntityFrameworkCore;
using Shared.Authorization;
using Shared.Infrastructure.Authorization;
using Shared.Testing;

namespace Shared.Infrastructure.Tests;

public sealed class PermissionDbContext(DbContextOptions<PermissionDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ConfigurePermissionCache();
}

public sealed class PermissionsChangedHandlerTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid Anna = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Store1 = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Store2 = Guid.Parse("00000000-0000-0000-0000-0000000000a2");

    private static PermissionSnapshot Snapshot(long version, Guid store) =>
        new(Anna, version, new Dictionary<string, PrivilegeReach>
        {
            ["absence:read"] = PrivilegeReach.Stores([store], [Anna]),
            ["faq:read"] = PrivilegeReach.Everywhere,
        });

    private async Task<PermissionDbContext> NewDb()
    {
        var options = new DbContextOptionsBuilder<PermissionDbContext>().UseNpgsql(await postgres.CreateDatabaseAsync()).Options;
        var db = new PermissionDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    [Fact]
    public async Task Newer_snapshot_is_applied_and_persisted()
    {
        await using var db = await NewDb();
        var cache = new InMemoryPermissionCache();
        var handler = new PermissionsChangedHandler(cache, new EfPermissionStore<PermissionDbContext>(db));

        await handler.HandleAsync(Snapshot(1, Store1));
        await handler.HandleAsync(Snapshot(2, Store2));

        cache.TryGet(Anna, out var current);
        current!.AppliesToStore("absence:read", Store2).ShouldBeTrue();
        current.AppliesToStore("absence:read", Store1).ShouldBeFalse();
        var rows = await db.Set<PermissionSnapshotRecord>().ToListAsync();
        rows.Single().Version.ShouldBe(2);
    }

    [Fact]
    public async Task Older_snapshot_changes_neither_cache_nor_store()
    {
        await using var db = await NewDb();
        var cache = new InMemoryPermissionCache();
        var handler = new PermissionsChangedHandler(cache, new EfPermissionStore<PermissionDbContext>(db));
        await handler.HandleAsync(Snapshot(5, Store1));

        await handler.HandleAsync(Snapshot(3, Store2));

        cache.TryGet(Anna, out var current);
        current!.AppliesToStore("absence:read", Store1).ShouldBeTrue();
        (await db.Set<PermissionSnapshotRecord>().SingleAsync()).Version.ShouldBe(5);
    }

    [Fact]
    public async Task Cache_is_restored_from_the_store_after_a_restart()
    {
        await using var db = await NewDb();
        var handler = new PermissionsChangedHandler(new InMemoryPermissionCache(), new EfPermissionStore<PermissionDbContext>(db));
        await handler.HandleAsync(Snapshot(7, Store1));

        var restarted = new InMemoryPermissionCache();
        await restarted.LoadAsync(new EfPermissionStore<PermissionDbContext>(db));

        restarted.TryGet(Anna, out var current).ShouldBeTrue();
        current!.Version.ShouldBe(7);
        current.AppliesToStore("absence:read", Store1).ShouldBeTrue();
        current.AppliesToEmployee("absence:read", Anna).ShouldBeTrue();
        current.AppliesToStore("faq:read", Guid.NewGuid()).ShouldBeTrue();
    }

    private sealed class FailingOnce(IPermissionStore inner) : IPermissionStore
    {
        private bool _failed;

        public Task<IReadOnlyList<PermissionSnapshot>> LoadAllAsync(CancellationToken cancellationToken) => inner.LoadAllAsync(cancellationToken);

        public Task SaveAsync(PermissionSnapshot snapshot, CancellationToken cancellationToken)
        {
            if (!_failed)
            {
                _failed = true;
                throw new TimeoutException("database");
            }

            return inner.SaveAsync(snapshot, cancellationToken);
        }

        public Task DeleteAsync(Guid employeeId, CancellationToken cancellationToken) => inner.DeleteAsync(employeeId, cancellationToken);
    }

    [Fact]
    public async Task A_redelivery_after_a_failed_save_still_persists_the_snapshot()
    {
        await using var db = await NewDb();
        var handler = new PermissionsChangedHandler(new InMemoryPermissionCache(), new FailingOnce(new EfPermissionStore<PermissionDbContext>(db)));
        await Should.ThrowAsync<TimeoutException>(() => handler.HandleAsync(Snapshot(1, Store1)));

        await handler.HandleAsync(Snapshot(1, Store1));

        (await db.Set<PermissionSnapshotRecord>().SingleAsync()).Version.ShouldBe(1);
    }

    [Fact]
    public async Task A_redelivery_after_a_rolled_back_transaction_still_persists_the_snapshot()
    {
        await using var db = await NewDb();
        var handler = new PermissionsChangedHandler(new InMemoryPermissionCache(), new EfPermissionStore<PermissionDbContext>(db));
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await handler.HandleAsync(Snapshot(1, Store1));
            await transaction.RollbackAsync(); // the inbox transaction fails after the handler
        }

        db.ChangeTracker.Clear();
        await handler.HandleAsync(Snapshot(1, Store1));

        (await db.Set<PermissionSnapshotRecord>().SingleAsync()).Version.ShouldBe(1);
    }

    [Fact]
    public async Task Erasure_removes_the_person_from_cache_and_database()
    {
        await using var db = await NewDb();
        var cache = new InMemoryPermissionCache();
        var handler = new PermissionsChangedHandler(cache, new EfPermissionStore<PermissionDbContext>(db));
        await handler.HandleAsync(Snapshot(1, Store1));

        await handler.EraseAsync(Anna);

        cache.TryGet(Anna, out _).ShouldBeFalse();
        (await db.Set<PermissionSnapshotRecord>().CountAsync()).ShouldBe(0);
    }
}
