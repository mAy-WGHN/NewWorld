namespace Portal.Core.Quiz;

/// <summary>Single choice (exactly one correct answer) or multiple choice (one or more).</summary>
public enum QuizQuestionKind
{
    Unknown = 0,
    SingleChoice = 1,
    MultipleChoice = 2,
}

/// <summary>Limits of questions and answers (so that nobody saves a book instead of a question).</summary>
public static class QuizLimits
{
    public const int MaxQuestionText = 1000;
    public const int MaxOptionText = 500;
    public const int MinOptions = 2;
    public const int MaxOptions = 10;
    public const int MaxSegmentName = 80;
}

/// <summary>A problem with one field of a request (the field in camel case, a plain German message).</summary>
public sealed record QuizProblem(string Field, string Message);

/// <summary>An answer as the team enters it.</summary>
public sealed record QuizOptionInput(string Text, bool Correct);

/// <summary>Why a person has to take the quiz.</summary>
public enum QuizAssignmentReason
{
    Unknown = 0,
    Initial = 1,
    Refresh = 2,
    Manual = 3,
}

public enum QuizAssignmentState
{
    Open = 0,
    Passed = 1,
}

public enum QuizAppealState
{
    Open = 0,
    Accepted = 1,
    Rejected = 2,
}
