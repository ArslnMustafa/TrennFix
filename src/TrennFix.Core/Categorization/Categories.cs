namespace TrennFix.Core.Categorization;

public static class Categories
{
    public const string Uncategorized = "Nicht kategorisiert";
    public const string WithoutPositions = "Ohne Positionsdetails";

    /// <summary>Default list, grouped by material. Editable in the settings.</summary>
    public static readonly IReadOnlyList<string> Default =
    [
        "Holz & Holzwerkstoffe",
        "Metall & Stahl",
        "Befestigungstechnik (Schrauben, Dübel, Nägel)",
        "Elektromaterial",
        "Sanitär & Heizung",
        "Baustoffe (Zement, Mörtel, Beton, Steine, Gips)",
        "Dämmstoffe",
        "Farben, Lacke & Klebstoffe",
        "Fliesen & Bodenbeläge",
        "Kunststoff, Folien & Abdichtung",
        "Glas",
        "Werkzeug & Maschinen",
        "Verbrauchsmaterial (Schleifmittel, Klebeband, Silikon)",
        "Arbeitsschutz & Arbeitskleidung",
        "Kraftstoff & Fahrzeug",
        "Büro & IT",
        "Reinigung & Hygiene",
        "Miete, Entsorgung & Dienstleistung",
        "Transport & Versand",
        "Lebensmittel & Bewirtung",
        "Sonstiges",
    ];
}

public sealed record CategorizeItem(int Id, string Description, string? Unit, string Supplier);

/// <summary>Assigns one of the given categories to each product description.</summary>
public interface ICategorizer
{
    /// <summary>Stored with the result: "ai" or "rule".</summary>
    string Source { get; }

    /// <returns>Category per item id; items the categorizer could not assign are missing.</returns>
    Task<Dictionary<int, string>> CategorizeAsync(
        IReadOnlyList<CategorizeItem> items,
        IReadOnlyList<string> categories,
        IReadOnlyList<(string Description, string Category)> examples,
        CancellationToken ct);
}
