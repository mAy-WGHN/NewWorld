import { buildTasks } from './home-logic';

describe('buildTasks', () => {
  it('says everything is done when nothing is open', () => {
    const tasks = buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0 });

    expect(tasks).toHaveLength(1);
    expect(tasks[0].tone).toBe('ok');
    expect(tasks[0].title).toBe('Alles erledigt');
  });

  it('treats unknown counts (not loaded, no privilege) as nothing open', () => {
    expect(buildTasks({ pendingApprovals: null, missingCertificates: 0, unread: null })[0].tone).toBe('ok');
  });

  it('lists vacation requests waiting for a decision, in singular and plural', () => {
    expect(buildTasks({ pendingApprovals: 1, missingCertificates: 0, unread: 0 })[0]).toMatchObject({
      title: '1 Urlaubsantrag wartet auf deine Entscheidung',
      link: '/approvals',
    });
    expect(buildTasks({ pendingApprovals: 3, missingCertificates: 0, unread: 0 })[0].title).toBe('3 Urlaubsanträge warten auf deine Entscheidung');
  });

  it('warns about a missing certificate (AU) first', () => {
    const tasks = buildTasks({ pendingApprovals: 2, missingCertificates: 1, unread: 4 });

    expect(tasks.map((t) => t.id)).toEqual(['certificates', 'approvals', 'unread']);
    expect(tasks[0]).toMatchObject({ tone: 'danger', title: 'Für 1 Krankmeldung fehlt die Arbeitsunfähigkeitsbescheinigung', link: '/my-sick-notes' });
  });

  it('tells about a waiting quiz and warns when it is overdue', () => {
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0, openQuiz: 1, overdueQuiz: 0 })[0]).toMatchObject({ id: 'quiz', tone: 'info', title: 'Dein Quiz wartet auf dich', link: '/quiz' });
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0, openQuiz: 1, overdueQuiz: 1 })[0]).toMatchObject({ tone: 'danger', title: 'Dein Quiz ist überfällig' });
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0, openQuiz: 0, overdueQuiz: 0 })[0].id).toBe('done');
    expect(buildTasks({ pendingApprovals: 1, missingCertificates: 0, unread: 2, openQuiz: 1 }).map((t) => t.id)).toEqual(['approvals', 'quiz', 'unread']);
  });

  it('names several missing certificates and unread messages', () => {
    const tasks = buildTasks({ pendingApprovals: 0, missingCertificates: 2, unread: 5 });

    expect(tasks[0].title).toBe('Für 2 Krankmeldungen fehlt die Arbeitsunfähigkeitsbescheinigung');
    expect(tasks[1].title).toBe('5 ungelesene Mitteilungen');
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 1 })[0].title).toBe('1 ungelesene Mitteilung');
  });
});
