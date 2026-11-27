using Portal.Core.Quiz;

namespace Portal.Core.Tests;

/// <summary>Rotation and grading of the quiz (decision 51).</summary>
public sealed class QuizDrawingTests
{
    private sealed class Series(params double[] values) : IQuizRandom
    {
        private int _next;

        public double NextUniform() => values[_next++ % values.Length];
    }

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:D12}");

    [Theory]
    [InlineData(null, 3.0)]
    [InlineData(0, 1.0)]
    [InlineData(1, 1.4)]
    [InlineData(2, 1.8)]
    [InlineData(5, 3.0)]
    [InlineData(40, 3.0)]
    public void The_weight_grows_with_the_runs_since_a_question_was_seen(int? runs, double expected) =>
        QuizDrawing.Weight(runs).ShouldBe(expected, 0.0001);

    [Fact]
    public void Questions_of_the_last_run_are_out_while_enough_others_remain()
    {
        var pool = Enumerable.Range(1, 4).Select(i => new DrawCandidate(Id(i), null)).ToList();
        var last = new HashSet<Guid> { Id(1), Id(2) };

        for (var i = 0; i < 50; i++)
        {
            QuizDrawing.Draw(pool, last, 2, new Series(0.9, 0.5, 0.1, 0.7, 0.3)).ShouldBe([Id(3), Id(4)], ignoreOrder: true);
        }
    }

    [Fact]
    public void The_lock_is_lifted_when_fewer_than_n_others_remain()
    {
        var pool = Enumerable.Range(1, 3).Select(i => new DrawCandidate(Id(i), 0)).ToList();

        var drawn = QuizDrawing.Draw(pool, new HashSet<Guid> { Id(1), Id(2) }, 3, new Series(0.5));

        drawn.Count.ShouldBe(3);
    }

    [Fact]
    public void The_highest_keys_win_and_a_heavier_question_has_the_better_chance()
    {
        // same random number u for all: key = u^(1/w) is larger for a larger weight, so the never seen question wins
        var pool = new List<DrawCandidate> { new(Id(1), 0), new(Id(2), null), new(Id(3), 2) };

        QuizDrawing.Draw(pool, new HashSet<Guid>(), 1, new Series(0.5)).ShouldBe([Id(2)]);
        QuizDrawing.Draw(pool, new HashSet<Guid>(), 2, new Series(0.5)).ShouldBe([Id(2), Id(3)]);
    }

    [Fact]
    public void Never_seen_questions_are_drawn_more_often_than_seen_ones_over_many_draws()
    {
        var pool = new List<DrawCandidate> { new(Id(1), 0), new(Id(2), null) };
        var random = new Random(7);
        var wins = 0;
        const int Trials = 4000;
        for (var i = 0; i < Trials; i++)
        {
            wins += QuizDrawing.Draw(pool, new HashSet<Guid>(), 1, new Quiz1(random)).Single() == Id(2) ? 1 : 0;
        }

        // weight 3 against 1: about 75 %
        ((double)wins / Trials).ShouldBeInRange(0.70, 0.80);
    }

    private sealed class Quiz1(Random random) : IQuizRandom
    {
        public double NextUniform() => Math.Clamp(random.NextDouble(), double.Epsilon, 1 - double.Epsilon);
    }

    [Fact]
    public void Asking_for_more_questions_than_there_are_is_refused() =>
        Should.Throw<ArgumentException>(() => QuizDrawing.Draw([new DrawCandidate(Id(1), null)], new HashSet<Guid>(), 2, new Series(0.5)));

    [Fact]
    public void Shuffling_keeps_all_items()
    {
        var shuffled = QuizDrawing.Shuffle(Enumerable.Range(1, 10), new Series(0.99, 0.1, 0.5, 0.7));

        shuffled.OrderBy(x => x).ShouldBe(Enumerable.Range(1, 10));
    }

    // ------------------------------------------------------------------ grading

    [Fact]
    public void Single_and_multiple_choice_count_only_when_exactly_the_correct_answers_are_chosen()
    {
        HashSet<Guid> Set(params int[] ids) => [.. ids.Select(Id)];

        QuizGrading.Grade(Set(1), Set(1)).ShouldBe(QuizGrade.Correct);
        QuizGrading.Grade(Set(1), Set(2)).ShouldBe(QuizGrade.Wrong);
        QuizGrading.Grade(Set(1), Set()).ShouldBe(QuizGrade.Wrong);
        QuizGrading.Grade(Set(1, 2), Set(1, 2)).ShouldBe(QuizGrade.Correct);
        QuizGrading.Grade(Set(1, 2), Set(1)).ShouldBe(QuizGrade.Wrong); // no partial points
        QuizGrading.Grade(Set(1, 2), Set(1, 2, 3)).ShouldBe(QuizGrade.Wrong);
    }

    [Theory]
    [InlineData(2, 0, 2, QuizOutcome.Passed)]
    [InlineData(3, 1, 2, QuizOutcome.Passed)]
    [InlineData(0, 1, 2, QuizOutcome.Failed)] // even with the appeal won only one is right
    [InlineData(1, 0, 2, QuizOutcome.Failed)]
    [InlineData(1, 1, 2, QuizOutcome.Open)]
    [InlineData(0, 2, 2, QuizOutcome.Open)]
    public void A_segment_is_passed_failed_or_open_depending_on_the_appeals(int correct, int underReview, int threshold, QuizOutcome expected) =>
        QuizGrading.Outcome(correct, underReview, threshold).ShouldBe(expected);
}
