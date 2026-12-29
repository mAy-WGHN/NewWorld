using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;
using Shared.Infrastructure.Audit;

namespace Portal.Infrastructure;

/// <summary>Audit of the Portal: everything done through the API (including public filing of reports, as anonymous) except the copies from messages.</summary>
public static class AuditExclusions
{
    public static void Configure(AuditOptions options) => options
        .Exclude<PersonRecord>()
        .Exclude<StoreRecord>()
        .Exclude<MainStoreCopyRecord>()
        // the Berichtsheft is kept for one year (decision 49): its content must not live on in the log; who did what stays in the report itself
        .Exclude<Logbook.LogbookReportRecord>()
        .Exclude<Logbook.LogbookCommentRecord>()
        // runs and answers of the quiz are class 2 and must not live on in the log (decision 51); questions, segments and assignments stay
        .Exclude<Quiz.QuizRunRecord>()
        .Exclude<Quiz.QuizRunSegmentRecord>()
        .Exclude<Quiz.QuizRunQuestionRecord>()
        .Exclude<Quiz.QuizRunOptionRecord>()
        .Exclude<Quiz.QuizAppealRecord>()
        // who has seen a post of the courier is not worth a log entry (decision 55); the posts themselves are logged
        .Exclude<News.NewsReadRecord>()
        // runs of the trainings carry the answers of a person (class 2) and must not live on in the log (decision 56); courses, questions and assignments stay
        .Exclude<Trainings.TrainingRunRecord>()
        .Exclude<Trainings.TrainingSignatureRecord>()
        .Exclude<Closing.ClosingRunSignatureRecord>()
        .Exclude<Trainings.TrainingReminderRecord>()
        // the IT check (decision 57): confirmations and screenshots can point to devices and threats (class 2) and must not live on in the log
        .Exclude<ItChecks.ItCheckRecord>()
        .Exclude<ItChecks.ItCheckImageRecord>()
        .Exclude<ItChecks.ItCheckReminderRecord>()
        // the Filialcheck (decision 70): its free texts name people and shortcomings (class 2); who completed it stays on the check itself
        .Exclude<StoreChecks.StoreCheckRecord>()
        .Exclude<StoreChecks.StoreCheckPhotoRecord>();
}

public sealed class PortalAuditPersonLookup : IAuditPersonLookup
{
    public async Task<AuditPerson?> FindAsync(DbContext db, Guid employeeId, CancellationToken cancellationToken) =>
        await db.Set<PersonRecord>().AsNoTracking()
            .Where(p => p.EmployeeId == employeeId)
            .Select(p => new AuditPerson(p.PersonnelNumber, p.Name))
            .FirstOrDefaultAsync(cancellationToken);
}
