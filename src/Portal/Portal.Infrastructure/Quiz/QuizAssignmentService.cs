using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Portal.Core.Quiz;
using Shared.Infrastructure.Persistence;

namespace Portal.Infrastructure.Quiz;

/// <summary>
/// Assigns the quiz automatically (decision 51): to new people from their entry date and a set time after the last passed quiz (<see cref="QuizPlanning"/>).
/// One round a day on one instance. A person gets one open assignment at a time.
/// </summary>
public sealed class QuizAssignmentService(PortalDbContext db, QuizNotifier notifier, TimeProvider clock)
{
    public async Task<QuizSettingsRecord> GetSettingsAsync(CancellationToken cancellationToken) =>
        await db.QuizSettings.FirstOrDefaultAsync(cancellationToken) ?? new QuizSettingsRecord();

    /// <summary>Creates what is due today. Returns the new assignments.</summary>
    public async Task<IReadOnlyList<QuizAssignmentRecord>> RunAutomaticAsync(CancellationToken cancellationToken)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var plan = new QuizPlanSettings(settings.AssignFrom, settings.RefreshMonths, settings.NewHireDays, settings.RetryDays);
        if (settings.AssignFrom is null && settings.RefreshMonths <= 0)
        {
            return [];
        }

        var people = await db.People.AsNoTracking().Select(p => new { p.EmployeeId, p.EntryDate, p.ExitDate }).ToListAsync(cancellationToken);
        var assignments = await db.QuizAssignments.AsNoTracking().Select(a => new { a.EmployeeId, a.State, a.CompletedAt }).ToListAsync(cancellationToken);
        var byPerson = assignments.GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        var now = clock.GetUtcNow();
        var created = new List<QuizAssignmentRecord>();
        foreach (var person in people)
        {
            var own = byPerson.GetValueOrDefault(person.EmployeeId) ?? [];
            var lastPassed = own.Where(a => a.State == QuizAssignmentState.Passed && a.CompletedAt is not null).Select(a => a.CompletedAt!.Value).DefaultIfEmpty().Max();
            var planned = QuizPlanning.Plan(
                new QuizPlanPerson(
                    person.EmployeeId, person.EntryDate, person.ExitDate,
                    own.Any(a => a.State == QuizAssignmentState.Open), own.Count > 0,
                    lastPassed == default ? null : DateOnly.FromDateTime(lastPassed.ToLocalTime().DateTime)),
                plan, today);
            if (planned is null)
            {
                continue;
            }

            created.Add(new QuizAssignmentRecord { EmployeeId = planned.EmployeeId, Reason = planned.Reason, CreatedAt = now, DueOn = planned.DueOn });
        }

        if (created.Count > 0)
        {
            db.QuizAssignments.AddRange(created);
            foreach (var assignment in created)
            {
                notifier.AssignedTo(assignment.EmployeeId, assignment.Id, Guid.Empty);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        return created;
    }
}

/// <summary>Every hour (one round per instance at a time) creates the automatic assignments of the quiz and sends its reminders. Logs counts and the type of an error only.</summary>
public sealed partial class QuizAssignmentBackgroundService(IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<QuizAssignmentBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "portal.quiz-assignments";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var held = await locks.TryAcquireAsync(LockName, cancellationToken);
            if (held is null)
            {
                return;
            }

            await using var scope = scopes.CreateAsyncScope();
            var created = await scope.ServiceProvider.GetRequiredService<QuizAssignmentService>().RunAutomaticAsync(cancellationToken);
            var reminded = await scope.ServiceProvider.GetRequiredService<QuizReminderService>().RunAutomaticAsync(cancellationToken);
            if (created.Count > 0 || reminded > 0)
            {
                LogRound(created.Count, reminded);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Quiz: {Created} assignments created, {Reminded} reminders sent")]
    private partial void LogRound(int created, int reminded);

    [LoggerMessage(Level = LogLevel.Error, Message = "Quiz assignments failed ({ErrorType})")]
    private partial void LogFailed(string errorType);
}
