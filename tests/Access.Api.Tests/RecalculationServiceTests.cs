using Access.Api;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shared.Authorization;
using Shared.Testing;
using static Access.Api.Tests.AccessApi;

namespace Access.Api.Tests;

/// <summary>A time-limited assignment ends on its own: the periodic recalculation takes the privilege away.</summary>
public sealed class RecalculationServiceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Start = new(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);

    private static Func<HttpRequestMessage, HttpRequestMessage> As(Guid person) => r => r.AsUser(person);

    [Fact]
    public async Task An_expired_assignment_is_taken_away_by_the_next_round()
    {
        await using var api = await StartAsync(postgres, configure: services => services.UseFakeTimeProvider(Start));
        await api.RegisterWorkforceCatalogAsync();
        var role = await api.CreateAsync("/api/roles", new CreateRoleRequest("Vertretung", ["absence:approve"]), As(Admin));
        await api.CreateAsync($"/api/people/{Max}/assignments", new CreateAssignmentRequest(role, false, [], true, null, Start.AddMinutes(30)), As(Admin));
        var cache = api.Services.GetRequiredService<IPermissionCache>();
        bool Holds() => cache.TryGet(Max, out var snapshot) && snapshot!.Privileges.ContainsKey("absence:approve");
        Holds().ShouldBeTrue();

        var time = api.Services.GetRequiredService<FakeTimeProvider>();
        for (var attempt = 0; attempt < 200 && Holds(); attempt++)
        {
            time.Advance(TimeSpan.FromMinutes(31));
            await Task.Delay(50);
        }

        Holds().ShouldBeFalse();
    }
}
