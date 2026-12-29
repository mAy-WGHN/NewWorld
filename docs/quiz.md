# Quiz (Auffrischungsquiz der Fachbereiche) – Konzept

Konzept vom 2026-11-27, aus dem Gespräch mit dem Projektverantwortlichen (Entscheidung 51 in `CLAUDE.md`), **gebaut am 2026-11-27 (Schritte 1 bis 7, Abweichungen am Ende)**. Neues Thema im Portal (`src/Portal`), ohne BC und ohne neue Nachricht. Im Plan steht „Quiz“ bereits als Besitz des Portal API; die Fachfunktion lag bisher außerhalb des beschlossenen Umfangs und ist damit freigegeben.

## Ziel

Jeder besondere Bereich (Regionalleitung, Bezirksleitung, Revision, Sales, Einkauf, HR, Geschäftsführung, Finanzbuchhaltung, IT) pflegt **eigene Fragen** (Einzel- oder Mehrfachauswahl). Aus allen Bereichen entsteht ein großes Quiz, das alle Mitarbeitenden bei Eintritt und danach regelmäßig absolvieren. Damit man nichts auswendig lernt, zieht der Dienst je Bereich zufällig einige Fragen aus der Fragenbank. Jeder Bereich ist für seine Fragen selbst verantwortlich, kein anderer Bereich kann sie ändern.

## Entschieden (2026-11-27)

| Thema | Entscheidung |
| --- | --- |
| Segmente | Ein **Segment** je Bereich, als Daten (nicht im Code). Neue Segmente kommen selten dazu; der Administrator legt sie an, das Portal meldet das Recht des Segments bei Access an. Zum Start die neun oben genannten. |
| Verantwortung | Je Segment ein eigenes Recht `quiz-<segment>:manage`. Kein Bereich kann die Fragen eines anderen ändern. Der Administrator hat alle Segmentrechte über seinen Platzhalter und kann einspringen; die Vorschau zeigt ihm nur die Ansicht der Rolle. |
| Fragen | Einzelauswahl (genau eine richtige Antwort) oder Mehrfachauswahl (mindestens eine). Mindestens zwei Antworten je Frage. Richtig und Antwortreihenfolge pflegt das Team. |
| Einstellungen je Segment | **n** = Fragen je Durchlauf, **k** = so viele müssen richtig sein (k ≤ n). **n darf die Zahl der aktiven Fragen nie überschreiten** (bei 100 Fragen höchstens 100). |
| Auffrischung | Der Administrator stellt ein, in welchem Abstand das Quiz wiederholt wird. |
| Rotation | Zufällige Ziehung mit Bevorzugung selten oder nie gesehener Fragen (Abschnitt „Rotation“). |
| Manuell | Jeder Bereich kann das **ganze Quiz** für einzelne Personen anstoßen (z. B. wenn jemand wiederholt dasselbe falsch macht). |
| Neue Mitarbeitende | Ab dem Eintrittsdatum zugewiesen und benachrichtigt; ist es nach spätestens zwei Wochen nicht abgeschlossen, werden alle besonderen Rollen darauf hingewiesen. |
| Durchfallen | Ein Segment nicht bestanden: nur dieses wiederholen (neue Ziehung). Zwei oder mehr nicht bestanden: das ganze Quiz wiederholen. Frist **14 Tage**. |
| Einspruch | Pro Frage möglich; der Zustand **„zu prüfen“** zählt weder als richtig noch als falsch (Abschnitt „Bestehen und Einspruch“). |
| Sicht | Mitarbeitende sehen nur das eigene Quiz. Die Filialleitung sieht nur, ob jemand das Quiz noch machen muss oder überfällig ist. Die besonderen Rollen sehen die **Punktzahlen** aller Mitarbeitenden in ihrer Reichweite; die Fragenstatistik („welche Frage wird oft falsch beantwortet“) sieht nur das jeweilige Segment. |
| Freigabe an die Filialleitung | Die besonderen Rollen können einer Filialleitung gezielt zeigen, in welchen **Segmenten** eine Person durchgefallen ist (nur die Segmente, keine Details). |
| Mitteilungen | An alle Beteiligten (Abschnitt „Mitteilungen“). Das Segment erfährt, wenn jemand „unterpunktet“ hat. |

## Rechte

Alle Rechte stehen mit Klartext-Beschreibung im Katalog (Entscheidung 27) und werden in `docs/rollen.json` den passenden Rollen zugeordnet.

| Recht | Wer | Bedeutung |
| --- | --- | --- |
| `quiz:take-own` | alle (Rolle „Public User“) | Das eigene Quiz absolvieren, die eigene Auswertung ansehen, Einspruch einlegen. Es gibt nur Zugriff auf eigene Daten. |
| `quiz-<segment>:manage` | je Segment das Team | Fragen und Antworten des Segments pflegen, n und k einstellen, die Fragenstatistik sehen, Einsprüche des Segments entscheiden. Nicht begrenzbar. Wird je Segment vom Portal bei Access angemeldet (Katalog = feste Rechte plus ein Recht je aktivem Segment). |
| `quiz:assign` | besondere Rollen | Das ganze Quiz für Personen in der Reichweite des Rechts anstoßen. Begrenzbar nach Filialen und Personen (z. B. Regionalleitung nur die eigene Region). |
| `quiz:read-scores` | besondere Rollen | Punktzahlen (gesamt und je Segment, ohne Fragen) der Personen in der Reichweite sehen. Begrenzbar. |
| `quiz:read-status` | Vorgesetzte (Filialleitung, Regional- und Bezirksleitung) | Nur den Stand sehen: offen, überfällig, erledigt; keine Punkte. Begrenzbar. |
| `quiz:share-failures` | besondere Rollen | Einer Filialleitung zeigen, in welchen Segmenten eine Person durchgefallen ist. Nur für Segmente, für die die Person auch `quiz-<segment>:manage` hat (Annahme, `TODO(Entscheidung)`). Begrenzbar. |
| `quiz:manage-settings` | Administrator | Segmente anlegen und deaktivieren, Abstand der Auffrischung, Fristen, Erinnerungen, Einspruchsfrist. Nicht begrenzbar. |

Die Bezirksleitung sieht den Stand ihres Bezirks auch ohne das Recht, wie beim Kassenregister (Hierarchie des Berichtsheftes).

## Datenmodell (Schema `portal`)

- `quiz_segments`: Id, Schlüssel (unveränderlich), Name, `questions_per_run` (n), `pass_threshold` (k), aktiv.
- `quiz_questions`: Id, Segment, Text, Art (`Single`, `Multiple`), aktiv, geändert am. **Nur weiches Löschen** (inaktiv), damit alte Ergebnisse nachvollziehbar bleiben.
- `quiz_options`: Id, Frage, Text, richtig, Position.
- `quiz_settings` (eine Zeile): Abstand der Auffrischung (Monate), Frist für neue Mitarbeitende (Tage, Standard 14), Frist zum Wiederholen (Tage, Standard 14), Einspruchsfrist (Tage), Erinnerungen (Zeitpunkte, Höchstzahl), Überfälligkeit für Vorgesetzte (Tage).
- `quiz_assignments`: eine Verpflichtung: Person, Grund (`Initial`, `Refresh`, `Manual`), angestoßen von, fällig am, Umfang (`Full` oder die Segmente, die zu wiederholen sind), Stand (`Open`, `Passed`), erledigt am.
- `quiz_runs`: ein Durchlauf einer Verpflichtung: Start, Abgabe, Ergebnis je Segment.
- `quiz_run_questions`: **Momentaufnahme** der gezogenen Frage (Text, Art, Antworten in der gemischten Reihenfolge mit Kennzeichen richtig), die gewählten Antworten, Bewertung `Correct`, `Wrong` oder `UnderReview`. Spätere Änderungen an der Frage ändern den Durchlauf nicht.
- `quiz_appeals`: Einspruch je Frage eines Durchlaufs (`Open`, `Accepted`, `Rejected`), Begründung der Person, Entscheidung und Begründung des Teams.
- `quiz_failure_shares`: Freigabe „Person X in den Segmenten … durchgefallen“ an eine Filialleitung.
- `quiz_reminders`: gesendete Erinnerungen je Verpflichtung und Zeitpunkt (wie beim Berichtsheft, damit nichts doppelt geht).

## Ablauf

1. **Zuweisung.** Ein täglicher Hintergrunddienst (hinter der Sperre für mehrere Instanzen) legt an: `Initial` ab dem Eintrittsdatum aus der Kopie der Mitarbeitenden (fällig nach der Frist für neue Mitarbeitende), `Refresh` am Tag *Datum des letzten bestandenen Quiz plus Abstand*. Eine manuelle Zuweisung ist immer das ganze Quiz; wer sie besteht, setzt den Abstand der Auffrischung neu.
2. **Start und Ziehen.** Mit dem Start zieht der Dienst je Segment n Fragen (Abschnitt „Rotation“). Die Antworten kommen **ohne** das Kennzeichen „richtig“ zum Frontend.
3. **Antworten.** Die Antworten werden je Frage gespeichert, ein begonnener Durchlauf kann fortgesetzt werden. `TODO(Entscheidung)`: Zeitlimit.
4. **Bewertung** im Dienst. Mehrfachauswahl zählt nur voll richtig (genau die richtigen Antworten gewählt), keine Teilpunkte.
5. **Folgen.** Siehe unten. Nach einer Wiederholung ist die Verpflichtung erledigt, sobald alle Segmente bestanden sind.

### Bestehen und Einspruch („zu prüfen“)

Je Segment mit `c` = richtig, `u` = zu prüfen, `n` = gestellte Fragen, `k` = nötig:

```
c ≥ k            → bestanden (endgültig)
c + u < k        → nicht bestanden (endgültig)
sonst            → offen (hängt an den Einsprüchen)
```

- Mit dem Einspruch wird die Frage auf **„zu prüfen“** gesetzt. Sie zählt weder richtig noch falsch. In der Auswertung steht zum Beispiel „87 richtig, 12 falsch, 1 zu prüfen“.
- Folgen (Wiederholung mit Frist, Mitteilung „unterpunktet“, Pflicht zur ganzen Wiederholung) treten erst ein, wenn das Ergebnis endgültig ist. Ob zwei oder mehr Segmente nicht bestanden sind, steht erst fest, wenn kein offenes Segment das Ergebnis mehr ändern kann.
- Entscheidet das Team **angenommen**, zählt die Frage für diesen Durchlauf als richtig, bei **abgelehnt** als falsch (mit Begründung), die Ergebnisse werden neu gerechnet, die Person wird benachrichtigt. Eine angenommene Frage geht zur Überarbeitung ins Team. `TODO(Entscheidung)`: Frage streichen statt richtig werten.
- Einspruch ist nur innerhalb der Einspruchsfrist möglich und nur mit den eigenen Antworten dieses Durchlaufs.

### Wiederholung

- Genau ein Segment endgültig nicht bestanden: neuer Durchlauf nur für dieses Segment (neue Ziehung). Zwei oder mehr: neuer Durchlauf mit allen Segmenten.
- Frist **14 Tage** ab dem endgültigen Ergebnis. Verpasst, gilt die Person als überfällig (Erinnerungen und Hinweise an Vorgesetzte).
- Keine Höchstzahl an Versuchen. Fällt jemand dreimal im selben Segment durch, bekommt das Segment eine Mitteilung (Annahme, `TODO(Entscheidung)`).

## Rotation (Ziehen der Fragen)

Je Segment und Person aus den N **aktiven** Fragen n ziehen:

1. **Sperre:** Fragen des letzten Durchlaufs der Person sind nicht dran, solange nach der Sperre noch mindestens n Fragen übrig bleiben.
2. **Gewicht** je Frage, `k` = Durchläufe der Person seit dem letzten Ziehen der Frage (nie gesehen zählt wie `k = K`), `K = 5`:

   ```
   w(k) = 1 + 2 · min(k, K) / K        (zwischen 1 und 3)
   ```
3. **Gewichtetes Ziehen ohne Zurücklegen** (Efraimidis/Spirakis): jede Frage bekommt `Schlüssel = u^(1 / w)` mit `u` zufällig in (0, 1), die n höchsten Schlüssel werden gezogen. Zufall aus einem kryptografischen Generator. Die Antwortreihenfolge wird je Durchlauf gemischt.

Beispiel (N = 100, n = 3, vier frühere Durchläufe, 12 Fragen gesehen): 88 unbekannte Fragen mit Gewicht 3 und neun bekannte mit 1,4 / 1,8 / 2,2 ergeben die Summe 280,2. Die Chance, dass ein Zug eine schon gesehene Frage trifft, liegt bei 5,8 % (reiner Zufall: 12 %), alle drei Fragen sind mit etwa 84 % neu. K und die Spanne sind Konstanten im Code. Kein eigener Verlauf nötig, die Momentaufnahmen der Durchläufe genügen.

Prüfungen im Dienst:
- n ≥ 1, k ≤ n, **n ≤ Zahl der aktiven Fragen**, beim Speichern von n und beim Deaktivieren oder Löschen von Fragen (dann ablehnen, nicht still senken).
- Einzelauswahl: genau eine richtige Antwort; Mehrfachauswahl: mindestens eine; jede Frage mindestens zwei Antworten.
- Hinweis an das Team, wenn die Fragenbank kleiner als 3 · n ist (die Rotation schützt dann kaum).
- Ein Segment ohne Fragen wird übersprungen; der Administrator sieht eine Übersicht „Segment ohne Fragen“, damit die Verantwortung beim Team bleibt, aber sichtbar wird.

## Sichtbarkeit

| Wer | Sieht |
| --- | --- |
| Die Person selbst | Das eigene Quiz: Gesamtscore („87/100“), darunter je Segment aufklappbar die beantworteten Fragen mit der eigenen Wahl und der richtigen Antwort; Einspruch pro Frage. |
| Filialleitung und andere Vorgesetzte | Nur den **Stand** (offen, überfällig, erledigt) für Personen in der Reichweite. Gezeigte durchgefallene Segmente nur, wenn ein Bereich sie freigegeben hat. |
| Besondere Rollen (Recht `quiz:read-scores`) | Punktzahlen gesamt und je Segment, ohne Fragen, im Rahmen der Reichweite. |
| Segment-Team | Fragenstatistik des **eigenen** Segments (wie oft falsch, Einsprüche); andere Segmente nicht. |
| Administrator | Alles über seine Rechte; Vorschau zeigt die Ansicht anderer Rollen. |

## Mitteilungen (alle über `SendNotification`)

InApp plus generischer Push, **ohne Fragen und ohne Ergebnis im Push**; InApp darf Klasse 2 tragen (Entscheidung 33). Texte pflegt die Personalabteilung. Fälligkeit und Erinnerungen sind Pflichtvorlagen.

| Anlass | Empfänger | Kanal |
| --- | --- | --- |
| Quiz zugewiesen (Eintritt, Auffrischung, manuell) mit Fälligkeit | die Person | InApp + Push |
| Erinnerung: 7 Tage vor der Fälligkeit, am Tag, danach alle 3 Tage, höchstens 5 | die Person | InApp + Push |
| Neue Person nach 2 Wochen nicht fertig | alle besonderen Rollen (Inhaber der Segmentrechte) | InApp |
| Ergebnis liegt vor (bestanden, nicht bestanden, was zu wiederholen ist) | die Person | InApp |
| Person hat ein Segment nicht bestanden („unterpunktet“) | Team des Segments | InApp (mit Name) |
| Quiz manuell angestoßen: Ergebnis | wer es angestoßen hat | InApp |
| Einspruch eingegangen | Team des Segments | InApp + Push |
| Einspruch entschieden | die Person | InApp |
| Person überfällig (Standard: nach 14 Tagen, einstellbar) | Filialleitung | InApp + Push |
| Person überfällig | Bezirksleitung | InApp, still |
| Durchgefallene Segmente freigegeben | Filialleitung | InApp |
| Fragen fehlen, Bank zu klein, Frage oft falsch (gesammelt) | Team des Segments | InApp |
| Segmente ohne Fragen, viele Überfällige (gesammelt) | Administrator | InApp |

Empfänger der Teams sind alle mit dem Recht des Segments (über die Rechtekopie, wie bei den Filialleitungen im Berichtsheft); Vorgesetzte folgen der Reichweite beziehungsweise der Hierarchie des Berichtsheftes. Keine neue Nachricht, kein neuer Konsument.

## Endpunkte (Entwurf)

- Mitarbeitende: `GET /api/quiz/me` (Verpflichtungen, Stand), `POST /api/quiz/runs` (Durchlauf starten), `GET/PUT /api/quiz/runs/{id}` (Fragen ohne Lösung, Antworten speichern), `POST …/submit`, `GET …/result` (Score, Segmente, Fragen mit Lösung), `POST /api/quiz/runs/{id}/questions/{qid}/appeal`.
- Teams: `GET/POST/PUT/DELETE` unter `/api/quiz/segments/{key}/questions` (weiches Löschen), `PUT /api/quiz/segments/{key}/settings` (n, k), `GET …/statistics`, `GET …/appeals`, `POST …/appeals/{id}/decide`.
- Zuweisung und Sicht: `POST /api/quiz/assignments` (manuell, ganzes Quiz), `GET /api/quiz/people` (Stand und Punktzahlen je Recht und Reichweite), `POST /api/quiz/people/{id}/share-failures` (an die Filialleitung).
- Administrator: `GET/PUT /api/quiz/settings`, `POST/PUT /api/quiz/segments` (Segment anlegen, deaktivieren), Übersicht der Segmente mit Problemen.

## Datenschutz

- Ergebnisse und Antworten sind **Klasse 2**; sie verlassen das Portal nie auf dem Bus. Die Vorgesetzten sehen nur den Stand, nicht die Punkte.
- Die Punktzahlen aller Mitarbeitenden für zehn Rollen sind viel Sichtbarkeit: **mit dem Datenschutzbeauftragten abzustimmen** (`TODO(Entscheidung)`), ebenso die **Aufbewahrungsfrist** der Ergebnisse.
- Änderungen an Fragen, Segmenten und Einstellungen stehen im Änderungsprotokoll. Antworten, Durchläufe und Einsprüche stehen nicht darin (wie die Berichte des Berichtsheftes), damit der Inhalt dort nicht länger lebt.
- Bei `EmployeeDataErasureRequested` werden Verpflichtungen, Durchläufe, Einsprüche und Freigaben der Person gelöscht, dazu ein Integrationstest.

## Oberfläche

- Bereich **„Quiz“** mit Karten je Rolle: *Mein Quiz* (Start, Fortsetzen, Auswertung), *Fragen* (Segment wählen, Fragen anlegen und bearbeiten, Einstellungen n und k, Statistik, Einsprüche), *Teilnehmende* (Stand und Punkte, manuell anstoßen, Freigabe an die Filialleitung), *Einstellungen* (Administrator).
- Auswertung: Gesamtscore groß, darunter je Segment eine **aufklappbare Zeile** mit Segmentscore; aufgeklappt jede Frage mit Wahl und richtiger Antwort und einem Knopf „Einspruch“. Der Zustand „zu prüfen“ ist sichtbar gekennzeichnet.
- Bausteine aus der Bibliothek `shared/wghn` (Tabelle, Meldungen, Bestätigungsfrage, Personensuche). Auf dem Dashboard ein Hinweis, wenn ein Quiz wartet.

## Bauschritte (je Tests zuerst, Stopp-Punkt mit Bericht)

1. **Segmente, Fragen, Rechte:** Tabellen, Katalogregistrierung der Segmentrechte, Fragenverwaltung mit allen Prüfungen (n ≤ aktive Fragen, Antwortregeln, weiches Löschen).
2. **Rotation und Durchlauf:** Ziehen (Gewichte, Sperre, kryptografischer Zufall, Schlüssel), Momentaufnahme, Antworten speichern, Bewertung, Bestehen je Segment einschließlich „zu prüfen“.
3. **Zuweisung:** Eintritt, Auffrischung, manuell; Wiederholung (ein Segment oder alles), Frist, Überfälligkeit.
4. **Einspruch:** einlegen, Prüfliste, entscheiden, neu rechnen, Folgen.
5. **Sichtbarkeit:** Stand für Vorgesetzte, Punktzahlen je Reichweite, Statistik je Segment, Freigabe an die Filialleitung.
6. **Mitteilungen:** Vorlagen, Erinnerungen als Hintergrunddienst, Hinweise an Teams, Vorgesetzte und Administrator.
7. **Frontend** und Dashboard-Hinweis, Rollen in `docs/rollen.json`.

## Offen (`TODO(Entscheidung)`)

- Zeitlimit und Zwischenspeichern beim Quiz.
- Einspruch angenommen: als richtig werten (Annahme) oder Frage streichen.
- Freigabe an die Filialleitung: nur eigene Segmente (Annahme) oder alle; Dauer der Freigabe (Annahme: bis zum nächsten bestandenen Quiz).
- Mitteilung nach dem dritten Durchfallen im selben Segment (Annahme).
- Standardwerte: Abstand der Auffrischung, Einspruchsfrist, Überfälligkeit für Vorgesetzte (Annahme: 14 Tage).
- Datenschutzbeauftragter: Sichtbarkeit der Punktzahlen, Aufbewahrung der Ergebnisse.

## Umsetzungsstand (2026-11-27)

Alle sieben Bauschritte sind gebaut, jeder mit Tests (Core, API, Frontend) und eigenem Commit. Abweichungen und Ergänzungen gegenüber dem Konzept:

- Das Recht der Mitarbeitenden heißt `quiz:take-own` (die Rolle „Public User“ hält nur Rechte mit `-own`, Architekturtest).
- **Ab Werk ist alles Automatische aus:** ohne `assignFrom` (Startdatum für neue Mitarbeitende) und ohne `refreshMonths` (Abstand der Auffrischung) weist der Hintergrunddienst niemanden zu; bestehende Personen stößt die Personalabteilung manuell an (`POST /api/quiz/assignments`, Recht `quiz:assign`, nur das ganze Quiz, wer schon ein offenes hat, wird übersprungen).
- Fristen (`/api/quiz/settings`): neue Mitarbeitende, Wiederholung, Einspruch, „überfällig für Vorgesetzte“, je 14 Tage. Die Fälligkeit einer manuellen Zuweisung und einer Auffrischung ist die Wiederholungsfrist.
- Eine Verpflichtung (`quiz_assignments`) bleibt dieselbe über alle Wiederholungen: nach einem Durchlauf setzt der Dienst Umfang (`ScopeSegmentIds`, leer = alles) und Frist neu oder schließt sie ab. Nach einer Einspruchsentscheidung wird neu gerechnet, die Frist bleibt, wenn sich der Umfang nicht ändert.
- Ziehen: Die Ausschlussliste des letzten Durchlaufs wirkt nur, solange nach dem Ausschluss mindestens n Fragen übrig bleiben; Gewicht = 1 + 2·min(k, 5)/5, k = Durchläufe seit dem letzten Ziehen (nie gesehen: 5). Die Reihenfolge der Antworten wird je Durchlauf gemischt.
- Sicht: `GET /api/quiz/people` (Stand für `quiz:read-status`, Punkte nur für `quiz:read-scores`, Bezirksleitungen immer den Stand ihres Bezirks); Freigabe `POST /api/quiz/people/{id}/share-failures` (nur Segmente, für die die handelnde Person das Segmentrecht hat, gilt bis zum nächsten bestandenen Quiz); Fragenstatistik `GET /api/quiz/segments/{key}/statistics`.
- Mitteilungen: elf Vorlagen `portal.quiz-*` (alle Pflicht, Push generisch, nur InApp trägt Name und Segment). Erinnerungen: 7 Tage vor Fälligkeit, am Tag, +3, +6, +9 (fünf höchstens), nie vor 08:00 Ortszeit; eine verpasste wird nicht nachgeholt, nur die jüngste geht raus. „Überfällig“ geht an die Filialleitung (mit Push) und still an die Bezirksleitung, „neue Person nicht fertig“ einmal an alle Teams.
- Nicht gebaut: die gesammelten Hinweise an Teams und Administrator („Frage fehlt“, „Bank zu klein“, „viele Überfällige“), Zeitlimit, Mitteilung nach dem dritten Durchfallen, Frage streichen statt als richtig werten.

**Ganze Filiale zuweisen (2026-12-29):** Neben einzelnen Personen lässt sich eine ganze Filiale anstoßen (`POST /api/quiz/assignments` mit `storeIds`, Auswahlliste `GET /api/quiz/stores`, Recht `quiz:assign`, nur Filialen in der Reichweite, sonst `403`). Zugewiesen werden alle, deren Hauptfiliale (Access, sonst BC) die Filiale ist, ohne Ausgeschiedene; wer ein offenes Quiz hat, wird übersprungen. Unbekannte, geschlossene oder leere Filiale: `422`. Es ist eine einmalige Zuweisung: wer später in die Filiale wechselt, bekommt das Quiz nicht automatisch.
