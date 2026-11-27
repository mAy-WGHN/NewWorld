using System.Security.Cryptography;
using System.Text;
using Notifications.Contracts;
using Portal.Core;
using Portal.Core.Quiz;
using Shared.Authorization;
using Shared.Infrastructure.Messaging;

namespace Portal.Infrastructure.Quiz;

/// <summary>
/// The notifications of the quiz (decision 51), sent as <c>SendNotification</c> through the outbox in the same transaction as the change. Push never carries
/// anything (generic text); only InApp may carry a name and a segment (class 2), and only where the template says so. The notification id is derived from what
/// happened, so a redelivery or a recalculation does not show the same notice twice.
/// </summary>
public sealed class QuizNotifier(Outbox<PortalDbContext> outbox, IPermissionCache permissions, TimeProvider time)
{
    public const string Assigned = "portal.quiz-assigned.employee";
    public const string Reminder = "portal.quiz-reminder.employee";
    public const string ResultToPerson = "portal.quiz-result.employee";
    public const string ResultToAssigner = "portal.quiz-result.assigner";
    public const string FailedSegment = "portal.quiz-failed-segment.team";
    public const string AppealReceived = "portal.quiz-appeal-received.team";
    public const string AppealDecided = "portal.quiz-appeal-decided.employee";
    public const string OverdueStore = "portal.quiz-overdue.store";
    public const string OverdueDistrict = "portal.quiz-overdue.district";
    public const string NewHireOpen = "portal.quiz-new-hire-open.team";
    public const string FailuresShared = "portal.quiz-failures-shared.store";

    private const string Link = "/quiz";
    private const string LinkParticipants = "/quiz/participants";

    /// <summary>The team of a segment: everybody who holds its privilege <c>quiz-&lt;segment&gt;:manage</c>.</summary>
    public IReadOnlyList<Guid> TeamOf(string segmentKey) => HoldersOf(QuizSegmentRules.ManagePrivilege(segmentKey));

    /// <summary>All teams: everybody who holds the privilege of one of the given segments (the "special roles").</summary>
    public IReadOnlyList<Guid> TeamsOf(IEnumerable<string> segmentKeys)
    {
        var privileges = segmentKeys.Select(QuizSegmentRules.ManagePrivilege).ToList();
        return [.. permissions.All().Where(s => privileges.Any(p => s.Privileges.ContainsKey(p))).Select(s => s.EmployeeId).Distinct().Order()];
    }

    /// <summary>The store managers of a store: those who see the status for exactly this store (not everybody with it everywhere).</summary>
    public IReadOnlyList<Guid> StoreManagersOf(Guid storeId) =>
        [.. permissions.All()
            .Where(s => s.Privileges.TryGetValue(PortalPrivileges.QuizReadStatus, out var reach) && !reach.Unrestricted && reach.StoreIds.Contains(storeId))
            .Select(s => s.EmployeeId)
            .Order()];

    private IReadOnlyList<Guid> HoldersOf(string privilege) =>
        [.. permissions.All().Where(s => s.Privileges.ContainsKey(privilege)).Select(s => s.EmployeeId).Order()];

    public bool AssignedTo(Guid employeeId, Guid assignmentId, Guid actor) =>
        Send(Assigned, $"{assignmentId}", [employeeId], actor, assignmentId, Link, push: true);

    public bool ReminderTo(Guid employeeId, Guid assignmentId, int index) =>
        Send(Reminder, $"{assignmentId}:{index}", [employeeId], Guid.Empty, assignmentId, Link, push: true);

    /// <summary>A submitted run: the person is told the result is there; whoever started a manual assignment is told as well.</summary>
    public void RunSubmitted(QuizRunRecord run, QuizAssignmentRecord assignment)
    {
        Send(ResultToPerson, $"{run.Id}", [run.EmployeeId], Guid.Empty, run.Id, Link, push: false);
        if (assignment.Reason == QuizAssignmentReason.Manual && assignment.AssignedBy is { } by)
        {
            Send(ResultToAssigner, $"{run.Id}", [by], run.EmployeeId, run.Id, LinkParticipants, push: false);
        }
    }

    /// <summary>"Unterpunktet": the team of the segment learns that a person failed it (with name, InApp only).</summary>
    public bool SegmentFailed(string segmentKey, string segmentName, string personName, Guid runId, Guid segmentId, Guid actor) =>
        Send(FailedSegment, $"{runId}:{segmentId}", TeamOf(segmentKey), actor, runId, LinkParticipants, push: false,
            new Dictionary<string, string> { ["DP.person"] = personName, ["DP.segment"] = segmentName });

    public bool AppealWasMade(string segmentKey, Guid appealId, Guid actor) =>
        Send(AppealReceived, $"{appealId}", TeamOf(segmentKey), actor, appealId, $"/quiz/questions/{segmentKey}", push: true);

    public bool AppealWasDecided(Guid employeeId, Guid appealId, Guid actor) =>
        Send(AppealDecided, $"{appealId}", [employeeId], actor, appealId, Link, push: false);

    public bool FailuresWereShared(Guid employeeId, Guid? homeStoreId, DateTimeOffset at, Guid actor) =>
        homeStoreId is { } store && Send(FailuresShared, $"{employeeId}:{at.UtcTicks}", StoreManagersOf(store), actor, employeeId, LinkParticipants, push: false);

    public bool OverdueToStore(Guid storeId, Guid assignmentId) =>
        Send(OverdueStore, $"{assignmentId}", StoreManagersOf(storeId), Guid.Empty, assignmentId, LinkParticipants, push: true);

    /// <summary>The district leaders are told quietly: an info in the portal only, no push.</summary>
    public bool OverdueToDistrict(IEnumerable<Guid> leaders, Guid districtId, Guid assignmentId) =>
        Send(OverdueDistrict, $"{assignmentId}:{districtId}", leaders, Guid.Empty, assignmentId, LinkParticipants, push: false);

    public bool NewHireIsStillOpen(IReadOnlyList<Guid> team, Guid assignmentId) =>
        Send(NewHireOpen, $"{assignmentId}", team, Guid.Empty, assignmentId, LinkParticipants, push: false);

    private bool Send(string template, string key, IEnumerable<Guid> recipients, Guid actor, Guid correlation, string deepLink, bool push, IReadOnlyDictionary<string, string>? data = null)
    {
        var to = recipients.Where(r => r != actor || actor == Guid.Empty).Distinct().ToList();
        if (to.Count == 0)
        {
            return false;
        }

        var now = time.GetUtcNow();
        outbox.Send(new SendNotification(
            Guid.CreateVersion7(now), correlation, now, Deterministic($"{template}:{key}"), to, template, data ?? new Dictionary<string, string>(),
            push ? [NotificationChannel.InApp, NotificationChannel.Push] : [NotificationChannel.InApp], deepLink));
        return true;
    }

    private static Guid Deterministic(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text))[..16]);
}
