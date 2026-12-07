using Portal.Core.Quiz;

namespace Portal.Infrastructure.Trainings;

/// <summary>
/// A training (decision 56): an additional quiz with a PDF, created and maintained by a role of the Head Office. The people of <see cref="OwnerRole"/> (with the
/// right to create trainings) maintain it. <see cref="QuestionsPerRun"/> (n) questions are drawn, <see cref="PassThreshold"/> (k) must be right; n = 0: reading
/// the document is all there is. <see cref="DocumentVersion"/> rises when the PDF is replaced; whoever read an older one reads again.
/// </summary>
public sealed class TrainingCourseRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string Description { get; set; } = string.Empty;
    public required string OwnerRole { get; set; }
    public bool IsActive { get; set; } = true;
    public int QuestionsPerRun { get; set; }
    public int PassThreshold { get; set; }

    /// <summary>Months after which the training is assigned again (0: never).</summary>
    public int RefreshMonths { get; set; }

    public int DueDays { get; set; } = 14;

    /// <summary>New people get the training from their entry date on (as soon as the quiz is set up to assign automatically).</summary>
    public bool AssignOnHire { get; set; } = true;

    /// <summary>Confirming the reading needs a drawn signature ("zur Kenntnis genommen"); only possible with a document.</summary>
    public bool RequiresSignature { get; set; }

    public Guid? DocumentId { get; set; }
    public string? DocumentName { get; set; }
    public long? DocumentLength { get; set; }
    public int DocumentVersion { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public bool HasDocument => DocumentId is not null;
}

/// <summary>A question of a training. Never deleted, only taken out, so results of the past stay understandable.</summary>
public sealed class TrainingQuestionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid CourseId { get; set; }
    public required string Text { get; set; }
    public QuizQuestionKind Kind { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public Guid? ChangedBy { get; set; }
    public List<TrainingOptionRecord> Options { get; set; } = [];
}

public sealed class TrainingOptionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid QuestionId { get; set; }
    public required string Text { get; set; }
    public bool IsCorrect { get; set; }
    public int Position { get; set; }
}

/// <summary>An obligation of a person to do a training: read the document (<see cref="ReadAt"/> with the version that was read) and pass the quiz.</summary>
public sealed class TrainingAssignmentRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid CourseId { get; set; }
    public Guid EmployeeId { get; set; }
    public QuizAssignmentReason Reason { get; set; }
    public Guid? AssignedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateOnly DueOn { get; set; }
    public QuizAssignmentState State { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public int? ReadVersion { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>One run of the quiz of an assignment: a snapshot of the drawn questions with the answers (JSON, class 2, never on the bus, not in the audit log).</summary>
public sealed class TrainingRunRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssignmentId { get; set; }
    public Guid CourseId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public int Asked { get; set; }
    public int Threshold { get; set; }
    public int? Correct { get; set; }
    public bool? Passed { get; set; }
    public required string Snapshot { get; set; }
}

/// <summary>
/// The drawn signature of a person for one reading of a document (PNG, class 2: never on the bus, not in the audit log, deleted with the erasure). One row
/// per confirmation, so the version of the document that was acknowledged stays provable.
/// </summary>
public sealed class TrainingSignatureRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssignmentId { get; set; }
    public Guid CourseId { get; set; }
    public Guid EmployeeId { get; set; }
    public int DocumentVersion { get; set; }
    public DateTimeOffset SignedAt { get; set; }
    public required byte[] Png { get; set; }
}

/// <summary>A reminder that went out for an assignment, so nothing is sent twice.</summary>
public sealed class TrainingReminderRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssignmentId { get; set; }
    public int Key { get; set; }
    public DateTimeOffset SentAt { get; set; }
}

/// <summary>The drawn question of a run as it is stored in the snapshot.</summary>
public sealed class TrainingSnapshotQuestion
{
    public Guid QuestionId { get; set; }
    public string Text { get; set; } = string.Empty;
    public QuizQuestionKind Kind { get; set; }
    public QuizGrade Grade { get; set; }
    public List<TrainingSnapshotOption> Options { get; set; } = [];
}

public sealed class TrainingSnapshotOption
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool Correct { get; set; }
    public bool Selected { get; set; }
}
