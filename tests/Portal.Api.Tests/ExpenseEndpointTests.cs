using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portal.Core;
using Portal.Infrastructure;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The Spesenabrechnung (decision 68). Erika may enter expenses (<c>expense:submit</c>), Revisor maintains the lists (<c>expense:manage-lists</c>), Ben has no privilege.
/// The migration brings the currency EUR.
/// </summary>
public sealed class ExpenseEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed record Setup(PortalApi Api, Guid Taxi, Guid Hotel, Guid Eur, Guid Usd);

    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body, HttpStatusCode expected)
    {
        using var response = await api.SendAsync(method, url, person, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NoContent && response.Content.Headers.ContentType?.MediaType == "application/json" ? await DataAsync(response) : default;
    }

    private async Task<Setup> StartedAsync()
    {
        var api = await StartAsync(postgres);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ExpenseSubmit));
        api.Grant(Hanna, TestGrant.Everywhere(PortalPrivileges.ExpenseSubmit));
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ExpenseManageLists));
        var taxi = (await SendAsync(api, HttpMethod.Post, "/api/expense-lists/categories", Revisor, new { name = "Taxi" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var hotel = (await SendAsync(api, HttpMethod.Post, "/api/expense-lists/categories", Revisor, new { name = "Übernachtung" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var usd = (await SendAsync(api, HttpMethod.Post, "/api/expense-lists/currencies", Revisor, new { name = "usd" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var lists = await SendAsync(api, HttpMethod.Get, "/api/expense-lists", Revisor, null, HttpStatusCode.OK);
        var eur = lists.GetProperty("currencies").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "EUR").GetProperty("id").GetGuid();
        return new Setup(api, taxi, hotel, eur, usd);
    }

    private static object Body(Setup s, string date, decimal amount, Guid? currency = null, Guid? category = null, string description = "Taxi zum Kunden") =>
        new { date, description, categoryId = category ?? s.Taxi, amount, currencyId = currency ?? s.Eur };

    // the test clock starts on 2026-10-23
    private const string Day = "2026-10-20";

    [Fact]
    public async Task An_entry_is_stored_and_the_month_is_added_up_per_currency()
    {
        var s = await StartedAsync();

        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 12.50m), HttpStatusCode.Created);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, "2026-10-21", 7.50m), HttpStatusCode.Created);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, "2026-10-22", 80m, currency: s.Usd, category: s.Hotel, description: "Hotel"), HttpStatusCode.Created);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, "2026-09-30", 99m), HttpStatusCode.Created); // another month

        var month = await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=2026-10", Erika, null, HttpStatusCode.OK);
        month.GetProperty("items").GetArrayLength().ShouldBe(3);
        month.GetProperty("monthName").GetString().ShouldBe("Oktober 2026");
        month.GetProperty("totals").EnumerateArray().Select(t => (t.GetProperty("currency").GetString(), t.GetProperty("total").GetDecimal(), t.GetProperty("count").GetInt32()))
            .ShouldBe([("EUR", 20m, 2), ("USD", 80m, 1)]);

        // without a month it is the current one (October 2026)
        (await SendAsync(s.Api, HttpMethod.Get, "/api/expenses", Erika, null, HttpStatusCode.OK)).GetProperty("items").GetArrayLength().ShouldBe(3);
    }

    [Fact]
    public async Task Everybody_sees_only_their_own_expenses_and_cannot_delete_those_of_others()
    {
        var s = await StartedAsync();
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 10m), HttpStatusCode.Created);
        var mine = (await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=2026-10", Erika, null, HttpStatusCode.OK)).GetProperty("items")[0].GetProperty("id").GetGuid();

        (await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=2026-10", Hanna, null, HttpStatusCode.OK)).GetProperty("items").GetArrayLength().ShouldBe(0);
        await SendAsync(s.Api, HttpMethod.Delete, $"/api/expenses/{mine}", Hanna, null, HttpStatusCode.NotFound);
        await SendAsync(s.Api, HttpMethod.Delete, $"/api/expenses/{mine}", Erika, null, HttpStatusCode.NoContent);
        (await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=2026-10", Erika, null, HttpStatusCode.OK)).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Rights_decide_who_enters_expenses_and_who_maintains_the_lists()
    {
        var s = await StartedAsync();

        foreach (var url in new[] { "/api/expenses/form", "/api/expenses", "/api/expenses/report" })
        {
            await SendAsync(s.Api, HttpMethod.Get, url, Ben, null, HttpStatusCode.Forbidden);
            await SendAsync(s.Api, HttpMethod.Get, url, Revisor, null, HttpStatusCode.Forbidden); // maintaining the lists is not entering
            await SendAsync(s.Api, HttpMethod.Get, url, null, null, HttpStatusCode.Unauthorized);
        }

        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Ben, Body(s, Day, 5m), HttpStatusCode.Forbidden);
        await SendAsync(s.Api, HttpMethod.Get, "/api/expense-lists", Erika, null, HttpStatusCode.Forbidden);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/categories", Erika, new { name = "Maut" }, HttpStatusCode.Forbidden);
        await SendAsync(s.Api, HttpMethod.Get, "/api/expense-lists", null, null, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_wrong_entry_is_refused_and_nothing_is_stored()
    {
        var s = await StartedAsync();

        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, "2026-10-24", 5m), HttpStatusCode.UnprocessableEntity); // tomorrow
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 0m), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, -3m), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 1.999m), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 5m, description: "  "), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 5m, category: Guid.NewGuid()), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 5m, currency: s.Taxi), HttpStatusCode.UnprocessableEntity); // a category is no currency
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, new { description = "x" }, HttpStatusCode.UnprocessableEntity);

        await using var scope = s.Api.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().ExpenseEntries.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_month_that_has_not_begun_or_is_no_month_is_refused()
    {
        var s = await StartedAsync();

        await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=2026-11", Erika, null, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=oktober", Erika, null, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/report?month=2027-01", Erika, null, HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task The_lists_are_maintained_deactivated_entries_cannot_be_chosen_but_old_entries_keep_them()
    {
        var s = await StartedAsync();
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 12m), HttpStatusCode.Created);

        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-lists/categories/{s.Taxi}", Revisor, new { active = false }, HttpStatusCode.OK);

        var form = await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/form", Erika, null, HttpStatusCode.OK);
        form.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ShouldBe(["Übernachtung"]);
        form.GetProperty("currencies").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ShouldBe(["EUR", "USD"]);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 5m), HttpStatusCode.UnprocessableEntity); // Taxi is off
        (await SendAsync(s.Api, HttpMethod.Get, "/api/expenses?month=2026-10", Erika, null, HttpStatusCode.OK)).GetProperty("items")[0].GetProperty("category").GetString().ShouldBe("Taxi");

        // the management still lists it, and it can be switched on again and renamed
        var lists = await SendAsync(s.Api, HttpMethod.Get, "/api/expense-lists", Revisor, null, HttpStatusCode.OK);
        lists.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ShouldBe(["Taxi", "Übernachtung"]);
        var renamed = await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-lists/categories/{s.Taxi}", Revisor, new { name = "Taxi / Uber", active = true }, HttpStatusCode.OK);
        renamed.GetProperty("name").GetString().ShouldBe("Taxi / Uber");
    }

    [Fact]
    public async Task A_list_entry_needs_a_name_that_is_new_and_a_currency_is_written_in_capitals()
    {
        var s = await StartedAsync();

        await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/categories", Revisor, new { name = "  " }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/categories", Revisor, new { name = new string('a', 101) }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/categories", Revisor, new { name = "taxi" }, HttpStatusCode.Conflict); // same name, other case
        await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/currencies", Revisor, new { name = "Eur" }, HttpStatusCode.Conflict);
        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-lists/categories/{s.Taxi}", Revisor, new { name = "Übernachtung" }, HttpStatusCode.Conflict);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/colours", Revisor, new { name = "x" }, HttpStatusCode.NotFound);
        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-lists/currencies/{s.Taxi}", Revisor, new { active = false }, HttpStatusCode.NotFound); // a category is no currency

        var chf = await SendAsync(s.Api, HttpMethod.Post, "/api/expense-lists/currencies", Revisor, new { name = "chf" }, HttpStatusCode.Created);
        chf.GetProperty("name").GetString().ShouldBe("CHF");
    }

    [Fact]
    public async Task The_month_is_exported_as_a_pdf_with_the_sums_per_currency()
    {
        var s = await StartedAsync();
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 12.50m), HttpStatusCode.Created);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, "2026-10-21", 80m, currency: s.Usd, description: "Hotel"), HttpStatusCode.Created);

        using var response = await s.Api.SendAsync(HttpMethod.Get, "/api/expenses/report?month=2026-10", Erika, null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/pdf");
        response.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
        response.Content.Headers.ContentDisposition?.FileNameStar.ShouldBe("spesenabrechnung-2026-10.pdf");
        var text = Encoding.ASCII.GetString(await response.Content.ReadAsByteArrayAsync());
        text.ShouldStartWith("%PDF-1.4");
        text.ShouldContain("Summe EUR: 12,50 EUR");
        text.ShouldContain("Summe USD: 80,00 USD");
    }

    [Fact]
    public async Task The_pdf_holds_only_the_entries_of_the_person_asking()
    {
        var s = await StartedAsync();
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 12.50m, description: "Geheim-Taxi"), HttpStatusCode.Created);

        using var response = await s.Api.SendAsync(HttpMethod.Get, "/api/expenses/report?month=2026-10", Hanna, null);

        var text = Encoding.ASCII.GetString(await response.Content.ReadAsByteArrayAsync());
        text.ShouldNotContain("Geheim-Taxi");
        text.ShouldContain("keine Ausgaben erfasst");
    }

    // ------------------------------------------------------------------ the statistic for the accounting

    private static async Task<Setup> WithAccountingAsync(ExpenseEndpointTests self)
    {
        var s = await self.StartedAsync();
        s.Api.Grant(It, TestGrant.Everywhere(PortalPrivileges.ExpenseReadStatistics));
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 12.50m, description: "Taxi Erika"), HttpStatusCode.Created);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, "2026-10-21", 80m, currency: s.Usd, category: s.Hotel, description: "Hotel Erika"), HttpStatusCode.Created);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Hanna, Body(s, Day, 7.25m, description: "Taxi Hanna"), HttpStatusCode.Created);
        return s;
    }

    [Fact]
    public async Task The_accounting_sees_every_person_of_the_month_with_the_sums_per_currency()
    {
        var s = await WithAccountingAsync(this);

        var stat = await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/statistics?month=2026-10", It, null, HttpStatusCode.OK);

        stat.GetProperty("monthName").GetString().ShouldBe("Oktober 2026");
        var people = stat.GetProperty("people").EnumerateArray().ToList();
        people.Count.ShouldBe(2);
        var erika = people.Single(p => p.GetProperty("employeeId").GetGuid() == Erika);
        erika.GetProperty("count").GetInt32().ShouldBe(2);
        erika.GetProperty("totals").EnumerateArray().Select(t => (t.GetProperty("currency").GetString(), t.GetProperty("total").GetDecimal())).ShouldBe([("EUR", 12.5m), ("USD", 80m)]);
        stat.GetProperty("totals").EnumerateArray().Select(t => (t.GetProperty("currency").GetString(), t.GetProperty("total").GetDecimal())).ShouldBe([("EUR", 19.75m), ("USD", 80m)]);

        (await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/statistics?month=2026-09", It, null, HttpStatusCode.OK)).GetProperty("people").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_statistic_needs_its_own_right_entering_expenses_is_not_enough()
    {
        var s = await WithAccountingAsync(this);

        foreach (var who in new Guid?[] { Erika, Ben, Revisor, null })
        {
            var expected = who is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/statistics", who, null, expected);
            await SendAsync(s.Api, HttpMethod.Get, $"/api/expenses/statistics/{Erika}/report", who, null, expected);
            await SendAsync(s.Api, HttpMethod.Get, $"/api/expenses/statistics/{Erika}/export", who, null, expected);
        }

        // and the right to read the statistic does not let the person enter own expenses
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", It, Body(s, Day, 5m), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_accounting_loads_the_month_of_one_person_as_pdf_and_as_excel()
    {
        var s = await WithAccountingAsync(this);

        using var pdf = await s.Api.SendAsync(HttpMethod.Get, $"/api/expenses/statistics/{Erika}/report?month=2026-10", It, null);
        pdf.StatusCode.ShouldBe(HttpStatusCode.OK);
        pdf.Content.Headers.ContentType?.MediaType.ShouldBe("application/pdf");
        pdf.Content.Headers.ContentDisposition?.FileNameStar.ShouldEndWith("-2026-10.pdf");
        var text = Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync());
        text.ShouldContain("Taxi Erika");
        text.ShouldContain("Hotel Erika");
        text.ShouldNotContain("Taxi Hanna"); // only the person asked for

        using var xlsx = await s.Api.SendAsync(HttpMethod.Get, $"/api/expenses/statistics/{Erika}/export?month=2026-10", It, null);
        xlsx.StatusCode.ShouldBe(HttpStatusCode.OK);
        xlsx.Content.Headers.ContentType?.MediaType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        xlsx.Content.Headers.ContentDisposition?.FileNameStar.ShouldEndWith("-2026-10.xlsx");
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync()), System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = await reader.ReadToEndAsync();
        sheet.ShouldContain("Taxi Erika");
        sheet.ShouldContain("Hotel Erika");
        sheet.ShouldContain("Gesamt EUR");
        sheet.ShouldContain("Gesamt USD");
        sheet.ShouldNotContain("Taxi Hanna");
    }

    [Fact]
    public async Task An_unknown_person_a_future_month_or_a_bad_month_is_refused_for_the_accounting()
    {
        var s = await WithAccountingAsync(this);

        await SendAsync(s.Api, HttpMethod.Get, $"/api/expenses/statistics/{Guid.NewGuid()}/report?month=2026-10", It, null, HttpStatusCode.NotFound);
        await SendAsync(s.Api, HttpMethod.Get, $"/api/expenses/statistics/{Guid.NewGuid()}/export?month=2026-10", It, null, HttpStatusCode.NotFound);
        await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/statistics?month=2026-11", It, null, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Get, $"/api/expenses/statistics/{Erika}/export?month=abc", It, null, HttpStatusCode.UnprocessableEntity);
    }

    // ------------------------------------------------------------------ cost centers (Verwalten)

    [Fact]
    public async Task The_cost_center_list_shows_the_people_who_may_enter_expenses()
    {
        var s = await StartedAsync();

        var list = await SendAsync(s.Api, HttpMethod.Get, "/api/expense-cost-centers", Revisor, null, HttpStatusCode.OK);

        var ids = list.EnumerateArray().Select(p => p.GetProperty("employeeId").GetGuid()).ToList();
        ids.ShouldContain(Erika);
        ids.ShouldContain(Hanna);
        ids.ShouldNotContain(Ben); // no expense:submit
        list.EnumerateArray().ShouldAllBe(p => p.GetProperty("costCenter").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task A_cost_center_is_set_changed_and_cleared_and_shows_in_the_list()
    {
        var s = await StartedAsync();

        var set = await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", Revisor, new { costCenter = "  KST-4711 " }, HttpStatusCode.OK);
        set.GetProperty("costCenter").GetString().ShouldBe("KST-4711");
        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", Revisor, new { costCenter = "KST-4712" }, HttpStatusCode.OK);

        var list = await SendAsync(s.Api, HttpMethod.Get, "/api/expense-cost-centers", Revisor, null, HttpStatusCode.OK);
        list.EnumerateArray().Single(p => p.GetProperty("employeeId").GetGuid() == Erika).GetProperty("costCenter").GetString().ShouldBe("KST-4712");

        var cleared = await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", Revisor, new { costCenter = "" }, HttpStatusCode.OK);
        cleared.GetProperty("costCenter").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_cost_center_that_is_too_long_or_for_somebody_without_the_right_is_refused()
    {
        var s = await StartedAsync();

        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", Revisor, new { costCenter = "12345678901" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Ben}", Revisor, new { costCenter = "4711" }, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_person_entering_expenses_never_sees_the_cost_center()
    {
        var s = await StartedAsync();
        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", Revisor, new { costCenter = "KST-4711" }, HttpStatusCode.OK);
        await SendAsync(s.Api, HttpMethod.Post, "/api/expenses", Erika, Body(s, Day, 5m), HttpStatusCode.Created);

        foreach (var url in new[] { "/api/expenses/form", "/api/expenses?month=2026-10" })
        {
            using var response = await s.Api.SendAsync(HttpMethod.Get, url, Erika, null);
            (await response.Content.ReadAsStringAsync()).ShouldNotContain("KST-4711");
            (await response.Content.ReadAsStringAsync()).ShouldNotContain("ostCenter");
        }
    }

    [Fact]
    public async Task Only_who_maintains_the_lists_maintains_the_cost_centers()
    {
        var s = await StartedAsync();

        foreach (var who in new Guid?[] { Erika, Ben, null })
        {
            var expected = who is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            await SendAsync(s.Api, HttpMethod.Get, "/api/expense-cost-centers", who, null, expected);
            await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", who, new { costCenter = "4711" }, expected);
        }
    }

    [Fact]
    public async Task The_cost_center_stands_in_the_statistic_pdf_and_excel_for_the_accounting_but_not_in_the_own_statement()
    {
        var s = await WithAccountingAsync(this);
        s.Api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ExpenseManageLists));
        await SendAsync(s.Api, HttpMethod.Put, $"/api/expense-cost-centers/{Erika}", Revisor, new { costCenter = "KST-4711" }, HttpStatusCode.OK);

        var stat = await SendAsync(s.Api, HttpMethod.Get, "/api/expenses/statistics?month=2026-10", It, null, HttpStatusCode.OK);
        var people = stat.GetProperty("people").EnumerateArray().ToList();
        people.Single(p => p.GetProperty("employeeId").GetGuid() == Erika).GetProperty("costCenter").GetString().ShouldBe("KST-4711");
        people.Single(p => p.GetProperty("employeeId").GetGuid() == Hanna).GetProperty("costCenter").ValueKind.ShouldBe(JsonValueKind.Null);

        using var pdf = await s.Api.SendAsync(HttpMethod.Get, $"/api/expenses/statistics/{Erika}/report?month=2026-10", It, null);
        Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync()).ShouldContain("Kostenstelle: KST-4711");

        using var own = await s.Api.SendAsync(HttpMethod.Get, "/api/expenses/report?month=2026-10", Erika, null);
        Encoding.ASCII.GetString(await own.Content.ReadAsByteArrayAsync()).ShouldNotContain("Kostenstelle"); // only the accounting sees it, never the person who enters the expenses

        using var xlsx = await s.Api.SendAsync(HttpMethod.Get, $"/api/expenses/statistics/{Erika}/export?month=2026-10", It, null);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync()), System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        (await reader.ReadToEndAsync()).ShouldContain("KST-4711");
    }
}
