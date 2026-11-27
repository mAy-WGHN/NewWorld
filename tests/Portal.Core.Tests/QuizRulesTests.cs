using Portal.Core.Quiz;

namespace Portal.Core.Tests;

public class QuizRulesTests
{
    private static QuizOptionInput Option(string text, bool correct) => new(text, correct);

    private static IReadOnlyList<string> Fields(IReadOnlyList<QuizProblem> problems) => [.. problems.Select(p => p.Field).Distinct()];

    // ------------------------------------------------------------------ questions

    [Fact]
    public void A_single_choice_question_has_exactly_one_correct_answer()
    {
        QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Was ist 2+2?", [Option("3", false), Option("4", true), Option("5", false)]).ShouldBeEmpty();

        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [Option("a", false), Option("b", false)])).ShouldBe(["options"]);
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [Option("a", true), Option("b", true)])).ShouldBe(["options"]);
    }

    [Fact]
    public void A_multiple_choice_question_has_at_least_one_correct_answer_and_may_have_several()
    {
        QuizQuestionRules.Validate(QuizQuestionKind.MultipleChoice, "Frage", [Option("a", true), Option("b", true), Option("c", false)]).ShouldBeEmpty();
        QuizQuestionRules.Validate(QuizQuestionKind.MultipleChoice, "Frage", [Option("a", true), Option("b", false)]).ShouldBeEmpty();

        Fields(QuizQuestionRules.Validate(QuizQuestionKind.MultipleChoice, "Frage", [Option("a", false), Option("b", false)])).ShouldBe(["options"]);
    }

    [Fact]
    public void A_question_needs_a_text_and_at_least_two_filled_distinct_answers_and_not_too_many()
    {
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "  ", [Option("a", true), Option("b", false)])).ShouldBe(["text"]);
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [Option("a", true)])).ShouldBe(["options"]);
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [Option("a", true), Option(" ", false)])).ShouldBe(["options"]);
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [Option("Ja", true), Option(" ja ", false)])).ShouldBe(["options"]); // the same twice
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [.. Enumerable.Range(0, QuizLimits.MaxOptions + 1).Select(i => Option($"o{i}", i == 0))])).ShouldBe(["options"]);
    }

    [Fact]
    public void Texts_that_are_too_long_are_refused_and_an_unknown_kind_too()
    {
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, new string('x', QuizLimits.MaxQuestionText + 1), [Option("a", true), Option("b", false)])).ShouldBe(["text"]);
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.SingleChoice, "Frage", [Option(new string('y', QuizLimits.MaxOptionText + 1), true), Option("b", false)])).ShouldBe(["options"]);
        Fields(QuizQuestionRules.Validate(QuizQuestionKind.Unknown, "Frage", [Option("a", true), Option("b", false)])).ShouldBe(["kind"]);
    }

    // ------------------------------------------------------------------ segment settings

    [Theory]
    [InlineData(3, 2, 100, true)]
    [InlineData(100, 100, 100, true)]
    [InlineData(3, 3, 3, true)]
    [InlineData(0, 0, 100, true)] // 0 = not set up yet, the segment is skipped
    [InlineData(101, 1, 100, false)] // never more than the questions there are
    [InlineData(103, 100, 100, false)]
    [InlineData(3, 4, 100, false)] // more must be right than are asked
    [InlineData(3, 0, 100, false)] // asked, but nothing needed
    [InlineData(-1, 0, 100, false)]
    [InlineData(1, 1, 0, false)] // nothing to ask
    public void The_number_of_questions_never_exceeds_the_active_questions_and_the_threshold_never_exceeds_the_number(int perRun, int threshold, int active, bool ok) =>
        QuizSegmentRules.ValidateSettings(perRun, threshold, active).Count.ShouldBe(ok ? 0 : 1);

    [Theory]
    [InlineData(100, 3, true)]
    [InlineData(4, 3, true)]
    [InlineData(3, 3, false)] // one less would leave fewer questions than are asked
    [InlineData(1, 0, true)] // not set up: nothing to protect
    public void A_question_can_only_be_taken_out_while_enough_stay(int active, int perRun, bool allowed) =>
        QuizSegmentRules.CanTakeOutOneQuestion(active, perRun).ShouldBe(allowed);

    [Theory]
    [InlineData("sales", true)]
    [InlineData("finanz-buchhaltung", true)]
    [InlineData("it", true)]
    [InlineData("a", false)]
    [InlineData("Sales", false)]
    [InlineData("sales team", false)]
    [InlineData("-sales", false)]
    [InlineData("sales:manage", false)]
    public void A_segment_key_is_short_lower_case_and_safe_to_put_into_a_privilege(string key, bool ok) => QuizSegmentRules.IsValidKey(key).ShouldBe(ok);

    [Fact]
    public void The_privilege_of_a_segment_follows_its_key() => QuizSegmentRules.ManagePrivilege("sales").ShouldBe("quiz-sales:manage");

    [Fact]
    public void A_small_question_bank_gets_a_hint()
    {
        QuizSegmentRules.BankIsSmall(active: 8, perRun: 3).ShouldBeTrue(); // fewer than three times the questions asked
        QuizSegmentRules.BankIsSmall(active: 9, perRun: 3).ShouldBeFalse();
        QuizSegmentRules.BankIsSmall(active: 2, perRun: 0).ShouldBeFalse();
    }
}
