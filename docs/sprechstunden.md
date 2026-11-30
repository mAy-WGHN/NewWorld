# Sprechstunden (Terminanfragen an Abteilungen des Head Office) – Konzept und Stand

Stand 2026-11-30. Konzept mit dem Projektverantwortlichen abgestimmt (Gespräch vom 2026-11-30), Umsetzung im Portal (`src/Portal`), ohne BC und ohne neue Nachricht.

## Entschieden

- **Anfrage, keine Buchung.** Mitarbeitende *fragen an*; der Status heißt *Angefragt*, bis eine zuständige Person *bestätigt*. Texte sagen ausdrücklich „noch keine Zusage“.
- **Abteilung** (zum Beispiel HR, Revision) = Anbieterstelle, **von der Verwaltung in der Webapp angelegt und mit einer Access-Rolle verknüpft** (Rollenverknüpfung wie bei den Gruppen der On-/Offboarding-Listen, Kopie der Rollen aus `PermissionsChanged`). Wer die Rolle hat, gehört zum Team.
- **Themenbereich** je Abteilung (optional; ohne Themen gibt es „Allgemein“). Je Thema können **Zuständige** (Teilmenge des Teams) gesetzt werden, sonst das ganze Team.
- **Anfragen gehören der Abteilung beziehungsweise den Zuständigen des Themas, bestätigte Termine der Person**, die bestätigt hat. Das Team sieht bestätigte Termine („bestätigt von …“), Anfragen und „Außer Haus“. Mehrere Anfragen für denselben Termin sind möglich; mit der ersten Bestätigung sind die anderen „vergeben“ (Hinweis an die Anfragenden).
- **Alle** Mitarbeitenden dürfen anfragen (Recht `officehours:request-own`, Rolle „Public User“). Das Team entscheidet (bestätigen oder ablehnen mit Begründung).
- **Notiz zum Anliegen und Rückrufnummer sind Pflicht** und nur für das angefragte Team (Zuständige) und die anfragende Person sichtbar (Klasse 2), nie in Mitteilungen.
- **Nur telefonisch** (kein „vor Ort“); die Oberfläche sagt den Mitarbeitenden, dass der Termin telefonisch ist.
- **Stornieren** bis 24 Stunden vorher (Mitarbeitende); wer nicht erscheint, hat keine Folgen. Das Team kann jederzeit absagen.
- **Regelwerk wie im Google Kalender** (eigene kleine Umsetzung, kein neues Paket): einmalig, täglich, wöchentlich (jede n-te Woche, Wochentage), monatlich (am n-ten Tag, am n-ten Wochentag, am letzten Tag), Ende nie / bis Datum / nach n Terminen; Zeit in Berlin.
- **Außer Haus** (Person, Zeitraum, optional **je Themenbereich**) nimmt die Person aus der Zuständigkeit; sind alle Zuständigen außer Haus, entfallen die Termine in dem Zeitraum, die Regel bleibt. Einzelne Termine lassen sich zusätzlich absagen. Das Team sieht „Außer Haus“.
- **Kalenderübernahme** per Knopf: Link zu Outlook im Web (Teams-Kalender) und Datei (.ics); keine Anmeldung des Portals bei Microsoft. Direkter Eintrag über Microsoft Graph wäre ein neuer Entra-Zugriff (Entscheidung 18) und ist **nicht** beschlossen.
- **Das ganze Team sieht den Teamkalender**, auch wer welchen Termin bestätigt hat. Die **Rückrufnummer geben die Anfragenden selbst an** (Pflicht).
- **Spätestens 48 Stunden vor dem Termin** geht eine Mitteilung ans Team, wenn eine Anfrage noch nicht beantwortet ist. Anfragende bekommen eine **Info bei Bestätigung und bei Ablehnung** (und wenn der Termin vergeben ist oder entfällt).
- **Kein Gegenvorschlag** (auch nicht später).
- Erinnerung am Vortag (ohne Inhalt) an Anfragende und Bestätigende; Aufbewahrung 90 Tage nach dem Termin (einstellbar später); Löschung bei `EmployeeDataErasureRequested`.

## Phasen

1. **Kern** (dieses Dokument, Stand unten).
2. Automatik über Abwesenheiten (neutralisiertes `EmployeeAvailabilityChanged`), Auswertung.
3. Direkter Teams-Eintrag per Graph (nur nach Entscheidung).

## Stand

Gebaut (2026-11-30): Backend (Abteilungen je Rolle, Themen mit Personen, Regeln mit Wiederholung, „Außer Haus“, Anfragen, Benachrichtigungen, Kalenderdatei und Outlook-Link, Aufbewahrung 90 Tage) und Oberfläche („Sprechstunden“ unter Erledigen, „Sprechstunden-Abteilungen“ in der Verwaltung).
Ergänzt (2026-11-30): Das Anfragen läuft über eine Monatsansicht (Tage mit freien Terminen markiert, Tag antippen, Zeit wählen; höchstens 60 Tage im Voraus). Das Team pflegt seine Sprechstunden ebenfalls im Monatskalender (Tage mit Sprechstunde, offenen Anfragen und entfallenden Terminen; neue Sprechstunde an einem Tag anlegen, einen Tag absagen oder wieder anbieten, Wiederholung bearbeiten oder entfernen; Endpunkt `GET /api/office-hours/team/{id}/occurrences`). Bestätigte Termine stehen bei „Meine nächsten Termine“ auf der Startseite, für die anfragende und die bestätigende Person (`GET /api/office-hours/upcoming`, ohne Recht, nur die eigenen).
Der Teamkalender ist ebenfalls eine Monatsansicht (bestätigte und offene Anfragen, „Außer Haus“; Tag antippen für Einzelheiten). Eine Anfrage lässt sich ohne Begründung ablehnen (der Grund ist freiwillig).
Rollen, die (fast) alle haben („Public User“, „Former Employee“), kann die Verwaltung keiner Abteilung zuordnen (422); sie stehen in der Auswahl nicht zur Verfügung, sonst wären alle Mitarbeitenden das Team. In der Rollenvorschau der Verwaltung („Ansicht als Rolle“) erscheinen die Team-Reiter nicht, weil das Team an den echten Rollen hängt.
Nicht gebaut: automatische Verfügbarkeit aus Abwesenheiten, direkter Eintrag in den Teams-Kalender über Graph, Hinweis auf offene Anfragen in Navigation und Startseite.
