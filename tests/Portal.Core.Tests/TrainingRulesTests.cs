using Portal.Core.Quiz;
using Portal.Core.Trainings;

namespace Portal.Core.Tests;

/// <summary>The rules of the trainings (decision 56): what a training needs, the settings of the quiz, the steps of a person.</summary>
public sealed class TrainingRulesTests
{
    private static List<string> Fields(IReadOnlyList<QuizProblem> problems) => [.. problems.Select(p => p.Field)];

    [Fact]
    public void A_good_training_has_no_problems_and_every_field_is_checked()
    {
        TrainingRules.ValidateCourse("Gesundheitsbelehrung", "Pflicht", "Personalabteilung", 12, 14).ShouldBeEmpty();
        Fields(TrainingRules.ValidateCourse(" ", null, "Personalabteilung", 0, 14)).ShouldBe(["name"]);
        Fields(TrainingRules.ValidateCourse(new string('x', 81), null, "Personalabteilung", 0, 14)).ShouldBe(["name"]);
        Fields(TrainingRules.ValidateCourse("A", new string('x', 1001), "Personalabteilung", 0, 14)).ShouldBe(["description"]);
        Fields(TrainingRules.ValidateCourse("A", null, null, 0, 14)).ShouldBe(["ownerRole"]);
        Fields(TrainingRules.ValidateCourse("A", null, "Public User", 0, 14)).ShouldBe(["ownerRole"]);
        Fields(TrainingRules.ValidateCourse("A", null, "Former Employee", 0, 14)).ShouldBe(["ownerRole"]);
        Fields(TrainingRules.ValidateCourse("A", null, "Revision", -1, 14)).ShouldBe(["refreshMonths"]);
        Fields(TrainingRules.ValidateCourse("A", null, "Revision", 121, 14)).ShouldBe(["refreshMonths"]);
        Fields(TrainingRules.ValidateCourse("A", null, "Revision", 0, 0)).ShouldBe(["dueDays"]);
        Fields(TrainingRules.ValidateCourse("A", null, "Revision", 0, 366)).ShouldBe(["dueDays"]);
        TrainingRules.ValidateCourse("A", null, "Revision", 0, 365).ShouldBeEmpty(); // the limits themselves are fine
        TrainingRules.ValidateCourse("A", null, "Revision", 120, 1).ShouldBeEmpty();
    }

    [Fact]
    public void The_settings_follow_the_quiz_n_never_above_the_active_questions_k_never_above_n_and_zero_means_no_quiz()
    {
        TrainingRules.ValidateSettings(0, 0, 0).ShouldBeEmpty(); // a training that is only read
        TrainingRules.ValidateSettings(3, 2, 5).ShouldBeEmpty();
        TrainingRules.ValidateSettings(5, 5, 5).ShouldBeEmpty();
        Fields(TrainingRules.ValidateSettings(6, 2, 5)).ShouldBe(["questionsPerRun"]);
        Fields(TrainingRules.ValidateSettings(0, 1, 5)).ShouldBe(["questionsPerRun"]);
        Fields(TrainingRules.ValidateSettings(3, 0, 5)).ShouldBe(["passThreshold"]);
        Fields(TrainingRules.ValidateSettings(3, 4, 5)).ShouldBe(["passThreshold"]);
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(false, 3, true)]
    [InlineData(true, 3, true)]
    [InlineData(false, 0, false)]
    public void A_training_has_content_with_a_document_or_questions(bool document, int perRun, bool expected) => TrainingRules.HasContent(document, perRun).ShouldBe(expected);

    [Theory]
    [InlineData(true, 1, null, true)]
    [InlineData(true, 1, 0, true)] // an older version was read
    [InlineData(true, 2, 2, false)]
    [InlineData(false, 1, null, false)] // nothing to read
    public void The_document_has_to_be_read_again_when_a_newer_version_exists(bool document, int version, int? read, bool expected) =>
        TrainingRules.NeedsReading(document, version, read).ShouldBe(expected);

    [Fact]
    public void Reading_completes_a_training_only_when_there_is_a_document_and_no_quiz()
    {
        TrainingRules.CompletesByReading(true, 0).ShouldBeTrue();
        TrainingRules.CompletesByReading(true, 3).ShouldBeFalse();
        TrainingRules.CompletesByReading(false, 0).ShouldBeFalse();
    }

    [Fact]
    public void The_step_of_a_person_goes_from_reading_to_the_quiz_to_done()
    {
        TrainingRules.StepOf(true, 1, null, 3, QuizAssignmentState.Open).ShouldBe(TrainingStep.Read);
        TrainingRules.StepOf(true, 1, 1, 3, QuizAssignmentState.Open).ShouldBe(TrainingStep.Quiz);
        TrainingRules.StepOf(false, 0, null, 3, QuizAssignmentState.Open).ShouldBe(TrainingStep.Quiz); // no document: the quiz at once
        TrainingRules.StepOf(true, 1, 1, 3, QuizAssignmentState.Passed).ShouldBe(TrainingStep.Done);
        TrainingRules.StepOf(true, 2, 1, 3, QuizAssignmentState.Passed).ShouldBe(TrainingStep.Done); // done stays done
        TrainingRules.StepOf(true, 1, 1, 0, QuizAssignmentState.Open).ShouldBe(TrainingStep.Done); // only reading, read
    }
}
