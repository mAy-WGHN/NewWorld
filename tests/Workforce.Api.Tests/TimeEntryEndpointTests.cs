using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;
using Workforce.Api;
using Workforce.Core.Employees;
using Workforce.Core.TimeEntries;
using Workforce.Infrastructure;
using static Workforce.Api.Tests.WorkforceApi;

namespace Workforce.Api.Tests;

/// <summary>The monthly overview of time stamps: the person sees their own, HR sees everybody's, everybody else is refused.</summary>
public sealed class TimeEntryEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeGateway(Func<string, string, TimeEntryResult> answer) : ITimeEntryGateway
    {
        public List<(string Number, string Month)> Calls { get; } = [];

        public Task<TimeEntryResult> GetMonthAsync(string personnelNumber, string month, CancellationToken cancellationToken)
        {
            Calls.Add((personnelNumber, month));
            return Task.FromResult(answer(personnelNumber, month));
        }
    }

    private static readonly TimeEntryLine Line = new("F017", new DateOnly(2026, 10, 5), new TimeOnly(8, 0), new DateOnly(2026, 10, 5), new TimeOnly(16, 30), 8.5m, false, false, "Original");

    private async Task<(WorkforceApi Api, FakeGateway Gateway)> StartAsync(Func<string, string, TimeEntryResult>? answer = null)
    {
        var gateway = new FakeGateway(answer ?? ((_, _) => new TimeEntryResult.Found([Line])));
        var api = await WorkforceApi.StartAsync(postgres, s => s.AddScoped<ITimeEntryGateway>(_ => gateway));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkforceDbContext>();
        // Erika comes from BC: a copy with a personnel number, no card in Workforce.
        (await db.People.FindAsync(Erika))!.PersonnelNumber = "1001";
        (await db.People.FindAsync(Ben))!.PersonnelNumber = null;
        await db.SaveChangesAsync();
        return (api, gateway);
    }

    [Fact]
    public async Task The_person_sees_their_own_stamps_of_the_month()
    {
        var (api, gateway) = await StartAsync();
        await using var _ = api;

        var view = await api.GetAsync<TimeEntriesDto>("/api/me/time-entries?month=2026-10", Erika);

        view.EmployeeId.ShouldBe(Erika);
        view.Month.ShouldBe("2026-10");
        view.Entries.ShouldBe([Line]);
        gateway.Calls.ShouldBe([("1001", "2026-10")]);
    }

    [Fact]
    public async Task HR_sees_the_stamps_of_a_person_and_everybody_else_is_refused()
    {
        var (api, gateway) = await StartAsync();
        await using var _ = api;

        (await api.GetAsync<TimeEntriesDto>($"/api/employees/{Erika}/time-entries?month=2026-10", Hanna)).Entries.ShouldBe([Line]);

        // Colleagues and store managers have no stamp privilege for others.
        foreach (var person in new Guid?[] { Ben, Max, Lena })
        {
            (await api.SendAsync(HttpMethod.Get, $"/api/employees/{Erika}/time-entries?month=2026-10", person)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        (await api.SendAsync(HttpMethod.Get, $"/api/employees/{Erika}/time-entries?month=2026-10", null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await api.SendAsync(HttpMethod.Get, "/api/me/time-entries?month=2026-10", null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        gateway.Calls.Count.ShouldBe(1); // only HR; no refused call reached BC
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-13")]
    [InlineData("Oktober")]
    [InlineData("2026-10-01")]
    public async Task An_invalid_month_is_422_without_asking_bc(string? month)
    {
        var (api, gateway) = await StartAsync();
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Get, "/api/me/time-entries" + (month is null ? "" : $"?month={month}"), Erika)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        gateway.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_person_created_here_is_found_by_the_card_until_bc_knows_them()
    {
        var (api, gateway) = await StartAsync();
        await using var _ = api;
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkforceDbContext>();
            db.EmployeeCards.Add(new EmployeeCard
            {
                EmployeeId = Ben, PersonnelNumber = "1002", FirstName = "Ben", LastName = "Kollege", ReceiptName = "Kollege", HireDate = new DateOnly(2020, 1, 1),
            });
            await db.SaveChangesAsync();
        }

        (await api.GetAsync<TimeEntriesDto>("/api/me/time-entries?month=2026-10", Ben)).Entries.ShouldBe([Line]);
        gateway.Calls.ShouldBe([("1002", "2026-10")]);
    }

    [Fact]
    public async Task A_person_without_a_personnel_number_or_unknown_to_bc_is_404()
    {
        var (api, _) = await StartAsync((_, _) => new TimeEntryResult.UnknownPerson());
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Get, "/api/me/time-entries?month=2026-10", Erika)).StatusCode.ShouldBe(HttpStatusCode.NotFound); // BC does not know 1001
        (await api.SendAsync(HttpMethod.Get, "/api/me/time-entries?month=2026-10", Ben)).StatusCode.ShouldBe(HttpStatusCode.NotFound); // Ben has no personnel number
    }

    [Fact]
    public async Task A_bc_outage_is_503_without_details()
    {
        var (api, _) = await StartAsync((_, _) => new TimeEntryResult.Unavailable());
        await using var _ = api;

        using var response = await api.SendAsync(HttpMethod.Get, "/api/me/time-entries?month=2026-10", Erika);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }
}
