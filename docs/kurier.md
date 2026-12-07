# Kurier (Tages-, Wochen- und Monatsnews) – Konzept und Stand

Stand 2026-12-01. Konzept mit dem Projektverantwortlichen abgestimmt, Umsetzung im Portal (`src/Portal`, Schema `portal`), ohne BC und ohne neue Nachricht.

## Idee

Das Head Office (HR, Revision, Bezirksleitung, Sales …) schreibt **Beiträge** für alle Mitarbeitenden. Jeder Beitrag erscheint in einem von drei **Kurieren**:

| Kurier | Für was | Beispiel |
| --- | --- | --- |
| Tageskurier | Gilt für einen Tag | „Outlook hat technische Störungen“ |
| Wochenkurier | Gilt für eine Kalenderwoche (Mo–So) | „Nächste Woche ist Oktoberfest“ |
| Monatskurier | Gilt für einen Monat | „Ab nächster Woche beginnt die Aktion XYZ“ |

Der Kurier ist **keine eigene Zusammenstellung**, sondern eine Ansicht der freigegebenen Beiträge nach Zeitraum. Es gibt deshalb keinen Hintergrunddienst, der Ausgaben erzeugt, und eine Korrektur gilt sofort überall.

## Entscheidungen

1. **Wer schreibt:** alle mit dem Recht `news:write` (in Access an Rollen des Head Office zu vergeben). Die Person ändert und zieht ihre eigenen Beiträge zurück; `news:manage` darf das bei allen und löscht.
2. **Wer liest:** alle. Das Recht `news:read-own` gehört in die Rolle „Public User“. Zielgruppen nach Rolle oder Filiale gibt es nicht (nicht verlangt, später additiv möglich).
3. **Zeitraum wählt die Autorin oder der Autor:** Tag (Datum), Woche (jede Woche, Montag als Anfang) oder Monat. Ein Beitrag für einen künftigen Zeitraum erscheint erst, wenn dieser beginnt („Ab nächster Woche“), bis dahin sieht ihn nur die Redaktion. Ein Zeitraum, der schon vorbei ist, lässt sich nicht mehr wählen.
4. **Freigabe = Bestätigung, kein zweites Augenpaar:** Ein Beitrag beginnt als **Entwurf**. „An alle freigeben“ fragt einmal nach („Wirklich an alle freigeben?“, Hinweis, ob benachrichtigt wird). Der Dienst verlangt dieselbe Bestätigung (`confirmed: true`), sonst `422`.
5. **Täglich, auch sonntags und an Feiertagen:** Der Tageskurier gilt für jeden Kalendertag, weil Filialen auch sonn- und feiertags öffnen. Es gibt keine Arbeitstage- oder Feiertagslogik.
6. **Wichtig:** Ein Beitrag kann als „wichtig“ markiert werden (steht oben, auffällig). Beim Freigeben lässt sich „Mitarbeitende benachrichtigen“ wählen (Standard: aus, bei „wichtig“ an).
7. **Mitteilungen** nur über das vorhandene `SendNotification` (InApp + generischer Push, **ohne Inhalt**, Link `/news`), an alle, die nicht ausgeschieden sind, in Blöcken zu 1000 (Grenze des Notification-Dienstes). Vorlagen `portal.news-published.employee` (abschaltbar) und `portal.news-important.employee` (Pflicht). Der Beitrag steht erst nach dem Öffnen im Portal.
8. **Gelesen/ungelesen** je Person (`news_reads`), Zahlenmarke an der Navigation und im Hinweis auf der Startseite. Das Anzeigen eines Beitrags markiert ihn als gelesen.
9. **Text** als Rich-Text-Dokument (TipTap/ProseMirror) wie bei der FAQ: gleiche Prüfung und Bereinigung (`FaqContent`), gleiche Anzeige ohne `innerHTML`. Bilder sind nicht vorgesehen (der Bilder-Upload gehört zur FAQ und hängt an deren Rechten).
10. **Datenschutz:** Klasse 1 (Organisationsdaten), keine personenbezogenen Inhalte in Mitteilungen. Beim Löschauftrag (`EmployeeDataErasureRequested`) werden nur die Lesemarken der Person gelöscht, die Beiträge bleiben. Das Änderungsprotokoll (Entscheidung 46) erfasst Beiträge wie die FAQ.

## Datenmodell (Schema `portal`)

- `news_posts`: Id, Titel, `content_json` (jsonb), Zeitraum (`scope` = Day/Week/Month, `period_start` = Tag, Montag oder Monatserster), wichtig, Status (Draft/Published), angelegt von/am, geändert am, freigegeben von/am.
- `news_reads`: (Beitrag, Person, gelesen am).

## Endpunkte (`/api/news`)

| Endpunkt | Recht |
| --- | --- |
| `GET /api/news?scope=&date=` freigegebene Beiträge des Zeitraums, wichtige zuerst | `news:read-own` |
| `GET /api/news/unread` ungelesene Beiträge der laufenden Zeiträume (Tag, Woche, Monat) | `news:read-own` |
| `POST /api/news/read` Beiträge als gelesen markieren | `news:read-own` |
| `GET /api/news/mine` eigene Beiträge (mit Entwürfen), mit `news:manage` alle | `news:write` |
| `POST /api/news`, `PUT /api/news/{id}` Entwurf anlegen/ändern | `news:write` |
| `POST /api/news/{id}/publish` (`confirmed`, `notify`), `…/withdraw` zurück in den Entwurf | `news:write` |
| `DELETE /api/news/{id}` | `news:write` (eigene), `news:manage` (alle) |

Fremde Beiträge ändern oder löschen ohne `news:manage` ergibt `403`, unbekannte `404`.

## Oberfläche

- **Kurier** (Bereich „Finden und Lernen“, Hinweis auf der Startseite): Reiter Tag, Woche, Monat, vor und zurück, „Heute“. Wichtige Beiträge oben. Ungelesene sind markiert.
- **Kurier schreiben** (Bereich „Team und Personal“, nur mit `news:write`): Liste der eigenen Beiträge, Editor, Zeitraum und „wichtig“, „An alle freigeben“ mit Bestätigung.
- **Startseite:** Über den Kacheln („Erledigen“, „Mein Bereich“ …) steht der Block **„Wichtig für dich“**: die wichtigen Beiträge **mit dem ganzen Text** in Signalrot (Kopf „WICHTIG“, Marke „NEU“) und die **Erinnerungen** (zum Beispiel „Für 1 Krankmeldung fehlt die AU“, überfälliges Quiz). Eine ungelesene wichtige Nachricht bleibt, bis die Person „Verstanden“ drückt (dann gelesen, bleibt ohne Signal im Block). **Rechts**, wo früher die Neuigkeiten standen, hat jeder Kurier ein eigenes Segment (Tageskurier, Wochenkurier, Monatskurier; leere entfallen) mit den gewöhnlichen Beiträgen als Karte mit Kurztext (höchstens 180 Zeichen), „Weiterlesen“ und „NEU“ in der Signalfarbe der Anwendung. Die Liste „Meine Aufgaben“ zeigt dann nur noch, was keine Erinnerung ist. **Auf sehr breiten Bildschirmen (ab 1800 px)** steht „Wichtig für dich“ als eigene Spalte links neben den Kacheln (drei Spalten: wichtig, Kacheln, Kuriere); darunter bleibt es über den Kacheln.

## Stand

Gebaut (2026-12-01): Beiträge mit Zeitraum, Freigabe mit Bestätigung, Lesemarken, Mitteilungen in Blöcken, Rechte `news:read-own`/`news:write`/`news:manage`, die Seiten „Kurier“ und „Kurier schreiben“, der Hinweis auf der Startseite und die Zahlenmarke in der Navigation. Entscheidung 55 in `CLAUDE.md`. Rechte in `docs/rollen.json`: „Public User“ liest, Personalabteilung schreibt und verwaltet, Bezirksleitung schreibt; weitere Rollen des Head Office (Revision, Sales …) bekommen `news:write` in Access.

Nicht gebaut / offen (`TODO(Entscheidung)`):

- **Aufbewahrung:** wie lange alte Beiträge bleiben (Vorschlag: 365 Tage, automatisch löschen). Bis dahin bleiben sie.
- Zielgruppen nach Rolle oder Filiale, Bilder und Anhänge in Beiträgen, automatische Beiträge aus anderen Bereichen (neue FAQ, Quizrunde …), Vier-Augen-Freigabe, geplantes Freigeben zu einer Uhrzeit.

## Bestätigung wichtiger Beiträge („Verstanden“) – Nachweis (2026-12-07)

- **Gespeichert wird die Bestätigung getrennt vom Lesen:** `news_reads.acknowledged_at` (Migration `NewsAcknowledgement`). Das bloße Anzeigen im Kurier setzt nur `read_at` (Zahlenmarke) und **nimmt bei einem wichtigen Beitrag das Signal nicht weg**; erst „Verstanden“ (`POST /api/news/{id}/acknowledge`, nur für freigegebene, schon geltende, wichtige Beiträge; sonst `404`/`409`) tut das. Den Knopf gibt es auf der Startseite und im Kurier. Bestehende Lesemarken wichtiger Beiträge gelten bei der Migration als bestätigt (Anzeigen und „Verstanden“ waren vorher nicht zu trennen).
- **Auswertung in der Statistik** (Reiter „Kurier“, eigenes Recht `news:read-statistics`, nicht scopable; in `docs/rollen.json` bei den Rollen mit `news:write`; wer nur schreibt oder liest, sieht sie nicht): `GET /api/news/statistics` listet die freigegebenen wichtigen Beiträge (neueste zuerst, höchstens 100) mit „X von Y haben bestätigt“; **wer dahinter steht, wird erst auf Klick geladen** (`GET /api/news/{id}/acknowledgements`, nur für freigegebene wichtige Beiträge, sonst `409`): Knopf „Wer fehlt noch?“ (die Offenen zuerst) und „Alle anzeigen“, Filter „Noch offen / Bestätigt / Alle". Je Person Name, Personalnummer, Hauptfiliale und Stand („Verstanden am …“, „nur gesehen“, „noch nicht gesehen“). **Erwartet** wird jede Person, die nicht ausgeschieden und schon eingetreten ist, außer der freigebenden Person (wer bestätigt hat und inzwischen ausgeschieden ist, bleibt in der Liste). Die Auswertung stand zuerst bei „Kurier schreiben“ und ist in die Statistik (Entscheidung 59) umgezogen.
- **Datenschutz:** Klasse 1; sichtbar nur mit `news:read-statistics`; nicht im Änderungsprotokoll, bei `EmployeeDataErasureRequested` gelöscht. Dass es einen Nachweis über die Kenntnisnahme einzelner Personen gibt, ist mit dem Datenschutzbeauftragten abzustimmen (`TODO(Entscheidung)`).
- **Offen:** Erinnerung an offene Personen, Auswertung nach Filiale/Bezirk für Leitungen, Export (CSV), Zielgruppe (wer überhaupt bestätigen muss), Hinweis „wer fehlt“ für die Autorin.
