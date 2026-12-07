# Kassen und Schlüsselbehälter je Filiale (Entscheidung 66)

Stand 2026-12-07. Welche Kassen eine Filiale hat, liefert BC nicht. Das Head Office pflegt es im Portal unter **Verwalten > Filialen**.

## Stammdaten

- Je Filiale beliebig viele **Kassen** (Name, z. B. „Kasse 1“, „Kasse 2“) und höchstens ein aktiver **Schlüsselbehälter**.
- Name je Filiale eindeutig (ohne Groß-/Kleinschreibung); die Art ändert sich nie; Einträge werden **nur deaktiviert**, nie gelöscht.
- Tabelle `portal.cash_registers` (`kind` = `Register`/`KeyBox`, `is_active`); Endpunkte `GET/POST /api/store-registers`, `PUT /api/store-registers/{id}`; Recht `storeregister:manage` (je Filiale begrenzbar; Personalabteilung und Bezirksleitung in `docs/rollen.json`).
- Anlegen, Umbenennen und Deaktivieren stehen in der Historie des Kassenregisters.

## Wer nutzt sie

| Thema | Bezug |
| --- | --- |
| Kassenregister (Siegel) | je Eintrag, **beide Arten** |
| Wechselgeld-Bestand (Entscheidung 58) | je **Kasse**, nicht der Schlüsselbehälter |
| Geldzählung (Entscheidung 65) | je **Kasse**, nicht der Schlüsselbehälter |
| Losbestand (Entscheidung 64) | bleibt je Filiale |
| Ladenschluss-Wizard (Entscheidung 63) | Wechselgeld und Geldzählung **je Kasse getrennt**; erledigt, wenn jede aktive Kasse heute gezählt ist |

## Regeln

- Zählen braucht `registerId` (aktive Kasse der Filiale, sonst `422`). Vergleich mit der Vorzählung, Korrektur und Abweichungsmeldung laufen je Kasse.
- Eine Filiale ohne gepflegte Kasse kann weder Wechselgeld noch Geldzählung erfassen (`422`), der Wizard-Schritt bleibt offen.
- Zählungen vor der Umstellung haben keine Kasse (`register_id` leer) und werden als „ohne Kasse (Altbestand)“ gezeigt.

## Offen

- Statistik der Zählungen je Kasse (bisher je Filiale aggregiert), Verlaufsfilter nach Kasse.
- Zuordnung der Altzählungen zu einer Kasse (derzeit nicht vorgesehen).
- Vergabe von `storeregister:manage` über die Referenzrollen hinaus.
