namespace Portal.Infrastructure.StoreRegisters;

/// <summary>
/// The short code BC uses for the store as a work location ("HO"). BC does not deliver which store number it belongs to, so the Head Office
/// maintains it once. Own table, because the copy of the stores is only written from messages.
/// </summary>
public sealed class StoreCodeRecord
{
    public const int MaxLength = 20;

    public Guid StoreId { get; set; }

    /// <summary>Upper case, as in BC; unique over all stores.</summary>
    public required string Code { get; set; }
}
