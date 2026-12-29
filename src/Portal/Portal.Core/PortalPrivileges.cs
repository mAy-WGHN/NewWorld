namespace Portal.Core;

/// <summary>
/// Privileges of the Portal API, registered with Access (decision 13). Creating a report is public (colleagues without a login report problems), so it
/// has no privilege. Reports and statistics are scopable by store ("one store is enough": a report that touches several stores is seen by everybody
/// who reaches one of them); the FAQ is for everybody to read, only its administration needs privileges.
/// </summary>
public static class PortalPrivileges
{
    public const string AppKey = "portal";

    public const string FaqRead = "faq:read";
    public const string FaqCreate = "faq:create";
    public const string FaqUpdate = "faq:update";
    public const string FaqDelete = "faq:delete";

    public const string ReportRead = "report:read";
    public const string ReportUpdate = "report:update";
    public const string ReportDelete = "report:delete";

    /// <summary>Who is told about new reports of which category (maintained by the administration; not scopable).</summary>
    public const string ReportManageRecipients = "report:manage-recipients";

    public const string StatisticRead = "statistic:read";

    public const string StatisticReadVirus = "statistic:read-virus";

    /// <summary>Berichtsheft (decision 49): the weekly report of the store manager. Where regional and district leaders look comes from the hierarchy of the Berichtsheft.</summary>
    public const string LogbookWrite = "logbook:write";

    public const string LogbookReview = "logbook:review";
    public const string LogbookManageTemplate = "logbook:manage-template";
    public const string LogbookManageStructure = "logbook:manage-structure";
    public const string LogbookManageReminders = "logbook:manage-reminders";

    public const string LogbookReadEvaluation = "logbook:read-evaluation";

    /// <summary>Kassenregister (Filialbetrieb): the seals of the cash registers of the stores. Scopable by store.</summary>
    public const string CashRegisterRead = "cashregister:read";

    public const string CashRegisterRecord = "cashregister:record";

    /// <summary>Filialen verwalten (decision 66): the cash registers and key boxes of a store (master data, not from BC). Scopable by store.</summary>
    public const string StoreRegisterManage = "storeregister:manage";

    /// <summary>Digital keys (decision 67): everybody hands over and confirms their own keys; the privilege to read shows who holds which key (scopable by store). Maintaining the keys needs <see cref="StoreRegisterManage"/>.</summary>
    public const string StoreKeyHandoverOwn = "storekey:handover-own";

    public const string StoreKeyRead = "storekey:read";

    public const string CashRegisterReadStatistics = "cashregister:read-statistics";
    public const string CashRegisterManageReminders = "cashregister:manage-reminders";

    /// <summary>Wechselgeld-Bestandsabfrage (decision 58): the daily count of the change money of a store.</summary>
    public const string ChangeCountSubmit = "changecount:submit";

    public const string ChangeCountSubmitOwn = "changecount:submit-own";

    public const string ChangeCountRead = "changecount:read";
    public const string ChangeCountReceiveAlerts = "changecount:receive-alerts";

    /// <summary>Losbestand (decision 64): the daily lottery stock of a store, same mechanics as the change money count.</summary>
    public const string LotteryStockSubmit = "lotterystock:submit";

    public const string LotteryStockSubmitOwn = "lotterystock:submit-own";
    public const string LotteryStockRead = "lotterystock:read";

    /// <summary>Geldzählung (decision 65): the daily count of the euro banknotes of a store, same mechanics as the change money count.</summary>
    public const string MoneyCountSubmit = "moneycount:submit";

    public const string MoneyCountSubmitOwn = "moneycount:submit-own";
    public const string MoneyCountRead = "moneycount:read";

    /// <summary>Ladenschluss-Wizard (docs/ladenschluss.md): everybody carries out the closing of a store for now; the Head Office maintains the modules and shows them per store.</summary>
    public const string ClosingRunOwn = "closing:run-own";

    public const string ClosingManageModules = "closing:manage-modules";

    /// <summary>Statistics of the closing wizard and the signatures of the closings (scopable by store; the leaders of a district always see their stores).</summary>
    public const string ClosingReadStatistics = "closing:read-statistics";

    /// <summary>Quiz of the departments (decision 51). The rights to maintain the questions of one segment are made per segment (<c>quiz-&lt;segment&gt;:manage</c>) and registered with Access when segments are added.</summary>
    public const string QuizTake = "quiz:take-own";

    public const string QuizAssign = "quiz:assign";
    public const string QuizReadScores = "quiz:read-scores";
    public const string QuizReadStatus = "quiz:read-status";
    public const string QuizShareFailures = "quiz:share-failures";
    public const string QuizManageSettings = "quiz:manage-settings";

    /// <summary>Which areas of the portal are hidden for everybody (for example because their content is not ready yet).</summary>
    /// <summary>Links to the OneDrive folders of the stores. Everybody sees the folder of their own main store without a privilege; leaders (district, region) see all; the privilege adds stores (or all, without a limit).</summary>
    public const string StoreFolderRead = "storefolder:read";
    public const string StoreFolderManage = "storefolder:manage";

    /// <summary>On- and offboarding lists (decision 53): the templates and the groups are maintained by those who hold the first privilege; the second sees the lists of the people in its reach and can complete points.</summary>
    public const string ChecklistManageTemplates = "checklist:manage-templates";
    public const string ChecklistReadAll = "checklist:read-all";

    /// <summary>Office hours (decision 54): everybody may ask for an appointment; the department administration (departments, roles, topics) is a privilege of its own. Who offers and answers follows the role of the department.</summary>
    public const string OfficeHoursRequestOwn = "officehours:request-own";
    public const string OfficeHoursManage = "officehours:manage";

    /// <summary>Kurier (decision 55): news for the day, the week and the month. Everybody reads; the Head Office writes (own posts); the manager changes and deletes all.</summary>
    public const string NewsReadOwn = "news:read-own";

    public const string NewsWrite = "news:write";
    public const string NewsManage = "news:manage";

    /// <summary>The statistic of the courier: who confirmed the important posts and who has not.</summary>
    public const string NewsReadStatistics = "news:read-statistics";

    /// <summary>Trainings (decision 56): additional quizzes of the Head Office with a PDF. Everybody takes their own; the roles of the Head Office create trainings and maintain those of their own role; the administrator maintains all.</summary>
    public const string TrainingTake = "training:take-own";

    public const string TrainingCreate = "training:create";

    public const string TrainingReadResults = "training:read-results";
    public const string TrainingManageAll = "training:manage-all";

    /// <summary>Monthly IT security check of the Head Office (decision 57): the people who take part confirm once a month; the IT sees everybody, handles what needs attention and exports the report.</summary>
    public const string ItCheckSubmit = "itcheck:submit";

    public const string ItCheckManage = "itcheck:manage";

    public const string ItCheckReadReport = "itcheck:read-report";

    /// <summary>Spesenabrechnung (decision 68): only people who travel for the company (not in the role "Public User"); the lists (kinds of expense, currencies) are maintained by the Head Office.</summary>
    public const string ExpenseSubmit = "expense:submit";

    public const string ExpenseManageLists = "expense:manage-lists";

    /// <summary>The statistic of the expense statements for the finance and payroll accounting: every month of every person, as PDF and Excel (not scopable).</summary>
    public const string ExpenseReadStatistics = "expense:read-statistics";

    /// <summary>Filialcheck (decision 70): the visit of a store with its checklist. Both scopable by store.</summary>
    public const string StoreCheckSubmit = "storecheck:submit";

    public const string StoreCheckRead = "storecheck:read";

    /// <summary>The points of the Filialcheck (not scopable) and its statistics (scopable by store).</summary>
    public const string StoreCheckManageTemplate = "storecheck:manage-template";

    public const string StoreCheckReadStatistics = "storecheck:read-statistics";

    public const string NavigationManage = "navigation:manage";

    public const string AuditRead = "portal-audit:read";
    public const string AuditReadValues = "portal-audit:read-values";

    /// <summary>The privileges with what they allow in plain words (German, shown in Access when roles are put together).</summary>
    public static readonly IReadOnlyList<(string Key, bool Scopable, string Description)> Catalog =
    [
        (FaqRead, false, "Archivierte FAQ-Einträge und alle hochgeladenen FAQ-Bilder ansehen (die aktiven Einträge sieht jeder)."),
        (FaqCreate, false, "FAQ-Einträge anlegen und Bilder für FAQ-Antworten hochladen."),
        (FaqUpdate, false, "FAQ-Einträge ändern, archivieren und ihre Reihenfolge festlegen."),
        (FaqDelete, false, "FAQ-Einträge und nicht mehr verwendete FAQ-Bilder endgültig löschen."),
        (ReportRead, true, "Meldungen (Probleme, Diebstahl, Vorschläge …) ansehen, die mindestens eine der Filialen betreffen, für die das Recht gilt, einschließlich der archivierten."),
        (ReportUpdate, true, "Meldungen bearbeiten: Status, Kommentar, Zuordnung zu Filialen und zu einer übergeordneten Meldung. Nur für Meldungen aus dem eigenen Bereich."),
        (ReportDelete, true, "Meldungen archivieren (ausblenden) und die Verknüpfung zur übergeordneten Meldung lösen. Nur für Meldungen aus dem eigenen Bereich."),
        (ReportManageRecipients, false, "Festlegen, wer bei neuen Meldungen welcher Kategorie benachrichtigt wird (z. B. Revisor bei Diebstahl, IT bei Fehlern und Viren)."),
        (StatisticRead, true, "Statistiken zu Meldungen ansehen (je Monat, Kategorie, Filiale, Personalnummer), begrenzt auf die Filialen, für die das Recht gilt."),
        (StatisticReadVirus, false, "Meldungen der Kategorie „Virus“ in den Statistiken mitzählen und sehen. Ohne dieses Recht zählen Viren-Meldungen in keiner Statistik mit (zusätzlich zu „Statistiken ansehen“)."),
        (LogbookWrite, true, "Den Wochenbericht (Berichtsheft) der eigenen Filiale ausfüllen, abgeben und nachbereiten (Filialleitung). Gilt für die Filialen, für die das Recht vergeben ist."),
        (LogbookReview, false, "Wochenberichte der eigenen Region oder des eigenen Bezirks lesen, beantworten, intern kommentieren, Stand setzen, Filialleitungen erinnern und an die Bezirksleitung eskalieren (Regional- und Bezirksleitung). Welche Filialen, ergibt sich aus der Hierarchie im Berichtsheft."),
        (LogbookManageTemplate, false, "Die Vorlage des Wochenberichts pflegen: Abschnitte mit Einzelauswahl, Mehrfachauswahl oder Freitext (Bezirksleitung)."),
        (LogbookManageStructure, false, "Die Hierarchie des Berichtsheftes pflegen: Bezirke, Regionen, Regional- und Bezirksleitungen und die Zuordnung der Filialen."),
        (LogbookManageReminders, false, "Die automatische Erinnerung an den Wochenbericht pflegen: ein oder aus, Fälligkeit, Zeitpunkte und Höchstzahl (der Text der Erinnerung läuft über die Textpflege der Personalabteilung)."),
        (LogbookReadEvaluation, false, "Die Auswertung des Berichtsheftes im Bereich „Statistik“ ansehen (pünktlich abgegeben, Bewertungen, eskaliert, erledigt je Filiale, Region und Bezirk). Welche Filialen, ergibt sich aus der Hierarchie des Berichtsheftes und aus dem Recht zum Ausfüllen."),
        (CashRegisterRead, true, "Das Kassenregister ansehen: die Kassen der Filialen mit Versiegelung, letzter Erfassung und die Filialhistorie, begrenzt auf die Filialen, für die das Recht gilt."),
        (CashRegisterRecord, true, "Das Siegel einer Kasse oder eines Schlüsselbehälters anbringen, erneuern und das Siegel aufheben (die Kasse als nicht versiegelt vermerken), begrenzt auf die Filialen, für die das Recht gilt."),
        (CashRegisterReadStatistics, true, "Die Statistik des Kassenregisters im Bereich „Statistik“ ansehen: je Filiale versiegelte und nicht versiegelte Kassen, seit wann Kassen nicht versiegelt sind, und wie oft im Monat Siegel angebracht oder aufgehoben wurden, begrenzt auf die Filialen, für die das Recht gilt (Bezirksleitungen sehen immer ihren Bezirk)."),
        (StoreRegisterManage, true, "Unter „Verwalten“ pflegen, welche Kassen (mit Namen) und welchen Schlüsselbehälter eine Filiale hat und welche digitalen Schlüssel (mit Besitzer): anlegen, umbenennen, deaktivieren und den Besitzer eines Schlüssels festlegen, begrenzt auf die Filialen, für die das Recht gilt. Siegel, Wechselgeld und Geldzählung richten sich danach."),
        (StoreKeyHandoverOwn, false, "Die eigenen digitalen Schlüssel der Filiale ansehen, einen Schlüssel zusammen mit dem echten Schlüssel an eine andere Person übergeben, eine eigene Übergabe zurücknehmen und den Erhalt eines übergebenen Schlüssels bestätigen oder ablehnen (Rolle „Public User“)."),
        (StoreKeyRead, true, "Ansehen, wer welchen Schlüssel einer Filiale gerade hat, und die Übergaben eines Schlüssels nachverfolgen, begrenzt auf die Filialen, für die das Recht gilt."),
        (CashRegisterManageReminders, false, "Die tägliche Erinnerung an nicht versiegelte Kassen pflegen: ein oder aus und die Uhrzeit (Bezirksleitungen werden immer erinnert; der Text läuft über die Textpflege der Personalabteilung)."),
        (ChangeCountSubmit, true, "Die tägliche Wechselgeld-Bestandsabfrage der eigenen Filiale ausfüllen (Anzahl der Rollen je Münzwert und sonstiges Bargeld), begrenzt auf die Filialen, für die das Recht gilt. Die abgegebenen Werte und frühere Zählungen sieht man damit nicht."),
        (ChangeCountSubmitOwn, false, "Die tägliche Wechselgeld-Bestandsabfrage der eigenen Hauptfiliale ausfüllen (Rolle „Public User“: jede Person einer Filiale). Die abgegebenen Werte und frühere Zählungen sieht man damit nicht."),
        (ChangeCountRead, true, "Die Wechselgeld-Bestandsabfragen ansehen: Zählungen der Filialen im Verlauf mit den Abweichungen zum Vortag, begrenzt auf die Filialen, für die das Recht gilt (Bezirksleitungen sehen immer die Filialen ihres Bezirks)."),
        (ChangeCountReceiveAlerts, false, "Bei einer Abweichung in der Wechselgeld-Bestandsabfrage einer Filiale benachrichtigt werden (Revision und Finanzbuchhaltung; Bezirksleitungen werden immer benachrichtigt)."),
        (LotteryStockSubmit, true, "Den täglichen Losbestand der Filiale ausfüllen (Lose je Spiel, Terminal-Verkäufe, Kassenbestand Lotto), begrenzt auf die Filialen, für die das Recht gilt. Frühere Zählungen sieht man damit nicht."),
        (LotteryStockSubmitOwn, false, "Den täglichen Losbestand der eigenen Hauptfiliale ausfüllen (Rolle „Public User“: jede Person einer Filiale). Frühere Zählungen sieht man damit nicht."),
        (MoneyCountSubmit, true, "Die tägliche Geldzählung der Filiale ausfüllen (Anzahl der Scheine je Nennwert), begrenzt auf die Filialen, für die das Recht gilt. Frühere Zählungen sieht man damit nicht."),
        (MoneyCountSubmitOwn, false, "Die tägliche Geldzählung der eigenen Hauptfiliale ausfüllen (Rolle „Public User“: jede Person einer Filiale). Frühere Zählungen sieht man damit nicht."),
        (MoneyCountRead, true, "Die Geldzählungen ansehen: Zählungen der Filialen im Verlauf, begrenzt auf die Filialen, für die das Recht gilt (Bezirksleitungen sehen immer die Filialen ihres Bezirks)."),
        (LotteryStockRead, true, "Die Losbestände ansehen: Zählungen der Filialen im Verlauf, begrenzt auf die Filialen, für die das Recht gilt (Bezirksleitungen sehen immer die Filialen ihres Bezirks)."),
        (ClosingRunOwn, false, "Den Ladenschluss einer Filiale durchführen: die Module der Filiale (Checklisten und eingebettete Formulare wie das Wechselgeld) Schritt für Schritt abarbeiten und abschließen (Rolle „Public User“; die Einschränkung auf anwesende Personen folgt)."),
        (ClosingReadStatistics, true, "Die Statistik des Ladenschlusses im Bereich „Statistik“ ansehen (wie viele Filialen ihn gemacht, nur angefangen oder ausgelassen haben, je Tag und je Filiale) und die Unterschriften der Ladenschlüsse öffnen, begrenzt auf die Filialen, für die das Recht gilt (Bezirksleitungen sehen immer ihren Bezirk)."),
        (ClosingManageModules, false, "Die Module des Ladenschlusses pflegen (Checklisten mit Punkten, eingebettete Formulare, Reihenfolge) und je Filiale ein- oder ausblenden. Alle eingeblendeten Module sind für die Filiale Pflicht (Head Office)."),
        (QuizTake, false,"Das eigene Quiz absolvieren, die eigene Auswertung mit den richtigen Antworten ansehen und Einspruch einlegen."),
        (QuizAssign, true, "Das ganze Quiz für einzelne Personen anstoßen (zum Beispiel wenn jemand wiederholt dasselbe falsch macht), begrenzt auf die Filialen und Personen, für die das Recht gilt."),
        (QuizReadScores, true, "Die Punktzahlen des Quiz (gesamt und je Segment, ohne die Fragen) der Mitarbeitenden ansehen, begrenzt auf die Filialen und Personen, für die das Recht gilt."),
        (QuizReadStatus, true, "Nur sehen, ob jemand das Quiz noch machen muss, überfällig ist oder fertig ist (ohne Punktzahlen), begrenzt auf die Filialen, für die das Recht gilt."),
        (QuizShareFailures, true, "Einer Filialleitung zeigen, in welchen Segmenten eine Person beim Quiz durchgefallen ist. Nur für Segmente, deren Fragen man selbst pflegt."),
        (QuizManageSettings, false, "Das Quiz einstellen: Segmente anlegen und deaktivieren, Abstand der Auffrischung, Fristen, Erinnerungen und Einspruchsfrist."),
        (StoreFolderRead, true, "Die Filialordner (Links nach OneDrive/SharePoint) ansehen und öffnen: ohne Begrenzung alle Filialen, sonst die Filialen, für die das Recht gilt. Die eigene Hauptfiliale sieht jede Person ohne dieses Recht, Bezirks- und Regionalleitungen sehen alle."),
        (StoreFolderManage, true, "Die Links zu den Filialordnern pflegen (eintragen, ändern, entfernen), begrenzt auf die Filialen, für die das Recht gilt. Wer den Ordner dann bearbeiten darf, bestimmt die Freigabe in OneDrive."),
        (ChecklistManageTemplates, false, "Die Vorlagen für das Onboarding und das Offboarding pflegen (Punkte, Fristen, Verantwortliche), die Gruppen der Verantwortlichen und den Start der automatischen Listen einstellen."),
        (ChecklistReadAll, true, "Die Onboarding- und Offboarding-Listen der Mitarbeitenden ansehen, Listen von Hand starten und Punkte abhaken oder wieder öffnen, begrenzt auf die Filialen, für die das Recht gilt."),
        (OfficeHoursRequestOwn, false, "Bei Abteilungen des Head Office einen Sprechstundentermin anfragen (telefonisch), die eigenen Anfragen ansehen und bis 24 Stunden vorher stornieren."),
        (NewsReadOwn, false, "Den Kurier lesen: die freigegebenen Beiträge des Tages, der Woche und des Monats, und sie als gelesen markieren."),
        (NewsWrite, false, "Beiträge für den Kurier schreiben, die eigenen ändern, an alle freigeben, zurückziehen und löschen."),
        (NewsManage, false, "Alle Beiträge des Kurier ändern, zurückziehen und löschen, auch die von anderen."),
        (NewsReadStatistics, false, "Die Statistik des Kurier im Bereich „Statistik“ ansehen: bei wichtigen Beiträgen, wer „Verstanden“ gedrückt hat und wer noch nicht (mit Name, Personalnummer und Filiale)."),
        (TrainingTake, false, "Die eigenen Schulungen ansehen, die Unterlage (PDF) als gelesen bestätigen und das Quiz der Schulung machen."),
        (TrainingReadResults, false, "Die Statistik der Schulungen im Bereich „Statistik“ ansehen (je Schulung zugewiesen, erledigt, offen, überfällig) und den Nachweis als Datei laden, für die Schulungen der eigenen Rollen (alle Schulungen mit „Alle Schulungen verwalten“)."),
        (TrainingCreate, false, "Schulungen (zusätzliche Quizze mit PDF) anlegen und die Schulungen der eigenen verantwortlichen Rolle pflegen: Fragen, Unterlage, Einstellungen, Zuweisung und Ergebnisse."),
        (TrainingManageAll, false, "Alle Schulungen pflegen, auch die anderer Rollen (Verwaltung)."),
        (StoreCheckSubmit, true, "Filialchecks durchführen: einen Filialbesuch mit Checkliste, Fotos und Maßnahmen anlegen, als Entwurf bearbeiten und abschließen, für die Filialen, für die das Recht gilt. Die eigenen Checks sieht man damit immer."),
        (StoreCheckRead, true, "Die abgeschlossenen Filialchecks aller Prüfer mit Anmerkungen, Fotos und Maßnahmen ansehen, begrenzt auf die Filialen, für die das Recht gilt. Entwürfe sieht nur, wer sie angelegt hat."),
        (StoreCheckManageTemplate, false, "Unter „Verwalten“ die Prüfpunkte des Filialchecks pflegen: Abschnitte und Punkte anlegen, umformulieren, sortieren und entfernen und festlegen, wo Fotos möglich sind. Änderungen gelten für neu begonnene Checks."),
        (StoreCheckReadStatistics, true, "Die Statistik des Filialchecks im Bereich „Statistik“ ansehen: Besuche und Erfüllung je Filiale, Monat, Abschnitt und Prüfpunkt, begrenzt auf die Filialen, für die das Recht gilt. Anmerkungen, Fotos und Prüfer sieht man damit nicht."),
        (ItCheckReadReport, false, "Die Statistik des IT-Sicherheitschecks im Bereich „Statistik“ ansehen (wer hat bestätigt, wer fehlt, wie viele brauchen Aufmerksamkeit) und den Monatsbericht als PDF laden. Ergebnisse, Notizen und Screenshots einzelner Personen sieht man damit nicht."),
        (ItCheckSubmit, false, "Den monatlichen IT-Sicherheitscheck bestätigen (Virenscan und Updates durchgeführt, ob etwas aufgefallen ist), zwei Screenshots hochladen und den eigenen Verlauf sehen. Für die Rollen des Head Office."),
        (ItCheckManage, false, "Den IT-Sicherheitscheck verwalten: alle Bestätigungen und Screenshots sehen, Meldungen mit Aufmerksamkeit bearbeiten, Erinnerungen einstellen und den Monatsbericht als PDF exportieren (IT)."),
        (OfficeHoursManage, false, "Die Abteilungen der Sprechstunden anlegen und pflegen: Name, die Rolle, deren Inhaber die Sprechstunden anbieten und beantworten, und die Themenbereiche mit ihren Zuständigen."),
        (ExpenseSubmit, false, "Die eigene Spesenabrechnung führen: Ausgaben mit Datum, Beschreibung, Art, Betrag und Währung erfassen, die Monatsübersicht je Währung ansehen und als PDF exportieren. Für Personen, die unterwegs Auslagen haben (z. B. Springer, Bezirksleitung); jede Person sieht nur die eigenen Ausgaben."),
        (ExpenseManageLists, false, "Unter „Verwalten“ die Auswahllisten der Spesenabrechnung pflegen: die Arten der Ausgabe und die Währungen anlegen, umbenennen, aktivieren und deaktivieren."),
        (ExpenseReadStatistics, false, "Die Statistik der Spesenabrechnungen im Bereich „Statistik“ ansehen (Finanz- und Lohnbuchhaltung): je Monat alle Personen mit ihren Summen je Währung, und die Monatsabrechnung jeder Person als PDF und als Excel-Datei laden. Man sieht damit auch die Beschreibungen der Ausgaben aller Personen."),
        (NavigationManage, false, "Einstellen, welche Bereiche des Portals für alle ausgeblendet sind (zum Beispiel weil der Inhalt noch nicht fertig ist). Das blendet nur aus, die Rechte der Dienste bleiben unverändert."),
        (AuditRead, false, "Das Änderungsprotokoll des Portals ansehen: wann wer (Name, Personalnummer) was angelegt, geändert oder gelöscht hat."),
        (AuditReadValues, false, "Im Änderungsprotokoll des Portals zusätzlich die geänderten Werte ansehen (nur zusammen mit dem Recht, das Protokoll zu lesen)."),
    ];

    public static readonly IReadOnlyList<string> All = [.. Catalog.Select(c => c.Key)];
}
