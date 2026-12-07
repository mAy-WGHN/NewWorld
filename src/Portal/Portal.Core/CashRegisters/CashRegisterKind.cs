namespace Portal.Core.CashRegisters;

/// <summary>
/// What a store keeps under seal (decision 66): a cash register (<see cref="Register"/>: seal, change money and money count are kept per register) or the key
/// box (<see cref="KeyBox"/>: only the seal). Stored as text.
/// </summary>
public enum CashRegisterKind
{
    Register = 1,
    KeyBox = 2,
}

public static class CashRegisterKinds
{
    /// <summary>The kind of the text ("register", "keybox", any case); <c>null</c> if it is none.</summary>
    public static CashRegisterKind? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "register" => CashRegisterKind.Register,
        "keybox" => CashRegisterKind.KeyBox,
        _ => null,
    };

    public static string Key(CashRegisterKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>Only a cash register is counted (change money, money count); the key box has none.</summary>
    public static bool IsCounted(CashRegisterKind kind) => kind == CashRegisterKind.Register;
}
