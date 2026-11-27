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
