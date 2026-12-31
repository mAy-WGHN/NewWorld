import { PrivilegeSet } from '../auth/privileges';

export interface NavItem {
  label: string;
  path: string;
  /** At least one of these privileges is needed; none means every signed-in person. */
  requires?: string[];
  /** Short description shown on the placeholder page and the overview of areas until the area is built. */
  about?: string;
  /** What people call it; the search finds the area by these words, too. */
  keywords?: string[];
}

export interface NavGroup {
  title: string;
  items: NavItem[];
}

/**
 * An area inside "Verwalten" (decision 60): everything somebody sets up for others. It has its own privileges like any area; `legacy` is the path it had before (it still works and
 * leads here). It is not a menu entry of its own: the menu has one entry, "Verwalten", and the area is reached through the sub-navigation of that page.
 */
export interface ManageItem extends NavItem {
  legacy: string;
}

/** The areas of "Verwalten", in the order of the sub-navigation. */
export const MANAGE_ITEMS: ManageItem[] = [
      { label: 'Rollen und Rechte', path: 'manage/access', legacy: 'admin/access', requires: ['access:role:read', 'access:assignment:read'], about: 'Rollen, Rechte, Zuständigkeiten und Hauptfilialen.', keywords: ['rollen', 'rechte', 'berechtigung', 'zuständigkeit'] },
      { label: 'Personal-Einstellungen', path: 'manage/hr', legacy: 'admin/hr', requires: ['absence:manage-vacation-rules', 'workingtime:manage-rules', 'employee:manage-lists'], about: 'Urlaubs- und Arbeitszeitregeln, Auswahllisten, Nummernkreis.', keywords: ['urlaubsregeln', 'nummernkreis', 'auswahllisten', 'regeln'] },
      { label: 'On-/Offboarding', path: 'manage/onboarding', legacy: 'checklists', requires: ['checklist:read-all', 'checklist:manage-templates'], about: 'Listen zu Eintritt und Austritt, Vorlagen, Gruppen der Zuständigen und die automatische Anlage.', keywords: ['onboarding', 'offboarding', 'eintritt', 'austritt', 'checkliste', 'neue mitarbeiter', 'vorlage'] },
      { label: 'Ladenschluss-Module', path: 'manage/closing', legacy: 'closing-manage', requires: ['closing:manage-modules'], about: 'Die Schritte des Ladenschlusses in Modulen pflegen (Checklisten, eingebettete Formulare) und je Filiale ein- oder ausblenden.', keywords: ['ladenschluss', 'module', 'checkliste', 'filiale', 'kaffeemaschine', 'wechselgeld', 'pflicht'] },
      { label: 'Filialen', path: 'manage/stores', legacy: 'store-registers', requires: ['storeregister:manage'], about: 'Welche Kassen, welchen Schlüsselbehälter und welche digitalen Schlüssel eine Filiale hat. Siegel, Wechselgeld und Geldzählung richten sich danach.', keywords: ['kasse', 'kassen', 'schlüsselbehälter', 'schlüssel', 'digitaler schlüssel', 'filiale', 'siegel', 'wechselgeld'] },
      { label: 'Dienstplan verwalten', path: 'manage/roster', legacy: 'roster-manage', requires: ['schedule:manage-mixed'], about: 'Mischpläne pflegen: ausgewählte Personen aus beliebigen Filialen in einem gemeinsamen Dienstplan zeigen, zum Beispiel alle Springer.', keywords: ['dienstplan', 'mischplan', 'springer', 'springerplan'] },
      { label: 'Kurier schreiben', path: 'manage/news', legacy: 'news-write', requires: ['news:write', 'news:manage'], about: 'Beiträge für den Tages-, Wochen- und Monatskurier schreiben und an alle freigeben.', keywords: ['news', 'beitrag', 'schreiben', 'kurier', 'neuigkeiten', 'redaktion'] },
      { label: 'Quiz verwalten', path: 'manage/quiz', legacy: 'quiz-manage', requires: ['quiz:manage-settings', 'quiz:read-status', 'quiz:read-scores', 'quiz:assign', 'quiz-*:manage'], about: 'Fragen der Fachbereiche pflegen, Einsprüche entscheiden, Stand der Teilnehmenden sehen und Segmente einstellen.', keywords: ['quiz', 'fragen', 'segment', 'einspruch', 'teilnehmende', 'punkte', 'überfällig'] },
      { label: 'Schulungen verwalten', path: 'manage/trainings', legacy: 'trainings-manage', requires: ['training:create', 'training:manage-all'], about: 'Schulungen anlegen: PDF-Unterlage, Fragen, Wiederholung, Zuweisung und wer sie erledigt hat.', keywords: ['schulung', 'belehrung', 'quiz anlegen', 'unterlage', 'nachweis', 'pdf'] },
      { label: 'Sicherheitscheck verwalten', path: 'manage/it-check', legacy: 'it-check/manage', requires: ['itcheck:manage'], about: 'Wer hat den monatlichen Sicherheitscheck bestätigt, was braucht Aufmerksamkeit, Erinnerungen und der Monatsbericht als PDF.', keywords: ['virenscan', 'sicherheit', 'it', 'bericht', 'pdf', 'monatsbericht', 'updates'] },
      { label: 'Berichtsheft-Verwaltung', path: 'manage/logbook', legacy: 'admin/logbook', requires: ['logbook:manage-structure', 'logbook:manage-template', 'logbook:manage-reminders'], about: 'Bezirke, Regionen und Leitungen, die Vorlage des Wochenberichts und die automatische Erinnerung pflegen.', keywords: ['berichtsheft', 'hierarchie', 'bezirk', 'region', 'vorlage', 'erinnerung'] },
      { label: 'Sprechstunden-Abteilungen', path: 'manage/office-hours', legacy: 'admin/office-hours', requires: ['officehours:manage'], about: 'Abteilungen der Sprechstunden anlegen, mit einer Rolle verknüpfen und Themenbereiche mit Zuständigen pflegen.', keywords: ['sprechstunde', 'abteilung', 'rolle', 'themen'] },
      { label: 'Filialcheck-Prüfpunkte', path: 'manage/store-check', legacy: 'store-check-manage', requires: ['storecheck:manage-template'], about: 'Die Abschnitte und Prüfpunkte des Filialchecks pflegen.', keywords: ['filialcheck', 'checkliste', 'prüfpunkte', 'filialbesuch', 'vorlage'] },
      { label: 'Spesen-Listen', path: 'manage/expenses', legacy: 'expense-lists', requires: ['expense:manage-lists'], about: 'Die Arten der Ausgabe und die Währungen der Spesenabrechnung pflegen.', keywords: ['spesen', 'ausgaben', 'art der ausgabe', 'währung', 'währungen', 'liste', 'auswahl', 'reisekosten'] },
      { label: 'Benachrichtigungstexte', path: 'manage/templates', legacy: 'admin/templates', requires: ['template:manage'], about: 'Texte der Benachrichtigungen pflegen.', keywords: ['texte', 'vorlagen', 'mitteilungstexte'] },
];

/** Any of these privileges shows the menu entry "Verwalten". */
export const MANAGE_REQUIRES: string[] = [...new Set(MANAGE_ITEMS.flatMap((i) => i.requires ?? []))];

/** The areas of the portal and who sees them. Keys are the privileges the services register in Access. */
export const NAV: NavGroup[] = [
  {
    title: 'Mein Bereich',
    items: [
      { label: 'Meine Krankmeldungen', path: 'my-sick-notes', requires: ['absence:read-own', 'absence:create-own'], about: 'Krank melden, eigene Krankmeldungen ansehen und die Arbeitsunfähigkeitsbescheinigung nachreichen.', keywords: ['krank', 'krankmelden', 'krankmeldung', 'au', 'bescheinigung', 'gelber schein'] },
      { label: 'Mein Urlaub', path: 'my-vacation', requires: ['absence:read-own', 'absence:create-own'], about: 'Urlaub beantragen, Urlaubskonto und eigene Urlaubsanträge.', keywords: ['urlaub', 'urlaub beantragen', 'urlaubskonto', 'urlaubstage', 'ferien'] },
      { label: 'Meine Termine', path: 'appointments', about: 'Urlaub, Sprechstunden und Fristen an einem Ort, als Liste und im Monat, mit Kalenderdatei.', keywords: ['termine', 'fristen', 'kalender', 'urlaub', 'sprechstunde', 'ics', 'wann'] },
      { label: 'Meine Abwesenheiten', path: 'absences', requires: ['absence:read-own', 'absence:create-own'], about: 'Alle eigenen Abwesenheiten auf einen Blick: Urlaub und Krankmeldungen.', keywords: ['fehlen', 'abwesend'] },
      { label: 'Meine Zeiterfassung', path: 'time-month', requires: ['time:read-own'], about: 'Bezahlte Arbeitszeit, Fahrzeit, Pause und Abwesenheit je Tag eines Monats, wie BC sie rechnet, mit den einzelnen Stempelungen.', keywords: ['zeiterfassung', 'stempelungen', 'monatsübersicht', 'stempelzeiten', 'fahrzeit', 'pause', 'stunden'] },
      { label: 'Arbeitszeitkonto', path: 'working-time', requires: ['workingtime:read-own'], about: 'Saldo und Buchungen des eigenen Arbeitszeitkontos.', keywords: ['stunden', 'überstunden', 'arbeitszeit', 'saldo'] },
      { label: 'Meine Karte', path: 'employee-card', requires: ['employee:read-own'], about: 'Eigene Stammdaten und Änderungsanträge.', keywords: ['daten', 'adresse', 'stammdaten', 'profil'] },
      { label: 'Schlüssel', path: 'store-keys', requires: ['storekey:handover-own', 'storekey:read'], about: 'Der digitale Schlüssel zeigt, wer den echten Schlüssel zur Filiale hat: Schlüssel übergeben, den Erhalt bestätigen und sehen, wer welchen Schlüssel hat.', keywords: ['schlüssel', 'filialschlüssel', 'übergabe', 'übergeben', 'ladenschlüssel', 'aufsperren', 'absperren', 'schließen', 'erhalt', 'bestätigen'] },
      { label: 'Spesenabrechnung', path: 'expenses', requires: ['expense:submit'], about: 'Ausgaben für die Firma eintragen (Datum, Beschreibung, Art, Betrag, Währung), den Monat nach Währung zusammengezählt ansehen und als PDF exportieren.', keywords: ['spesen', 'spesenabrechnung', 'auslagen', 'reisekosten', 'reisekostenbericht', 'ausgaben', 'belege', 'quittung', 'taxi', 'fahrtkosten', 'pdf', 'abrechnung', 'springer'] },
    ],
  },
  {
    title: 'Erledigen',
    items: [
      { label: 'Störung melden', path: 'report-issue', about: 'Fehler, Virus, Diebstahl, sonstige Verstöße oder einen Verbesserungsvorschlag melden.', keywords: ['störung', 'fehler', 'virus', 'diebstahl', 'verstoß', 'vorschlag', 'verbesserung', 'problem', 'melden', 'etwas ist vorgefallen'] },
      { label: 'Mitteilungen', path: 'notifications', requires: ['notification:read-own'], about: 'Deine Mitteilungen und was du erhalten möchtest.', keywords: ['benachrichtigungen', 'nachrichten', 'glocke'] },
      { label: 'On-/Offboarding-Aufgaben', path: 'tasks', about: 'Aufgaben zu Eintritt und Austritt von Kolleginnen und Kollegen, für die du zuständig bist.', keywords: ['aufgaben', 'onboarding', 'offboarding', 'eintritt', 'austritt', 'checkliste', 'todo'] },
      { label: 'Sicherheitscheck', path: 'it-check', requires: ['itcheck:submit'], about: 'Monatliche Bestätigung: Virenscan und Updates durchgeführt, mit zwei Screenshots (Head Office).', keywords: ['virenscan', 'virus', 'updates', 'sicherheit', 'it', 'screenshot', 'antivirus', 'treiber', 'aktualisierung'] },
      { label: 'Filialcheck', path: 'store-check', requires: ['storecheck:submit', 'storecheck:read'], about: 'Filialbesuch mit Checkliste: beobachten, bewerten, Fotos und Maßnahmen festhalten und als Bericht drucken.', keywords: ['filialcheck', 'filialbesuch', 'checkliste', 'prüfung', 'revision', 'kontrolle', 'samurai', 'kiosk', 'begehung'] },
      { label: 'Ladenschluss', path: 'closing', requires: ['closing:run-own'], about: 'Schritt für Schritt durch den Ladenschluss deiner Filiale: Checklisten und Formulare, alle eingeblendeten Schritte sind Pflicht.', keywords: ['ladenschluss', 'feierabend', 'abschluss', 'schließen', 'checkliste', 'wizard', 'kaffeemaschine', 'kasse', 'filiale schließen'] },
      { label: 'Wechselgeld zählen', path: 'change-counts', requires: ['changecount:submit-own', 'changecount:submit'], about: 'Tägliche Bestandsabfrage des Wechselgelds deiner Filiale: Rollen je Münzwert und sonstiges Bargeld zählen und eintragen.', keywords: ['wechselgeld', 'bargeld', 'münzen', 'rollen', 'bestand', 'bestandsabfrage', 'zählung', 'zählen', 'kasse'] },
      { label: 'Losbestand erfassen', path: 'lottery-stocks', requires: ['lotterystock:submit-own', 'lotterystock:submit'], about: 'Täglicher Losbestand deiner Filiale: Lose je Spiel, Terminal-Verkäufe und Kassenbestand Lotto eintragen.', keywords: ['losbestand', 'lose', 'lotto', 'rubbellos', 'terminal', 'lottokasse', 'z-bericht', 'bayernlos', 'bestand', 'zählen'] },
      { label: 'Geldzählung', path: 'money-counts', requires: ['moneycount:submit-own', 'moneycount:submit'], about: 'Tägliche Geldzählung deiner Filiale: Anzahl der Euro-Scheine je Nennwert eintragen (kein Münzgeld).', keywords: ['geldzählung', 'geld', 'scheine', 'banknoten', 'bargeld', '5 euro', '10 euro', 'kasse', 'bestand', 'zählen'] },
      { label: 'Berichtsheft', path: 'logbook', requires: ['logbook:write', 'logbook:review'], about: 'Wochenbericht der Filiale ausfüllen, abgeben und nachbereiten; als Leitung die Berichte lesen, beantworten und erinnern.', keywords: ['wochenbericht', 'bericht', 'filialbericht', 'filialleitung', 'regionalleitung', 'bezirksleitung', 'erinnerung'] },
      { label: 'Sprechstunden', path: 'office-hours', requires: ['officehours:request-own'], about: 'Bei Abteilungen des Head Office einen telefonischen Termin anfragen; Teams beantworten Anfragen und pflegen ihre Sprechstunden.', keywords: ['sprechstunde', 'termin', 'anfragen', 'hr', 'personal', 'datenschutz', 'beratung', 'rückruf'] },
    ],
  },
  {
    title: 'Finden und Lernen',
    items: [
      { label: 'Kurier', path: 'news', requires: ['news:read-own'], about: 'Tages-, Wochen- und Monatsnews aus der Zentrale.', keywords: ['news', 'nachrichten', 'neuigkeiten', 'zentrale', 'mitteilung', 'aktuelles', 'kurier'] },
      { label: 'Schulungen', path: 'trainings', requires: ['training:take-own'], about: 'Zusätzliche Schulungen mit PDF-Unterlage und Quiz, zum Beispiel Gesundheitsbelehrung oder Jugendschutz.', keywords: ['schulung', 'belehrung', 'gesundheitsbelehrung', 'jugendschutz', 'unterweisung', 'unterlage', 'pdf', 'lernen'] },
      { label: 'Quiz', path: 'quiz', requires: ['quiz:take-own'], about: 'Dein Quiz aus den Fachbereichen: beantworten, Auswertung ansehen und Einspruch einlegen.', keywords: ['quiz', 'test', 'fragen', 'auffrischung', 'einspruch', 'auswertung'] },
      { label: 'FAQ', path: 'faq', about: 'Häufige Fragen und Antworten.', keywords: ['fragen', 'antworten', 'hilfe', 'anleitung'] },
      { label: 'Filialordner', path: 'store-folders', about: 'Die Ordner der Filialen in OneDrive: die eigene Filiale, Leitungen und besondere Rollen sehen alle.', keywords: ['ordner', 'onedrive', 'dokumente', 'filiale', 'unterlagen', 'aushänge'] },
    ],
  },
  {
    title: 'Team und Personal',
    items: [
      { label: 'Team-Abwesenheiten', path: 'team-absences', requires: ['absence:read-availability', 'absence:read-reason', 'absence:read-team-own'], about: 'Wer in deiner Filiale ist wann abwesend (nur „Abwesend“, ohne Grund).', keywords: ['team', 'kollegen', 'wer ist weg', 'dienstplan'] },
      { label: 'Dienstplan', path: 'roster', requires: ['schedule:read', 'schedule:read-mixed'], about: 'Wer arbeitet wann in der Filiale (freigegebener Plan, nur ansehen).', keywords: ['dienstplan', 'mischplan', 'springer', 'schicht', 'schichtplan', 'wer arbeitet', 'woche'] },
      { label: 'Krankmeldungen im Team', path: 'team-sickness', requires: ['absence:read-sick-overview'], about: 'Wer ist von wann bis wann krank gemeldet (nur Name und Zeitraum).', keywords: ['krank', 'wer ist krank', 'krankmeldung', 'bezirk'] },
      { label: 'Genehmigungen', path: 'approvals', requires: ['absence:approve', 'absence:approve-final'], about: 'Urlaubsanträge freigeben und genehmigen.', keywords: ['genehmigen', 'antrag', 'urlaubsantrag', 'freigeben'] },
      { label: 'Krankmeldungen und Arbeitsunfähigkeitsbescheinigungen', path: 'sick-notes', requires: ['certificate:read-status', 'certificate:review'], about: 'Stand der Arbeitsunfähigkeitsbescheinigungen.', keywords: ['au', 'bescheinigung', 'krankschreibung'] },
      { label: 'Mitarbeitende', path: 'employees', requires: ['employee:read', 'employee:decide-change', 'employee:create'], about: 'Mitarbeiterkarten ansehen und anlegen.', keywords: ['personal', 'mitarbeiter', 'anlegen', 'neue mitarbeiter'] },
    ],
  },
  {
    title: 'Filialbetrieb',
    items: [
      { label: 'Kassenregister', path: 'cash-registers', requires: ['cashregister:read'], about: 'Siegel der Kassen und Schlüsselbehälter im Überblick: Siegel anbringen oder erneuern und die Filialhistorie ansehen.', keywords: ['kasse', 'kassen', 'schlüsselbehälter', 'siegel', 'versiegelung', 'versiegeln', 'filialkasse', 'kassenregister', 'filialhistorie'] },
      { label: 'Meldungen', path: 'reports', requires: ['report:read'], about: 'Eingegangene Meldungen bearbeiten.', keywords: ['meldung', 'incident', 'diebstahl', 'störung'] },
      { label: 'Statistik', path: 'statistics', requires: ['statistic:read', 'logbook:read-evaluation', 'changecount:read', 'lotterystock:read', 'moneycount:read', 'closing:read-statistics', 'storecheck:read-statistics', 'cashregister:read-statistics', 'quiz:read-status', 'quiz:read-scores', 'training:read-results', 'itcheck:read-report', 'news:read-statistics', 'expense:read-statistics'], about: 'Alle Auswertungen an einem Ort, je Thema eine eigene Unterseite (Meldungen, Berichtsheft, Kassenregister, Ladenschluss, Filialcheck, Wechselgeld, Losbestand, Geldzählung, Quiz, Schulungen, Sicherheitscheck, Kurier, Spesen); welche du siehst, hängt an deinen Rechten.', keywords: ['auswertung', 'zahlen', 'kennzahlen', 'statistik', 'meldungen', 'berichtsheft', 'ladenschluss', 'filialcheck', 'unterschrift', 'wechselgeld', 'abweichung', 'verlauf', 'quiz', 'schulungen', 'sicherheitscheck', 'kurier', 'verstanden', 'bestätigt', 'nachweis', 'spesen', 'spesenabrechnung', 'excel', 'buchhaltung', 'lohnbuchhaltung'] },
    ],
  },
  {
    title: 'Verwaltung',
    items: [
      { label: 'Verwalten', path: 'manage', requires: MANAGE_REQUIRES, about: 'Alles, was du für andere einstellst, an einem Ort: Rollen und Rechte, Personal-Einstellungen, On-/Offboarding, Kurier, Quiz, Schulungen, Sicherheitscheck, Berichtsheft, Sprechstunden, Filialen (Kassen), Filialcheck-Prüfpunkte, Spesen-Listen und Benachrichtigungstexte. Welche Bereiche du siehst, hängt an deinen Rechten.', keywords: ['verwalten', 'verwaltung', 'einstellen', 'einstellungen', 'pflegen', 'administration'] },
      { label: 'Bereiche ein- und ausblenden', path: 'admin/navigation', requires: ['navigation:manage'], about: 'Festlegen, welche Bereiche des Portals für alle sichtbar sind.', keywords: ['ausblenden', 'einblenden', 'sichtbar', 'bereiche', 'reiter', 'navigation'] },
      { label: 'Änderungsprotokoll', path: 'admin/audit', requires: ['access-audit:read', 'workforce-audit:read', 'portal-audit:read', 'notification-audit:read'], about: 'Wer wann was angelegt, geändert oder gelöscht hat.', keywords: ['protokoll', 'audit', 'änderungen', 'log'] },
    ],
  },
];

/** Areas the administration has hidden for everybody are left out (paths without a leading slash). */
const NOTHING_HIDDEN: ReadonlySet<string> = new Set();

export const ALL_ITEMS: NavItem[] = NAV.flatMap((g) => g.items);

/** The groups with only the entries this person may see; empty groups disappear. */
export function visibleNav(privileges: PrivilegeSet, hidden: ReadonlySet<string> = NOTHING_HIDDEN): NavGroup[] {
  return NAV.map((g) => ({ ...g, items: g.items.filter((i) => privileges.hasAny(i.requires) && !hidden.has(i.path)) })).filter((g) => g.items.length > 0);
}

/** Every area this person may see, flat (for the search and the favorites; the areas inside "Verwalten" are found by their own names). */
export function visibleItems(privileges: PrivilegeSet, hidden: ReadonlySet<string> = NOTHING_HIDDEN): NavItem[] {
  return [...ALL_ITEMS, ...MANAGE_ITEMS].filter((i) => privileges.hasAny(i.requires) && !hidden.has(i.path));
}

/** The icon of a group of the side bar (the same as on the start page where the groups meet). */
export const GROUP_ICONS: Record<string, string> = {
  'Mein Bereich': 'person',
  Erledigen: 'checklist',
  'Finden und Lernen': 'school',
  'Team und Personal': 'groups',
  Filialbetrieb: 'storefront',
  Verwaltung: 'admin_panel_settings',
};

/** The icon in front of an area in the side bar. */
export const AREA_ICONS: Record<string, string> = {
  'my-sick-notes': 'healing',
  'my-vacation': 'beach_access',
  absences: 'event_busy',
  'time-month': 'timer',
  'working-time': 'schedule',
  'employee-card': 'badge',
  notifications: 'notifications',
  tasks: 'assignment',
  'office-hours': 'support_agent',
  news: 'newspaper',
  trainings: 'workspace_premium',
  'it-check': 'shield',
  'it-check/manage': 'admin_panel_settings',
  'trainings-manage': 'library_books',
  'news-write': 'edit_note',
  'admin/office-hours': 'business',
  checklists: 'person_add',
  'report-issue': 'report_problem',
  quiz: 'quiz',
  faq: 'help_outline',
  'store-folders': 'folder_shared',
  'team-absences': 'calendar_month',
  roster: 'view_week',
  'team-sickness': 'sick',
  approvals: 'task_alt',
  'sick-notes': 'medical_services',
  employees: 'people',
  'quiz-manage': 'fact_check',
  logbook: 'menu_book',
  'cash-registers': 'point_of_sale',
  'change-counts': 'savings',
  'lottery-stocks': 'confirmation_number',
  'money-counts': 'payments',
  closing: 'nightlight',
  'store-check': 'rule',
  'store-check-manage': 'rule',
  'closing-manage': 'checklist',
  'store-registers': 'store',
  'store-keys': 'vpn_key',
  expenses: 'receipt_long',
  'expense-lists': 'receipt_long',
  'roster-manage': 'view_week',
  appointments: 'event',
  reports: 'inbox',
  statistics: 'bar_chart',
  'admin/access': 'key',
  'admin/hr': 'manage_accounts',
  'admin/logbook': 'account_tree',
  'admin/navigation': 'visibility',
  'admin/templates': 'edit_note',
  'admin/audit': 'history',
};

AREA_ICONS['manage'] = 'tune';
for (const item of MANAGE_ITEMS) {
  AREA_ICONS[item.path] = AREA_ICONS[item.legacy] ?? 'chevron_right';
}

export function areaIcon(path: string): string {
  return AREA_ICONS[path] ?? 'chevron_right';
}
