export interface HomeChip {
  label: string;
  path: string;
  /** At least one of these privileges is needed; none means everybody. */
  requires?: string[];
}

export interface HomeCard {
  id: string;
  title: string;
  about: string;
  tone: 'blue' | 'green' | 'purple' | 'orange';
  icon: string;
  chips: HomeChip[];
  /** Shown instead of (or below) the links while the area is not built. */
  soon?: string;
  /** An extra area for leaders and special roles: only shown if at least one of its links is open to the person. */
  extra?: boolean;
}

/** The four areas for everybody and two extra areas for leaders and special roles. Links only point to areas that exist; the rest is announced, not faked. */
export const HOME_CARDS: HomeCard[] = [
  {
    id: 'do',
    title: 'Erledigen',
    about: 'Meldungen, Anträge und Aufgaben schnell erledigen.',
    tone: 'blue',
    icon: 'checklist',
    chips: [
      { label: 'Mitteilungen', path: '/notifications', requires: ['notification:read-own'] },
      { label: 'Aufgaben', path: '/tasks' },
      { label: 'Sprechstunden', path: '/office-hours', requires: ['officehours:request-own'] },
      { label: 'Sicherheitscheck', path: '/it-check', requires: ['itcheck:submit'] },
      { label: 'Wechselgeld zählen', path: '/change-counts', requires: ['changecount:submit-own', 'changecount:submit'] },
      { label: 'Störung melden', path: '/report-issue' },
    ],
  },
  {
    id: 'mine',
    title: 'Mein Bereich',
    about: 'Deine persönlichen Informationen und Kennzahlen.',
    tone: 'orange',
    icon: 'bar_chart',
    chips: [
      { label: 'Krankmeldungen', path: '/my-sick-notes', requires: ['absence:read-own', 'absence:create-own'] },
      { label: 'Urlaub beantragen', path: '/my-vacation', requires: ['absence:create-own'] },
      { label: 'Meine Abwesenheiten', path: '/absences', requires: ['absence:read-own', 'absence:create-own'] },
      { label: 'Arbeitszeitkonto', path: '/working-time', requires: ['workingtime:read-own'] },
      { label: 'Meine Karte', path: '/employee-card', requires: ['employee:read-own'] },
    ],
  },
  {
    id: 'find',
    title: 'Finden',
    about: 'Wissen, Dokumente und Informationen schnell finden.',
    tone: 'green',
    icon: 'search',
    chips: [
      { label: 'Kurier', path: '/news', requires: ['news:read-own'] },
      { label: 'FAQ', path: '/faq' },
      { label: 'Filialordner', path: '/store-folders' },
    ],
    soon: 'Anleitungen und Angebote folgen.',
  },
  {
    id: 'learn',
    title: 'Lernen',
    about: 'Schulungen, Zertifikate und Wissenschecks.',
    tone: 'purple',
    icon: 'school',
    chips: [
      { label: 'Schulungen', path: '/trainings', requires: ['training:take-own'] },
      { label: 'Quiz', path: '/quiz', requires: ['quiz:take-own'] },
    ],
    soon: 'Schulungen und Zertifikate folgen.',
  },
  {
    id: 'team',
    title: 'Team und Personal',
    about: 'Genehmigen, Team im Blick behalten und Personal verwalten.',
    tone: 'blue',
    icon: 'groups',
    extra: true,
    chips: [
      { label: 'Genehmigungen', path: '/approvals', requires: ['absence:approve'] },
      { label: 'Kurier schreiben', path: '/news-write', requires: ['news:write', 'news:manage'] },
      { label: 'Sicherheitscheck verwalten', path: '/it-check/manage', requires: ['itcheck:manage'] },
      { label: 'Team-Abwesenheiten', path: '/team-absences', requires: ['absence:read-availability', 'absence:read-reason'] },
      { label: 'Krankmeldungen und AU', path: '/sick-notes', requires: ['certificate:read-status', 'certificate:review'] },
      { label: 'Mitarbeitende', path: '/employees', requires: ['employee:read', 'employee:decide-change', 'employee:create'] },
      { label: 'On-/Offboarding', path: '/checklists', requires: ['checklist:read-all', 'checklist:manage-templates'] },
      { label: 'Quiz verwalten', path: '/quiz-manage', requires: ['quiz:manage-settings', 'quiz:read-status', 'quiz:read-scores', 'quiz:assign', 'quiz-*:manage'] },
    ],
  },
  {
    id: 'store',
    title: 'Filialbetrieb',
    about: 'Berichte, Kassen und Meldungen der Filialen.',
    tone: 'orange',
    icon: 'storefront',
    extra: true,
    chips: [
      { label: 'Berichtsheft', path: '/logbook', requires: ['logbook:write', 'logbook:review'] },
      { label: 'Kassenregister', path: '/cash-registers', requires: ['cashregister:read'] },
      { label: 'Meldungen bearbeiten', path: '/reports', requires: ['report:read'] },
      { label: 'Statistik', path: '/statistics', requires: ['statistic:read', 'logbook:read-evaluation', 'changecount:read', 'cashregister:read-statistics', 'quiz:read-status', 'quiz:read-scores', 'training:read-results', 'itcheck:read-report'] },
    ],
  },
];
