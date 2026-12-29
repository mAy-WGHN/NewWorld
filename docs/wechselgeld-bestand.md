# Wechselgeld-Bestandsabfrage (tägliche Zählung der Filialen) – Konzept und Stand

Stand 2026-12-01. Nachbau eines bestehenden Formulars („tägliche Bestandsabfrage Bargeld“). Umsetzung im Portal (`src/Portal`, Schema `portal`), ohne BC und ohne neue Nachricht (Entscheidung 58 in `CLAUDE.md`).

## Idee

Jede Person einer Filiale zählt **einmal täglich** das Wechselgeld: die **Anzahl der Rollen je Münzwert** (2 €, 1 €, 0,50 €, 0,20 €, 0,10 €, 0,05 €, 0,02 €, 0,01 €) und das **sonstige Bargeld** (Wechselgeldbehälter) in Euro. Das Portal speichert jede Zählung und vergleicht sie mit der **letzten Zählung eines früheren Tages**. Weicht ein Wert ab (zum Beispiel hat sich jemand verzählt), werden die **Bezirksleitung, die Revision und die Finanzbuchhaltung** benachrichtigt.

## Entscheidungen

1. **Wer zählt:** **jede Person** zählt für ihre **eigene Hauptfiliale**: Das Recht `changecount:submit-own` (Rolle „Public User“, ohne Reichweite; die Filiale kommt aus der Hauptfiliale der Person, Access vor BC) genügt. Wer zusätzlich für andere Filialen zählen soll, bekommt `changecount:submit` (je Filiale begrenzbar); beides zusammen ergibt die Filialen zur Auswahl. Ohne Hauptfiliale (z. B. Head Office) gibt das Eigen-Recht keine Filiale.
2. **Einmal täglich, Korrektur möglich:** Der Tag ist der **lokale Tag** (Europe/Berlin). Zählungen werden nur angefügt, nie geändert. Eine zweite Zählung am selben Tag gilt als **Korrektur**: Sie ersetzt die erste in der Auswertung, die erste bleibt als „ersetzt durch Korrektur“ sichtbar. Verglichen wird immer mit der letzten Zählung eines **früheren** Tages.
3. **Alle Werte sind Pflicht,** 0 ist ein Wert. Rollen sind ganze Zahlen von 0 bis 10 000, das sonstige Bargeld 0 bis 1 000 000 € mit höchstens zwei Nachkommastellen.
4. **Blind zählen:** Wer zählt, sieht **keine früheren Werte** (sonst würde der Vortag abgeschrieben) und erfährt auch nicht, ob die Zählung abweicht. Er sieht nur, ob heute schon gezählt wurde.
5. **Abweichung = jeder Wert unterscheidet sich vom Vortag** (Annahme `TODO(Entscheidung)`: keine Toleranz; ob und wann Wechselgeld legitim verbraucht wird, klärt die Fachseite). Eine Abweichung steht in der Verlaufsansicht rot mit „vorher/jetzt“. Die erste Zählung einer Filiale hat keinen Vergleich und löst nichts aus.
6. **Wer benachrichtigt wird** (`SendNotification`, InApp + generischer Push, in derselben Transaktion wie die Zählung; der Text nennt nur die Filiale, nie die Werte; Vorlagen `portal.change-count-difference.district` und `.audit`, Pflicht): **immer die Bezirksleitung** der Filiale (Hierarchie des Berichtsheftes, unabhängig von Rechten) und die Inhaber von `changecount:receive-alerts` (Rollen „Revision“ und „Finanzbuchhaltung“). Wer in beiden Gruppen steht, bekommt eine Nachricht; wer selbst zählt, wird nicht benachrichtigt. Eine Filiale ohne Bezirk benachrichtigt nur Revision und Finanzbuchhaltung.
7. **Wer liest:** Inhaber von `changecount:read` (je Filiale begrenzbar) und **immer die Bezirksleitung** für die Filialen ihres Bezirks. Die Auswertung der ersten Version ist die Ansicht im Portal (Verlauf mit Filter nach Filiale und Zeitraum, Standard die letzten 30 Tage; „heute noch nicht gezählt“; Zahl der Abweichungen). Kein Export.
8. **Datenschutz und Aufbewahrung:** Klasse 1 (Organisationsdaten). Zählungen werden **365 Tage** aufbewahrt und beim Anlegen einer neuen Zählung bereinigt. Bei `EmployeeDataErasureRequested` bleibt die Zählung (sie gehört zur Filiale), die zählende Person wird nicht mehr genannt.
9. **Rollen** (`docs/rollen.json`): „Public User“ zählt (`changecount:submit-own`), „Bezirksleitung“, „Revision“ und „Finanzbuchhaltung“ lesen (`changecount:read`), „Revision“ und „Finanzbuchhaltung“ werden benachrichtigt (`changecount:receive-alerts`). Die Personen für Revision und Finanzbuchhaltung werden in Access zugewiesen.

## Endpunkte (`/api/change-counts`)

- `GET /form` (`changecount:submit-own` oder `changecount:submit`): die Filialen der Person mit „heute gezählt“, nie Werte.
- `POST` (gleiche Rechte, die Filiale muss zu den Filialen der Person gehören, sonst `403`): `{storeId, rolls: {"200":n, "100":n, "50":n, "20":n, "10":n, "5":n, "2":n, "1":n}, otherAmount}`; Antwort `{id, day, countedAt, correction}`, ohne Hinweis auf Abweichungen.
- `GET ?storeId=&from=&to=&take=` (`changecount:read` oder Bezirksleitung): Zählungen mit Werten, Abweichungen und „ersetzt“; dazu die Filialen mit „heute gezählt“.

## Oberfläche

Zwei getrennte Seiten: **Wechselgeld zählen** (Gruppe „Erledigen“, auch als Chip auf der Startseite, für jede Person) mit dem Formular (Filiale, ein Feld je Münzwert, sonstiges Bargeld, „Absenden“), und **Wechselgeld-Verlauf** (Gruppe „Filialbetrieb“, Recht `changecount:read`) mit Kennzahlen, Filtern und der Tabelle. Abweichende Werte sind rot und fett, ein Hinweis zeigt „vorher/jetzt“.

## Nicht gebaut / offen (`TODO(Entscheidung)`)

- Gesamtbetrag in Euro: die Zahl der Münzen je Rolle ist nicht festgelegt.
- Toleranz oder Schwelle für Abweichungen; Soll-Bestand je Münzwert mit Warnung bei zu wenig Wechselgeld.
- Erinnerung an Filialen, die heute noch nicht gezählt haben (bisher nur die Anzeige „heute noch nicht gezählt“).
- Export (CSV/PDF) und Auswertungen über den Verlauf hinaus.
- Die Zählungen stehen im Änderungsprotokoll (Klasse 1); ob das gewünscht ist, ist offen.

## Eine Zählung je Filiale (Entscheidung 69, 2026-12-28)

Von 2026-12-07 bis 2026-12-28 wurde das Wechselgeld je Kasse erfasst (Entscheidung 66). Seitdem gilt wieder **eine Zählung je Filiale**, auch wenn die Filiale mehrere oder keine Kassen gepflegt hat. Die Zählungen aus der Zwischenzeit bleiben im Verlauf lesbar (mit dem Kassennamen), werden aber weder zum Vergleich noch für Korrekturen herangezogen; die erste Zählung je Filiale nach der Umstellung wird mit der letzten Filialzählung von früher verglichen, gibt es keine, löst sie nichts aus.
