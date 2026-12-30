using Portal.Core;
using Microsoft.EntityFrameworkCore;
using Portal.Core.Quiz;
using Portal.Infrastructure.Logbook;

namespace Portal.Infrastructure.Quiz;

/// <summary>
/// Reminders and hints for open assignments (decision 51): the person 7 days before the due date, on the day and then every 3 days (five at most); the store
/// manager (with push) and the district leaders (quietly) once the person is overdue by the set number of days; the teams once when a new person has not
/// finished after the deadline. Nothing goes out before 08:00 local time. A reminder that fell into the past is skipped, only the latest one is sent. What went out is
/// kept in <c>quiz_reminders</c>, so nothing is sent twice.
/// </summary>
public sealed class QuizReminderService(PortalDbContext db, LogbookStructureStore structures, QuizNotifier notifier, TimeProvider clock, PortalCalendar calendar)
{
    /// <summary>Days relative to the due date: 7 before, on the day, then every 3 days; five reminders at most.</summary>
    public static readonly IReadOnlyList<int> ReminderOffsets = [-7, 0, 3, 6, 9];

    private static readonly TimeOnly EarliestTime = new(8, 0);

    public async Task<int> RunAutomaticAsync(CancellationToken cancellationToken)
    {
        var local = calendar.Now;
        if (TimeOnly.FromDateTime(local.DateTime) < EarliestTime)
        {
            return 0;
        }

        var today = DateOnly.FromDateTime(local.DateTime);
        var settings = await db.QuizSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? new QuizSettingsRecord();
        var open = await db.QuizAssignments.AsNoTracking().Where(a => a.State == QuizAssignmentState.Open).ToListAsync(cancellationToken);
        if (open.Count == 0)
        {
            return 0;
        }

        var ids = open.Select(a => a.Id).ToList();
        var sentBefore = (await db.QuizReminders.AsNoTracking().Where(r => ids.Contains(r.AssignmentId)).ToListAsync(cancellationToken)).ToLookup(r => r.AssignmentId);
        var people = await db.People.AsNoTracking().Where(p => open.Select(a => a.EmployeeId).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, cancellationToken);
        var structure = await structures.LoadAsync(cancellationToken);
        var team = notifier.TeamsOf((await db.QuizSegments.AsNoTracking().Where(s => s.IsActive).Select(s => s.Key).ToListAsync(cancellationToken)));
        var now = clock.GetUtcNow();
        var count = 0;

        foreach (var assignment in open)
        {
            people.TryGetValue(assignment.EmployeeId, out var person);
            if (person?.ExitDate is { } exit && exit <= today)
            {
                continue; // somebody who has left is not reminded
            }

            var sent = sentBefore[assignment.Id].ToList();
            var created = calendar.DayOf(assignment.CreatedAt);

            // the reminder: the latest one that is due and was not skipped over by one that already went out
            var index = Enumerable.Range(0, ReminderOffsets.Count).Where(i =>
                    assignment.DueOn.AddDays(ReminderOffsets[i]) is var day && day <= today && day >= created && !sent.Any(r => r.Kind == "reminder" && r.Key >= i))
                .Select(i => (int?)i).LastOrDefault();
            if (index is { } due && notifier.ReminderTo(assignment.EmployeeId, assignment.Id, due))
            {
                Mark(assignment.Id, "reminder", due, now);
                count++;
            }

            // overdue by the set number of days: the store manager (with push) and the district leaders (quietly)
            if (today >= assignment.DueOn.AddDays(settings.OverdueDays) && !sent.Any(r => r.Kind == "overdue") && person?.HomeStoreId is { } store)
            {
                var told = notifier.OverdueToStore(store, assignment.Id);
                foreach (var district in structure.Districts.Where(d => structure.Stores.Any(s => s.StoreId == store && s.DistrictId == d.Id)))
                {
                    told |= notifier.OverdueToDistrict(district.LeaderIds, district.Id, assignment.Id);
                }

                if (told)
                {
                    Mark(assignment.Id, "overdue", 1, now);
                    count++;
                }
            }

            // a new person who has not finished after the deadline: all teams know
            if (assignment.Reason == QuizAssignmentReason.Initial && today > assignment.DueOn && !sent.Any(r => r.Kind == "newhire") && notifier.NewHireIsStillOpen(team, assignment.Id))
            {
                Mark(assignment.Id, "newhire", 1, now);
                count++;
            }
        }

        if (count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return count;
    }

    private void Mark(Guid assignmentId, string kind, int key, DateTimeOffset at) =>
        db.QuizReminders.Add(new QuizReminderRecord { AssignmentId = assignmentId, Kind = kind, Key = key, SentAt = at });
}
