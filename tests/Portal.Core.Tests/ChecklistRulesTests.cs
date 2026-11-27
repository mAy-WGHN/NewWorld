using Portal.Core.Checklists;

namespace Portal.Core.Tests;

/// <summary>On- and offboarding lists (decision 53).</summary>
public sealed class ChecklistRulesTests
{
    private static readonly Guid Group = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly DateOnly Today = new(2026, 11, 27);

    [Theory]
    [InlineData(-7, "2026-12-25")]
    [InlineData(0, "2027-01-01")]
    [InlineData(14, "2027-01-15")]
    [InlineData(60, "2027-03-02")]
    public void The_due_date_is_the_reference_date_plus_the_offset(int offset, string expected) =>
        ChecklistRules.DueOn(new DateOnly(2027, 1, 1), offset).ShouldBe(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void The_due_date_crosses_months_years_and_the_leap_day()
    {
        ChecklistRules.DueOn(new DateOnly(2028, 3, 1), -1).ShouldBe(new DateOnly(2028, 2, 29));
        ChecklistRules.DueOn(new DateOnly(2026, 12, 20), 14).ShouldBe(new DateOnly(2027, 1, 3));
    }

    [Fact]
    public void A_good_point_has_no_problems_and_a_bad_one_says_what_is_wrong()
    {
        ChecklistRules.ValidateTemplateItem(ChecklistKind.Onboarding, "Laptop bestellen", null, ChecklistResponsible.Group, Group, -7).ShouldBeEmpty();
        ChecklistRules.ValidateTemplateItem(ChecklistKind.Offboarding, "Schlüssel", "zurück", ChecklistResponsible.StoreManager, null, 0).ShouldBeEmpty();

        ChecklistRules.ValidateTemplateItem(ChecklistKind.Unknown, " ", null, ChecklistResponsible.Unknown, null, 999)
            .Select(p => p.Field).ShouldBe(["kind", "title", "responsible", "dueOffsetDays"]);
        ChecklistRules.ValidateTemplateItem(ChecklistKind.Onboarding, "x", null, ChecklistResponsible.Group, null, 0).Single().Field.ShouldBe("groupId");
        ChecklistRules.ValidateTemplateItem(ChecklistKind.Onboarding, "x", null, ChecklistResponsible.StoreManager, Group, 0).Single().Field.ShouldBe("groupId");
        ChecklistRules.ValidateTemplateItem(ChecklistKind.Onboarding, new string('x', 201), new string('y', 1001), ChecklistResponsible.StoreManager, null, 0)
            .Select(p => p.Field).ShouldBe(["title", "description"]);
    }

    [Theory]
    [InlineData(-120, true)]
    [InlineData(-121, false)]
    [InlineData(365, true)]
    [InlineData(366, false)]
    public void The_offset_has_limits(int offset, bool fine) =>
        (ChecklistRules.ValidateTemplateItem(ChecklistKind.Onboarding, "x", null, ChecklistResponsible.StoreManager, null, offset).Count == 0).ShouldBe(fine);

    [Fact]
    public void Nobody_gets_a_list_automatically_without_a_start_date_and_before_it()
    {
        var entry = new DateOnly(2026, 12, 1);
        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, entry, null, null, false, Today).ShouldBeNull();
        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, entry, null, new DateOnly(2026, 12, 2), false, Today).ShouldBeNull(); // existing staff
        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, entry, null, new DateOnly(2026, 12, 1), false, Today).ShouldBe(entry);
        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, null, null, new DateOnly(2026, 1, 1), false, Today).ShouldBeNull();
    }

    [Fact]
    public void A_list_is_made_once_and_the_offboarding_follows_the_exit_date()
    {
        var from = new DateOnly(2026, 11, 1);
        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, Today, null, from, alreadyHasList: true, Today).ShouldBeNull();
        ChecklistRules.AutomaticReference(ChecklistKind.Offboarding, new DateOnly(2020, 1, 1), null, from, false, Today).ShouldBeNull(); // no exit date
        ChecklistRules.AutomaticReference(ChecklistKind.Offboarding, new DateOnly(2020, 1, 1), new DateOnly(2027, 1, 31), from, false, Today).ShouldBe(new DateOnly(2027, 1, 31));
        ChecklistRules.AutomaticReference(ChecklistKind.Offboarding, new DateOnly(2020, 1, 1), new DateOnly(2026, 10, 31), from, false, Today).ShouldBeNull(); // left before the start date
    }

    [Fact]
    public void Somebody_who_has_left_does_not_get_an_onboarding_list()
    {
        var from = new DateOnly(2026, 1, 1);

        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, new DateOnly(2026, 6, 1), new DateOnly(2026, 11, 1), from, false, Today).ShouldBeNull();
        ChecklistRules.AutomaticReference(ChecklistKind.Onboarding, new DateOnly(2026, 6, 1), new DateOnly(2026, 12, 31), from, false, Today).ShouldBe(new DateOnly(2026, 6, 1));
    }

    [Fact]
    public void Progress_counts_done_total_and_open_points_past_their_due_date()
    {
        var progress = ChecklistRules.Progress(
            [(ChecklistItemState.Done, new DateOnly(2026, 11, 1)), (ChecklistItemState.Open, new DateOnly(2026, 11, 26)), (ChecklistItemState.Open, Today), (ChecklistItemState.Open, Today.AddDays(1))], Today);

        progress.ShouldBe((1, 4, 1)); // due today is not overdue yet; a done point is never overdue
    }
}
