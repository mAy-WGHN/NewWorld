# IT-Sicherheitscheck (monatliche Bestätigung des Head Office) – Konzept und Stand

Stand 2026-12-01. Wunsch der IT, abgestimmt im Gespräch. Umsetzung im Portal (`src/Portal`, Schema `portal`), ohne BC und ohne neue Nachricht.

## Idee

Einmal im Monat müssen die Kolleginnen und Kollegen des Head Office einen **vollständigen Virenscan** und die **Aktualisierung von Software, Betriebssystem und Treibern** durchführen. Sie bekommen dazu eine Erinnerung, bestätigen im Portal, **dass sie es getan haben und ob dabei etwas aufgefallen ist**, und laden **zwei Screenshots** hoch. Die IT sieht, wer bestätigt hat, wer nicht, und wo etwas Aufmerksamkeit braucht, und exportiert den **Monatsbericht als PDF** für das ganze Head-Office-Team.

## Entscheidungen

1. **Wer teilnimmt:** alle, die das Recht `itcheck:submit` haben (in Access an die Rollen des Head Office zu vergeben, nicht an Filialen). Wer das Recht nicht hat, sieht den Bereich nicht. Die IT (`itcheck:manage`) sieht alle, ändert die Einstellungen und exportiert den Bericht.
2. **Bestätigung als Einzelauswahl (Radio Buttons), „alles passt“ ist vorausgewählt:**
   - *Vollständiger Virenscan:* „Durchgeführt, keine Bedrohung gefunden“ (Standard) oder „Durchgeführt, **Bedrohung gefunden** (braucht Aufmerksamkeit)“.
   - *Updates (Software, Betriebssystem, Treiber):* „Alles aktualisiert, keine Fehler“ (Standard) oder „Durchgeführt, **es gab Fehler oder Probleme** (braucht Aufmerksamkeit)“.
   Beides gilt als erledigt; ob der Scan oder das Update „nicht durchgeführt“ wurde, gibt es nicht: Die Bestätigung wird erst abgegeben, wenn es gemacht ist. Bei „braucht Aufmerksamkeit“ ist eine kurze Notiz Pflicht.
3. **Zwei Screenshots sind Pflicht:** einer vom Ergebnis des Virenscans, einer vom Stand der Updates (PNG, JPEG oder WebP, je höchstens 5 MB, Erkennung am Inhalt). Sie liegen als Dateien unter zufälliger UUID außerhalb des Anwendungsverzeichnisses (`Portal:ItChecks:ImagePath`) und sind nur für die Person selbst und die IT sichtbar.
4. **Monatlich:** Ein Eintrag je Person und Kalendermonat. Die Person kann ihre Bestätigung im selben Monat korrigieren; neue Screenshots ersetzen die alten.
5. **Erinnerung (ab Werk aus, von der IT einschaltbar):** Die IT stellt ein: Erinnerungstag (Standard 1.), Fälligkeitstag (Standard 10.) und ob die Erinnerungen laufen. Erinnert wird am Erinnerungstag, am Fälligkeitstag und danach alle 3 Tage (höchstens 4), nie vor 08:00 Ortszeit, nur Personen, die noch nicht bestätigt haben und nicht ausgeschieden sind. Mitteilung nur über `SendNotification` (InApp + generischer Push **ohne Inhalt**), Vorlage `portal.itcheck-reminder.employee` (Pflicht). Auf der Startseite steht der fehlende Check als Erinnerung; **überfällig** erscheint er rot bei „Wichtig für dich“.
6. **Aufmerksamkeit:** Wählt jemand „braucht Aufmerksamkeit“, bekommt die IT sofort eine Mitteilung (`portal.itcheck-attention.it`, InApp + generischer Push, ohne Inhalt) und der Eintrag steht in der Übersicht rot. Die IT öffnet ihn (Notiz, Screenshots) und markiert ihn mit einer Notiz als **erledigt**. **Auch umgekehrt:** Findet die IT beim Blick auf die Screenshots etwas, obwohl die Person „alles passt“ gewählt hat, markiert sie den Eintrag selbst als „braucht Aufmerksamkeit“ (`POST /api/it-checks/{id}/flag`, Notiz Pflicht); er steht dann wie eine Meldung der Person in der Liste, im Bericht und beim Verlauf der Person (mit dem Hinweis der IT). Ein erledigter Eintrag lässt sich ebenso wieder öffnen. **Bearbeiten in beide Richtungen:** Die IT kann einen Eintrag frei ändern (`PUT /api/it-checks/{id}`: Virenscan, Updates, Notiz der Person, Stand bei der IT mit Notiz), z. B. einen Fehlalarm auf „erledigt, alles in Ordnung“ setzen oder eine Falschangabe berichtigen. Eine Bedrohung oder ein Problem kann nicht „keine Bearbeitung nötig“ sein; öffnet die IT einen Eintrag ohne Meldung, braucht sie eine Notiz. Ändert die IT Ergebnisse oder Notiz der Person, steht bei ihr „Von der IT angepasst am …“. Korrigiert die Person ihre Bestätigung, beginnt die Bewertung neu.
7. **Monatsbericht als PDF** (`GET /api/it-checks/report?month=`, Recht `itcheck:manage`): Kopf mit Monat und Erstellungsdatum, Zusammenfassung (Teilnehmende, bestätigt, offen, Aufmerksamkeit), Tabelle je Person (Name, Personalnummer, bestätigt am, Virenscan, Updates, Hinweis/Stand der Bearbeitung) und die offenen Personen. Das PDF entsteht **ohne zusätzliches Paket** mit einem kleinen eigenen Schreiber (`SimplePdf`, Schrift Helvetica, A4); Screenshots sind im PDF nicht eingebettet (die IT sieht sie im Portal). Ein Einbetten ließe sich mit einer PDF-Bibliothek nachrüsten (neues Paket, nur nach Rückfrage).
8. **Datenschutz:** Klasse 2, nie auf dem Bus, nicht im Änderungsprotokoll (Notizen und Screenshots können Hinweise auf Geräte und Bedrohungen enthalten). Bei `EmployeeDataErasureRequested` werden Einträge, Screenshots und Erinnerungsmarken der Person gelöscht. Einträge und Screenshots werden nach 13 Monaten gelöscht (`Portal:ItChecks:RetentionMonths`, Standard 13; `TODO(Entscheidung)` mit dem Datenschutzbeauftragten).

## Rechte

| Recht | Wer | Bedeutung |
| --- | --- | --- |
| `itcheck:submit` | Rollen des Head Office | Den monatlichen Sicherheitscheck bestätigen, Screenshots hochladen, den eigenen Verlauf sehen. |
| `itcheck:manage` | IT | Alle Bestätigungen und Screenshots sehen, Aufmerksamkeit bearbeiten, Einstellungen ändern, den Monatsbericht exportieren. |

## Datenmodell (Schema `portal`)

- `it_checks`: Person, Monat (erster Tag), Ergebnis Virenscan (`Clean`, `ThreatFound`), Ergebnis Updates (`UpToDate`, `Problems`), Notiz, bestätigt am, Screenshots (Scan, Updates), Bearbeitung (`None`, `Open`, `Resolved`) mit Notiz, wer und wann. Eindeutig je Person und Monat.
- `it_check_images`: Screenshot (Erweiterung, hochgeladen von, wann, verwendet).
- `it_check_settings`: eine Zeile (an/aus, Erinnerungstag, Fälligkeitstag).
- `it_check_reminders`: gesendete Erinnerungen je Person, Monat und Schritt.

## Endpunkte (`/api/it-checks`)

Teilnehmende: `GET me`, `POST screenshots`, `GET images/{id}`, `PUT me`.
IT: `GET overview?month=`, `POST {id}/review`, `POST {id}/flag`, `PUT {id}` (bearbeiten), `GET/PUT settings`, `GET report?month=`.

## Oberfläche

- **Sicherheitscheck** (Bereich „Erledigen“, nur mit `itcheck:submit`): Status des Monats, das Formular mit den zwei Radiogruppen (Standard „alles passt“), den zwei Screenshot-Feldern und der Notiz, darunter der Verlauf.
- **Sicherheitscheck verwalten** (Bereich „Team und Personal“, nur mit `itcheck:manage`): Monatsauswahl, Übersicht mit Zahlen, Liste der Personen mit Stand, Detail mit Screenshots und Notiz, „Als erledigt markieren“, Einstellungen, „Monatsbericht (PDF)“.

## Stand

Gebaut: siehe Entscheidung 57 in `CLAUDE.md`.

Nicht gebaut / offen (`TODO(Entscheidung)`): Screenshots im PDF, weitere Prüfpunkte, Zuweisung des Rechts an einzelne Rollen in der Oberfläche (geschieht in Access), Aufbewahrungsfrist mit dem Datenschutzbeauftragten.
