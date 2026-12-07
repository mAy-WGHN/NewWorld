using Portal.Core.MoneyCounts;

namespace Portal.Core.Tests;

/// <summary>The daily money count (decision 65): which fields a form has, what is valid, the total and the labels.</summary>
public sealed class MoneyCountRulesTests
{
    private static Dictionary<string, decimal?> Full(int notes = 5) => MoneyCountRules.Keys.ToDictionary(k => k, _ => (decimal?)notes);

    private static List<string> Fields(IReadOnlyList<MoneyCountProblem> problems) => [.. problems.Select(p => p.Field)];

    [Fact]
    public void The_form_has_one_field_per_euro_banknote()
    {
        MoneyCountRules.Notes.Select(n => n.Value).ShouldBe([5, 10, 20, 50, 100, 200, 500]);
        MoneyCountRules.Keys.ShouldBe(["notes.5", "notes.10", "notes.20", "notes.50", "notes.100", "notes.200", "notes.500"]);
    }

    [Fact]
    public void A_full_form_is_valid_and_zero_is_a_value()
    {
        MoneyCountRules.Validate(Full()).ShouldBeEmpty();
        MoneyCountRules.Validate(Full(0)).ShouldBeEmpty();
        MoneyCountRules.Validate(Full(MoneyCountRules.MaxNotes)).ShouldBeEmpty();
    }

    [Fact]
    public void Every_field_is_required_and_unknown_fields_are_refused()
    {
        var values = Full();
        values.Remove(MoneyCountRules.NotesKey("500"));
        values[MoneyCountRules.NotesKey("5")] = null;
        values["notes.3"] = 1;

        Fields(MoneyCountRules.Validate(values)).ShouldBe(["values.notes.3", "values.notes.5", "values.notes.500"], ignoreOrder: true);
        Fields(MoneyCountRules.Validate(null)).Count.ShouldBe(MoneyCountRules.Keys.Count);
    }

    [Fact]
    public void Counts_are_whole_numbers_within_the_limit()
    {
        var values = Full();
        values[MoneyCountRules.NotesKey("10")] = 2.5m;
        values[MoneyCountRules.NotesKey("20")] = -1;
        values[MoneyCountRules.NotesKey("50")] = MoneyCountRules.MaxNotes + 1;

        Fields(MoneyCountRules.Validate(values)).ShouldBe(["values.notes.10", "values.notes.20", "values.notes.50"], ignoreOrder: true);
    }

    [Fact]
    public void The_total_is_the_number_of_notes_times_their_value()
    {
        // 15 times 5 EUR and 20 times 10 EUR
        var values = MoneyCountRules.Keys.ToDictionary(k => k, _ => 0m);
        values[MoneyCountRules.NotesKey("5")] = 15;
        values[MoneyCountRules.NotesKey("10")] = 20;

        MoneyCountRules.Total(values).ShouldBe(275m);
        MoneyCountRules.Total(Full(1).ToDictionary(v => v.Key, v => v.Value!.Value)).ShouldBe(885m);
    }

    [Fact]
    public void Labels_name_the_banknote()
    {
        MoneyCountRules.Label(MoneyCountRules.NotesKey("5")).ShouldBe("5 €-Scheine (Anzahl)");
        MoneyCountRules.Label(MoneyCountRules.NotesKey("500")).ShouldBe("500 €-Scheine (Anzahl)");
    }
}
