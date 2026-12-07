using Portal.Core.Quiz;

namespace Portal.Core.Trainings;

/// <summary>Limits of a training (so that nobody saves a book instead of a description).</summary>
public static class TrainingLimits
{
    public const int MaxName = 80;
    public const int MaxDescription = 1000;
    public const int MaxRefreshMonths = 120;
    public const int MaxDueDays = 365;
    public const long MaxDocumentBytes = 10 * 1024 * 1024;
    public const int MaxSignatureBytes = 300 * 1024;
}

/// <summary>Where a person stands with one training: read the document, take the quiz, or done.</summary>
public enum TrainingStep
{
    Read = 1,
    Quiz = 2,
    Done = 3,
}

/// <summary>
/// Rules of the trainings (decision 56): additional quizzes of the Head Office with a PDF that is read first. The questions follow the rules of the quiz
/// (<see cref="QuizQuestionRules"/>, n never above the active questions). A training without questions (n = 0) is only a confirmation of reading.
/// </summary>
public static class TrainingRules
{
    /// <summary>Roles that fit (almost) everybody: a training of such a role would make all employees its team. Names as in Access.</summary>
    public static readonly IReadOnlySet<string> EveryoneRoles = new HashSet<string>(StringComparer.Ordinal) { "Public User", "Former Employee" };

    public static IReadOnlyList<QuizProblem> ValidateCourse(string? name, string? description, string? ownerRole, int refreshMonths, int dueDays)
    {
        var problems = new List<QuizProblem>();
        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add(new("name", "Bitte einen Namen eintragen."));
        }
        else if (name.Trim().Length > TrainingLimits.MaxName)
        {
            problems.Add(new("name", $"Der Name ist zu lang (höchstens {TrainingLimits.MaxName} Zeichen)."));
        }

        if (description is { } text && text.Trim().Length > TrainingLimits.MaxDescription)
        {
            problems.Add(new("description", $"Die Beschreibung ist zu lang (höchstens {TrainingLimits.MaxDescription} Zeichen)."));
        }

        if (string.IsNullOrWhiteSpace(ownerRole))
        {
            problems.Add(new("ownerRole", "Bitte die Rolle wählen, die die Schulung pflegt."));
        }
        else if (EveryoneRoles.Contains(ownerRole.Trim()))
        {
            problems.Add(new("ownerRole", "Diese Rolle haben alle Mitarbeitenden. Bitte eine Rolle des Teams wählen."));
        }

        if (refreshMonths is < 0 or > TrainingLimits.MaxRefreshMonths)
        {
            problems.Add(new("refreshMonths", $"Der Abstand der Wiederholung muss zwischen 0 (keine) und {TrainingLimits.MaxRefreshMonths} Monaten liegen."));
        }

        if (dueDays is < 1 or > TrainingLimits.MaxDueDays)
        {
            problems.Add(new("dueDays", $"Die Frist muss zwischen 1 und {TrainingLimits.MaxDueDays} Tagen liegen."));
        }

        return problems;
    }

    /// <summary>n and k against the active questions (the rules of the quiz, in the words of the trainings): never more asked than there are, never more needed than asked.</summary>
    public static IReadOnlyList<QuizProblem> ValidateSettings(int perRun, int threshold, int activeQuestions)
    {
        if (perRun == 0 && threshold == 0)
        {
            return []; // no quiz: reading the document is all there is
        }

        if (perRun < 1)
        {
            return [new("questionsPerRun", "Die Zahl der Fragen muss mindestens 1 sein (oder 0 für eine Schulung ohne Quiz).")];
        }

        if (perRun > activeQuestions)
        {
            return [new("questionsPerRun", $"Die Schulung hat nur {activeQuestions} aktive Fragen, es können nicht mehr gestellt werden.")];
        }

        if (threshold < 1 || threshold > perRun)
        {
            return [new("passThreshold", $"Richtig sein müssen mindestens 1 und höchstens {perRun} Fragen.")];
        }

        return [];
    }

    /// <summary>Whether somebody can do anything with the training: there is a document to read or questions to answer.</summary>
    public static bool HasContent(bool hasDocument, int questionsPerRun) => hasDocument || questionsPerRun > 0;

    /// <summary>The person still has to confirm that they read the document: there is one, and what they confirmed is not its current version.</summary>
    public static bool NeedsReading(bool hasDocument, int documentVersion, int? readVersion) => hasDocument && readVersion != documentVersion;

    /// <summary>Confirming the reading is all there is to do: a document and no questions.</summary>
    public static bool CompletesByReading(bool hasDocument, int questionsPerRun) => hasDocument && questionsPerRun == 0;

    public static TrainingStep StepOf(bool hasDocument, int documentVersion, int? readVersion, int questionsPerRun, QuizAssignmentState state)
    {
        if (state == QuizAssignmentState.Passed)
        {
            return TrainingStep.Done;
        }

        return NeedsReading(hasDocument, documentVersion, readVersion) ? TrainingStep.Read : questionsPerRun > 0 ? TrainingStep.Quiz : TrainingStep.Done;
    }
}

/// <summary>The drawn signature: a PNG (checked by its content) of limited size.</summary>
public static class TrainingSignatureRules
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads the PNG from base64 (a <c>data:image/png;base64,</c> prefix is allowed).</summary>
    /// <returns>The bytes, or <c>null</c> with the reason in <paramref name="problem"/>.</returns>
    public static byte[]? TryRead(string? base64, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(base64))
        {
            problem = "Bitte unterschreiben (mit Maus oder Finger im Feld zeichnen).";
            return null;
        }

        var text = base64.Trim();
        var comma = text.IndexOf(',', StringComparison.Ordinal);
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
        {
            text = text[(comma + 1)..];
        }

        if (text.Length > TrainingLimits.MaxSignatureBytes * 2)
        {
            problem = "Die Unterschrift ist zu groß.";
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            problem = "Die Unterschrift ist kein gültiges Bild.";
            return null;
        }

        if (bytes.Length > TrainingLimits.MaxSignatureBytes)
        {
            problem = "Die Unterschrift ist zu groß.";
            return null;
        }

        if (bytes.Length < PngHeader.Length || !bytes.AsSpan(0, PngHeader.Length).SequenceEqual(PngHeader))
        {
            problem = "Die Unterschrift muss ein PNG-Bild sein.";
            return null;
        }

        return bytes;
    }
}

/// <summary>Where the PDF files of the trainings live (files, outside the web root, only reachable through the API after the sign-in), named by the random id.</summary>
public interface ITrainingDocumentStorage
{
    Task SaveAsync(Guid id, Stream content, CancellationToken cancellationToken);

    /// <returns>The content, or <c>null</c> if there is no such file.</returns>
    Stream? Open(Guid id);

    void Delete(Guid id);
}
