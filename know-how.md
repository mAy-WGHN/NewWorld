# know-how.md

Kurze Vorgehensweisen für den Alltag. Details zu den Entscheidungen stehen in `CLAUDE.md`.

## Lokal starten

Voraussetzung: Docker Desktop läuft, .NET-10-SDK und Node/npm sind installiert.

```bash
cd src/AppHost && dotnet run     # Backend: Container + fünf Dienste (kein docker compose nötig)
cd Frontend && npm start         # Frontend (beim ersten Mal vorher: npm install), http://localhost:4200
```

- **Einmalig auf jedem Rechner:** Postgres-Passwort in die User Secrets (ohne startet Postgres nicht).
  Das Passwort darf sich danach nicht mehr ändern, es gehört zum Docker-Volume.

  ```bash
  dotnet user-secrets set "Parameters:postgres-password" "<Passwort>" --id newworld-apphost
  ```

- **Testnutzer** (PIN immer `4711`): `10099` Administrator, `10044` Personalabteilung, `10042` normale Mitarbeiterin (Filiale F017); für die Berichtsheft-Demo ohne Administrator `10043` Filialleitung (F017), `10051` Regionalleitung, `10052` Bezirksleitung (Hierarchie und Rollen legt der Start selbst an, siehe `README.md`).
- **Feste Ports** 5101 (Access), 5102 (Workforce), 5103 (Portal), 5104 (Notifications); `Frontend/proxy.conf.json` zeigt darauf.
- **Wartezeit:** Der erste Start dauert 3 bis 10 Minuten (Images, Datenbanken anlegen). Bereit heißt: alle vier Ports antworten auf `/health/ready` mit 200.
- **Beenden:** Strg+C im Fenster des AppHost. Die Daten bleiben im Volume `newworld-postgres-data-local`.
- **Von vorn anfangen:** AppHost stoppen, dann `docker volume rm newworld-postgres-data-local` (vorher die gestoppten Postgres-Container entfernen, falls das Volume „in use“ meldet).
- Der Urlaubsanspruch fehlt nach einem frischen Start. Er lässt sich nur per API setzen: `PUT /api/employees/{id}/vacation-entitlements/{year}` mit `{"days":30}` (Recht `absence:manage-entitlement`, z. B. als 10044).

## PIN und Stempeluhr gegen das echte BC

Standard ist die BC-Attrappe (Demo-Nummern, PIN 4711). Im Live-Modus ist deine Person lokal Administrator (die Demo-Personen können sich dann nicht anmelden); die Zuweisung bleibt in der lokalen Datenbank. Mit `BcLive:Enabled` gehen **nur PIN-Prüfung, Stempeluhr, eigener Urlaub, Genehmigungen und bezahlte Stunden** ans echte BC, mit `BcLive:CompanyId` auch die Stempelungen des Monats („Meine Zeiterfassung“; ohne sie meldet die Seite, dass sie nicht geladen werden können); Stammdaten und alles Übrige bleiben Attrappe, deine Person kommt zusätzlich zu den Demo-Personen dazu. Mit `BcLive:Stores` kommen die echten Filialen in die lokale Datenbank und bleiben dort; lehnt BC den Abruf ab, scheitert der ganze Stammdatenabgleich (dann wieder auf `false`). **Stempelungen und Entscheidungen über Urlaubsanträge sind dann echt, BC verschickt dabei Mails.** Als lokaler Administrator siehst du unter „Genehmigungen“ die Anträge aller Personen. Voraussetzung ist die BC-Erweiterung „WGHN Inventur API“ ab 1.4.0.0 mit dem Permission Set „WGHN INV API PORT WR“ für die App; ohne sie meldet die Seite, dass die Anträge nicht geladen werden konnten.

```powershell
dotnet user-secrets set "BcLive:TenantId" "<Tenant-ID>" --id newworld-apphost
dotnet user-secrets set "BcLive:Environment" "<Umgebung, z. B. Sandbox oder Production>" --id newworld-apphost
dotnet user-secrets set "BcLive:CompanyName" "<Firmenname in BC>" --id newworld-apphost
dotnet user-secrets set "BcLive:ClientId" "<Client-ID der App-Registrierung>" --id newworld-apphost
dotnet user-secrets set "Parameters:bc-live-client-secret" "<Client-Secret>" --id newworld-apphost
dotnet user-secrets set "BcLive:PersonnelNumber" "<deine Personalnummer>" --id newworld-apphost
dotnet user-secrets set "BcLive:Name" "<dein Name>" --id newworld-apphost
dotnet user-secrets set "BcLive:CompanyId" "<Firmen-ID (GUID) in BC, freiwillig>" --id newworld-apphost
dotnet user-secrets set "BcLive:Stores" "true" --id newworld-apphost   # freiwillig: echte Filialen (Nummer, Name) zusätzlich zur Demo-Filiale
dotnet user-secrets set "BcLive:Cards" "true" --id newworld-apphost   # erst wenn die Erweiterung 1.4.0.0 in BC installiert ist: echte Mitarbeiterkarten und Dienstpläne
dotnet user-secrets set "BcLive:Enabled" "true" --id newworld-apphost
```

Mit `BcLive:Cards` (braucht zusätzlich `BcLive:CompanyId`) liest der Abgleich die **echten** Mitarbeitenden samt privaten Daten in die lokale Datenbank und keine Demo-Personen mehr. Trägt eine echte Person dieselbe Personalnummer wie eine Demo-Person, wird sie übersprungen (Warnung mit Anzahl im Log von BC Integration); deshalb vorher von vorn anfangen: AppHost stoppen, `docker volume rm newworld-postgres-data-local` (löscht alle lokalen Daten). Der Dienstplan einer Filiale braucht in BC am Arbeitsort die Filialnummer und im Portal die Filiale selbst (`BcLive:Stores`).

Weitere echte Personen zum Testen: `dotnet user-secrets set "BcLive:TestPeople:<Personalnummer>" "<Vorname Nachname>" --id newworld-apphost`, danach den AppHost neu starten. Sie melden sich mit ihrer eigenen BC-PIN an, gehören lokal zur Demo-Filiale und haben nur die Rolle „Public User“ (weitere Rollen in Access zuweisen). Ihre Stempelungen und Anträge sind echt. Mit `BcLive:Cards` ist das nicht mehr nötig, dann kommen alle aus BC.

Einfacher: `.\src\AppHost\Enable-BcLive.ps1` übernimmt die Werte aus dem HR-Tool und fragt nur Personalnummer, Name, Firmen-ID und ob die echten Karten geladen werden sollen (`-Disable` schaltet zurück).

Die Werte für Tenant, Umgebung, Firma, Client-ID und Secret sind dieselben wie im HR-Tool (`BC_TENANT_ID`, `BC_ENVIRONMENT`, `BC_COMPANY`, `BC_CLIENT_ID`, `BC_CLIENT_SECRET`). Zurück zur Attrappe: `BcLive:Enabled` auf `false`, AppHost neu starten.

Die AppHost-Tests (`dotnet test`) sprechen nie das echte BC an, auch wenn der Schalter an ist: sie starten den AppHost mit `BcLive:Blocked=true` und brechen vor dem Start ab, falls doch eine Live-Verbindung eingerichtet wäre.

## Login hängt / Backend läuft nicht: Fehlersuche

1. **Läuft das Backend?** Das klärt fast alles:

   ```bash
   curl -i http://localhost:5101/health/ready      # ebenso 5102, 5103, 5104; erwartet: 200
   ```

2. **Browser** (F12, Netzwerk): `POST /svc/access/api/auth/login` hängt = Backend fehlt, `502`/`503` = Dienst startet noch, `401` = falsche PIN.
3. **Aspire-Dashboard:** `dotnet run` druckt die Adresse (`https://localhost:…/login?t=…`). „Waiting“ = wartet auf eine Abhängigkeit, „Finished“ = Dienst abgestürzt.
4. **Log eines Dienstes:**

   ```bash
   dotnet dnx --yes aspire.cli@13.6.2 -- logs access-api
   ```

5. **Postgres-Log:**

   ```bash
   docker logs --tail 30 $(docker ps -q --filter name=postgres)
   ```

6. **Einzelnen Dienst neu starten** (z. B. wenn er sich beim Start beendet hat):

   ```bash
   dotnet dnx --yes aspire.cli@13.6.2 -- resource workforce-api restart
   ```

7. **Debugger:** AppHost laufen lassen und in der IDE an den Prozess des Dienstes anhängen (`Access.Api.exe` usw.). Einzeln starten geht nur mit der Verdrahtung des AppHost.

## Bekannte Stolpersteine

| Symptom | Ursache | Lösung |
| --- | --- | --- |
| Dienste bleiben in „Waiting“, Postgres-Log: `password authentication failed` | Passwort in den User Secrets passt nicht zum Volume (anderes Profil, gelöscht, neu erzeugt) | Altes Passwort wieder setzen (Befehl oben) oder Volume löschen (Daten weg) |
| Ressource `postgres-password` steht auf `ValueMissing`, Postgres startet nicht | Secret fehlt | `dotnet user-secrets set …` (siehe oben) |
| Ein Dienst, meist Workforce, ist „Finished“, Log: `Database migration failed` | Datenbank war beim Start noch nicht bereit | Nur diesen Dienst neu starten (Punkt 6) |
| Menü leer, „Für dieses Jahr ist kein Urlaubsanspruch hinterlegt“ | Datenbank neu (z. B. Volume gelöscht) oder veraltete Browser-Sitzung | Abmelden und neu anmelden; Anspruch neu setzen |
| `dotnet build`/`dotnet test` meldet gesperrte DLLs | AppHost und Dienste laufen noch | AppHost beenden, ggf. übrig gebliebene `*.Api`-Prozesse beenden; ohne Beenden: in ein eigenes Ausgabeverzeichnis bauen (Umgebungsvariable `BaseOutputPath=<Ordner>/`, auch für `dotnet ef … --no-build`) |
| Container laufen nach hartem Beenden weiter | AppHost wurde nicht mit Strg+C beendet | Nur die Projekt-Container stoppen (`bc-mock`, `postgres`, `clamav`, `servicebus*`), nie pauschal alle |

## Mehrere Instanzen, Proxy, Migrationen (Betrieb)

- **Hintergrunddienste** (Stammdatenabgleich in BC Integration, Wartung der AU und des Arbeitszeitkontos in Workforce) laufen je Runde nur auf einer Instanz: `IDistributedLock` (`Shared.Infrastructure/Persistence`) auf einer PostgreSQL-Sitzungssperre der Dienst-Datenbank, ohne Tabelle und ohne Migration. Wer die Sperre nicht bekommt, überspringt die Runde (Log auf Debug); stirbt der Halter, gibt Postgres sie frei. Der Outbox-Dispatcher braucht keine Sperre: mehrfach gesendete Nachrichten erkennt der Empfänger (Inbox).
- **Proxy:** `ForwardedHeaders:KnownProxies` (Adressen) und/oder `ForwardedHeaders:KnownNetworks` (CIDR) legen fest, von wem `X-Forwarded-*` geglaubt wird. Ohne Konfiguration geschieht in Access nichts (alle Aufrufer teilen sich sonst die Adresse des Proxys, das Login-Limit je Client wird dann zu grob: **in Produktion setzen**); das Portal vertraut ohne Konfiguration jedem Proxy (wie bisher, wegen des Limits der öffentlichen Formulare).
- **Migrationen in Produktion:** nicht beim Start, sondern als Schritt der Auslieferung: `dotnet <Dienst>.Api.dll --migrate` wendet die Migrationen an und beendet das Programm (Fehler → Exit-Code ungleich 0, der Schritt schlägt fehl). Development und Testing migrieren weiter beim Start.
- **Azure prüfen:** `infra/Test-ServiceBusDeployment.ps1` (what-if, Deployment in eine Wegwerf-Resource-Group, Abgleich mit der Emulator-Topologie, keine Shared Access Keys, danach löschen). Braucht `az login` und Rechte für Rollenzuweisungen; noch nicht gegen echtes Azure gelaufen.
- **AU:** ClamAV-Vorlage und Prüfliste in `infra/clamav/`, Schlüsselrotation (Schlüsselring) in `docs/krankmeldung-au.md`.

## Rollen und Rechte

- Referenzdatei `docs/rollen.json` (Rollen „Public User“ und „Personalabteilung“). Wer ein Recht anlegt oder ändert, passt sie im selben Commit an. Ein Architekturtest prüft, dass jedes Recht dort existiert.
- Import in der Oberfläche: Bereich „Rollen“ → Datei vergleichen → Ausgewählte übernehmen.
- Lokal richtet der AppHost die Rollen und Ben (10044) als HR-Person ein (Seed, nur lokal).

## Tests

```bash
dotnet test NewWorld.slnx                          # gesamte Solution (AppHost und Container müssen vorher beendet sein)
cd Frontend && npx ng test --watch=false           # Frontend
```

- Die AppHost-Tests starten die Landschaft selbst, mit freien Ports und leerer Datenbank (`--Ports:Fixed=false --Seed:Development=false --Volumes:Persistent=false`).
- Die Integrationstests brauchen Docker (Testcontainers: Postgres 17, Service-Bus-Emulator 2.0.1).

## Docker-Images (lokal)

| Image | Version | Wofür |
| --- | --- | --- |
| `postgres` | 18.3 | Datenbanken der neuen Dienste |
| `servicebus-emulator` | 2.0.0 | Ersatz für Azure Service Bus |
| `mssql/server` | 2022-latest | Datenbank des Service-Bus-Emulators |
| `sheyenrath/wiremock.net` | 2.19.0 | BC-Mock (Business Central) |
| `clamav/clamav` | 1.4 | Virenscan der hochgeladenen AU |

`docker-compose.yaml` und `make up` gehören nur zu den Archiv-Diensten unter `Archiv/`.
