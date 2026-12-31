# Kassen, Schlüsselbehälter und digitale Schlüssel je Filiale (Entscheidungen 66 und 67)

Stand 2026-12-07. Welche Kassen eine Filiale hat, liefert BC nicht. Das Head Office pflegt es im Portal unter **Verwalten > Filialen**.

## Stammdaten

- Je Filiale beliebig viele **Kassen** (Name, z. B. „Kasse 1“, „Kasse 2“) und höchstens ein aktiver **Schlüsselbehälter**.
- Name je Filiale eindeutig (ohne Groß-/Kleinschreibung); die Art ändert sich nie; Einträge werden **nur deaktiviert**, nie gelöscht.
- Tabelle `portal.cash_registers` (`kind` = `Register`/`KeyBox`, `is_active`); Endpunkte `GET/POST /api/store-registers`, `PUT /api/store-registers/{id}`; Recht `storeregister:manage` (je Filiale begrenzbar; Personalabteilung und Bezirksleitung in `docs/rollen.json`).
- Anlegen, Umbenennen und Deaktivieren stehen in der Historie des Kassenregisters.

## Filialkürzel (2026-12-31)

BC führt eine Filiale an zwei Stellen: als Filiale mit Nummer und Name („95 HeadOffice“) und als Arbeitsort mit Kürzel („HO“, an Mitarbeitenden und Stempelungen). Welche Nummer zu welchem Kürzel gehört, liefert keine angebundene Schnittstelle. Deshalb wird es einmal zum Release unter **Verwalten > Filialen > Filialkürzel** eingetragen (Liste aller Filialen, gemeinsam gespeichert).

- Tabelle `portal.store_codes` (Filiale, Kürzel; eindeutig, Großbuchstaben, höchstens 20 Zeichen); kein automatischer Vorschlag, keine Nachricht, Klasse 1.
- `PUT /api/store-codes` (`storeregister:manage`, alle Filialen in Reichweite, sonst `403`; alles oder nichts; vergebenes Kürzel `409`; leeres Kürzel entfernt es), `GET /api/store-codes` für jede angemeldete Person.
- Genutzt von „Meine Zeiterfassung“ (Name der Filiale statt Kürzel). Ein nicht gepflegtes Kürzel wird so angezeigt, wie BC es liefert.
- Nummer und Name der Filialen kommen aus der BC-Codeunit `GetStores` (`Bc:StoresFromCodeunit=true`, lokal `BcLive:Stores`). Adresse, Öffnungszeiten und „geschlossen“ liest sie noch nicht (`TODO(BC-Modell)`); ohne Adresse fehlt die Stadt für den Augsburger Feiertag.

## Wer nutzt sie

| Thema | Bezug |
| --- | --- |
| Kassenregister (Siegel) | je Eintrag, **beide Arten** |
| Wechselgeld-Bestand (Entscheidung 58) | **je Filiale**, unabhängig von den Kassen (Entscheidung 69) |
| Geldzählung (Entscheidung 65) | je **Kasse**, nicht der Schlüsselbehälter |
| Losbestand (Entscheidung 64) | bleibt je Filiale |
| Ladenschluss-Wizard (Entscheidung 63) | Geldzählung **je Kasse getrennt**, erledigt, wenn jede aktive Kasse heute gezählt ist; Wechselgeld eine Zählung je Filiale |

## Regeln

- Die Geldzählung braucht `registerId` (aktive Kasse der Filiale, sonst `422`). Vergleich mit der Vorzählung, Korrektur und Abweichungsmeldung laufen je Kasse.
- Eine Filiale ohne gepflegte Kasse kann keine Geldzählung erfassen (`422`), der Wizard-Schritt bleibt offen.
- Zählungen vor der Umstellung haben keine Kasse (`register_id` leer) und werden als „ohne Kasse (Altbestand)“ gezeigt.

## Offen

- Statistik der Zählungen je Kasse (bisher je Filiale aggregiert), Verlaufsfilter nach Kasse.
- Zuordnung der Altzählungen zu einer Kasse (derzeit nicht vorgesehen).
- Vergabe von `storeregister:manage` über die Referenzrollen hinaus.

## Digitale Schlüssel (Entscheidung 67, 2026-12-08)

Ein digitaler Schlüssel ist die digitale Darstellung eines **echten Schlüssels zum Auf- und Absperren der Filiale**. Er zeigt, wer den echten Schlüssel gerade hat; wenn ein Schlüssel fehlt oder auftaucht, ist klar, wen man fragen muss und wer verantwortlich ist.

- **Eigene Tabellen** `portal.store_keys` (Filiale, Name, aktiv, Besitzer, Besitzer seit) und `portal.store_key_transfers` (jeder Schritt: von, an, Status, Zeiten). Er liegt bewusst nicht in `cash_registers`: kein Siegel, keine Zählung, keine tägliche Erinnerung.
- **Pflege** unter Verwalten > Filialen (Recht `storeregister:manage`): Art „Digitaler Schlüssel“, Besitzer beim Anlegen freiwillig, später „Besitzer festlegen“ (gilt sofort, für den ersten Besitzer oder eine Korrektur), Umbenennen, Deaktivieren. Name je Filiale eindeutig; nur deaktivieren, nie löschen.
- **Übergabe** (`storekey:handover-own`, Rolle „Public User“): Seite „Schlüssel“ unter Erledigen. Der Besitzer wählt die Person und übergibt den echten Schlüssel; die Person bestätigt den Erhalt („Schlüssel erhalten“) oder lehnt ab. Erst mit der Bestätigung wechselt der Besitzer, bis dahin bleibt der bisherige verantwortlich. Der Besitzer kann die Übergabe zurücknehmen. Je Schlüssel eine offene Übergabe.

| Schritt | Status | Wirkung |
| --- | --- | --- |
| Besitzer legt Übergabe an | `Pending` | Schlüssel bleibt beim Besitzer, Empfänger wird benachrichtigt |
| Empfänger bestätigt | `Accepted` | Empfänger ist Besitzer, bisheriger Besitzer wird benachrichtigt |
| Empfänger lehnt ab | `Declined` | Besitzer bleibt, bisheriger Besitzer wird benachrichtigt |
| Besitzer nimmt zurück | `Cancelled` | Besitzer bleibt, Empfänger wird benachrichtigt |
| Verwaltung legt fest | `Assigned` | sofort, eine offene Übergabe wird `Cancelled` |

- **Sicht:** Jede Person sieht ihre Schlüssel und die ihr übergebenen. `storekey:read` (je Filiale begrenzbar; Filialleitung, Regionalleitung, Bezirksleitung, Personalabteilung) sieht, wer welchen Schlüssel hat, mit Verlauf und Hinweis bei ausgeschiedenem Besitzer.
- **Endpunkte:** `GET /api/store-keys/mine`, `GET /api/store-keys`, `GET /api/store-keys/{id}/history`, `GET /api/store-keys/people?query=`, `POST /api/store-keys/{id}/handover`, `POST /api/store-keys/transfers/{id}/accept|decline|cancel`; Verwaltung: `POST /api/store-keys`, `PUT /api/store-keys/{id}`, `POST /api/store-keys/{id}/assign`, Liste mit `GET /api/store-registers` (Feld `keys`).
- **Datenschutz:** Klasse 1, keine neue Nachricht. Mitteilungen ohne Daten (InApp + generischer Push). Bei `EmployeeDataErasureRequested` hat der Schlüssel keinen Besitzer mehr, offene Übergaben entfallen, der Verlauf nennt die Person nicht mehr.
- **Offen:** Erinnerung an unbestätigte Übergaben, Hinweis auf der Startseite, Meldung an die Verwaltung bei Austritt eines Besitzers, Aufbewahrung des Verlaufs, Rückgabe in einen Schlüsselbehälter statt an eine Person.

### Digitale Schlüssel: Sicht für alle, Empfänger ohne Filiale (2026-12-09)

- Der Bereich „Schlüssel“ steht unter **Mein Bereich**. Jede Person sieht dort, wer die Schlüssel ihrer **Hauptfiliale** hat (`GET /api/store-keys/own-store`, Recht `storekey:handover-own`, nur aktive Schlüssel, offene Übergaben bleiben privat); wer `storekey:read` hat, sieht wie bisher alle Filialen mit Verlauf.
- **Empfänger kann jede Person sein**, die in der Mitarbeiterkopie steht und nicht ausgeschieden ist, auch ohne Filialverknüpfung (Bezirksleitung, Revision, IT, Geschäftsführung, Administrator).
- Die Suche (Name, Vorname, Personalnummer, beliebige Reihenfolge) schließt die eigene Person aus; nur beim **Festlegen durch die Verwaltung** (`storeregister:manage`, `includeMe=true`) kann man sich selbst wählen.
