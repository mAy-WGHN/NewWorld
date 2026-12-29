using Portal.Core.StoreChecks;

namespace Portal.Core.Tests;

/// <summary>The Filialcheck (decision 70): which points a store type gets, which of them take photos and what a filled-in check may contain.</summary>
public sealed class StoreCheckRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 28);

    private static StoreCheckContent Content(Action<StoreCheckContent>? change = null)
    {
        var content = new StoreCheckContent();
        change?.Invoke(content);
        return content;
    }

    [Theory]
    [InlineData(StoreCheckType.Vaping, 51)]
    [InlineData(StoreCheckType.Kiosk, 66)]
    [InlineData(StoreCheckType.Mixed, 66)]
    public void Each_store_type_has_its_points(StoreCheckType type, int count) =>
        StoreCheckCatalog.SectionsFor(StoreCheckCatalog.Sections, type).Sum(s => s.Items.Count).ShouldBe(count);

    [Fact]
    public void Only_vaping_has_the_advice_section_and_only_kiosk_and_mixed_have_the_shop_sections_and_figures()
    {
        StoreCheckCatalog.SectionsFor(StoreCheckCatalog.Sections, StoreCheckType.Vaping).Select(s => s.Key).ShouldBe(["exterior", "salesroom", "service", "team", "advice", "revision"]);
        StoreCheckCatalog.SectionsFor(StoreCheckCatalog.Sections, StoreCheckType.Kiosk).Select(s => s.Key).ShouldBe(["exterior", "salesroom", "service", "presentation", "selling", "stock", "team", "revision"]);
        StoreCheckCatalog.HasFigures(StoreCheckType.Vaping).ShouldBeFalse();
        StoreCheckCatalog.HasFigures(StoreCheckType.Mixed).ShouldBeTrue();
    }

    [Fact]
    public void Item_keys_are_unique()
    {
        var keys = StoreCheckCatalog.Sections.SelectMany(s => s.Items).Select(i => i.Key).ToList();
        keys.Distinct(StringComparer.Ordinal).Count().ShouldBe(keys.Count);
    }

    [Theory]
    [InlineData("exterior.1", true)]
    [InlineData("revision.17", true)]
    [InlineData("section:service", true)]
    [InlineData("service.1", false)]
    [InlineData("unknown.1", false)]
    public void Photos_are_taken_for_the_marked_points_and_for_every_section_note(string key, bool allowed) =>
        StoreCheckCatalog.AllowsPhoto(StoreCheckCatalog.Sections, key).ShouldBe(allowed);

    [Fact]
    public void An_empty_check_is_valid_and_so_is_a_filled_one() =>
        StoreCheckRules.Validate(Content(c =>
        {
            c.Answers["exterior.1"] = "bad";
            c.ItemNotes["exterior.1"] = "Schild defekt";
            c.SectionNotes["exterior"] = "Insgesamt gepflegt";
            c.Measures.Add(new StoreCheckMeasure("Schild ersetzen", "Max", Today.AddDays(7), "Schild leuchtet"));
            c.Contact = "Erika";
        }), StoreCheckCatalog.Sections).ShouldBeEmpty();

    [Theory]
    [InlineData("exterior.1", "maybe")]
    [InlineData("exterior.99", "ok")]
    public void Unknown_points_and_ratings_are_refused(string key, string rating) =>
        StoreCheckRules.Validate(Content(c => c.Answers[key] = rating), StoreCheckCatalog.Sections).ShouldNotBeEmpty();

    [Fact]
    public void Too_long_texts_too_many_measures_and_negative_figures_are_refused()
    {
        StoreCheckRules.Validate(Content(c => c.ItemNotes["exterior.1"] = new string('x', 2001)), StoreCheckCatalog.Sections).ShouldNotBeEmpty();
        StoreCheckRules.Validate(Content(c => c.Measures.AddRange(Enumerable.Repeat(new StoreCheckMeasure("a", null, null, null), 4))), StoreCheckCatalog.Sections).ShouldNotBeEmpty();
        StoreCheckRules.Validate(Content(c => c.Figures.Add(new StoreCheckFigure("revenue", -1m, null))), StoreCheckCatalog.Sections).ShouldNotBeEmpty();
        StoreCheckRules.Validate(Content(c => c.Figures.Add(new StoreCheckFigure("other", 1m, null))), StoreCheckCatalog.Sections).ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("2026-12-28", true)]
    [InlineData("2026-12-29", false)]
    [InlineData("2028-02-29", true)]
    public void The_visit_cannot_be_in_the_future(string date, bool valid)
    {
        var today = date == "2028-02-29" ? new DateOnly(2028, 3, 1) : Today;
        StoreCheckRules.IsValidVisitDate(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), today).ShouldBe(valid);
    }
}
