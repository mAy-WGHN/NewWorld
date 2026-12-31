using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BcIntegration.Core.Errors;
using BcIntegration.Core.MasterData;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Stores from the SOAP codeunit <c>GetStores</c> of LS Central, the call the archived BC-Anbindung and the Inventur API make.</summary>
public sealed partial class BcClient
{
    private const string StoresCodeunit = "GetStores";
    private const string StoresDataSet = "LSC Store";

    /// <summary>
    /// Always all stores: the codeunit knows no change date, the comparison with the last published state finds the real changes.
    /// TODO(BC-Modell): address, opening hours and "closed" are not read, the fields of the data set for them are not confirmed.
    /// </summary>
    private async Task<IReadOnlyList<BcStore>> GetStoresFromCodeunitAsync(CancellationToken cancellationToken)
    {
        // storeGetType 1 = all stores (found out live for the Inventur API)
        var (value, rejection) = await CallCodeunitAsync(
            StoresCodeunit, "GetStores", cancellationToken, ("storeGetType", "1"), ("searchText", string.Empty), ("includeDetail", "true"));
        if (rejection is not null)
        {
            throw new BcTechnicalFailureException("BcUnknownRefusal");
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            if (FindDataSet(document.RootElement) is not { } dataSet)
            {
                throw new BcTechnicalFailureException("BcInvalidResponse");
            }

            var fields = dataSet.GetProperty("DataSetFields").EnumerateArray()
                .ToDictionary(f => f.GetProperty("FieldName").GetString() ?? string.Empty, f => f.GetProperty("FieldIndex").GetInt32());
            var number = fields["No."];
            var name = fields["Name"];
            return [.. dataSet.GetProperty("DataSetRows").EnumerateArray()
                .Select(row => row.GetProperty("Fields").EnumerateArray().ToDictionary(f => f.GetProperty("FieldIndex").GetInt32(), f => f.GetProperty("FieldValue").ToString().Trim()))
                .Select(row => (Number: row.GetValueOrDefault(number, string.Empty), Name: row.GetValueOrDefault(name, string.Empty)))
                .Where(s => s.Number.Length > 0 && s.Name.Length > 0)
                .Select(s => new BcStore(StoreSystemId(s.Number), s.Number, s.Name, null, [], IsActive: true, DateTimeOffset.MinValue))];
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new BcTechnicalFailureException("BcInvalidResponse");
        }
    }

    /// <summary>The codeunit delivers no SystemId; the store number is the key in BC, so the ID is derived from it and stays the same.</summary>
    private static Guid StoreSystemId(string storeNumber) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{StoresDataSet}/{storeNumber}")).AsSpan(0, 16));

    private static JsonElement? FindDataSet(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().Select(FindDataSet).FirstOrDefault(found => found is not null);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return element.TryGetProperty("DynDataSet", out var dataSet) && dataSet.TryGetProperty("DataSetName", out var name) && name.GetString() == StoresDataSet
            ? dataSet
            : element.EnumerateObject().Select(p => FindDataSet(p.Value)).FirstOrDefault(found => found is not null);
    }
}
