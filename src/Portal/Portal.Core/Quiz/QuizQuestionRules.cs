namespace Portal.Core.Quiz;

/// <summary>What a question must look like (decision 51): a text, two to ten distinct answers, exactly one correct for single choice, at least one for multiple choice.</summary>
public static class QuizQuestionRules
{
    public static IReadOnlyList<QuizProblem> Validate(QuizQuestionKind kind, string? text, IReadOnlyList<QuizOptionInput>? options)
    {
        var problems = new List<QuizProblem>();
        if (kind is not (QuizQuestionKind.SingleChoice or QuizQuestionKind.MultipleChoice))
        {
            problems.Add(new("kind", "Bitte Einzelauswahl oder Mehrfachauswahl wählen."));
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add(new("text", "Bitte die Frage eintragen."));
        }
        else if (text.Trim().Length > QuizLimits.MaxQuestionText)
        {
            problems.Add(new("text", $"Die Frage ist zu lang (höchstens {QuizLimits.MaxQuestionText} Zeichen)."));
        }

        var list = options ?? [];
        if (list.Count < QuizLimits.MinOptions || list.Count > QuizLimits.MaxOptions)
        {
            problems.Add(new("options", $"Eine Frage braucht {QuizLimits.MinOptions} bis {QuizLimits.MaxOptions} Antworten."));
        }
        else if (list.Any(o => string.IsNullOrWhiteSpace(o.Text)))
        {
            problems.Add(new("options", "Jede Antwort braucht einen Text."));
        }
        else if (list.Any(o => o.Text.Trim().Length > QuizLimits.MaxOptionText))
        {
            problems.Add(new("options", $"Eine Antwort ist zu lang (höchstens {QuizLimits.MaxOptionText} Zeichen)."));
        }
        else if (list.Select(o => o.Text.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Count)
        {
            problems.Add(new("options", "Zwei Antworten haben denselben Text."));
        }
        else
        {
            var correct = list.Count(o => o.Correct);
            if (kind == QuizQuestionKind.SingleChoice && correct != 1)
            {
                problems.Add(new("options", "Bei Einzelauswahl muss genau eine Antwort richtig sein."));
            }
            else if (kind == QuizQuestionKind.MultipleChoice && correct < 1)
            {
                problems.Add(new("options", "Bei Mehrfachauswahl muss mindestens eine Antwort richtig sein."));
            }
        }

        return problems;
    }
}
