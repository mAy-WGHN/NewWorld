# Statistik – ein Bereich, eine Unterseite je Thema

Stand 2026-12-01. Entscheidung 59 in `CLAUDE.md`.

## Idee

Alle Auswertungen stehen unter einem Menüpunkt **Statistik** (`/statistics`), statt über das Portal verteilt zu sein. Innerhalb der Seite gibt es je Thema einen Reiter. Jeder Reiter hat sein **eigenes Recht**; so steuert die Rollenverwaltung, welche Rolle welche Statistik sieht. Der Menüpunkt (und der Chip auf der Startseite) erscheint, sobald mindestens ein Recht da ist.

## Unterseiten und Rechte

| Reiter | Recht | Inhalt | Reichweite |
| --- | --- | --- | --- |
| Meldungen | `statistic:read` | Meldungen pro Monat, nach Kategorie, Filiale, Personalnummer | je Filiale begrenzbar |
| Berichtsheft | `logbook:read-evaluation` | Jahresauswertung je Filiale, Region, Bezirk | aus der Hierarchie des Berichtsheftes |
| Kassenregister | `cashregister:read-statistics` (neu) | Kassen gesamt, versiegelt und nicht versiegelt mit Quote, je Filiale die Kassen ohne Siegel und seit wann, Siegel angebracht und aufgehoben je Monat (letzte zwölf Monate) | je Filiale begrenzbar, Bezirksleitungen immer ihr Bezirk |
| Wechselgeld | `changecount:read` | Verlauf der täglichen Zählungen mit Abweichungen | je Filiale begrenzbar, Bezirksleitungen immer ihr Bezirk |
| Quiz | `quiz:read-status` oder `quiz:read-scores` (zwei Stufen) | Stand der Personen (erledigt, offen, überfällig), mit `read-scores` zusätzlich Punkte und Durchschnitt; nur ansehen, kein Anstoßen | je Filiale und Person begrenzbar |
| Schulungen | `training:read-results` (neu) | je Schulung zugewiesen, erledigt, offen, überfällig, Quote und der Nachweis als CSV | die Schulungen der eigenen Rollen, alle mit „Alle Schulungen verwalten“ |
| Sicherheitscheck | `itcheck:read-report` (neu) | je Monat Teilnehmende, bestätigt, offen, überfällig, wie viele Aufmerksamkeit brauchten (nur die Zahl), wer fehlt, Monatsbericht als PDF | alle Teilnehmenden |

**Viren-Meldungen:** Ohne `statistic:read-virus` zählen Meldungen der Kategorie „Virus“ in keiner Auswertung der Meldungen mit; die Spalte „Virus“ wird ausgeblendet. Mit dem Recht erscheinen sie wie bisher.

## Verhalten

- Die Anzeige folgt den Rechten, die Dienste prüfen jede Anfrage mit demselben Recht noch einmal (ein Reiter ist nie nur ein Verstecken).
- Wer kein Recht hat, sieht den Menüpunkt nicht; wer nur eines hat, sieht nur diesen Reiter.
- Neue Statistiken kommen als weiterer Eintrag in `STATISTIC_TABS` (Frontend) mit eigenem Recht im Katalog des Dienstes dazu.
- Die Seiten zum Verwalten bleiben getrennt (Sicherheitscheck verwalten, Quiz verwalten, Schulungen verwalten, Kassenregister).

## Datenschutz der neuen Reiter

- **Sicherheitscheck:** Die Statistik zeigt nie Ergebnisse, Notizen oder Screenshots einzelner Personen, nur ob bestätigt wurde. Wer Aufmerksamkeit brauchte, steht nur als Zahl da. Der Monatsbericht (PDF) enthält mehr und gehört deshalb zum selben Recht wie die Statistik (für die IT und `itcheck:read-report`). Die Arbeitsliste mit Notizen und Screenshots bleibt bei `itcheck:manage`.
- **Schulungen:** Ergebnisse (Klasse 2) bleiben je Schulung an die verantwortliche Rolle gebunden; das Recht zeigt nur die Schulungen der eigenen Rollen.
- **Quiz:** Punkte nur mit `quiz:read-scores`, wie bisher.

## Offen

Weitere Auswertungen; die Verwaltungsseiten (Sicherheitscheck verwalten, Quiz verwalten, Schulungen verwalten) behalten ihre Listen für die tägliche Arbeit.
