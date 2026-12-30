# Ladenschluss-Wizard (Checkliste in Modulen) – Konzept und Stand

Stand 2026-12-04. **Erste Version in Umsetzung** (Antworten des Projektverantwortlichen vom 2026-12-04 sind eingearbeitet). Umsetzung im Portal (`src/Portal`, Schema `portal`), ohne BC und ohne neue Nachricht. Nach Freigabe als Entscheidung 63 in `CLAUDE.md` übernehmen.

## Idee

Beim Ladenschluss führt ein Wizard die Person Schritt für Schritt durch die Aufgaben ihrer Filiale. Nicht jede Filiale hat dieselbe Liste: Die Inhalte stehen in **Modulen**, die je Filiale ein- oder ausgeblendet werden. Manche Module sind einfache Checklisten (Kaffeemaschine: reinigen, Bohnen auffüllen), andere **betten ein Fachformular ein** (Wechselgeld zählen), das direkt im Wizard ausgefüllt wird.

## Entschieden (2026-12-04)

1. **Wer pflegt:** die Rollen des Head Office. Ein Recht `closing:manage-modules` (Module, Punkte **und** Zuordnung je Filiale; ein getrenntes Zuordnungsrecht gibt es vorerst nicht). In `docs/rollen.json` bei Personalabteilung, IT, Revision und Finanzbuchhaltung.
2. **Wer durchführt:** jede Person, die in der Filiale anwesend ist. Die genaue Regel kommt später; **vorerst darf jede angemeldete Person den Ladenschluss jeder aktiven Filiale durchführen** (Recht `closing:run-own`, Rolle „Public User“; die Hauptfiliale ist voreingestellt). Mehrere Personen dürfen am selben Lauf arbeiten.
3. **Alle eingeblendeten Module sind Pflicht.** Es gibt kein „freiwillig“ je Modul oder Punkt. Wer ein Modul nicht braucht, blendet es für die Filiale aus. Abschließen geht erst, wenn alles erledigt ist.
4. **Benachrichtigungen:** aufgeschoben (keine Erinnerung, keine Mitteilung).
5. **Siegel (Kassenregister) ist nicht Teil des Wizards.**
6. **Keine Fotos.** Damit entfällt die Frage nach Aufbewahrung und Datenschutz der Fotos; ein Punkt hat Titel und freiwilligen Hinweis, keine Notiz und kein Bild.
7. **Kassenbestand** kommt gesondert und später (als eigenes Thema, dann als weiterer Modultyp). Ebenso aufgeschoben: Statistik, Erinnerung, Profile für Filialtypen, Öffnungszeiten. Das Modulregister macht das Nachziehen möglich, ohne den Wizard umzubauen.

## Bausteine

| Baustein | Beschreibung |
| --- | --- |
| Modultyp | Im Code festgelegt: `Checklist` (Punkte mit Häkchen) oder `Embedded` (Fachformular, Schlüssel). Eingebettete Typen: `change-count` („Wechselgeld zählen“), `lottery-stock` („Losbestand erfassen“). |
| Modul | Daten: Name, Typ, Reihenfolge. Bei `Checklist` mit Punkten (Titel, freiwilliger Hinweis). Pflege ohne Entwicklung. |
| Zuordnung | Tabelle Filiale ↔ Modul: eine Zeile heißt „für diese Filiale eingeblendet“. |
| Lauf | Ein Lauf je Filiale und lokalem Tag (`closing_runs`) mit **Momentaufnahme** der Module und Punkte beim Start (wie beim Quiz): spätere Änderungen verändern einen laufenden Lauf nicht. |
| Häkchen | `closing_run_checks`: je Punkt Zeit und Person. |

## Ablauf

1. Person öffnet „Ladenschluss“, wählt die Filiale (Hauptfiliale voreingestellt) und startet oder setzt den heutigen Lauf fort. Hat die Filiale keine Module, geht es nicht (Hinweis).
2. Der Wizard zeigt die Module in Reihenfolge mit Fortschritt. Häkchen werden sofort gespeichert; Abbrechen und Fortsetzen (auch durch eine andere Person) ist möglich.
3. „Abschließen“ prüft im Dienst: alle Punkte gehakt, alle eingebetteten Module erledigt. Danach ist der Lauf schreibgeschützt; ein zweiter Lauf am selben Tag entsteht nicht. Die eingebetteten Zählungen (Wechselgeld, Losbestand, Geldzählung) nimmt nur der **heutige** Lauf an (`409`), weil sie auf den heutigen Tag gebucht werden; Häkchen, Unterschrift und Abschluss bleiben bei einem älteren Lauf möglich, damit ein Ladenschluss nach Mitternacht fertig werden kann.

## Eingebettete Module

- **Wechselgeld:** Das Formular (Münzrollen, sonstiges Bargeld) läuft im Wizard über `POST /api/closing/runs/{id}/change-count` und damit über **denselben Dienst** (`ChangeCountService`) wie die eigene Seite. Alle Regeln des Fachthemas bleiben: einmal täglich, zweite Zählung am Tag ist eine Korrektur, blind zählen, Abweichungen an Bezirksleitung und Revision. Der Weg über den Lauf ist nötig, weil das Recht `changecount:submit-own` nur die Hauptfiliale erlaubt, der Wizard aber vorerst jede Filiale (Entscheidung 2).
- **Losbestand:** ebenfalls eingebettet (Typ `lottery-stock`, `POST /api/closing/runs/{id}/lottery-stock`, Entscheidung 64); dieselbe Komponente wie die eigene Seite, erledigt = heute für die Filiale erfasst.
- **Unterschrift (2026-12-07):** Eingebetteter Typ `signature` („Unterschrift“). Das Head Office schaltet ihn wie jedes Modul je Filiale oder für alle ein (Zuordnung); wo er nicht zugeordnet ist, gibt es keine Unterschrift. **Er kommt immer als letzter Schritt**, egal an welcher Position er in der Liste steht (der Dienst sortiert ihn beim Start des Laufs und in der Verwaltung ans Ende), und lässt sich **erst geben, wenn alle anderen Schritte erledigt sind** (`POST /api/closing/runs/{id}/signature` mit PNG in base64, sonst `409`, ungültiges Bild `422`). Wird danach ein Punkt wieder geöffnet, entfällt die Unterschrift. Je Lauf eine Unterschrift (`closing_run_signatures`, erneutes Unterschreiben ersetzt sie bis zum Abschluss); erledigt = Unterschrift vorhanden, damit lässt sich der Lauf ohne sie nicht abschließen. **Klasse 2:** nie auf dem Bus, nicht im Änderungsprotokoll, mit dem Lauf nach 365 Tagen gelöscht, bei `EmployeeDataErasureRequested` entfernt; das Bild öffnet nur das Head Office mit `closing:manage-modules` (`GET /runs/{id}/signature`). Dieselbe Zeichenfläche (`wghn-signature-pad`) wie bei den Schulungen.
- **Statistik und Unterschriften ansehen (2026-12-07):** Reiter „Ladenschluss“ in der Statistik (`/statistics`, Entscheidung 59), Recht `closing:read-statistics` (je Filiale begrenzbar, Bezirksleitungen sehen immer ihren Bezirk; in `docs/rollen.json` bei Bezirksleitung, Revision und Finanzbuchhaltung). `GET /api/closing/statistics?from=&to=&storeId=` (Standard: die letzten 30 Tage, höchstens 92, nie nach heute): **heute** wie viele Filialen den Ladenschluss machen müssen (Filialen, die jetzt mindestens ein Modul zeigen; für früher gibt es keinen Verlauf der Zuordnung), wie viele abgeschlossen, begonnen und noch nicht gemacht haben; **im Zeitraum** der Anteil „richtig gemacht“ (abgeschlossen = alle Punkte, alle Formulare und, wo es die Unterschrift gibt, die Unterschrift; der Dienst schließt einen Lauf nur dann ab), je Filiale (schwächste zuerst) und je Tag (abgeschlossen, begonnen, ausgelassen; heute zählt eine Filiale, die noch nicht angefangen hat, nicht als ausgelassen) und die **Läufe** mit „unterschrieben von … / nicht unterschrieben“ und dem Knopf „Unterschrift ansehen“ (`GET /api/closing/runs/{id}/signature`: Reichweite des Rechts für die Filiale des Laufs, außerdem wer die Module pflegt; sonst `403`, andere Filiale `404`). Rechnung in `ClosingStatistics` (Core). Nicht gebaut: Export, Auswertung nach Modul oder Uhrzeit, Verlauf der Zuordnung.
- **Erledigt = aus den Daten abgeleitet** („heute gezählt“), kein doppelter Zustand, keine Verknüpfung an der Zählung.
- Ein neuer Modultyp ist ein Eintrag in `ClosingEmbeddedTypes` (Dienst) und im Register der Komponenten (Frontend).

## Rechte

| Recht | Zweck | Reichweite |
| --- | --- | --- |
| `closing:run-own` | Ladenschluss durchführen | nicht scopable, Rolle „Public User“ |
| `closing:manage-modules` | Module pflegen, je Filiale ein-/ausblenden | nicht scopable, Head Office |

Beide mit Beschreibung im Katalog (Entscheidung 27). Später: Einschränkung auf anwesende Personen, Leserecht und Auswertung für Leitungen.

## Endpunkte (`/api/closing`)

- Durchführen (`closing:run-own`): `GET /stores`, `POST /stores/{storeId}/run`, `GET /runs/{id}`, `PUT /runs/{id}/items/{itemId}`, `POST /runs/{id}/change-count`, `POST /runs/{id}/complete`.
- Pflegen (`closing:manage-modules`): `GET/POST /modules`, `PUT/DELETE /modules/{id}`, `PUT /modules/order`, `PUT /modules/{id}/stores`, `GET /embedded-types`, `GET /manage/stores`.

## Datenschutz und Aufbewahrung

Klasse 1 (Häkchen, Zeit, Person; keine Notizen, keine Bilder). Nie auf dem Bus, keine neue Nachricht. Läufe werden 365 Tage aufbewahrt (Bereinigung beim Start eines Laufs). Bei `EmployeeDataErasureRequested` wird die Person in Läufen und Häkchen nicht mehr genannt.

## Oberfläche

- **Ladenschluss** (Gruppe „Erledigen“): der Wizard.
- **Verwalten → Ladenschluss-Module:** Module, Punkte, Reihenfolge, Zuordnung je Filiale.

## Bauschritte

1. Kern: Regeln, Datenmodell, Migration `Closing`, Dienst, Endpunkte, Rechte, Tests. **Gebaut in dieser Version.**
2. Frontend: Wizard und Pflege. **Gebaut in dieser Version.**
3. Später: Kassenbestand als eigenes Thema und Modultyp, Einschränkung auf Anwesende, Statistik, Erinnerung/Mitteilungen, Profile für Filialtypen.

## Offen (`TODO(Entscheidung)`)

- Wie wird „anwesend in der Filiale“ festgestellt?
- Soll die Reihenfolge je Filiale änderbar sein (derzeit eine Reihenfolge für alle)?
- Kassenbestand: was genau wird erfasst, Soll-Wert mit Abweichungsmeldung?
- Wer sieht, ob und von wem ein Ladenschluss gemacht wurde (Leserecht für Leitungen)?

## Kassen je Filiale (Entscheidung 66)

Die Geldzählung läuft seit 2026-12-07 **je Kasse** der Filiale, das Wechselgeld seit 2026-12-28 wieder als eine Zählung je Filiale (Entscheidung 69); Kassen und Schlüsselbehälter pflegt das Head Office unter Verwalten > Filialen. Einzelheiten: `docs/filialen-kassen.md`.
