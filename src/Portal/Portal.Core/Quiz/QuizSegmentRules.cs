using System.Text.RegularExpressions;

namespace Portal.Core.Quiz;

/// <summary>
/// Rules of a segment (decision 51): how many questions are asked (n) and how many must be right (k), and the key that its privilege is made of.
/// n = 0 means "not set up yet": the segment is skipped until the team sets it up.
/// </summary>
public static partial class QuizSegmentRules
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,29}$")]
    private static partial Regex KeyRegex();

    public static bool IsValidKey(string? key) => key is not null && KeyRegex().IsMatch(key);

    /// <summary>The privilege that lets a team maintain the questions of the segment, for example <c>quiz-sales:manage</c>.</summary>
    public static string ManagePrivilege(string key) => $"quiz-{key}:manage";

    /// <summary>What the right of a segment says in plain words, shown in Access when roles are put together.</summary>
    public static string ManageDescription(string name) =>
        $"Die Fragen des Quiz-Segments „{name}“ pflegen (anlegen, ändern, deaktivieren), die Zahl der Fragen und die nötige Trefferzahl einstellen, die Fragenstatistik sehen und Einsprüche entscheiden.";

    /// <summary>n and k against the active questions: never more questions asked than there are, never more needed than asked.</summary>
    public static IReadOnlyList<QuizProblem> ValidateSettings(int perRun, int threshold, int activeQuestions)
    {
        if (perRun == 0 && threshold == 0)
        {
            return [];
        }

        if (perRun < 1)
        {
            return [new("questionsPerRun", "Die Zahl der Fragen muss mindestens 1 sein.")];
        }

        if (perRun > activeQuestions)
        {
            return [new("questionsPerRun", $"Das Segment hat nur {activeQuestions} aktive Fragen, es können nicht mehr gestellt werden.")];
        }

        if (threshold < 1 || threshold > perRun)
        {
            return [new("passThreshold", $"Richtig sein müssen mindestens 1 und höchstens {perRun} Fragen.")];
        }

        return [];
    }

    /// <summary>Whether one active question can be taken out (deactivated) without leaving fewer than are asked.</summary>
    public static bool CanTakeOutOneQuestion(int activeQuestions, int perRun) => perRun == 0 || activeQuestions - 1 >= perRun;

    /// <summary>A hint for the team: fewer than three times the questions asked, so the rotation protects little.</summary>
    public static bool BankIsSmall(int active, int perRun) => perRun > 0 && active < 3 * perRun;
}
