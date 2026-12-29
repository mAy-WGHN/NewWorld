using Portal.Core.StoreChecks;

namespace Portal.Core.Tests;

public sealed class StoreCheckTemplateTests
{
    private static readonly IReadOnlyList<StoreCheckSection> Current = StoreCheckCatalog.Sections;

    private static StoreCheckSectionInput Input(StoreCheckSection s) =>
        new(s.Key, s.Title, s.Scope.ToString(), s.Hint, [.. s.Items.Select(i => new StoreCheckItemInput(i.Key, i.Text, i.Photo))]);

    private static List<StoreCheckSectionInput> All() => [.. Current.Select(Input)];

    [Fact]
    public void Existing_points_keep_their_key_and_new_ones_get_one_that_was_never_used()
    {
        var input = All();
        input[0] = input[0] with { Items = [.. input[0].Items!, new StoreCheckItemInput(null, "  Neuer Punkt  ", true)] };
        input.Add(new StoreCheckSectionInput(null, "Neuer Abschnitt", "Vaping", " ", [new StoreCheckItemInput("", "Punkt", false)]));

        var (sections, problems) = StoreCheckTemplate.Build(Current, input);

        problems.ShouldBeEmpty();
        sections[0].Items[0].Key.ShouldBe("exterior.1");
        sections[0].Items[^1].Text.ShouldBe("Neuer Punkt");
        sections[^1].Hint.ShouldBeNull();
        var added = new[] { sections[0].Items[^1].Key, sections[^1].Key, sections[^1].Items[0].Key };
        added.ShouldAllBe(k => k.Length > 0 && ("section:" + k).Length <= 40);
        added.Distinct().Count().ShouldBe(3);
        added.ShouldNotContain(k => Current.Any(s => s.Key == k) || Current.SelectMany(s => s.Items).Any(i => i.Key == k));
    }

    [Fact]
    public void Unknown_or_doubled_keys_empty_texts_and_a_store_type_without_points_are_refused()
    {
        StoreCheckTemplate.Build(Current, []).Problems.ShouldNotBeEmpty();
        StoreCheckTemplate.Build(Current, [new("x", "T", "All", null, [new(null, "P", false)])]).Problems.ShouldNotBeEmpty();
        StoreCheckTemplate.Build(Current, [Input(Current[0]), Input(Current[0])]).Problems.ShouldNotBeEmpty();
        StoreCheckTemplate.Build(Current, [new(null, "  ", "All", null, [new(null, "P", false)])]).Problems.ShouldNotBeEmpty();
        StoreCheckTemplate.Build(Current, [new(null, "T", "All", null, [])]).Problems.ShouldNotBeEmpty();
        StoreCheckTemplate.Build(Current, [new(null, "T", "nope", null, [new(null, "P", false)])]).Problems.ShouldNotBeEmpty();
        // kiosk and combined stores would have nothing to check
        StoreCheckTemplate.Build(Current, [new(null, "T", "Vaping", null, [new(null, "P", false)])]).Problems.ShouldNotBeEmpty();
    }
}
