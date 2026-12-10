namespace Portal.Core.StoreKeys;

/// <summary>
/// How a step of a digital key ended (decision 67). A handover starts as <see cref="Pending"/> and only becomes <see cref="Accepted"/> when the recipient
/// confirms; <see cref="Assigned"/> is what the administration sets directly (first holder or a correction). Stored as text.
/// </summary>
public enum StoreKeyTransferStatus
{
    Pending = 1,
    Accepted = 2,
    Declined = 3,
    Cancelled = 4,
    Assigned = 5,
}
