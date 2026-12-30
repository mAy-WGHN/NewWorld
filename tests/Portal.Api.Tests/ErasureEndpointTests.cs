using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portal.Infrastructure;
using Portal.Infrastructure.ChangeCounts;
using Portal.Infrastructure.Expenses;
using Portal.Infrastructure.LotteryStocks;
using Portal.Infrastructure.MoneyCounts;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>Erasure of a person: their expenses go, the counts of the store stay without naming them; other people keep everything.</summary>
public sealed class ErasureEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static Task<Shared.Infrastructure.Messaging.DispatchResult> EraseAsync(PortalApi api, Guid person) =>
        api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, person));

    private static async Task<T> WithDbAsync<T>(PortalApi api, Func<PortalDbContext, Task<T>> work)
    {
        using var scope = api.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<PortalDbContext>());
    }

    [Fact]
    public async Task Expenses_and_cost_center_of_the_person_are_deleted()
    {
        await using var api = await StartAsync(postgres);
        await WithDbAsync(api, db =>
        {
            foreach (var person in new[] { Erika, Ben })
            {
                db.ExpenseEntries.Add(new ExpenseEntryRecord { EmployeeId = person, Date = new DateOnly(2026, 10, 1), Description = "Fahrt", Amount = 12.5m, CreatedAt = Start });
                db.ExpenseCostCenters.Add(new ExpenseCostCenterRecord { EmployeeId = person, CostCenter = "4711" });
            }

            return db.SaveChangesAsync();
        });

        await EraseAsync(api, Erika);

        (await WithDbAsync(api, db => db.ExpenseEntries.Select(e => e.EmployeeId).ToListAsync())).ShouldBe([Ben]);
        (await WithDbAsync(api, db => db.ExpenseCostCenters.Select(e => e.EmployeeId).ToListAsync())).ShouldBe([Ben]);
    }

    [Fact]
    public async Task Counts_stay_but_no_longer_name_the_person()
    {
        await using var api = await StartAsync(postgres);
        var day = new DateOnly(2026, 10, 23);
        await WithDbAsync(api, db =>
        {
            foreach (var (person, store) in new[] { (Erika, StoreA), (Ben, StoreB) })
            {
                db.ChangeCounts.Add(new ChangeCountRecord { StoreId = store, Day = day, CountedAt = Start, CountedBy = person, RollsJson = "{}" });
                db.LotteryStocks.Add(new LotteryStockRecord { StoreId = store, Day = day, CountedAt = Start, CountedBy = person, ValuesJson = "{}" });
                db.MoneyCounts.Add(new MoneyCountRecord { StoreId = store, Day = day, CountedAt = Start, CountedBy = person, ValuesJson = "{}" });
            }

            return db.SaveChangesAsync();
        });

        await EraseAsync(api, Erika);

        Guid[] expected = [Guid.Empty, Ben];
        (await WithDbAsync(api, db => db.ChangeCounts.OrderBy(c => c.CountedBy).Select(c => c.CountedBy).ToListAsync())).ShouldBe(expected, ignoreOrder: true);
        (await WithDbAsync(api, db => db.LotteryStocks.Select(c => c.CountedBy).ToListAsync())).ShouldBe(expected, ignoreOrder: true);
        (await WithDbAsync(api, db => db.MoneyCounts.Select(c => c.CountedBy).ToListAsync())).ShouldBe(expected, ignoreOrder: true);
    }
}
