# Krankmeldung mit Arbeitsunfähigkeitsbescheinigung (AU)

Dienst `Workforce`, Entscheidungen 20 und 42 (`CLAUDE.md`). Überarbeitet 2026-11-10.

Krankmeldungen gibt es in BC nicht in dieser Form, Workforce bildet sie ab. Die Person meldet sich krank, lädt die AU hoch, sobald sie vorliegt, und trägt den Zeitraum laut AU ein; HR prüft, dass wirklich eine AU hochgeladen wurde. Der Zeitraum pflegt die Abwesenheit.

## Ablauf

1. **Krankmeldung** (`POST /api/me/absences/sick`, für andere `…/employees/{id}/absences/sick`): erster und letzter Tag (Ende ist Pflicht) und die Art `First` oder `FollowUp`. Eine Folgekrankmeldung ist nur **direkt im Anschluss** an eine vorhandene Krankmeldung der Person möglich und braucht eine eigene AU. Die AU ist freiwillig dabei: Datei oder das Kennzeichen **eAU** (liegt bei HR in DATEV; der Stand ist `ElectronicPending`, HR prüft in DATEV, keine Erinnerung an die Person).
2. **AU hochladen** (jederzeit, auch mehrfach): selbst `POST /api/me/absences/{id}/certificates`, für andere `POST /api/employees/{employeeId}/absences/{id}/certificates`. Formular mit `file` (PDF, JPEG, PNG, bis 10 MB), `certifiedFrom`, `certifiedTo`. Status `Submitted`. Ein Papier-AU entfernt das eAU-Kennzeichen wieder.
   **eAU prüfen (HR):** Eine als eAU gekennzeichnete Krankmeldung hat den Stand `ElectronicPending` („eAU wartet auf Prüfung“) und erscheint in HRs Filter „Wartet auf Prüfung“ (zusammen mit hochgeladenen AU). HR sucht die eAU in DATEV und bestätigt (`POST /api/absences/{id}/electronic-certificate/verify`, Stand `ElectronicVerified`) oder lehnt ab, wenn sie nicht gefunden wird (`…/reject`: Kennzeichen entfällt, Stand `Rejected`, die Person wird ohne Daten benachrichtigt und erinnert wie nach einer abgelehnten Datei, sie kann erneut „eAU“ angeben oder ein Papier-AU hochladen). Recht `certificate:review` je Person; anders als bei hochgeladenen Dateien darf HR die **eigene** eAU bestätigen (die Personalleitung hat sonst niemanden); die Entscheidung steht im Zugriffsprotokoll (leere Dokument-ID, Aktion `ElectronicVerified`/`ElectronicRejected`). Eine bestätigte eAU lässt sich nicht mehr zurücknehmen.
3. **HR prüft:** öffnet die Datei, bestätigt (`…/verify`, `Verified`) oder lehnt mit festem Grund ab (`…/reject`, `Rejected`; `Unreadable`, `WrongPerson`, `WrongPeriod`, `NotACertificate`, kein Freitext). Die Datei bleibt erhalten, die Person lädt neu hoch.
4. **Erinnerungen:** Fehlt die AU (`Missing`/`Rejected`, nicht bei eAU), erinnert das System frühestens am ersten Tag zurück, dann alle 2 Tage, höchstens 5. HR ändert den Rhythmus (`GET/PUT /api/certificates/reminders`, `certificate:manage-retention`). Die Erinnerung enthält keine Daten (InApp, Push generisch).
5. **Löschen:** automatisch nach Ende der Krankmeldung plus Löschfrist (HR stellt sie ein, `GET/PUT /api/certificates/retention`, Standard 365 Tage, 0 bis 3650, gilt auch für vorhandene Dateien); von Hand durch HR (`certificate:delete`) oder die hochladende Person vor der Prüfung; bei `EmployeeDataErasureRequested`. Eine geprüfte AU verliert nur die Datei, Zeitraum und Status bleiben, damit niemand erneut erinnert wird.

## Zeitraum pflegt die Abwesenheit

| Fall | Wirkung |
| --- | --- |
| AU geht über das gemeldete Ende hinaus (Folgebescheinigung) | Krankmeldung wird bis dahin verlängert |
| AU endet früher als gemeldet | Krankmeldung bleibt, „AU gültig bis“ merkt sich den Stand |
| AU beginnt bis zu 3 Tage vor der Meldung | Beginn wird vorgezogen; früher nicht erlaubt |
| AU passt nicht (anderer Zeitraum, Ende vor Beginn, mehr als ein Jahr) | abgelehnt (422) |
| Verlängerung überschneidet eine andere Krankmeldung | abgelehnt (409), nichts gespeichert |
| Verlängerung überschneidet genehmigten Urlaub | Krankheit gewinnt, die Urlaubstage werden storniert und gutgeschrieben |

Jede Änderung des Zeitraums erhöht die Version und geht per `SyncAbsenceToBc` nach BC (Typ und Zeitraum, **nie** Datei oder AU-Status). Statusänderungen der AU gehen nicht nach BC.

## Wer was sieht (Rechte einzeln in Access, standardmäßig niemand)

| Recht | Scopebar | Wirkung |
| --- | --- | --- |
| `certificate:upload-own` | nein | eigene AU hochladen (gehört in „Public User“) |
| `certificate:upload-for` | ja | AU für Personen im Bereich hochladen (z. B. Filialleitung) |
| `certificate:read-status` | ja | sieht **dass** eine AU da ist, Status und Dokumenteinträge (nie die Datei); HR-Übersicht `GET /api/sick-notes` (Filter u. a. `certificateStatus`, `electronic`, Zeitraum, Filiale, Person) |
| `certificate:review` | ja | Dateien öffnen, bestätigen, ablehnen (HR); die eigene AU prüft man nicht |
| `certificate:delete` | ja | AU von Hand löschen (HR) |
| `certificate:manage-retention` | nein | Löschfrist und Erinnerungsrhythmus einstellen (HR) |
| `certificate:read-access-log` | nein | Zugriffsprotokoll lesen (`GET /api/certificates/access-log`) |

Die **Datei** öffnen nur die hochladende Person und Inhaber von `certificate:review`. Wer den Status sehen, aber die Datei nicht öffnen darf, bekommt **403**; wer den Status nicht sehen darf (Kolleginnen, andere Filialen), bekommt **404** und erfährt nicht einmal, dass eine AU existiert. Art und eAU-Kennzeichen sehen dieselben wie den Status.

## Datenschutz

- **Eigene Dokumentklasse** (Abweichung von „Klasse 3 nur über die HR API“, Abstimmung mit dem Datenschutzbeauftragten offen): Die Datei bleibt nur in Workforce, nie auf dem Bus, nie nach BC, nie in Logs oder Benachrichtigungen. Keine Inhaltsauswertung (kein OCR).
- **Getrennter Speicher:** nicht in der Datenbank und nicht im Anwendungsverzeichnis, sondern in `Workforce:Certificates:StoragePath` (absoluter Pfad, nur für den Dienst zugänglich; der Dienst startet nicht, wenn er fehlt oder im Anwendungsverzeichnis liegt, außer in Development/Testing). Dateiname ist eine zufällige UUID ohne Endung, Person, Datum und Typ stehen nur in der Datenbank, der Originalname wird nie gespeichert. Schreiben über eine temporäre Datei mit Umbenennen; ein stündlicher Abgleich löscht Dateien ohne Dokument (älter als `OrphanGraceMinutes`). Hinter dem Port `ICertificateFileStorage` später auf Azure Blob Storage umstellbar.
- **Verschlüsselt** mit AES-256-GCM, an die Dokument-ID gebunden; Schlüssel `Workforce:Certificates:EncryptionKey` (base64, 32 Bytes, nur User Secrets/Key Vault). In Produktion ohne Schlüssel startet der Dienst nicht; **geht der Schlüssel verloren, sind die Dateien unlesbar.** In Development/Testing gilt ein flüchtiger Schlüssel.
- **Schlüsselrotation (Schlüsselring):** Jede Datei trägt die Kennung ihres Schlüssels (Format 2: Version, Schlüssel-ID, Nonce, Tag, Daten); Dateien im alten Format 1 werden weiter gelesen und zählen als „umzuschlüsseln“. Ablauf: (1) neuen Schlüssel erzeugen (32 Zufallsbytes, base64); (2) `EncryptionKey` auf den neuen Schlüssel, `EncryptionKeyId` auf eine neue Nummer (0 bis 255, Standard 1) und den alten Schlüssel unter `PreviousKeys:<alte-ID>` eintragen; (3) neu starten: neue Uploads gehen unter dem neuen Schlüssel, alte Dateien bleiben lesbar; (4) der stündliche Wartungslauf verschlüsselt je Runde bis zu 500 Dateien neu (nur solange ältere Schlüssel im Ring stehen) und meldet im Log `Certificate key rotation: N files encrypted anew, M still under an older key`; (5) erst wenn M = 0 ist, den alten Schlüssel aus `PreviousKeys` entfernen (eine Datei, die kein Schlüssel öffnet, bleibt in M und blockiert das Entfernen). Bei mehreren Instanzen laufen alle mit demselben Ring; der Wartungslauf läuft je Runde nur auf einer Instanz (Sperre).
- **Auslieferung:** Typ aus dem Inhalt, neutraler Dateiname, `Cache-Control: no-store`, `nosniff`, `CSP: sandbox`; Formulare werden im Speicher gepuffert (kein Temp-File).
- **Zugriffsprotokoll** für jeden Upload, Download, jede Prüfung und Löschung (Zeit, Person, Abwesenheit, Dokument, nie Inhalt), 365 Tage.
- **Virenprüfung:** Jeder Upload geht nach Typ- und Größenprüfung und **vor** der Verschlüsselung an ClamAV (`clamd`, `INSTREAM`); jeder Fehler gilt als „nicht sauber“ (fail closed). Konfiguration `Workforce:Certificates:Scanner:Host` (Pflicht außerhalb von Development/Testing), `Port` (3310), `TimeoutSeconds` (30). Lokal startet der AppHost `clamav/clamav`; ohne Host nutzen Development/Testing einen Platzhalter. `/health/ready` meldet `Degraded`, wenn `clamd` nicht antwortet (Uploads werden dann abgelehnt).

## Konfiguration (`Workforce:Certificates`, Standardwerte)

`MaxFileBytes` 10 MB · `MaxDocumentsPerAbsence` 5 · `BackdatingDays` 3 · `FirstReminderAfterReturnDays` 0 · `ReminderEveryDays` 2 · `MaxReminders` 5 · `MaxReminderSettingDays` 90 · `RetentionAfterEndDays` 365 · `MaxRetentionAfterEndDays` 3650 · `OrphanGraceMinutes` 60 · `AccessLogRetentionDays` 365 · `StoragePath` · `EncryptionKey` · `EncryptionKeyId` · `PreviousKeys:<ID>`.

## Offen

- **Datenschutzbeauftragter und HR:** Standard von Löschfrist und Erinnerungsrhythmus, Rechtsgrundlage, Passung der Dokumentklasse.
- **Betrieb (`TODO(Betrieb)`):** `clamd` nur im selben Pod oder privaten Netz (die Verbindung ist unverschlüsselt), `StreamMaxLength` und `MaxScanSize` mindestens so groß wie `MaxFileBytes`, rund 1 bis 2 GB RAM, keine Cloud-Scanner: Vorlage und Prüfliste in `infra/clamav/` (Konfiguration, Compose-Beispiel), noch nicht in einer echten Umgebung betrieben; Speicherverzeichnis mit eigenem Benutzer oder Volume und getrennter Sicherung (Datenbank und Dateien zusammen wiederherstellen). Mehrere Instanzen: Erinnerungen, Löschung und Umschlüsselung laufen je Runde nur auf einer Instanz (Datenbank-Sperre `IDistributedLock`). Rotation: siehe oben (Schlüsselring); wer den Schlüssel im Key Vault rotiert, pflegt den Ring, bis das Log `0 still under an older key` meldet.
- **eAU** bleibt bei DATEV; abgebildet sind nur das Kennzeichen und HRs Bestätigung (Stand), nie die Bescheinigung selbst.
