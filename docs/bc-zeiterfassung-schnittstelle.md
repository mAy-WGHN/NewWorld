# BC-Schnittstelle „Zeiterfassung“

Ursprünglich 2026-10-26, gekürzt 2026-11-10. Nichts davon ist seither entschieden oder gebaut (außer der PIN-Prüfung, Entscheidung 19).

**Verlässlichkeit:** Alles ist aus dem **Aufruferverhalten** des HR-Tools (`wghn-hr-tool`, `src/services/*.ts`, `api/soap-proxy`) und des Archivs (`Archiv/BC-Anbindung`) abgeleitet. Die AL-Seite von BC wurde nicht gesehen, es lief nichts gegen BC. Parameter und Antwortfelder sind belastbar (so ruft das produktive HR-Tool auf), Regeln in BC, Fehlerfälle und Berechtigungsprüfung sind **offen**.

## Aufrufkonvention

- SOAP 1.1 an `…/WS/{Firma}/Codeunit/Zeiterfassung`, `SOAPAction` `urn:microsoft-dynamics-schemas/codeunit/Zeiterfassung:<Funktion>`. Antwort: `<return_value>` mit **JSON als Text**; ein SOAP-Fault ist ein Fehler.
- Daten als `YYYY-MM-DD`, ein leeres Datum ist `0001-01-01`, Wahrheitswerte teils als Text. Personen über die **Personalnummer** (`employeeNo`, `supervisorNo`, `approverNo`), nicht über eine GUID.
- Das HR-Tool hängt an **jeden** Aufruf die PIN der angemeldeten Person (`password`) an. Ob BC sie bei jeder Funktion prüft oder nur bei `GetStatus`, ist unbekannt (F1).

## Funktionen

| Funktion | Zweck | Unser Gegenstück |
| --- | --- | --- |
| `GetStatus` (`employeeNo`, `queryDate`, `password`) | Anmeldung/PIN-Prüfung, Tagesstatus | **umgesetzt** (PIN-Login) |
| `GetVacationBalance` | Urlaubskonto: Anspruch, Übertrag, genommen, beantragt, Rest | Konto in Workforce (heute von HR gepflegt) |
| `GetVacationAvailability`, `GetVacationThresholds` | Besetzungsampel und Mindestbesetzung je Filiale/Region | nicht vorhanden |
| `RequestVacation`, `GetMyVacationRequests` | Antrag stellen, eigene Anträge (Status `requested` → `supervisorApproved` → `approved` / `rejected`) | Urlaubsantrag in Workforce |
| `CheckSupervisorStatus`, `GetPendingApprovalsForSupervisor` | Ist die Person Vorgesetzte, offene Anträge | Zuständigkeit `absence.approval` in Access (manuell) |
| `ApproveVacationRequestAsSupervisor`, `RejectVacationRequest` (Grund max. 250) | Genehmigung, Ablehnung; Anträge über (Personalnummer, Startdatum) adressiert | `Shared.Approvals` |
| `GetTeamVacationCalendar` | Urlaubskalender des Teams | Team-Sicht in Workforce |
| `GetScheduleRange` | Dienstplan einer Person (Standort, Zeiten je Tag) | geplante Dienstplan-Einsicht |
| `GetTimeEntries`, `RegisterTime` (`In`, `Out`, `PauseStart`, `PauseEnd`, `TravelStart`, `TravelEnd`), `AddComment` (Freitext, max. 250) | Zeitbuchungen und Stempeln | Zeiterfassung (später) |

Im HR-Tool gibt es **keine Krankmeldung**.

## Folgen für unsere Annahmen

| Annahme | Befund |
| --- | --- |
| Abwesenheiten über eine neue API-Seite mit Upsert über externe ID | Für Urlaub gibt es Codeunit-Funktionen, adressiert über (Personalnummer, Startdatum). Upsert über unsere `AbsenceId` passt dafür nicht (D2). |
| Eine Genehmigungsstufe | BC kennt **zwei** (`supervisorApproved`, dann `approved`) (D1). |
| Urlaubsanspruch manuell pflegen | `GetVacationBalance` liefert ihn; Workforce führt ihn aber inzwischen selbst (Entscheidung 24). |
| Krankmeldung nach BC (`KRANK`) | Kein Gegenstück im HR-Tool (F4). |
| Stammdaten über REST-API-Seiten | Das HR-Tool nutzt dafür keine Funktion; Filialen kommen im Archiv über die Codeunit `GetStores` (F5 für Mitarbeitende). |

## Stempelungen für die Monatsübersicht (seit 2026-12-18)

Anders als die obigen SOAP-Funktionen liest BC Integration die Stempelungen über die **API-Seiten der Erweiterung „WGHN Inventur API“** (Repo `WGHN-Inventur-API`, Seiten 50402 `timeEntries` und 50403 `staffEmployees`, Entra-Konto statt PIN): `GET /internal/employees/{personnelNumber}/time-entries?month=yyyy-MM` (Service Role `BcIntegration.TimeEntries.Read`). Die Personalnummer wird über `staffEmployees` auf die Nummer abgebildet, unter der gestempelt wurde (`timeEntryId`, sonst die Personalnummer). Geliefert werden die **rohen** Stempelungen ohne Testbuchungen; die Pausen- und Korrekturregeln der HR-Monatsprüfung (WGHN Tabellen 50804/50805) sind darin nicht enthalten. Workforce reicht sie über `/api/me/time-entries` (Recht `time:read-own`) und `/api/employees/{id}/time-entries` (`time:read`) weiter (Klasse 2, nichts wird gespeichert); die Personalnummer kommt aus der Personenkopie, nur bei hier angelegten Personen ersatzweise aus der Mitarbeiterkarte. Die Quelle einer Stempelung (`entryStatus`) kommt im echten BC als deutsche Beschriftung (`Stempelung`, `Bearbeitet`, `Manuell`), BC Integration übersetzt sie in `Original`, `Modified`, `New`.

## Stempeluhr (seit 2026-12-28)

Gebaut: `GetStatus`, `GetTimeEntries`, `RegisterTime`, `AddComment` über BC Integration (`GET /internal/employees/{Nr}/time-clock`, `POST …/stamps`, `POST …/time-comment`), für Personen über Workforce (`/api/me/time-clock`) und als Stempeluhr in der Kopfzeile. Gegen die AL-Quelle (`WGHN/src/HR/codeunit/Codeunit.50032`) geprüft, **noch nie gegen echtes BC gelaufen**.

Damit beantwortet: **F1** – die PIN wird nur geprüft, wenn sie nicht leer ist; wir schicken `password` leer. **F2** – BC prüft keine Berechtigung; die Endpunkte lassen nur die eigene Personalnummer zu. Folge: Das BC-Konto von BC Integration darf für jede Person stempeln und gehört entsprechend geschützt.

**Monatsübersicht (bezahlte Stunden):** neuer SOAP-Webdienst `WGHNPortalTime`, Funktion `GetMonthPay(employeeNo, monthDate)` (Codeunit 50405 im Repo `WGHN-Inventur-API`, ruft `CalcEmployeePeriod` der Monatsprüfung nur rechnend auf), über `GET /internal/employees/{Nr}/month-pay?month=` und `/api/me/time-month` (Recht `time:read-own`) zur Seite „Meine Zeiterfassung“. Das Portal rechnet an den bezahlten Stunden nichts selbst, es zählt sie nur zusammen (Arbeit, Fahrt, Pause, Abwesenheit, Gesamt). Seit 2026-12-31 stehen die Tage nach Kalenderwochen mit einem Zeitstrahl der Stempelungen auf der Seite (aufklappbar mit Zeiten, Filiale, Herkunft und gestempelter Zeit ohne Fahrten); Tage mit Auffälligkeit und Tage, an denen trotz Abwesenheit gestempelt wurde, sind oben gesammelt. Fallen die Stempelungen aus, bleiben die Stunden sichtbar. Die Erweiterung „WGHN Inventur API“ (Version 1.3.0.0) muss dafür veröffentlicht werden und die App-Registrierung des Portals braucht den Berechtigungssatz „WGHN INV API PORTAL“.

**Mein Urlaub:** `GetVacationBalance`, `GetMyVacationRequests` und `RequestVacation` sind angebunden (`/internal/employees/{Nr}/vacation`, `/api/me/bc-vacation`, CLAUDE.md Entscheidung 72).

**Genehmigen:** eigener Webdienst `WGHNPortalVacation` der Erweiterung „WGHN Inventur API“ ab 1.4.0.0 mit `GetRequests`, `DecideAsSupervisor` und `DecideAsHR` (`/internal/vacation-approvals`, `/internal/employees/{Nr}/team-vacation-approvals`, `/internal/employees/{Nr}/vacation-decisions`, `/api/vacation-approvals`; Entscheidung 76). Noch nie gegen echtes BC gelaufen.

Grenzen: BC hat keinen Pausenzustand (Pause Start schließt die Buchung; Workforce merkt sich den Pausenstart in `time_clock_pauses`, eine anderswo begonnene Pause erscheint als abgemeldet); `RegisterTime` verlangt „Allow Web Time Entry“ und einen für die Zeiterfassung aktiven Arbeitsplatz; ein Kommentar braucht eine Buchung des Tages.

## Fragen an die BC-Verantwortlichen

- **F1 – PIN bei jedem Aufruf?** Falls ja, bräuchte BC Integration pro Person eine PIN-freie Funktion oder ein technisches Konto; wir speichern die PIN bewusst nicht im Klartext. Die wichtigste Frage für alles Weitere.
- **F2 – Berechtigungsprüfung in BC:** Darf man mit fremder `employeeNo` fremde Daten abfragen? Mit einem Dienstkonto wäre die ACL in Access die einzige Schranke.
- **F3 – Zwei Genehmigungsstufen:** beantwortet (2026-12-31): erst der direkte Vorgesetzte (`Supervisor No.` der Mitarbeiterkarte in BC), dann die Personalabteilung. Die Personalabteilung sieht jeden Antrag in jedem Stand und darf auch **ohne** Freigabe des Vorgesetzten genehmigen. Die vorhandenen Funktionen in BC können das nicht (die Endfreigabe verlangt den Stand `Supervisor Approved` und ist kein Webdienst), deshalb der eigene Webdienst `WGHNPortalVacation`. `flexible`: flexible Arbeitszeit, die Anzahl der Urlaubstage trägt die Personalabteilung in BC ein.
- **F4 – Krankmeldung:** entfällt (2026-12-31): Krankmeldungen bleiben im Portal und werden höchstens im Dienstplan festgehalten, nicht nach BC geschrieben. Der gebaute Weg `SyncAbsenceToBc` ist davon noch nicht berührt.
- **F5 – Mitarbeiterstammdaten:** Quelle gefunden (2026-12-31): Erweiterung „WGHN Inventur API“ ab 1.4.0.0 mit `employeeCards`, `employeeWorkLocations` (Hauptarbeitsort = `linkType` Primary), `workLocations` (Kürzel → Filialnummer und Region), `workRegions`, `cashierCards`, `cashierStores` und für Dienstpläne `rosterEntries`, `rosterPlans`, `workRoles`, `workShifts` (alle mit `lastModifiedDateTime`, ohne PIN, Lohn und Umsätze). **Im Portal angebunden** (Entscheidung 77, `Bc:EmployeesFromCards`, Standard aus), noch nie gegen echtes BC gelaufen; geprüft werden die Seiten mit `scripts/Test-PortalData.ps1` der Erweiterung. Offen: Sollstunden.
- **F6 – Stornierung:** zurückgestellt (2026-12-31), Zurückziehen wird vorerst nicht gebraucht (BC hat dafür keine Funktion).
- **F7 – Schwellenwerte:** harte Sperre oder nur Ampel?

## Entscheidungen für dich

- **D1 – Wer führt die Genehmigung?** (a) Workforce genehmigt (eine Stufe, wie gebaut) und schreibt das Ergebnis nach BC, oder (b) BC bleibt für den Workflow führend. Das Projektziel (Workforce führend, BC gespiegelt) spricht für (a); dann muss BC die Genehmigung per Funktion übernehmen können.
- **D2 – Schlüssel der Anträge:** zusätzliche ID in BC, oder (Personalnummer, Startdatum) als BC-Schlüssel speichern und gleiche Startdaten je Person verbieten (die Überlappungsregel gibt es ohnehin).
- **D3 – Technisches Konto:** Falls F1 „ja“, von BC eine PIN-freie Funktion bzw. ein Dienstkonto verlangen. Die PIN gehört nicht in ein Token oder eine Sitzung.

## Rechte (Vorschlag, noch nicht gebaut)

Alles, was Klasse 2 ist, braucht ein eigenes, einzeln vergebbares Recht, standardmäßig an niemanden; „Public User“ erhält nur `*-own`-Rechte. Für Urlaub und Dienstplan wären das zusätzlich zu `absence:*`: `vacation:read-own-balance`/`read-balance`, `request-own`/`request-for`, `read-availability` (aggregiert), `read-team`, `approve`, `read-thresholds`/`manage-thresholds`, `schedule:read-own`/`read`/`read-locations` und später `time:*`. Wird BC Integration mit einem Dienstkonto aufgerufen (F2/D3), muss jeder Endpunkt die lokale Prüfung „Recht + Filiale/Person“ behalten. Das **Änderungsprotokoll** und die Schutzregeln gegen Rechteausweitung gibt es inzwischen (Entscheidung 46, `AclGuard`).

## Nächster Schritt

F1 und F2 mit den BC-Verantwortlichen klären, dann D1 bis D3 entscheiden; erst danach den BC-Teil von Workforce (Urlaub, Konto, Dienstplan) bauen.
