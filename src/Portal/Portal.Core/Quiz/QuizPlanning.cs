namespace Portal.Core.Quiz;

public enum QuizFollowUpKind
{
    Undecided = 0,
    Passed = 1,
    RepeatSegments = 2,
    RepeatAll = 3,
}

/// <summary>What follows a submitted run (decision 51): nothing yet, done, repeat only the failed segment, or repeat everything.</summary>
public sealed record QuizFollowUp(QuizFollowUpKind Kind, IReadOnlyList<Guid> SegmentIds)
{
    /// <summary>
    /// Nothing failed: passed. Exactly one failed segment: repeat that one. Two or more: the whole quiz. As long as a segment is still open (appeals) and could
    /// change whether one or two failed, nothing is decided; two failed segments are final even when others are open.
    /// </summary>
    public static QuizFollowUp Decide(IReadOnlyList<(Guid SegmentId, QuizOutcome Outcome)> segments)
    {
        var failed = segments.Where(s => s.Outcome == QuizOutcome.Failed).Select(s => s.SegmentId).ToList();
        var open = segments.Count(s => s.Outcome == QuizOutcome.Open);
        if (failed.Count >= 2)
        {
            return new QuizFollowUp(QuizFollowUpKind.RepeatAll, []);
        }

        if (open > 0)
        {
            return new QuizFollowUp(QuizFollowUpKind.Undecided, []);
        }

        return failed.Count == 1 ? new QuizFollowUp(QuizFollowUpKind.RepeatSegments, failed) : new QuizFollowUp(QuizFollowUpKind.Passed, []);
    }
}

public sealed record QuizPlanPerson(Guid EmployeeId, DateOnly? EntryDate, DateOnly? ExitDate, bool HasOpenAssignment, bool HasAnyAssignment, DateOnly? LastPassedOn);

/// <summary>
/// <c>AssignFrom</c>: the first entry date for which new people are assigned automatically (empty: nobody, so the go-live does not assign the quiz to everybody
/// who is already there). <c>RefreshMonths</c> 0: no refresh.
/// </summary>
public sealed record QuizPlanSettings(DateOnly? AssignFrom, int RefreshMonths, int NewHireDays, int RetryDays);

public sealed record QuizPlanned(Guid EmployeeId, QuizAssignmentReason Reason, DateOnly DueOn);

/// <summary>Who gets the quiz today (decision 51): new people from their entry date, everybody a set time after the last passed quiz.</summary>
public static class QuizPlanning
{
    public static QuizPlanned? Plan(QuizPlanPerson person, QuizPlanSettings settings, DateOnly today)
    {
        if (person.HasOpenAssignment || (person.ExitDate is { } exit && exit <= today))
        {
            return null;
        }

        if (person.LastPassedOn is { } passed)
        {
            return settings.RefreshMonths > 0 && passed.AddMonths(settings.RefreshMonths) <= today
                ? new QuizPlanned(person.EmployeeId, QuizAssignmentReason.Refresh, today.AddDays(settings.RetryDays))
                : null;
        }

        if (!person.HasAnyAssignment && settings.AssignFrom is { } from && person.EntryDate is { } entry && entry >= from && entry <= today)
        {
            return new QuizPlanned(person.EmployeeId, QuizAssignmentReason.Initial, today.AddDays(settings.NewHireDays)); // found late: not overdue at once
        }

        return null;
    }
}
