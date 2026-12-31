import { MANAGE_REQUIRES } from '../../core/nav/nav-items';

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
      { label: 'On-/Offboarding-Aufgaben', path: '/tasks' },
      { label: 'Sprechstunden', path: '/office-hours', requires: ['officehours:request-own'] },
      { label: 'Sicherheitscheck', path: '/it-check', requires: ['itcheck:submit'] },
      { label: 'Berichtsheft', path: '/logbook', requires: ['logbook:write', 'logbook:review'] },
      { label: 'Ladenschluss', path: '/closing', requires: ['closing:run-own'] },
      { label: 'Wechselgeld zählen', path: '/change-counts', requires: ['changecount:submit-own', 'changecount:submit'] },
      { label: 'Losbestand erfassen', path: '/lottery-stocks', requires: ['lotterystock:submit-own', 'lotterystock:submit'] },
      { label: 'Geldzählung', path: '/money-counts', requires: ['moneycount:submit-own', 'moneycount:submit'] },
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
      { label: 'Schlüssel', path: '/store-keys', requires: ['storekey:handover-own', 'storekey:read'] },
      { label: 'Spesenabrechnung', path: '/expenses', requires: ['expense:submit'] },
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
      { label: 'Genehmigungen', path: '/approvals', requires: ['absence:approve', 'absence:approve-final'] },
      { label: 'Verwalten', path: '/manage', requires: MANAGE_REQUIRES },
      { label: 'Team-Abwesenheiten', path: '/team-absences', requires: ['absence:read-availability', 'absence:read-reason', 'absence:read-team-own'] },
      { label: 'Krankmeldungen und Arbeitsunfähigkeitsbescheinigungen', path: '/sick-notes', requires: ['certificate:read-status', 'certificate:review'] },
      { label: 'Dienstplan', path: '/roster', requires: ['schedule:read', 'schedule:read-mixed'] },
      { label: 'Krankmeldungen im Team', path: '/team-sickness', requires: ['absence:read-sick-overview'] },
      { label: 'Mitarbeitende', path: '/employees', requires: ['employee:read', 'employee:decide-change', 'employee:create'] },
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
      { label: 'Kassenregister', path: '/cash-registers', requires: ['cashregister:read'] },
      { label: 'Meldungen bearbeiten', path: '/reports', requires: ['report:read'] },
      { label: 'Statistik', path: '/statistics', requires: ['statistic:read', 'logbook:read-evaluation', 'changecount:read', 'lotterystock:read', 'moneycount:read', 'closing:read-statistics', 'storecheck:read-statistics', 'cashregister:read-statistics', 'quiz:read-status', 'quiz:read-scores', 'training:read-results', 'itcheck:read-report', 'news:read-statistics', 'expense:read-statistics'] },
    ],
  },
];
