using BcIntegration.Core.Errors;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>Stores from the SOAP codeunit <c>GetStores</c> (data set format as the archived BC-Anbindung reads it).</summary>
public class BcStoreCodeunitTests
{
    private static Dictionary<string, string?> Settings(string path = "") => new() { ["Bc:StoresFromCodeunit"] = "true", ["Bc:StoresPath"] = path };

    [Fact]
    public async Task Number_and_name_are_read_and_the_id_stays_the_same()
    {
        await using var bc = BcTestHost.Start("stores-codeunit", Settings());

        var first = await bc.Client.GetStoresModifiedSinceAsync(null, CancellationToken.None);
        var second = await bc.Client.GetStoresModifiedSinceAsync(DateTimeOffset.UnixEpoch, CancellationToken.None);

        first.Select(s => (s.StoreNumber, s.Name, s.IsActive)).ShouldBe([("95", "HeadOffice", true), ("17", "Filiale Musterstadt & Co", true)]);
        first.Select(s => s.BcSystemId).Distinct().Count().ShouldBe(2);
        second.Select(s => s.BcSystemId).ShouldBe(first.Select(s => s.BcSystemId));
        first.ShouldAllBe(s => s.LastModified == DateTimeOffset.MinValue); // must not move the watermark
    }

    [Fact]
    public async Task With_a_page_configured_as_well_both_sources_are_used()
    {
        await using var bc = BcTestHost.Start("stores-codeunit", Settings("test/stores/v1.0/companies({companyId})/stores"));

        var stores = await bc.Client.GetStoresModifiedSinceAsync(null, CancellationToken.None);

        stores.Select(s => s.StoreNumber).ShouldBe(["F017", "95", "17"]);
    }

    [Fact]
    public async Task An_answer_without_the_stores_is_a_technical_failure_not_an_empty_list()
    {
        await using var bc = BcTestHost.Start("stores-codeunit-other", Settings());

        var ex = await Should.ThrowAsync<BcTechnicalFailureException>(() => bc.Client.GetStoresModifiedSinceAsync(null, CancellationToken.None));

        ex.Reason.ShouldBe("BcInvalidResponse");
    }
}
