using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notifications.Infrastructure;
using Notifications.Infrastructure.Delivery;
using Shared.Testing;

namespace Notifications.Api.Tests;

/// <summary>The background service really runs the retention: at start and again after each interval.</summary>
public sealed class CleanupServiceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Old_rows_are_removed_in_the_next_round()
    {
        await using var api = await NotificationsApi.StartAsync(postgres);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero));
        var options = new NotificationOptions();
        using var service = new NotificationCleanupService(
            api.Services.GetRequiredService<IServiceScopeFactory>(), time, options, NullLogger<NotificationCleanupService>.Instance);
        await service.StartAsync(CancellationToken.None);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        db.Deliveries.Add(new DeliveryRow
        {
            NotificationId = Guid.NewGuid(), EmployeeId = Guid.NewGuid(), Channel = "InApp", Status = "Delivered",
            At = DateTimeOffset.UtcNow - options.InAppRetention - TimeSpan.FromDays(1),
        });
        await db.SaveChangesAsync();

        for (var attempt = 0; attempt < 200 && await db.Deliveries.AsNoTracking().AnyAsync(); attempt++)
        {
            time.Advance(options.CleanupInterval);
            await Task.Delay(50);
        }

        (await db.Deliveries.AsNoTracking().CountAsync()).ShouldBe(0);
        await service.StopAsync(CancellationToken.None);
    }
}
