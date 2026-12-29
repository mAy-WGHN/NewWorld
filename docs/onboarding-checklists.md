# On- und Offboarding-Listen – Stand und nächste Schritte

Stand 2026-11-30 (fertig gebaut). Konzept von Claude vorgeschlagen, vom Projektverantwortlichen freigegeben mit der Änderung: **Vorlagen pflegen dürfen Personalleitung, Revision und Bezirksleitung.**

## Entschieden

- Zwei Listenarten je Person: **Onboarding** (Bezug: Eintrittsdatum) und **Offboarding** (Bezug: Austrittsdatum), je eine pro Person.
- **Vorlagen** (Punkte mit Titel, Beschreibung, Frist in Tagen relativ zum Datum, Verantwortlicher) pflegt, wer `checklist:manage-templates` hat: in `docs/rollen.json` Personalabteilung und Bezirksleitung; **Revision hat keine Rolle in der Datei, das Recht muss in Access zugewiesen werden.**
- **Verantwortliche** je Punkt: eine **Gruppe** (im Portal gepflegt, zum Beispiel HR, IT, Einkauf) oder die **Filialleitung** der Hauptfiliale der Person (Inhaber von `logbook:write` nur für diese Filiale).
- Listen sehen und von Hand starten: `checklist:read-all` (je Filiale begrenzbar). Die Person selbst sieht ihre Liste **nicht**.
- Automatik **ab Werk aus**: erst wenn die Verwaltung ein Startdatum (`autoFrom`) einträgt, entstehen Listen für Personen, deren Eintritts- beziehungsweise Austrittsdatum auf oder nach diesem Datum liegt.
- **Gruppen können einer Rolle folgen:** Gruppe aus einer Rolle anlegen (gleicher Name, alle Personen mit der Rolle gehören dazu, dazu freiwillig von Hand ergänzte). Die Rollen kommen aus `PermissionsChanged.RoleAdditions` (Tabelle `person_roles`); in einer bestehenden Umgebung füllt sich die Liste erst, wenn Access für die Personen neu veröffentlicht.
- Mitteilungen nur über `SendNotification`, **ohne Inhalt** (InApp + generischer Push, Link `/tasks`): beim Anlegen einer Liste und einmal, wenn ein Punkt fällig ist (ab 08:00 Ortszeit). Keine neue Nachricht, kein neuer Konsument.
- Ändert sich das Datum, ziehen offene Punkte mit; erledigte behalten ihr Datum. Bei `EmployeeDataErasureRequested` werden Listen und Gruppenzugehörigkeit gelöscht.

## Gebaut (committet)

Backend (`src/Portal`, Tests grün: Core 14 Regeltests, API 17 Tests):
- `Portal.Core/Checklists/ChecklistRules.cs`, Tabellen `checklist_groups/_group_members/_template_items`, `checklists`, `checklist_items`, `checklist_settings` (Migration `Checklists`).
- `ChecklistService` + `ChecklistBackgroundService` (stündlich, `IDistributedLock`), `ChecklistNotifier`, Vorlagen `portal.checklist-created.responsible` und `portal.checklist-due.responsible`.
- Endpunkte (`Portal.Api/Checklists/ChecklistEndpoints.cs`): Gruppen, Vorlagen, Einstellungen (alle `manage-templates`); `overview`, `{id}`, `start`, `items/{id}/reopen` (`read-all`); `people?query=` (`read-all` in Reichweite oder `manage-templates` alle); `my-tasks` und `items/{id}/complete` (jede angemeldete Person, Zuständigkeit wird geprüft).
- Rechte `checklist:manage-templates`, `checklist:read-all` im Katalog (mit Beschreibung), `docs/rollen.json` ergänzt.

## Frontend (gebaut 2026-11-30)

`Frontend/src/app/features/checklists/`: `checklist.api.ts`, `tasks.page.ts` („On-/Offboarding-Aufgaben“, jede angemeldete Person), `checklists.page.ts/.html` („On-/Offboarding“ mit den Reitern Übersicht, Vorlagen, Gruppen, Einstellungen nach Rechten), Spec `checklists.spec.ts`. Navigation (Gruppen „Erledigen“ und „Team und Personal“), Dashboard-Chips, Zahlenmarke an „On-/Offboarding-Aufgaben“ und Hinweis auf der Startseite sind verdrahtet.

## Hinweise

- Vor dem Bauen den AppHost stoppen (DLL-Sperren), danach wieder starten.
- Offen für später: Absender „System“ bei Mitteilungen, mehrere Listen je Funktion oder Filiale, Eskalation bei Überfälligkeit, Anzeige für die Person selbst.
