using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using Portal.Core.Quiz;
using Portal.Core.Trainings;
using Portal.Infrastructure.Quiz;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;

namespace Portal.Infrastructure.Trainings;

/// <summary>PDF files as files in one folder (<c>Portal:Trainings:DocumentPath</c>, outside the application folder), named by the random id.</summary>
public sealed class FileSystemTrainingDocumentStorage(string root) : ITrainingDocumentStorage
{
    private string PathFor(Guid id) => Path.Combine(root, $"{id}.pdf");

    public async Task SaveAsync(Guid id, Stream content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        await using var target = File.Create(PathFor(id));
        await content.CopyToAsync(target, cancellationToken);
    }

    public Stream? Open(Guid id)
    {
        var path = PathFor(id);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
    }

    public void Delete(Guid id)
    {
        var path = PathFor(id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

/// <summary>
/// The notifications of the trainings (decision 56), sent as <c>SendNotification</c> through the outbox in the same transaction as the change: InApp and a generic
/// push, <b>no data</b> (no name of the training). The id is derived from what happened, so a redelivery is not shown twice.
/// </summary>
public sealed class TrainingNotifier(Outbox<PortalDbContext> outbox, TimeProvider time)
{
    public const string Assigned = "portal.training-assigned.employee";
    public const string Reminder = "portal.training-reminder.employee";
    private const string Link = "/trainings";

    public bool AssignedTo(Guid employeeId, Guid assignmentId, Guid actor) => Send(Assigned, $"{assignmentId}", employeeId, actor, assignmentId);

    public bool ReminderTo(Guid employeeId, Guid assignmentId, int index) => Send(Reminder, $"{assignmentId}:{index}", employeeId, Guid.Empty, assignmentId);

    private bool Send(string template, string key, Guid employeeId, Guid actor, Guid correlation)
    {
        if (employeeId == actor && actor != Guid.Empty)
        {
            return false; // nobody is told about what they did themselves
        }

        var now = time.GetUtcNow();
        outbox.Send(new SendNotification(
            Guid.CreateVersion7(now), correlation, now, new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{template}:{key}"))[..16]), [employeeId], template,
            new Dictionary<string, string>(), [NotificationChannel.InApp, NotificationChannel.Push], Link));
        return true;
    }
}

/// <summary>
/// Assigns the trainings (decision 56): by hand, to new people from their entry date and a set time after the last pass, exactly like the quiz
/// (<see cref="QuizPlanning"/>). The automatic part follows the start date of the quiz settings (<c>AssignFrom</c>), so that the go-live does not assign a training to
/// everybody who is already there; the interval of the repetition belongs to each training. A person has one open assignment per training.
/// </summary>
public sealed class TrainingService(PortalDbContext db, TrainingNotifier notifier, TimeProvider clock)
{
    private static readonly TimeOnly EarliestTime = new(8, 0);

    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>Assigns the training to the people (not to those who have left, are unknown or already have it open). Returns the new assignments.</summary>
    public async Task<IReadOnlyList<TrainingAssignmentRecord>> AssignAsync(TrainingCourseRecord course, IEnumerable<Guid> employeeIds, QuizAssignmentReason reason, Guid? actor, CancellationToken cancellationToken)
    {
        var ids = employeeIds.Distinct().ToList();
        var today = Today;
        var people = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId) && (p.ExitDate == null || p.ExitDate > today)).Select(p => p.EmployeeId).ToListAsync(cancellationToken);
        var open = (await db.TrainingAssignments.AsNoTracking().Where(a => a.CourseId == course.Id && a.State == QuizAssignmentState.Open && ids.Contains(a.EmployeeId)).Select(a => a.EmployeeId).ToListAsync(cancellationToken)).ToHashSet();
        var now = clock.GetUtcNow();
        var created = new List<TrainingAssignmentRecord>();
        foreach (var id in people.Where(p => !open.Contains(p)))
        {
            var assignment = new TrainingAssignmentRecord { CourseId = course.Id, EmployeeId = id, Reason = reason, AssignedBy = actor, CreatedAt = now, DueOn = today.AddDays(course.DueDays) };
            created.Add(assignment);
            db.TrainingAssignments.Add(assignment);
            notifier.AssignedTo(id, assignment.Id, actor ?? Guid.Empty);
        }

        return created;
    }

    /// <summary>Creates what is due today: new people from their entry date, a repetition after the set interval.</summary>
    public async Task<IReadOnlyList<TrainingAssignmentRecord>> RunAutomaticAsync(CancellationToken cancellationToken)
    {
        var settings = await db.QuizSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? new QuizSettingsRecord();
        var courses = (await db.TrainingCourses.AsNoTracking().Where(c => c.IsActive).ToListAsync(cancellationToken)).Where(c => TrainingRules.HasContent(c.HasDocument, c.QuestionsPerRun)).ToList();
        if (courses.Count == 0)
        {
            return [];
        }

        var today = Today;
        var people = await db.People.AsNoTracking().Select(p => new { p.EmployeeId, p.EntryDate, p.ExitDate }).ToListAsync(cancellationToken);
        var all = (await db.TrainingAssignments.AsNoTracking().Select(a => new { a.CourseId, a.EmployeeId, a.State, a.CompletedAt }).ToListAsync(cancellationToken)).ToLookup(a => a.CourseId);
        var now = clock.GetUtcNow();
        var created = new List<TrainingAssignmentRecord>();
        foreach (var course in courses)
        {
            var plan = new QuizPlanSettings(course.AssignOnHire ? settings.AssignFrom : null, course.RefreshMonths, course.DueDays, course.DueDays);
            if (plan.AssignFrom is null && plan.RefreshMonths <= 0)
            {
                continue;
            }

            var byPerson = all[course.Id].GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var person in people)
            {
                var own = byPerson.GetValueOrDefault(person.EmployeeId) ?? [];
                var lastPassed = own.Where(a => a.State == QuizAssignmentState.Passed && a.CompletedAt is not null).Select(a => a.CompletedAt!.Value).DefaultIfEmpty().Max();
                var planned = QuizPlanning.Plan(
                    new QuizPlanPerson(
                        person.EmployeeId, person.EntryDate, person.ExitDate, own.Any(a => a.State == QuizAssignmentState.Open), own.Count > 0,
                        lastPassed == default ? null : DateOnly.FromDateTime(lastPassed.ToLocalTime().DateTime)),
                    plan, today);
                if (planned is null)
                {
                    continue;
                }

                var assignment = new TrainingAssignmentRecord { CourseId = course.Id, EmployeeId = planned.EmployeeId, Reason = planned.Reason, CreatedAt = now, DueOn = planned.DueOn };
                created.Add(assignment);
                db.TrainingAssignments.Add(assignment);
                notifier.AssignedTo(assignment.EmployeeId, assignment.Id, Guid.Empty);
            }
        }

        if (created.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return created;
    }

    /// <summary>Reminders like the quiz: 7 days before the due date, on the day, then every 3 days (five at most), never before 08:00 local time, one per round.</summary>
    public async Task<int> RunRemindersAsync(CancellationToken cancellationToken)
    {
        var local = clock.GetLocalNow();
        if (TimeOnly.FromDateTime(local.DateTime) < EarliestTime)
        {
            return 0;
        }

        var today = DateOnly.FromDateTime(local.DateTime);
        var activeCourses = await db.TrainingCourses.AsNoTracking().Where(c => c.IsActive).Select(c => c.Id).ToListAsync(cancellationToken);
        var open = await db.TrainingAssignments.AsNoTracking().Where(a => a.State == QuizAssignmentState.Open && activeCourses.Contains(a.CourseId)).ToListAsync(cancellationToken);
        if (open.Count == 0)
        {
            return 0;
        }

        var ids = open.Select(a => a.Id).ToList();
        var sentBefore = (await db.TrainingReminders.AsNoTracking().Where(r => ids.Contains(r.AssignmentId)).ToListAsync(cancellationToken)).ToLookup(r => r.AssignmentId);
        var people = await db.People.AsNoTracking().Where(p => open.Select(a => a.EmployeeId).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, cancellationToken);
        var offsets = QuizReminderService.ReminderOffsets;
        var now = clock.GetUtcNow();
        var count = 0;
        foreach (var assignment in open)
        {
            if (people.TryGetValue(assignment.EmployeeId, out var person) && person.ExitDate is { } exit && exit <= today)
            {
                continue; // somebody who has left is not reminded
            }

            var sent = sentBefore[assignment.Id].ToList();
            var created = DateOnly.FromDateTime(assignment.CreatedAt.ToLocalTime().DateTime);
            var index = Enumerable.Range(0, offsets.Count).Where(i => assignment.DueOn.AddDays(offsets[i]) is var day && day <= today && day >= created && !sent.Any(r => r.Key >= i))
                .Select(i => (int?)i).LastOrDefault();
            if (index is { } due && notifier.ReminderTo(assignment.EmployeeId, assignment.Id, due))
            {
                db.TrainingReminders.Add(new TrainingReminderRecord { AssignmentId = assignment.Id, Key = due, SentAt = now });
                count++;
            }
        }

        if (count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return count;
    }
}

/// <summary>Every hour (one round per instance at a time) creates the automatic assignments of the trainings and sends their reminders. Logs counts and the type of an error only.</summary>
public sealed partial class TrainingBackgroundService(IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<TrainingBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "portal.training-assignments";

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
            var service = scope.ServiceProvider.GetRequiredService<TrainingService>();
            var created = await service.RunAutomaticAsync(cancellationToken);
            var reminded = await service.RunRemindersAsync(cancellationToken);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Trainings: {Created} assignments created, {Reminded} reminders sent")]
    private partial void LogRound(int created, int reminded);

    [LoggerMessage(Level = LogLevel.Error, Message = "Training assignments failed ({ErrorType})")]
    private partial void LogFailed(string errorType);
}
