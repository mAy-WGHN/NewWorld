# Spesenabrechnung (Entscheidung 68)

Stand 2026-12-11. Vorlage war das Excel „Reisekostenbericht“ des Projektverantwortlichen.

## Was es ist

Personen, die für die Firma unterwegs Auslagen haben (Springer, Bezirksleitungen …), tragen jede Ausgabe in einer Maske ein. Daraus entsteht je Person eine **Monatsübersicht**, nach **Währung** zusammengezählt, die als **PDF** exportiert werden kann. Das Thema liegt im Portal (Schema `portal`), ohne BC und ohne Bus (keine neue Nachricht, kein neuer Konsument).

## Maske (Mein Bereich > Spesenabrechnung)

| Feld | Verhalten |
| --- | --- |
| Datum | Datumsauswahl; nicht in der Zukunft (lokaler Tag, `Portal:Logbook`-Zeitzone) |
| Beschreibung der Ausgabe | mehrzeilig, in der Höhe verstellbar, Pflicht, höchstens 500 Zeichen |
| Art der Ausgabe | Auswahl aus der Liste, die das Head Office pflegt (nur aktive Einträge) |
| Betrag | nur Ziffern und ein Komma (Punkt wird zum Komma), größer als 0, höchstens zwei Nachkommastellen, höchstens 1.000.000 |
| Währung der Ausgabe | Auswahl aus der Liste, die das Head Office pflegt; ab Werk **EUR** (Migration) |

Nach dem Speichern bleiben Datum und Währung stehen (mehrere Ausgaben einer Reise hintereinander). Darunter: der Monat (vor/zurück, nie ein Monat, der nicht begonnen hat), die Summe je Währung, die Einträge und **Als PDF exportieren**. Die eigenen Einträge lassen sich löschen (nach Rückfrage); es gibt kein Bearbeiten, ein Fehler wird gelöscht und neu erfasst.

## Verwalten > Spesen-Listen

Die **Arten der Ausgabe** und die **Währungen** pflegt, wer `expense:manage-lists` hat: anlegen, umbenennen, deaktivieren, wieder aktivieren. Einträge werden **nie gelöscht** (frühere Ausgaben verweisen darauf); ein deaktivierter Eintrag steht nicht mehr zur Wahl, bleibt aber bei alten Ausgaben und im PDF. Der Name ist je Liste eindeutig (ohne Beachtung der Groß-/Kleinschreibung, sonst `409`); Währungen werden in Großbuchstaben gespeichert (`chf` wird `CHF`).

## Rechte

- `expense:submit` (nicht scopable): Ausgaben erfassen, Monat ansehen, PDF. **Bewusst nicht** in der Rolle „Public User“ (nur für gewisse Mitarbeitende), sondern in Access an die betreffenden Rollen zu vergeben (zum Beispiel „Springer“, „Bezirksleitung“).
- `expense:manage-lists` (nicht scopable): die beiden Listen pflegen (Head Office).

Jede Person sieht und exportiert **nur die eigenen** Ausgaben; fremde Einträge sind `404`. Eine Sicht für Vorgesetzte oder die Buchhaltung gibt es noch nicht.

## Endpunkte

`GET /api/expenses/form`, `GET /api/expenses?month=JJJJ-MM`, `POST /api/expenses`, `DELETE /api/expenses/{id}`, `GET /api/expenses/report?month=JJJJ-MM` (PDF), `GET /api/expense-lists`, `POST /api/expense-lists/{categories|currencies}`, `PUT /api/expense-lists/{kind}/{id}`.

## PDF

Erzeugt mit dem vorhandenen `SimplePdf` (kein neues Paket): Kopf mit Name, Personalnummer und Erstellzeit, Zusammenfassung (Anzahl und Summe je Währung), dann je Währung ein Abschnitt mit Datum, Beschreibung, Art, Betrag und der Summe. Belege (Bilder) stehen nicht im PDF.

## Daten

Tabellen `expense_options` (Art `Category`/`Currency`, Name, aktiv, Reihenfolge) und `expense_entries` (Person, Datum, Beschreibung, Art, Betrag mit zwei Nachkommastellen, Währung, erfasst am), Migration `Expenses`. Klasse 2 (Beschreibungen können Persönliches enthalten): nie auf dem Bus, nur der Person selbst sichtbar. Bei `EmployeeDataErasureRequested` werden alle Ausgaben der Person gelöscht.

## Offen (`TODO(Entscheidung)`)

- Einsicht für Vorgesetzte, Buchhaltung oder Revision (Freigabe, Sammel-PDF je Monat) und ein Abrechnungsstatus („eingereicht“, „erstattet“).
- Belege (Foto der Quittung) je Ausgabe.
- Aufbewahrungsfrist der Ausgaben (derzeit unbegrenzt; steuerlich relevant, mit Buchhaltung und Datenschutzbeauftragtem klären).
- Kilometergeld und Kilometersatz aus dem Excel (Felder „Kilometer“, „Erstattung Fahrtkosten“, „Kilometersatz“) sowie Kostenstelle und „Autorisiert durch“: bewusst nicht gebaut, weil sie nicht gewünscht waren.
- Umrechnung in eine Währung (Devisen-Wechselkurs im Excel): bewusst nicht gebaut, die Summen stehen je Währung.
- Vergabe der Rechte an Rollen in Access (`docs/rollen.json` fehlt derzeit im Repo: sie wurde im Commit `8d2cf85` gelöscht).

## Statistik für die Finanz- und Lohnbuchhaltung

Statistik > Reiter „Spesen“ (Recht `expense:read-statistics`, nicht scopable; in `docs/rollen.json` bei Finanzbuchhaltung und Personalabteilung).

- `GET /api/expenses/statistics?month=yyyy-MM`: alle Personen mit Ausgaben im Monat (Name, Personalnummer, Anzahl, Summen je Währung) und die Summen aller.
- `GET /api/expenses/statistics/{employeeId}/report?month=`: Monatsabrechnung einer Person als PDF (wie bei der Person selbst).
- `GET /api/expenses/statistics/{employeeId}/export?month=`: dieselbe als Excel-Datei: Kopf (Name, Personalnummer, Zeitraum, Erstellt am), Tabelle mit Datum, Beschreibung, **einer Spalte je verwendeter Art der Ausgabe** (Betrag in der Spalte seiner Art), Währung, Gesamt (Formel je Zeile), darunter je Währung eine Summenzeile mit `SUMIFS`-Formeln (mit zwischengespeichertem Wert, damit auch Vorschauen die Summen zeigen).
- Ohne das Recht `403` (anonym `401`); unbekannte Person ohne Ausgaben `404`; ungültiger oder künftiger Monat `422`.
- Der Excel-Schreiber ist `Portal.Core/Xlsx/SimpleXlsx` (xlsx = Zip aus XML, kein neues Paket).
- Nicht übernommen aus der Vorlage: Abteilung, Autorisiert durch, Kilometer/Kilometersatz, Wechselkurs.

## Kostenstelle

- Je Person, die Spesen erfassen darf (Inhaber von `expense:submit`), pflegt das Head Office eine **Kostenstelle** als Freitext mit höchstens 10 Zeichen: Verwalten > Spesen-Listen > „Kostenstellen“ (`GET /api/expense-cost-centers`, `PUT /api/expense-cost-centers/{employeeId}` mit `{"costCenter":"…"}`, Recht `expense:manage-lists`). Leer entfernt sie. Wer das Recht zum Erfassen nicht hat, hat keine (`404`); zu lang `422`.
- **Nur die Finanzbuchhaltung sieht sie:** Spalte in der Statistik, Zeile „Kostenstelle“ im Kopf des PDF und des Excel einer Person (`…/statistics/{employeeId}/report|export`). Die erfassende Person sieht sie nirgends (Formular, eigene Übersicht und eigenes PDF enthalten sie nicht; ein Test sichert das ab).
- Tabelle `expense_cost_centers` (Migration `ExpenseCostCenters`), bei `EmployeeDataErasureRequested` gelöscht.
