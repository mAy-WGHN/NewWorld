# Schulungen (zusätzliche Quizze mit PDF) – Konzept und Stand

Stand 2026-12-01. Konzept mit dem Projektverantwortlichen abgestimmt, Umsetzung im Portal (`src/Portal`, Schema `portal`), ohne BC und ohne neue Nachricht. Ergänzt das allgemeine Quiz (`docs/quiz.md`, Entscheidung 51), ersetzt es nicht.

## Idee

Neben dem allgemeinen Quiz gibt es **Schulungen**, zum Beispiel „Gesundheitsbelehrung“ oder „Jugendschutz“. Jede Schulung hat einen Namen, ein **PDF** (Schulungsunterlage), das die Mitarbeitenden als **gelesen** markieren, und ein **eigenes Quiz** mit Einzel- oder Mehrfachauswahl. Das Head Office legt Schulungen an und pflegt sie. Sie fließen **nicht** in das allgemeine Quiz und dessen Punktzahl ein.

## Entscheidungen

1. **Anlegen und Pflegen:** Alle Rollen des Head Office, die das Recht `training:create` haben (HR, Revision, Bezirksleitung, Sales … in Access zu vergeben), legen Schulungen an. **Die Rolle, die eine Schulung anlegt, pflegt sie** (Verantwortliche Rolle): Wer diese Rolle hat und `training:create` besitzt, ändert Fragen, Unterlage und Einstellungen, weist zu und sieht die Ergebnisse. Die anlegende Person wählt die Rolle aus ihren eigenen Rollen; „Public User“ und „Former Employee“ sind nicht wählbar (sonst wäre jeder im Team). Der Administrator (`training:manage-all`) darf alle Schulungen pflegen.
2. **Ablauf für die Mitarbeitenden:** (1) das PDF öffnen und mit „Ich habe die Unterlage gelesen“ bestätigen, (2) das Quiz starten (erst nach der Lesebestätigung, wenn es ein PDF gibt). Bestanden = mindestens k von n Fragen richtig; sonst beliebig oft wiederholen (neue Ziehung). Eine Schulung **ohne Fragen** (n = 0) ist eine reine Lesebestätigung: Mit „gelesen“ ist sie erledigt. Ohne PDF startet das Quiz sofort.
3. **Fragen:** Einzelauswahl (genau eine richtige Antwort) oder Mehrfachauswahl (mindestens eine), zwei bis zehn Antworten, **gleiche Regeln und Prüfungen wie beim allgemeinen Quiz** (`QuizQuestionRules`; n darf die Zahl der aktiven Fragen nie übersteigen; Fragen werden nur deaktiviert). Mehrfachauswahl zählt nur voll richtig. Ziehen mit Rotation (selten gesehene Fragen bevorzugt, Fragen des letzten Durchlaufs ausgenommen), Antwortreihenfolge gemischt. Kein Einspruch bei Schulungen.
4. **Rhythmus und Zuweisung wie beim allgemeinen Quiz:** **Neue Mitarbeitende bekommen die Schulung zum Eintritt** (Eintrittsdatum der Kopie; je Schulung abschaltbar), **Auffrischung nach einstellbarem Abstand** (Monate je Schulung, 0 = keine) und **manuelles Zuweisen** an einzelne Personen. Wie beim Quiz ist alles Automatische ab Werk aus: Das Startdatum (`assignFrom`) der Quiz-Einstellungen gilt auch hier (ohne Startdatum weist niemand automatisch zu), damit beim Start nicht alle Bestehenden eine Schulung bekommen. Frist je Schulung in Tagen (Standard 14).
5. **Nachweis (nice to have, gebaut):** Je Schulung eine Liste der Teilnehmenden mit Stand (offen, überfällig, gelesen, erledigt), Fälligkeit, gelesen am, bestanden am und Ergebnis, für das pflegende Team, als CSV herunterladbar.
6. **Mitteilungen** nur über `SendNotification` (InApp + generischer Push, **ohne Inhalt**): zugewiesen und Erinnerungen (7 Tage vorher, am Tag, danach alle 3 Tage, höchstens 5). Vorlagen `portal.training-assigned.employee`, `portal.training-reminder.employee` (Pflicht). Keine neue Nachricht, kein neuer Konsument.
7. **PDF:** Nur echtes PDF (Erkennung am Inhalt wie bei den FAQ-Anhängen), höchstens 10 MB, als Datei unter zufälliger UUID außerhalb des Anwendungsverzeichnisses (`Portal:Trainings:DocumentPath`), nur über die API nach der Anmeldung erreichbar (Zugriff: wer die Schulung zugewiesen bekam und das pflegende Team), mit `nosniff` und `sandbox`. Wird das PDF ersetzt, müssen offene Zuweisungen es erneut als gelesen bestätigen.
8. **Datenschutz:** Ergebnisse sind Klasse 2, nie auf dem Bus, nicht im Änderungsprotokoll (Durchläufe); die Schulungen selbst und die Zuweisungen sind protokolliert. Bei `EmployeeDataErasureRequested` werden Zuweisungen und Durchläufe der Person gelöscht. Die Teilnehmerliste ist Klasse 2 und nur für das pflegende Team sichtbar (`TODO(Entscheidung)`: Sichtbarkeit und Aufbewahrung mit dem Datenschutzbeauftragten).

## Rechte

| Recht | Wer | Bedeutung |
| --- | --- | --- |
| `training:take-own` | alle (Rolle „Public User“) | Die eigenen Schulungen ansehen, das PDF lesen, das Quiz machen. |
| `training:create` | Rollen des Head Office | Schulungen anlegen und die der eigenen verantwortlichen Rolle pflegen. |
| `training:manage-all` | Administrator | Alle Schulungen pflegen, auch fremder Rollen. |

## Datenmodell (Schema `portal`)

- `training_courses`: Name, Beschreibung, verantwortliche Rolle, aktiv, n, k, Auffrischung (Monate), Frist (Tage), bei Eintritt zuweisen, Unterlage (Id, Name, Größe, Version), angelegt von/am.
- `training_questions`, `training_options`: wie beim Quiz (nur weiches Löschen).
- `training_assignments`: Schulung, Person, Grund (`Initial`, `Refresh`, `Manual`), fällig am, Stand (`Open`, `Passed`), gelesen am (mit der Version der Unterlage), erledigt am.
- `training_runs`: Durchlauf mit Momentaufnahme der gezogenen Fragen und Antworten (JSON, Klasse 2), Ergebnis.

## Endpunkte (`/api/trainings`)

Mitarbeitende: `GET me`, `GET assignments/{id}/document`, `POST assignments/{id}/read`, `POST assignments/{id}/runs`, `PUT runs/{id}`, `POST runs/{id}/submit`, `GET runs/{id}`.
Pflege: `GET manage`, `POST /`, `PUT {id}`, `GET/POST/DELETE {id}/document`, `GET/POST {id}/questions`, `PUT/DELETE {id}/questions/{qid}`, `POST {id}/assign`, `GET {id}/participants` (und `.csv`), `GET roles` (die eigenen Rollen zur Auswahl).

## Unterschrift (2026-12-07)

Eine Schulung kann **„Unterschrift erforderlich“** verlangen (`requiresSignature`, schon beim Anlegen einstellbar; wirkt, sobald eine PDF-Unterlage da ist, denn die Unterschrift bestätigt das Lesen der Unterlage; nachträglich einschalten geht jederzeit, dann bestätigen alle, die noch nicht fertig sind, die Unterlage erneut mit Unterschrift (die Version der Unterlage steigt), Erledigte bleiben erledigt). Dann bestätigt die Person das Lesen **mit einer gezeichneten Unterschrift** (Maus, Stift oder Finger im Feld `wghn-signature-pad`): `POST /api/trainings/assignments/{id}/read` mit `{"signature":"<PNG in base64 oder Data-URL>"}`; ohne gültiges PNG (am Inhalt erkannt, höchstens 300 KB) `422` auf `signature`, bei Schulungen ohne Unterschrift wird ein mitgeschicktes Bild ignoriert. Je Bestätigung eine Zeile in `training_signatures` (Version der Unterlage, Zeitpunkt, PNG), eine neue Unterlage verlangt eine neue Unterschrift. **Klasse 2:** nie auf dem Bus, nicht im Änderungsprotokoll, bei `EmployeeDataErasureRequested` gelöscht. Sehen darf sie nur das pflegende Team (`GET {id}/participants/{assignmentId}/signature`, sonst `403`/`404`); die Teilnehmerliste zeigt „unterschrieben am“, die CSV hat die Spalte „Unterschrieben am“. **Offen (`TODO(Entscheidung)`):** Aufbewahrungsfrist der Unterschriften (Datenschutzbeauftragter; sie sind biometrienah), rechtliche Beweiskraft einer gezeichneten Unterschrift, Bescheinigung als Druckansicht mit Unterschrift.

## Oberfläche

- **Schulungen** (Bereich „Finden und Lernen“, Zahlenmarke für offene): Karten je Zuweisung mit Schritten „Unterlage lesen“ → „Quiz“, Frist, Stand und Ergebnis.
- **Schulungen verwalten** (Bereich „Team und Personal“, mit `training:create`): Liste der eigenen Schulungen, Anlegen, Einstellungen, PDF, Fragen, Zuweisen, Teilnehmerliste.

## Stand

Gebaut: siehe Entscheidung 56 in `CLAUDE.md`.

Nicht gebaut / offen (`TODO(Entscheidung)`): Hinweise an Vorgesetzte bei Überfälligkeit, Einspruch, Zeitlimit, Zuweisung nach Funktion oder Filiale, mehrere PDF je Schulung, Bescheinigung als Druckansicht, Aufbewahrungsfrist der Ergebnisse, Virenprüfung des PDF.

**Ganze Filiale zuweisen (2026-12-29):** `POST {id}/assign` nimmt zusätzlich `storeIds` (Auswahlliste `GET /api/trainings/stores`, Recht `training:create`, Zuweisen nur für das pflegende Team). Zugewiesen werden alle mit dieser Hauptfiliale (Access, sonst BC), ohne Ausgeschiedene und ohne Personen, die die Schulung schon offen haben; unbekannte, geschlossene oder leere Filiale: `422`. Einmalige Zuweisung, keine Regel für spätere Zugänge.
