using Portal.Core.Quiz;

namespace Portal.Infrastructure.Quiz;

/// <summary>
/// A segment of the quiz (decision 51): one department with its own questions. <see cref="QuestionsPerRun"/> (n) questions are drawn for every run and
/// <see cref="PassThreshold"/> (k) of them must be right; n = 0 means "not set up yet", the segment is skipped. The key is part of the privilege of the team.
/// </summary>
public sealed class QuizSegmentRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Key { get; set; }
    public required string Name { get; set; }
    public int QuestionsPerRun { get; set; }
    public int PassThreshold { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A question of a segment. Never deleted, only taken out (<see cref="IsActive"/>), so results of the past stay understandable.</summary>
public sealed class QuizQuestionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SegmentId { get; set; }
    public required string Text { get; set; }
    public QuizQuestionKind Kind { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public Guid? ChangedBy { get; set; }
    public List<QuizOptionRecord> Options { get; set; } = [];
}

/// <summary>An answer of a question; <see cref="IsCorrect"/> never leaves the service towards the people who take the quiz.</summary>
public sealed class QuizOptionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid QuestionId { get; set; }
    public required string Text { get; set; }
    public bool IsCorrect { get; set; }
    public int Position { get; set; }
}

/// <summary>
/// An obligation to take the quiz: for a person, due on a date. <see cref="ScopeSegmentIds"/> empty means the whole quiz, otherwise only these segments
/// (a repetition after one failed segment).
/// </summary>
public sealed class QuizAssignmentRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }
    public QuizAssignmentReason Reason { get; set; }
    public Guid? AssignedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateOnly DueOn { get; set; }
    public Guid[] ScopeSegmentIds { get; set; } = [];
    public QuizAssignmentState State { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>One run of an assignment: a snapshot of the drawn questions (later changes to the questions do not change a run). Class 2, never on the bus.</summary>
public sealed class QuizRunRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssignmentId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public List<QuizRunSegmentRecord> Segments { get; set; } = [];
    public List<QuizRunQuestionRecord> Questions { get; set; } = [];
}

/// <summary>The segment of a run with n and k as they were when the run started.</summary>
public sealed class QuizRunSegmentRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RunId { get; set; }
    public Guid SegmentId { get; set; }
    public required string SegmentName { get; set; }
    public int Asked { get; set; }
    public int Threshold { get; set; }
}

public sealed class QuizRunQuestionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RunId { get; set; }
    public Guid SegmentId { get; set; }
    public Guid QuestionId { get; set; }
    public int Position { get; set; }
    public required string Text { get; set; }
    public QuizQuestionKind Kind { get; set; }
    public QuizGrade Grade { get; set; }
    public List<QuizRunOptionRecord> Options { get; set; } = [];
}

public sealed class QuizRunOptionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RunQuestionId { get; set; }
    public Guid OptionId { get; set; }
    public required string Text { get; set; }
    public bool IsCorrect { get; set; }
    public bool IsSelected { get; set; }
    public int Position { get; set; }
}

/// <summary>
/// The settings of the quiz, one row (administration, decision 51). <see cref="AssignFrom"/> empty: nobody is assigned automatically; <see cref="RefreshMonths"/> 0:
/// no refresh. TODO(Entscheidung): the defaults (refresh interval, appeal period) are not decided yet; everything automatic is off until set.
/// </summary>
public sealed class QuizSettingsRecord
{
    public int Id { get; set; } = 1;
    public DateOnly? AssignFrom { get; set; }
    public int RefreshMonths { get; set; }
    public int NewHireDays { get; set; } = 14;
    public int RetryDays { get; set; } = 14;
    public int AppealDays { get; set; } = 14;
    public int OverdueDays { get; set; } = 14;
}

/// <summary>
/// An appeal against one question of a submitted run (decision 51). While it is open the question counts neither right nor wrong; the team of the segment
/// accepts (counts as right) or rejects (counts as wrong, with a reason). Class 2, goes with the person on erasure (the run is deleted with its appeals).
/// </summary>
public sealed class QuizAppealRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RunId { get; set; }
    public Guid RunQuestionId { get; set; }
    public Guid SegmentId { get; set; }
    public Guid EmployeeId { get; set; }
    public required string Reason { get; set; }
    public QuizAppealState State { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecisionReason { get; set; }
}

/// <summary>
/// A team shows the store manager that a person failed a segment (decision 51): only the segment, no details. Valid until the person passes the quiz next.
/// TODO(Entscheidung): only segments of the sharing team (assumption) and the duration.
/// </summary>
public sealed class QuizFailureShareRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }
    public Guid SegmentId { get; set; }
    public Guid SharedBy { get; set; }
    public DateTimeOffset SharedAt { get; set; }
}

/// <summary>A reminder or hint that went out for an assignment, so nothing is sent twice. <see cref="Kind"/>: <c>reminder</c> (key = index), <c>overdue</c>, <c>newhire</c>.</summary>
public sealed class QuizReminderRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssignmentId { get; set; }
    public required string Kind { get; set; }
    public int Key { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
