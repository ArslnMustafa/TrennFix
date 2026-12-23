using ClosedXML.Excel;

namespace TrennFix.Core.Categorization;

/// <summary>
/// Excel file to categorise products outside the program – by hand, or by sending it to Claude in the chat
/// (no API key needed) – and to read the result back.
///
/// Sheet "Produkte": one row per product; column "Kategorie" is filled in (drop-down from sheet "Kategorien").
/// The hidden column "Schlüssel" links the row back to the products in TrennFix.
/// </summary>
public static class CategoryExchange
{
    public sealed record Row(string Product, string? Category, string? PreviousCategory, IReadOnlyList<string> DescKeys);

    private const string ProductSheet = "Produkte";
    private const string CategorySheet = "Kategorien";
    private const int ColNr = 1, ColProduct = 2, ColUnit = 3, ColSuppliers = 4, ColSpellings = 5, ColPurchases = 6,
        ColCategory = 7, ColPrevious = 8, ColSource = 9, ColKeys = 10;

    public static void Export(IReadOnlyList<CategoryItem> items, IReadOnlyList<string> categories, string path)
    {
        using var wb = new XLWorkbook();

        var help = wb.AddWorksheet("Anleitung");
        string[] lines =
        [
            "Kategorien für TrennFix",
            "",
            "Bitte im Blatt \"Produkte\" für jede Zeile in Spalte G (\"Kategorie\") genau eine Kategorie aus dem Blatt \"Kategorien\" eintragen.",
            "Die Kategorien sind nach Material gebildet. Entscheidend ist das Material bzw. der Zweck des Artikels, nicht der Lieferant.",
            "Wenn nichts passt: \"Sonstiges\". Bereits ausgefüllte Kategorien dürfen geändert werden.",
            "Spalte J (\"Schlüssel\") bitte nicht verändern – damit ordnet TrennFix die Zeile beim Import wieder zu.",
            "",
            "Danach in TrennFix: Ausgabenanalyse → \"Kategorien importieren\".",
        ];
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        help.Column(1).Width = 130;

        var cats = wb.AddWorksheet(CategorySheet);
        cats.Cell(1, 1).Value = "Kategorie";
        cats.Cell(1, 1).Style.Font.SetBold();
        for (var i = 0; i < categories.Count; i++) cats.Cell(i + 2, 1).Value = categories[i];
        cats.Column(1).Width = 55;

        var ws = wb.AddWorksheet(ProductSheet);
        string[] headers = ["Nr", "Produkt", "Einheit", "Lieferant(en)", "Weitere Schreibweisen", "Käufe", "Kategorie", "Bisher", "Quelle", "Schlüssel"];
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        var row = 2;
        foreach (var item in items)
        {
            ws.Cell(row, ColNr).Value = row - 1;
            ws.Cell(row, ColProduct).Value = item.Name;
            ws.Cell(row, ColUnit).Value = item.Unit ?? "";
            ws.Cell(row, ColSuppliers).Value = item.Suppliers;
            ws.Cell(row, ColSpellings).Value = string.Join(" | ", item.OtherSpellings);
            ws.Cell(row, ColPurchases).Value = item.Purchases;
            ws.Cell(row, ColCategory).Value = item.Category ?? "";
            ws.Cell(row, ColPrevious).Value = item.Category ?? "";
            ws.Cell(row, ColSource).Value = item.Source switch
            {
                Storage.CategorySources.Manual => "von Hand",
                Storage.CategorySources.Ai => "KI",
                Storage.CategorySources.Rule => "Stichwort",
                _ => "",
            };
            ws.Cell(row, ColKeys).Value = string.Join(" | ", item.DescKeys);
            row++;
        }

        var last = Math.Max(row - 1, 2);
        var table = ws.Range(1, 1, last, headers.Length).CreateTable("Produkte");
        table.Theme = XLTableTheme.TableStyleLight9;
        ws.Range(2, ColCategory, last, ColCategory).Style.Fill.SetBackgroundColor(XLColor.FromHtml("#FFF4CE"));
        ws.Range(2, ColCategory, last, ColCategory).CreateDataValidation()
            .List(cats.Range(2, 1, Math.Max(categories.Count + 1, 2), 1), true);
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(row, 300), 6, 60);
        ws.Column(ColCategory).Width = 45;
        ws.Column(ColKeys).Hide();
        ws.SetTabActive();
        wb.SaveAs(path);
    }

    public static List<Row> Read(string path)
    {
        using var wb = new XLWorkbook(path);
        if (!wb.TryGetWorksheet(ProductSheet, out var ws))
            throw new InvalidOperationException($"Die Datei enthält kein Blatt \"{ProductSheet}\" – bitte eine von TrennFix exportierte Datei verwenden.");

        // find columns by header name (the file may have been rearranged)
        var header = ws.Row(1).CellsUsed().ToDictionary(c => c.GetString().Trim(), c => c.Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);
        int Col(string name, int fallback) => header.TryGetValue(name, out var c) ? c : fallback;
        int product = Col("Produkt", ColProduct), category = Col("Kategorie", ColCategory),
            previous = Col("Bisher", ColPrevious), keys = Col("Schlüssel", ColKeys);

        var rows = new List<Row>();
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= lastRow; r++)
        {
            var keyText = ws.Cell(r, keys).GetString();
            var descKeys = keyText.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (descKeys.Count == 0) continue;
            rows.Add(new Row(ws.Cell(r, product).GetString(), ws.Cell(r, category).GetString(), ws.Cell(r, previous).GetString(), descKeys));
        }
        return rows;
    }
}
