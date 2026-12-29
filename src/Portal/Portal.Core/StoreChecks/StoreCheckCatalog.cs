namespace Portal.Core.StoreChecks;

public enum StoreCheckType
{
    Unknown = 0,
    Vaping = 1,
    Kiosk = 2,
    Mixed = 3,
}

/// <summary>Which store types see a section.</summary>
public enum StoreCheckScope
{
    All = 0,
    /// <summary>Kiosk and combined stores.</summary>
    Shop = 1,
    /// <summary>Samurai Vaping only.</summary>
    Vaping = 2,
}

public sealed record StoreCheckItem(string Key, string Text, bool Photo);

public sealed record StoreCheckSection(string Key, string Title, StoreCheckScope Scope, string? Hint, IReadOnlyList<StoreCheckItem> Items);

public sealed record StoreCheckFigureKind(string Key, string Label);

/// <summary>
/// The points the Filialcheck (decision 70) starts with, taken over from the former "Samurai Filialcheck" page: version 0 of the template, used until the points are
/// maintained under "Verwalten" (see <see cref="StoreCheckTemplate"/>). Item keys here are section key and position and must not change.
/// </summary>
public static class StoreCheckCatalog
{
    public const string SectionNotePrefix = "section:";

    public static readonly IReadOnlyList<StoreCheckSection> Sections =
    [
        Section("exterior", "Außenwirkung & erster Eindruck", StoreCheckScope.All, null, p => true,
            "Filiale von außen gut erkennbar",
            "Eingang, Fenster und Außenflächen sauber",
            "Öffnungszeiten aktuell und gut lesbar",
            "Schaufenster übersichtlich und gepflegt",
            "Veraltete Aushänge und beschädigte Werbemittel entfernt",
            "Eingang und Laufwege frei zugänglich"),
        Section("salesroom", "Verkaufsraum & Orientierung", StoreCheckScope.All, null, p => true,
            "Boden, Regale, Theke und Geräte sauber",
            "Beleuchtung und Raumtemperatur angenehm",
            "Sortimentsbereiche schnell auffindbar",
            "Preise eindeutig zugeordnet und gut lesbar",
            "Einrichtung gepflegt und funktionsfähig",
            "Kassenbereich ordentlich, keine privaten Gegenstände",
            "Keine Kartons oder Lieferungen in Kundenwegen"),
        Section("service", "Kundenkontakt & Service", StoreCheckScope.All, null, p => false,
            "Kunden werden wahrgenommen und freundlich begrüßt",
            "Bei erkennbarem Bedarf wird Hilfe angeboten",
            "Anliegen wird vor der Beratung erfragt",
            "Auskünfte verständlich, sachlich und ohne Kaufdruck",
            "Wartende Kunden werden kurz angesprochen",
            "Reklamationen werden lösungsorientiert bearbeitet",
            "Kunden werden freundlich verabschiedet",
            "Keine private Handynutzung oder internen Gespräche im Kundenkontakt"),
        Section("presentation", "Warenpräsentation", StoreCheckScope.Shop, "Für Getränke, Snacks, Kaffee und Presse.", p => true,
            "Häufig nachgefragte Getränke und Snacks gut sichtbar",
            "Regallücken zeitnah aufgefüllt",
            "Gekühlte Getränke ausreichend verfügbar",
            "Aktuelle Presseausgaben ordentlich präsentiert",
            "Passende Ergänzungen zusammen platziert, z. B. Kaffee und Gebäck",
            "Kassenzone mit wenigen passenden Impulsartikeln übersichtlich",
            "Saisonale Artikel rechtzeitig platziert",
            "Flächenanteil der Artikel passt zum Absatz"),
        Section("selling", "Aktiver Verkauf", StoreCheckScope.Shop, "Für Getränke, Snacks, Kaffee und Presse.", p => false,
            "Aktuelle Angebote und Preise für Getränke, Snacks und Kaffee bekannt",
            "Passende Ergänzungen freundlich angeboten",
            "Angebote konkret erklärt",
            "Alternativen für ausverkaufte Artikel angeboten",
            "Angebotskombinationen attraktiv und wirtschaftlich sinnvoll",
            "Häufig nachgefragte, fehlende Artikel dokumentiert",
            "Ein Nein wird ohne Überredungsversuche akzeptiert"),
        Section("stock", "Warenbestand & Wirtschaftlichkeit", StoreCheckScope.Shop, "Für Getränke, Snacks, Kaffee und Presse.", p => p is 1 or 3 or 4 or 5 or 6,
            "Wichtige Kioskartikel zu Stoßzeiten verfügbar",
            "Bestellmengen passen zum Absatz",
            "Mindesthaltbarkeit und Warenrotation kontrolliert",
            "Abschriften und Verderb dokumentiert und ausgewertet",
            "Überbestände und Langsamdreher erkannt",
            "Ausgezeichnete Preise stimmen mit Kassenpreisen überein",
            "Aktionen nach Ertrag und Abschriften bewertet"),
        Section("team", "Team & Organisation", StoreCheckScope.All, null, p => p is 4,
            "Besetzung passt zu den Stoßzeiten",
            "Zuständigkeiten für Auffüllen, Sauberkeit und Preispflege klar",
            "Aktuelle Filialaufgaben sind dem Team bekannt",
            "Kasse, Kartenzahlung und relevante Geräte funktionieren",
            "Wiederkehrende Zeitverluste erkannt",
            "Team nach Hindernissen im Kundenkontakt gefragt"),
        Section("advice", "Beratungsqualität & Produktsicherheit", StoreCheckScope.Vaping, "Sachliche Beratung, sichere Anwendung und verlässlicher Service.", p => false,
            "Kundenanliegen und Vorkenntnisse mit offenen Fragen geklärt",
            "Aktiv zugehört, Rückfragen ermöglicht und Anliegen zusammengefasst",
            "Produktinformationen verständlich und sachlich erklärt, ohne Kaufdruck oder verharmlosende Gesundheitsversprechen",
            "Bedienung, Befüllung, Reinigung und Wartung anhand der Herstellerangaben erklärt",
            "Sicheren Umgang mit Akkus, Laden und Aufbewahrung erläutert; beschädigte Akkus oder Geräte nicht weiterverwenden",
            "Bei Geräteproblemen eine nachvollziehbare Fehlerklärung durchgeführt und Grenzen der eigenen Auskunft beachtet",
            "Reklamationen und Sicherheitsmängel dokumentiert sowie zuständige Ansprechpartner und nächste Schritte genannt"),
        Section("revision", "Revision & Sicherheit", StoreCheckScope.All, null, p => true,
            "Feuerlöscher vorhanden, frei zugänglich und äußerlich unbeschädigt; Prüfkennzeichnung kontrolliert",
            "Verbandskasten vorhanden, zugänglich und vollständig; Verpackungen und Ablaufdaten kontrolliert",
            "Kassensiegel vorhanden und unbeschädigt; Siegelnummer mit interner Dokumentation abgeglichen",
            "Wechselgeld gezählt und mit dem vorgesehenen Sollbestand abgeglichen; Differenzen dokumentiert",
            "Notausgänge und Fluchtwege frei von Waren, Kartons und sonstigen Hindernissen",
            "Fluchtweg- und Notausgangskennzeichnung sichtbar und unbeschädigt",
            "Brandschutztüren frei beweglich und nicht durch Keile oder Gegenstände offengehalten",
            "Notfallkontakte und vorhandene Flucht- und Rettungspläne gut auffindbar und aktuell",
            "Kassenbestand und Kassenabschluss nachvollziehbar abgeglichen; Abweichungen dokumentiert",
            "Stornos, Retouren und Barauszahlungen mit Belegen und vorgesehenen Freigaben dokumentiert",
            "Bargeld und Wertbestände gemäß interner Vorgaben gesichert und nicht offen zugänglich",
            "Schlüssel und Zutrittsmittel sicher aufbewahrt; Ausgabe und Rückgabe nachvollziehbar dokumentiert",
            "Kabel, Stecker und Steckdosen ohne erkennbare Schäden; auffällige Geräte zur Klärung gemeldet",
            "Böden, Laufwege und Arbeitsbereiche ohne erkennbare Stolper- oder Rutschstellen",
            "Regale und Lagerstapel standsicher; schwere Waren sicher gelagert",
            "Leitern und Tritte äußerlich unbeschädigt und sicher abgestellt",
            "Bekannte Störungen an Sicherheits- oder Alarmtechnik dokumentiert und an zuständige Stelle gemeldet"),
    ];

    /// <summary>The figures of the kiosk range (optional).</summary>
    public static readonly IReadOnlyList<StoreCheckFigureKind> Figures =
    [
        new("revenue", "Umsatz (€)"),
        new("receipts", "Anzahl Bons"),
        new("receipt-value", "Bonwert (€)"),
        new("items-per-receipt", "Artikel je Bon"),
        new("gross-profit", "Rohertrag (€)"),
        new("write-offs", "Abschriften (€)"),
    ];

    public static IReadOnlyList<StoreCheckSection> SectionsFor(IReadOnlyList<StoreCheckSection> sections, StoreCheckType type) =>
        [.. sections.Where(s => s.Scope == StoreCheckScope.All || (s.Scope == StoreCheckScope.Vaping) == (type == StoreCheckType.Vaping))];

    public static bool HasFigures(StoreCheckType type) => type != StoreCheckType.Vaping;

    public static bool AllowsPhoto(IReadOnlyList<StoreCheckSection> sections, string key) =>
        key.StartsWith(SectionNotePrefix, StringComparison.Ordinal)
            ? sections.Any(s => s.Key == key[SectionNotePrefix.Length..])
            : sections.SelectMany(s => s.Items).Any(i => i.Key == key && i.Photo);

    // photo: which points (1-based) take photos
    private static StoreCheckSection Section(string key, string title, StoreCheckScope scope, string? hint, Func<int, bool> photo, params string[] texts) =>
        new(key, title, scope, hint, [.. texts.Select((t, i) => new StoreCheckItem($"{key}.{i + 1}", t, photo(i + 1)))]);
}
