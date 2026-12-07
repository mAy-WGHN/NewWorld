using Portal.Core.Closing;

namespace Portal.Core.Tests;

/// <summary>The closing wizard (docs/ladenschluss.md): what a module needs and when a run can be completed (everything shown is mandatory).</summary>
public sealed class ClosingRulesTests
{
    private static readonly IReadOnlyList<(string? Title, string? Hint)> OnePoint = [("Maschine reinigen", null)];

    private static List<string> Fields(IReadOnlyList<ClosingProblem> problems) => [.. problems.Select(p => p.Field)];

    [Fact]
    public void A_checklist_with_a_name_and_points_is_valid_and_the_hint_is_optional()
    {
        ClosingRules.Validate("Kaffeemaschine", ClosingRules.ChecklistKind, null, [("Reinigen", null), ("Bohnen auffüllen", "Behälter bis zur Markierung")]).ShouldBeEmpty();
    }

    [Fact]
    public void A_module_needs_a_name_and_a_known_kind()
    {
        Fields(ClosingRules.Validate(" ", ClosingRules.ChecklistKind, null, OnePoint)).ShouldBe(["name"]);
        Fields(ClosingRules.Validate(new string('x', ClosingRules.MaxNameLength + 1), ClosingRules.ChecklistKind, null, OnePoint)).ShouldBe(["name"]);
        Fields(ClosingRules.Validate("Kasse", "Other", null, OnePoint)).ShouldBe(["kind"]);
        Fields(ClosingRules.Validate("Kasse", null, null, OnePoint)).ShouldBe(["kind"]);
    }

    [Fact]
    public void A_checklist_needs_points_with_titles_within_the_limits()
    {
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, [])).ShouldBe(["items"]);
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, null)).ShouldBe(["items"]);
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, [("ok", null), (" ", null)])).ShouldBe(["items[1].title"]);
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, [(new string('t', ClosingRules.MaxTitleLength + 1), null)])).ShouldBe(["items[0].title"]);
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, [("ok", new string('h', ClosingRules.MaxHintLength + 1))])).ShouldBe(["items[0].hint"]);
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, [.. Enumerable.Repeat(("p", (string?)null), ClosingRules.MaxItems + 1)])).ShouldBe(["items"]);
        ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, null, [.. Enumerable.Repeat(("p", (string?)null), ClosingRules.MaxItems)]).ShouldBeEmpty();
    }

    [Fact]
    public void A_checklist_has_no_embedded_form()
    {
        Fields(ClosingRules.Validate("Kaffee", ClosingRules.ChecklistKind, ClosingEmbeddedTypes.ChangeCount, OnePoint)).ShouldBe(["embeddedKey"]);
    }

    [Fact]
    public void An_embedded_module_needs_a_known_form_and_has_no_points()
    {
        ClosingRules.Validate("Wechselgeld", ClosingRules.EmbeddedKind, ClosingEmbeddedTypes.ChangeCount, []).ShouldBeEmpty();
        ClosingRules.Validate("Wechselgeld", ClosingRules.EmbeddedKind, ClosingEmbeddedTypes.ChangeCount, null).ShouldBeEmpty();
        Fields(ClosingRules.Validate("Wechselgeld", ClosingRules.EmbeddedKind, "unknown", [])).ShouldBe(["embeddedKey"]);
        Fields(ClosingRules.Validate("Wechselgeld", ClosingRules.EmbeddedKind, null, [])).ShouldBe(["embeddedKey"]);
        Fields(ClosingRules.Validate("Wechselgeld", ClosingRules.EmbeddedKind, ClosingEmbeddedTypes.ChangeCount, OnePoint)).ShouldBe(["items"]);
    }

    [Fact]
    public void Embedded_forms_have_a_label()
    {
        ClosingEmbeddedTypes.Exists(ClosingEmbeddedTypes.ChangeCount).ShouldBeTrue();
        ClosingEmbeddedTypes.Exists("nope").ShouldBeFalse();
        ClosingEmbeddedTypes.Label(ClosingEmbeddedTypes.ChangeCount).ShouldBe("Wechselgeld zählen");
    }

    // ------------------------------------------------------------------ what is open

    private static readonly Guid P1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid P2 = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private static readonly ClosingSnapshotModule Coffee = new(Guid.NewGuid(), "Kaffeemaschine", ClosingRules.ChecklistKind, null, [new(P1, "Reinigen", null), new(P2, "Bohnen auffüllen", "bis zur Markierung")]);
    private static readonly ClosingSnapshotModule Cash = new(Guid.NewGuid(), "Wechselgeld", ClosingRules.EmbeddedKind, ClosingEmbeddedTypes.ChangeCount, []);

    [Fact]
    public void Everything_is_open_until_it_is_ticked_or_done()
    {
        var open = ClosingRules.Open([Coffee, Cash], new HashSet<Guid>(), _ => false);

        open.Select(o => (o.ModuleName, o.Title)).ShouldBe([("Kaffeemaschine", "Reinigen"), ("Kaffeemaschine", "Bohnen auffüllen"), ("Wechselgeld", null)]);
    }

    [Fact]
    public void A_run_is_complete_when_every_point_is_ticked_and_every_embedded_module_is_done()
    {
        ClosingRules.Open([Coffee, Cash], new HashSet<Guid> { P1, P2 }, key => key == ClosingEmbeddedTypes.ChangeCount).ShouldBeEmpty();
    }

    [Fact]
    public void One_open_point_or_one_missing_count_is_enough_to_block()
    {
        ClosingRules.Open([Coffee, Cash], new HashSet<Guid> { P1 }, _ => true).Select(o => o.Title).ShouldBe(["Bohnen auffüllen"]);
        ClosingRules.Open([Coffee, Cash], new HashSet<Guid> { P1, P2 }, _ => false).Select(o => o.ModuleName).ShouldBe(["Wechselgeld"]);
    }

    [Fact]
    public void A_form_the_service_does_not_know_never_counts_as_done()
    {
        var unknown = new ClosingSnapshotModule(Guid.NewGuid(), "Alt", ClosingRules.EmbeddedKind, "gone", []);

        ClosingRules.Open([unknown], new HashSet<Guid>(), key => key == ClosingEmbeddedTypes.ChangeCount).Count.ShouldBe(1);
        ClosingRules.Open([new ClosingSnapshotModule(Guid.NewGuid(), "Leer", ClosingRules.EmbeddedKind, null, [])], new HashSet<Guid>(), _ => true).Count.ShouldBe(1);
    }

    [Fact]
    public void A_run_without_modules_has_nothing_open()
    {
        ClosingRules.Open([], new HashSet<Guid>(), _ => false).ShouldBeEmpty();
    }
}
