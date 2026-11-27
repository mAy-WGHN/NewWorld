namespace Portal.Core.Quiz;

/// <summary>How a question of a run counts. <c>Pending</c>: not submitted yet. <c>UnderReview</c> ("zu prüfen", an appeal is open): neither right nor wrong.</summary>
public enum QuizGrade
{
    Pending = 0,
    Correct = 1,
    Wrong = 2,
    UnderReview = 3,
}

/// <summary>Where a segment stands in a run. <c>Open</c> only while appeals can still change the result.</summary>
public enum QuizOutcome
{
    Open = 0,
    Passed = 1,
    Failed = 2,
}

/// <summary>Grading in the service (decision 51): multiple choice only counts when exactly the correct answers were chosen, no partial points.</summary>
public static class QuizGrading
{
    public static QuizGrade Grade(IReadOnlySet<Guid> correct, IReadOnlySet<Guid> selected) =>
        selected.SetEquals(correct) ? QuizGrade.Correct : QuizGrade.Wrong;

    /// <summary>With <c>c</c> right, <c>u</c> under review and <c>k</c> needed: c ≥ k passed, c + u &lt; k failed, otherwise open.</summary>
    public static QuizOutcome Outcome(int correct, int underReview, int threshold)
    {
        if (correct >= threshold)
        {
            return QuizOutcome.Passed;
        }

        return correct + underReview < threshold ? QuizOutcome.Failed : QuizOutcome.Open;
    }
}
