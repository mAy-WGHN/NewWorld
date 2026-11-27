# On- und Offboarding-Listen – Stand und nächste Schritte

Stand 2026-11-27 (Pause). Konzept von Claude vorgeschlagen, vom Projektverantwortlichen freigegeben mit der Änderung: **Vorlagen pflegen dürfen Personalleitung, Revision und Bezirksleitung.**

## Entschieden

- Zwei Listenarten je Person: **Onboarding** (Bezug: Eintrittsdatum) und **Offboarding** (Bezug: Austrittsdatum), je eine pro Person.
- **Vorlagen** (Punkte mit Titel, Beschreibung, Frist in Tagen relativ zum Datum, Verantwortlicher) pflegt, wer `checklist:manage-templates` hat: in `docs/rollen.json` Personalabteilung und Bezirksleitung; **Revision hat keine Rolle in der Datei, das Recht muss in Access zugewiesen werden.**
- **Verantwortliche** je Punkt: eine **Gruppe** (im Portal gepflegt, zum Beispiel HR, IT, Einkauf) oder die **Filialleitung** der Hauptfiliale der Person (Inhaber von `logbook:write` nur für diese Filiale).
- Listen sehen und von Hand starten: `checklist:read-all` (je Filiale begrenzbar). Die Person selbst sieht ihre Liste **nicht**.
- Automatik **ab Werk aus**: erst wenn die Verwaltung ein Startdatum (`autoFrom`) einträgt, entstehen Listen für Personen, deren Eintritts- beziehungsweise Austrittsdatum auf oder nach diesem Datum liegt.
- Mitteilungen nur über `SendNotification`, **ohne Inhalt** (InApp + generischer Push, Link `/tasks`): beim Anlegen einer Liste und einmal, wenn ein Punkt fällig ist (ab 08:00 Ortszeit). Keine neue Nachricht, kein neuer Konsument.
- Ändert sich das Datum, ziehen offene Punkte mit; erledigte behalten ihr Datum. Bei `EmployeeDataErasureRequested` werden Listen und Gruppenzugehörigkeit gelöscht.

## Gebaut (committet)

Backend (`src/Portal`, Tests grün: Core 14 Regeltests, API 17 Tests):
- `Portal.Core/Checklists/ChecklistRules.cs`, Tabellen `checklist_groups/_group_members/_template_items`, `checklists`, `checklist_items`, `checklist_settings` (Migration `Checklists`).
- `ChecklistService` + `ChecklistBackgroundService` (stündlich, `IDistributedLock`), `ChecklistNotifier`, Vorlagen `portal.checklist-created.responsible` und `portal.checklist-due.responsible`.
- Endpunkte (`Portal.Api/Checklists/ChecklistEndpoints.cs`): Gruppen, Vorlagen, Einstellungen (alle `manage-templates`); `overview`, `{id}`, `start`, `items/{id}/reopen` (`read-all`); `people?query=` (`read-all` in Reichweite oder `manage-templates` alle); `my-tasks` und `items/{id}/complete` (jede angemeldete Person, Zuständigkeit wird geprüft).
- Rechte `checklist:manage-templates`, `checklist:read-all` im Katalog (mit Beschreibung), `docs/rollen.json` ergänzt.

## Offen (Frontend, noch nicht fertig)

Angefangen, **nicht verdrahtet und nicht getestet** (Ordner `Frontend/src/app/features/checklists/`): `checklist.api.ts` (alle Aufrufe, Hilfsfunktionen) und `tasks.page.ts` („Aufgaben“, eigene Aufgaben abhaken).

Noch zu tun:
1. `tasks.page.ts` prüfen, Spec dazu (Liste, Abhaken mit Notiz, leerer Zustand, Fehlertext).
2. Seite **„On-/Offboarding“** (`checklists.page.ts`) mit Reitern: *Übersicht* (Listen mit Fortschritt x/y und Überfällig-Zahl, Filter, Detail mit Punkten, Wieder öffnen, Liste von Hand starten über Personensuche – `wghn-person-picker` mit Quelle `ChecklistApi.people`), *Vorlagen* (Punkte je Art anlegen, ändern, entfernen), *Gruppen* (Name, Mitglieder über Personensuche, aktiv), *Einstellungen* (Startdatum der Automatik). Reiter nach Rechten ein- und ausblenden. Spec dazu.
3. Verdrahten: Routen `tasks` und `checklists` in `app.routes.ts` (`builtAreas`), Einträge in `core/nav/nav-items.ts` (`tasks` in Gruppe „Erledigen“ ohne Recht, Symbol zum Beispiel `assignment`; `checklists` in „Team und Personal“, Recht `checklist:read-all` oder `checklist:manage-templates`, Symbol zum Beispiel `person_add`), Symbole in `AREA_ICONS`.
4. Zahlenmarke an „Aufgaben“ in der Seitenleiste (`layout/shell.ts`, `badgeOf`) und Hinweis auf der Startseite (`home-logic.ts` `buildTasks`, wie beim Quiz); Dashboard-Chip „Aufgaben“ in der Karte „Erledigen“.
5. `ng test` und `ng build`, danach `dotnet test` für die gesamte Solution, `CLAUDE.md` Entscheidung 53 schreiben (diese Notiz zusammenfassen) und committen.

## Hinweise

- Vor dem Bauen den AppHost stoppen (DLL-Sperren), danach wieder starten.
- Offene Punkte für später: Absender „System“ bei Mitteilungen, mehrere Listen je Funktion oder Filiale, Eskalation bei Überfälligkeit, Anzeige für die Person selbst.
