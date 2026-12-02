# Meine Termine und Fristen

Stand 2026-12-02. Entscheidung 61 in `CLAUDE.md`.

## Idee

Alles mit einem Datum in der Zukunft, das mich betrifft, an einem Ort: als Karte auf der Startseite (die nächsten sechs) und als Seite **Meine Termine** (alles, als Liste und im Monat, mit Kalenderdatei). Jeder Bereich liefert seine Einträge selbst; das Frontend sammelt sie. Es gibt keinen neuen Dienst, keine neue Nachricht und keine neuen Rechte.

## Wer gehört wohin

| Karte | Inhalt |
| --- | --- |
| **Wichtig für dich** | Überfälliges und Fehlendes (zum Beispiel fehlende AU, überfälliger Sicherheitscheck). |
| **Meine Aufgaben** | Was jetzt zu tun ist, ohne festes Datum (offene Genehmigungen, ungelesene Mitteilungen, Zahl offener Aufgaben). |
| **Meine Termine und Fristen** | Alles mit einem Datum in der Zukunft. Eine Frist steht nur hier, bis sie fällig ist; danach geht sie als Erinnerung zu „Wichtig für dich“. |

## Arten

| Art | Quelle | Sichtbar mit | Frist |
| --- | --- | --- | --- |
| Urlaub | eigene Abwesenheiten (beantragt, genehmigt, laufend) | `absence:read-own` | nein |
| Sprechstunde | bestätigte Termine | jede Person | nein |
| Quiz | offene Zuweisung, nicht überfällig | `quiz:take-own` | ja |
| Schulung | offene Zuweisung, nicht überfällig | `training:take-own` | ja |
| Sicherheitscheck | offener Monat, vor dem Fälligkeitstag | `itcheck:submit` | ja |
| Aufgabe | Aufgaben zu Eintritt und Austritt, nicht überfällig | jede Person | ja |
| Abwesenheiten im Team | Wer in den Filialen der Reichweite abwesend ist, nächste 14 Tage, nur „Name: abwesend“ (kein Grund) | `absence:read-availability` oder `absence:read-reason` (Leitungen) | nein |

**Team:** Bei begrenzter Reichweite werden die Filialen der Reichweite gefragt (höchstens drei), bei weiter Reichweite die Hauptfiliale. Die eigenen Abwesenheiten stehen dort nicht doppelt. Es steht nur „abwesend“, nie ein Grund (Entscheidung 62).

## Anzeige

- Gruppen: **Heute** (mit dem, was gerade läuft, zum Beispiel ein Urlaub), **Diese Woche** (bis Sonntag), **Später**.
- Jeder Eintrag führt in seinen Bereich und hat das Symbol und die Farbe seiner Art.
- Die Übersicht hat die Monatsansicht (Fristen rot, Termine und Urlaub grau), das Anklicken eines Tages zeigt, was darauf liegt, und „Als Kalenderdatei (.ics)“ nimmt alles Gezeigte mit (Termine mit Uhrzeit, alles andere als ganze Tage).

## Ein- und ausblenden

Einstellungen, Reiter **Meine Termine**: Jede Art lässt sich ausblenden; Leitungen sehen zusätzlich den Block „Für mein Team“. Die Wahl gilt für Karte und Übersicht und wird **nur in diesem Browser** gespeichert. Sie blendet aus, mehr nicht; ob jemand etwas sehen darf, entscheiden weiter die Dienste.

## Neue Quelle

Eine neue Art kommt in `KIND_META` und mit einer kleinen Funktion, die aus den Daten des Bereichs Einträge baut (`agenda-models.ts`), und als Aufruf in `AgendaService.load`. Pflicht: das Recht der Art, die Frist-Kennzeichnung und ein Test.

## Offen

Abgabe des Wochenberichts (Filialleitungen), Dienstplan, Termine des Teams über Urlaub hinaus, die Wahl am Konto statt im Browser speichern.
