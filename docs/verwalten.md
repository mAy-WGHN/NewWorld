# Verwalten – ein Bereich für alles, was man für andere einstellt

Stand 2026-12-02. Entscheidung 60 in `CLAUDE.md`.

## Idee

Statt zehn einzelner Menüpunkte („Quiz verwalten“, „Schulungen verwalten“, „Sicherheitscheck verwalten“, „Berichtsheft-Verwaltung“, „Sprechstunden-Abteilungen“ …) gibt es **einen** Menüpunkt **Verwalten** (`/manage`). Die Seite hat eine Unternavigation (Chips) und eine Übersicht mit einer Kachel je Bereich. Jeder Bereich öffnet darunter unter `/manage/<bereich>`.

## Bereiche und Rechte

Jeder Bereich behält **seine bisherigen Rechte**; es gibt keine neuen. Der Menüpunkt und der Chip auf der Startseite erscheinen, sobald mindestens eines davon da ist.

| Bereich | Adresse | Rechte (eines genügt) |
| --- | --- | --- |
| Rollen und Rechte | `/manage/access` | `access:role:read`, `access:assignment:read` |
| Personal-Einstellungen | `/manage/hr` | `absence:manage-vacation-rules`, `workingtime:manage-rules`, `employee:manage-lists` |
| On-/Offboarding | `/manage/onboarding` | `checklist:read-all`, `checklist:manage-templates` |
| Kurier schreiben | `/manage/news` | `news:write`, `news:manage` |
| Quiz verwalten | `/manage/quiz` | `quiz:manage-settings`, `quiz:read-status`, `quiz:read-scores`, `quiz:assign`, `quiz-*:manage` |
| Schulungen verwalten | `/manage/trainings` | `training:create`, `training:manage-all` |
| Sicherheitscheck verwalten | `/manage/it-check` | `itcheck:manage` |
| Berichtsheft-Verwaltung | `/manage/logbook` | `logbook:manage-structure`, `logbook:manage-template`, `logbook:manage-reminders` |
| Sprechstunden-Abteilungen | `/manage/office-hours` | `officehours:manage` |
| Benachrichtigungstexte | `/manage/templates` | `template:manage` |

## Was bleibt, wo es war

- **Änderungsprotokoll** und **Bereiche ein- und ausblenden** (Verwaltung, eigene Einträge).
- Arbeitsseiten, die etwas bearbeiten statt für andere einzustellen: Genehmigungen, Krankmeldungen und AU, Mitarbeitende, Team-Abwesenheiten, Kassenregister, Meldungen und das Berichtsheft selbst.

## Verhalten

- **Alte Adressen** (`/quiz-manage`, `/it-check/manage`, `/admin/access`, `/admin/hr`, `/admin/logbook`, `/admin/office-hours`, `/admin/templates`, `/checklists`, `/news-write`, `/trainings-manage`) leiten auf die neuen um.
- Die **Suche** findet die Bereiche weiter unter ihrem Namen, aber nur, wenn das Recht da ist.
- Die Anzeige folgt den Rechten, die Dienste prüfen jede Anfrage selbst.
- Ein neuer Bereich kommt als Eintrag in `MANAGE_ITEMS` (`Frontend/src/app/core/nav/nav-items.ts`) dazu, mit seinem Recht und seiner Beschreibung.

## Offen

Die Bereiche lassen sich unter „Bereiche ein- und ausblenden“ nicht mehr einzeln ausblenden, nur „Verwalten“ als Ganzes.
