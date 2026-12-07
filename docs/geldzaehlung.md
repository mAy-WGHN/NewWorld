# Geldzählung (Scheine)

Entscheidung 65 in `CLAUDE.md`. Einmal täglich zählt eine Person der Filiale, **wie viele Scheine je Nennwert** vorhanden sind (5, 10, 20, 50, 100, 200 und 500 €). Eingetragen wird nur die **Anzahl**, nie ein Betrag: 15 Scheine zu 5 € und 20 Scheine zu 10 € werden als `15` und `20` erfasst. **Münzgeld wird nicht erfasst** (das ist das Wechselgeld, Entscheidung 58). Alle sieben Felder sind Pflicht, 0 ist ein Wert. Die Summe in € rechnet der Dienst aus (Anzahl × Nennwert).

## Wie beim Wechselgeld und beim Losbestand

1. **Wer erfasst:** jede Person für ihre **eigene Hauptfiliale** (`moneycount:submit-own`, Rolle „Public User“); weitere Filialen mit `moneycount:submit` (je Filiale begrenzbar).
2. **Einmal täglich, Korrektur möglich:** lokaler Tag (Europe/Berlin), nur anfügen; eine zweite Erfassung am selben Tag ist eine Korrektur und ersetzt die erste in der Auswertung (die erste bleibt als „ersetzt durch Korrektur“ sichtbar).
3. **Blind:** Wer erfasst, sieht keine früheren Werte, nur ob heute schon gezählt wurde.
4. **Lesen:** `moneycount:read` (je Filiale begrenzbar; Rollen Bezirksleitung, Revision, Finanzbuchhaltung in `docs/rollen.json`) und **immer die Bezirksleitung** für ihren Bezirk. Ansicht: Reiter „Geldzählung“ in der Statistik (Verlauf mit Anzahl je Schein und Summe, Filter nach Filiale und Zeitraum, „heute noch nicht gezählt“).
5. **Datenschutz:** Klasse 1, Aufbewahrung 365 Tage (Bereinigung beim Anlegen), bei `EmployeeDataErasureRequested` bleibt die Zählung, die Person wird nicht mehr genannt. Die Zählungen stehen im Änderungsprotokoll (wie beim Wechselgeld).
6. **Keine neue Nachricht, kein neuer Konsument.**

## Endpunkte (`/api/money-counts`)

- `GET /form`: die Filialen der Person mit „heute gezählt“, nie Werte.
- `POST`: `{storeId, values: {"notes.5": n, "notes.10": n, ..., "notes.500": n}}`, alle Felder Pflicht (ganze Zahl 0 bis 100 000), Antwort `{id, day, countedAt, correction}`.
- `GET ?storeId=&from=&to=&take=`: Zählungen mit Werten, `total` (€) und „ersetzt“ (nur mit Leserecht oder als Bezirksleitung).

Tabelle `portal.money_counts` (Migration `MoneyCounts`), Werte als JSON nach Feldschlüssel `notes.{nennwert}`.

## Ladenschluss-Wizard

Eingebettetes Modul vom Typ `money-count` („Geldzählung (Scheine)“, `ClosingEmbeddedTypes.MoneyCount`): `POST /api/closing/runs/{id}/money-count` nutzt denselben Dienst und dieselben Regeln wie die Seite („erledigt“ = heute für die Filiale gezählt). Das Formular ist dieselbe Komponente (`MoneyCountForm`). Die Verwaltung wählt das Modul unter „Ladenschluss-Module“ aus der Liste der Formulare (es ist **nicht automatisch** in einer Filiale eingeblendet).

## Oberfläche

Seite „Geldzählung“ (Erledigen, `/money-counts`, Startseite), Reiter „Geldzählung“ in der Statistik.

## Offen (`TODO(Entscheidung)`)

- Keine Abweichungsprüfung und keine Benachrichtigung (wie beim Losbestand): ob es einen Soll-Bestand oder eine Toleranz je Schein gibt, klärt die Fachseite.
- 200- und 500-€-Scheine sind enthalten (gesetzliches Zahlungsmittel); die Fachseite kann sie entfernen, falls sie in den Filialen nie vorkommen.
- Rechte `moneycount:*` in Access den Rollen zuweisen (Referenz: `docs/rollen.json`).

## Kassen je Filiale (Entscheidung 66)

Die Erfassung läuft seit 2026-12-07 **je Kasse** der Filiale, nicht mehr je Filiale; Kassen und Schlüsselbehälter pflegt das Head Office unter Verwalten > Filialen. Einzelheiten: `docs/filialen-kassen.md`.
