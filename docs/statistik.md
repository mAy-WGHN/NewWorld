# Statistik – ein Bereich, eine Unterseite je Thema

Stand 2026-12-01. Entscheidung 59 in `CLAUDE.md`.

## Idee

Alle Auswertungen stehen unter einem Menüpunkt **Statistik** (`/statistics`), statt über das Portal verteilt zu sein. Innerhalb der Seite gibt es je Thema einen Reiter. Jeder Reiter hat sein **eigenes Recht**; so steuert die Rollenverwaltung, welche Rolle welche Statistik sieht. Der Menüpunkt (und der Chip auf der Startseite) erscheint, sobald mindestens ein Recht da ist.

## Unterseiten und Rechte

| Reiter | Recht | Inhalt | Reichweite |
| --- | --- | --- | --- |
| Meldungen | `statistic:read` | Meldungen pro Monat, nach Kategorie, Filiale, Personalnummer | je Filiale begrenzbar |
| Berichtsheft | `logbook:read-evaluation` | Jahresauswertung je Filiale, Region, Bezirk | aus der Hierarchie des Berichtsheftes |
| Wechselgeld | `changecount:read` | Verlauf der täglichen Zählungen mit Abweichungen | je Filiale begrenzbar, Bezirksleitungen immer ihr Bezirk |

**Viren-Meldungen:** Ohne `statistic:read-virus` zählen Meldungen der Kategorie „Virus“ in keiner Auswertung der Meldungen mit; die Spalte „Virus“ wird ausgeblendet. Mit dem Recht erscheinen sie wie bisher.

## Verhalten

- Die Anzeige folgt den Rechten, die Dienste prüfen jede Anfrage mit demselben Recht noch einmal (ein Reiter ist nie nur ein Verstecken).
- Wer kein Recht hat, sieht den Menüpunkt nicht; wer nur eines hat, sieht nur diesen Reiter.
- Neue Statistiken kommen als weiterer Eintrag in `STATISTIC_TABS` (Frontend) mit eigenem Recht im Katalog des Dienstes dazu.
- Die Seiten zum Verwalten bleiben getrennt (Sicherheitscheck verwalten, Quiz verwalten, Schulungen verwalten, Kassenregister).

## Offen

Weitere Unterseiten (Quiz-Punktzahlen, Schulungs-Nachweise, Monatsbericht des Sicherheitschecks, Kassenregister-Übersicht): Sie liegen heute in den Verwaltungsseiten und müssen erst als eigene Auswertung herausgelöst werden.
