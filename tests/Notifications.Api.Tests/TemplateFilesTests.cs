using Notifications.Core.Delivery;
using Notifications.Infrastructure.Templates;

namespace Notifications.Api.Tests;

public class TemplateFilesTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Templates");

    [Fact]
    public void Shipped_templates_load_and_follow_the_naming_scheme()
    {
        var catalog = TemplateLoader.Load(Folder);

        catalog.Keys.Order().ShouldBe(
        ["portal.cash-register-unsealed.district", "portal.cash-register-unsealed.store", "portal.change-count-difference.audit", "portal.change-count-difference.district", "portal.checklist-created.responsible", "portal.checklist-due.responsible", "portal.itcheck-attention.it", "portal.itcheck-reminder.employee", "portal.logbook-escalated.district", "portal.logbook-followed-up.regional", "portal.logbook-reminder.store", "portal.logbook-reply.regional", "portal.logbook-reply.store", "portal.logbook-submitted.district", "portal.logbook-submitted.regional", "portal.news-important.employee", "portal.news-published.employee", "portal.officehours-cancelled.requester", "portal.officehours-cancelled.team", "portal.officehours-confirmed.requester", "portal.officehours-declined.requester", "portal.officehours-reminder.participant", "portal.officehours-requested.team", "portal.officehours-taken.requester", "portal.officehours-unanswered.team", "portal.quiz-appeal-decided.employee", "portal.quiz-appeal-received.team", "portal.quiz-assigned.employee", "portal.quiz-failed-segment.team", "portal.quiz-failures-shared.store", "portal.quiz-new-hire-open.team", "portal.quiz-overdue.district", "portal.quiz-overdue.store", "portal.quiz-reminder.employee", "portal.quiz-result.assigner", "portal.quiz-result.employee", "portal.report-created.handler", "portal.store-key-handover-decided.employee", "portal.store-key-handover-requested.employee", "portal.store-key-handover-withdrawn.employee", "portal.training-assigned.employee", "portal.training-reminder.employee", "workforce.employee-change-decision.employee", "workforce.employee-change-request.hr", "workforce.shift-uncovered-absence.hr", "workforce.shift-uncovered-sickness.hr", "workforce.sick-note-certificate-rejected.employee", "workforce.sick-note-certificate-reminder.employee", "workforce.sick-note.store-manager", "workforce.vacation-decision.requester", "workforce.vacation-request.supervisor", "workforce.working-time-payout-reminder.hr"]);
        catalog.TryGet("workforce.sick-note.store-manager", out var sick).ShouldBeTrue();
        sick!.Mandatory.ShouldBeTrue();
        sick.Placeholders.Values.ShouldAllBe(sensitive => sensitive); // everything about an absence is class 2
    }

    [Fact]
    public void Push_and_mail_texts_of_all_shipped_templates_are_identical_and_generic()
    {
        var all = TemplateLoader.Load(Folder).All;

        all.Select(t => t.Push.Title).Distinct().ShouldHaveSingleItem().ShouldBe("Neue Mitteilung im Portal");
        all.SelectMany(t => new[] { t.Push.Body, t.Email.Body, t.Email.Title }).ShouldAllBe(text => !text.Contains('{', StringComparison.Ordinal));
    }

    [Fact]
    public void A_faulty_or_misnamed_file_stops_the_load()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "portal.news.employee.json"),
            """{"key":"portal.other.employee","inApp":{"title":"t","body":"b"},"push":{"title":"t","body":"b"},"email":{"title":"t","body":"b"}}""");
        try
        {
            Should.Throw<Notifications.Core.Templates.TemplateException>(() => TemplateLoader.Load(folder));
            Should.Throw<Notifications.Core.Templates.TemplateException>(() => TemplateLoader.Load(Path.Combine(folder, "missing")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_message_handed_to_push_and_mail_adapters_cannot_carry_data()
    {
        typeof(GenericMessage).GetProperties().Select(p => p.Name).Order().ShouldBe(["Body", "DeepLink", "EmployeeId", "Title"]);
        typeof(GenericMessage).GetProperties().Where(p => p.Name is "Body" or "Title" or "DeepLink").ShouldAllBe(p => p.PropertyType == typeof(string));
    }
}
