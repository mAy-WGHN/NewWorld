using Portal.Core.CashRegisters;

namespace Portal.Core.Tests;

public sealed class CashRegisterKindTests
{
    [Theory]
    [InlineData("register", CashRegisterKind.Register)]
    [InlineData("Register", CashRegisterKind.Register)]
    [InlineData("  KEYBOX ", CashRegisterKind.KeyBox)]
    [InlineData("keybox", CashRegisterKind.KeyBox)]
    public void Parse_reads_the_kind_in_any_case_and_ignores_blanks(string text, CashRegisterKind expected) =>
        CashRegisterKinds.Parse(text).ShouldBe(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("drawer")]
    [InlineData("key box")]
    [InlineData("1")]
    public void Parse_gives_null_for_anything_else(string? text) => CashRegisterKinds.Parse(text).ShouldBeNull();

    [Theory]
    [InlineData(CashRegisterKind.Register, "register")]
    [InlineData(CashRegisterKind.KeyBox, "keybox")]
    public void Key_is_the_lower_case_name_and_parses_back(CashRegisterKind kind, string key)
    {
        CashRegisterKinds.Key(kind).ShouldBe(key);
        CashRegisterKinds.Parse(CashRegisterKinds.Key(kind)).ShouldBe(kind);
    }

    [Fact]
    public void Only_a_register_is_counted()
    {
        CashRegisterKinds.IsCounted(CashRegisterKind.Register).ShouldBeTrue();
        CashRegisterKinds.IsCounted(CashRegisterKind.KeyBox).ShouldBeFalse();
    }
}
