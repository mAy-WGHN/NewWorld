# Filialcheck (Entscheidung 70)

Nachbau der Seite „Samurai · Filialcheck“ im Portal, Bereich „Erledigen“: ein Filialbesuch mit Checkliste, Fotos, Kennzahlen, Maßnahmen und Bericht.

## Inhalt
Der Ausgangsstand steht in `Portal.Core/StoreChecks/StoreCheckCatalog.cs` (Version 0: Samurai Vaping 51 Punkte, Kiosk und kombinierte Filiale 66) und wird unter
„Verwalten“ gepflegt (siehe unten). Bewertungen: Erfüllt, Verbesserungsbedarf,
Handlungsbedarf, Nicht relevant; offene Punkte sind beim Abschließen erlaubt.

## Ablauf und Rechte
- Entwurf anlegen (Filiale, Typ, Besuchsdatum nicht in der Zukunft), speichert sich beim Ausfüllen (Version gegen parallele Änderungen), abschließen = schreibgeschützt.
- `storecheck:submit` (je Filiale): anlegen, eigene Entwürfe bearbeiten und löschen, abschließen. `storecheck:read` (je Filiale): abgeschlossene Checks aller Prüfer.
  Entwürfe sieht nur der Prüfer. In `docs/rollen.json` bei Regionalleitung, Bezirksleitung und Revision.
- Endpunkte: `GET /api/store-checks/form`, `GET/POST /api/store-checks`, `GET/PUT/DELETE /api/store-checks/{id}`, `POST …/complete`,
  `POST …/photos?itemKey=`, `GET/DELETE …/photos/{photoId}`.
- Fotos: PNG, JPEG, WebP, höchstens 5 MB, 3 je Punkt, unter `Portal:StoreChecks:PhotoPath`.
- Bericht: Ansicht im Portal mit Fotos, „Drucken / als PDF speichern“ über den Browser, „Bericht kopieren“ als Text.

## Prüfpunkte pflegen
„Verwalten > Filialcheck-Prüfpunkte“ (`/manage/store-check`, Recht `storecheck:manage-template`, nicht je Filiale): Abschnitte und Punkte anlegen, umformulieren, sortieren,
entfernen, Filialart und Fotostellen festlegen. Jedes Speichern ist eine neue Version (`store_check_templates`, `GET/PUT /api/store-checks/template`, `409` bei veraltetem
Stand). Ein Check behält die Version, mit der er begonnen wurde. Umformulierte Punkte behalten ihren Schlüssel, neue bekommen einen nie benutzten. Die Kennzahlen sind nicht pflegbar.

## Statistik
Reiter „Filialcheck“ (`GET /api/store-checks/statistics?from&to&storeId`, Recht `storecheck:read-statistics`, je Filiale; ohne Datum die letzten zwölf Monate nach Besuchsdatum):
nur abgeschlossene Checks; Besuche und Erfüllung (erfüllt ÷ bewertet ohne „Nicht relevant“) je Filiale (auch nie besuchte), Abschnitt und Monat sowie die zehn häufigsten Mängel.
Keine Anmerkungen, Fotos oder Prüfer.
Die Zahl „Handlungsbedarf“ ist anklickbar: Ein Dialog zeigt die so bewerteten Punkte je Filiale und Besuchstag (Punkt und Abschnitt, Feld `findings` je Filiale).

Rechte in `docs/rollen.json`: Pflege bei Bezirksleitung und Revision, Statistik zusätzlich bei Regionalleitung.

## Datenschutz
Klasse 2 (Anmerkungen nennen Personen und Mängel, Fotos können Personen zeigen): nie auf dem Bus, nicht im Änderungsprotokoll. Bei `EmployeeDataErasureRequested` bleibt
der Check, Prüfer und Hochladende werden nicht mehr genannt. Namen in Freitexten werden dabei nicht entfernt.

## Unterschiede zur Vorlage
Daten im Portal statt nur im Browser; Prüfer ist die angemeldete Person (keine feste Namensliste); Filiale aus der Filialliste; kein Versand per Mailprogramm an eine feste
Adresse; kein Word- oder Excel-Export.

## Offen (`TODO(Entscheidung)`)
Aufbewahrungsfrist der Checks und Fotos, Mitteilung bei abgeschlossenem Check (an wen), ob die kombinierte Filiale auch die Beratungspunkte (Vaping) bekommen soll
(Vorlage: nein), Excel/Word-Export, Verfolgung der Maßnahmen, pflegbare Kennzahlen.
