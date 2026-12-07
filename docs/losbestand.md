# Losbestand (tägliche Erfassung der Filialen) – Konzept und Stand

Stand 2026-12-07. Nachbau eines bestehenden Formulars (Lose je Spiel, Terminal-Verkäufe, Kassenbestand Lotto) nach dem Muster der Wechselgeld-Bestandsabfrage (`docs/wechselgeld-bestand.md`). Umsetzung im Portal (`src/Portal`, Schema `portal`, Tabelle `lottery_stocks`, Migration `LotteryStocks`), ohne BC und ohne neue Nachricht (Entscheidung 64 in `CLAUDE.md`).

## Felder (alle Pflicht, 0 ist ein Wert)

- **Anzahl der Lose** je Spiel (ganze Zahl 0 bis 100 000): Bayernlos, EXTRA GEHALT, BayernGLÜCK, RUCK ZUCK, diridari, MAGIC 7, MEGA GEHALT, RUBBEL DIE 100.
- **Losverkauf Terminal in €** je Spiel (Eurobetrag aus dem Terminal, nicht Anzahl der Lose; 0 bis 1 000 000 €, höchstens zwei Nachkommastellen).
- **Kassenbestand Lotto aus Lottokasse** (Betrag aus der Lottokasse) und **Kassenbestand Lotto Z-Bericht** (Betrag aus dem Z-Bericht), gleiche Regeln wie die Beträge.

Die Werte stehen als flache Zuordnung nach Feldschlüssel in der Datenbank (`tickets.<spiel>`, `sales.<spiel>`, `cash.lottery`, `cash.zreport`); ein neues Spiel ist ein Eintrag in `LotteryStockRules.Games` und in `LOTTERY_GAMES` des Frontends.

## Wie beim Wechselgeld

1. **Wer erfasst:** jede Person für ihre **eigene Hauptfiliale** (`lotterystock:submit-own`, Rolle „Public User“); weitere Filialen mit `lotterystock:submit` (je Filiale begrenzbar).
2. **Einmal täglich, Korrektur möglich:** lokaler Tag (Europe/Berlin), nur anfügen; eine zweite Erfassung am selben Tag ist eine Korrektur und ersetzt die erste in der Auswertung (die erste bleibt als „ersetzt durch Korrektur“ sichtbar).
3. **Blind:** Wer erfasst, sieht keine früheren Werte, nur ob heute schon erfasst wurde.
4. **Lesen:** `lotterystock:read` (je Filiale begrenzbar; Rollen Bezirksleitung, Revision, Finanzbuchhaltung in `docs/rollen.json`) und **immer die Bezirksleitung** für ihren Bezirk. Ansicht: Reiter „Losbestand“ in der Statistik (Verlauf, Filter nach Filiale und Zeitraum, „heute noch nicht erfasst“).
5. **Datenschutz:** Klasse 1, Aufbewahrung 365 Tage (Bereinigung beim Anlegen), bei `EmployeeDataErasureRequested` bleibt die Erfassung, die Person wird nicht mehr genannt. Die Erfassungen stehen im Änderungsprotokoll (wie beim Wechselgeld).

## Endpunkte (`/api/lottery-stocks`)

- `GET /form`: die Filialen der Person mit „heute erfasst“, nie Werte.
- `POST`: `{storeId, values: {"tickets.bayernlos": n, ..., "cash.zreport": x}}`, alle Felder Pflicht, Antwort `{id, day, countedAt, correction}`.
- `GET ?storeId=&from=&to=&take=`: Erfassungen mit Werten und „ersetzt“ (nur mit Leserecht oder als Bezirksleitung).

## Ladenschluss-Wizard

Eingebettetes Modul vom Typ `lottery-stock` („Losbestand erfassen“, `ClosingEmbeddedTypes.LotteryStock`): `POST /api/closing/runs/{id}/lottery-stock` nutzt denselben Dienst und dieselben Regeln wie die Seite („erledigt“ = heute für die Filiale erfasst). Das Formular ist dieselbe Komponente (`LotteryStockForm`). Die Verwaltung wählt das Modul unter „Ladenschluss-Module“ aus der Liste der Formulare.

## Oberfläche

Seite **Losbestand erfassen** (Gruppe „Erledigen“, Chip auf der Startseite, für jede Person), Statistik-Reiter **Losbestand** (`lotterystock:read`).

## Offen (`TODO(Entscheidung)`)

- **Keine Abweichungsprüfung und keine Benachrichtigung** (anders als beim Wechselgeld): Der Bestand an Losen ändert sich mit jedem Verkauf, ein Vergleich mit dem Vortag wäre ohne Soll-Regel nur Rauschen. Was eine Abweichung ist (zum Beispiel Lose + Verkäufe gegen Vortag, Terminal gegen Kasse oder Z-Bericht), klärt die Fachseite.
- Anzeige von Summen (Terminal gegen Lottokasse gegen Z-Bericht).
- Erinnerung an Filialen ohne Erfassung, Export.
- Neue Spiele oder abweichende Spiele je Filiale (Spiele sind bisher fest im Code).
