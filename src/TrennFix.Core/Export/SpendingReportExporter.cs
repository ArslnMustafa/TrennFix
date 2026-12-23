using ClosedXML.Excel;
using TrennFix.Core.Categorization;

namespace TrennFix.Core.Export;

/// <summary>
/// "Ausgabenanalyse": where the money went – per category, worker, supplier and month, plus the price
/// comparison and every single position, as one Excel file.
/// </summary>
public static class SpendingReportExporter
{
    private const string Red = "#B3261E";
    private const string Green = "#1B6E20";
    private const string Accent = "#1F6FB2";
    private const string MoneyFormat = "#,##0.00 €;-#,##0.00 €";

    public static void Export(SpendingReport report, string path, decimal alertPercent)
    {
        using var wb = new XLWorkbook();
        Overview(wb.AddWorksheet("Übersicht"), report);
        CategorySheet(wb.AddWorksheet("Kategorien"), report);
        WorkerSheet(wb.AddWorksheet("Arbeiter"), report);
        MonthSheet(wb.AddWorksheet("Monate"), report);
        SupplierSheet(wb.AddWorksheet("Lieferanten"), report);
        PriceSheet(wb.AddWorksheet("Preisvergleich"), report, alertPercent);
        PositionsSheet(wb.AddWorksheet("Alle Positionen"), report, alertPercent);
        InvoicesSheet(wb.AddWorksheet("Rechnungen"), report);
        wb.SaveAs(path);
    }

    // ------------------------------------------------------------------ Übersicht

    private static void Overview(IXLWorksheet ws, SpendingReport r)
    {
        ws.Cell(1, 1).Value = "Ausgabenanalyse";
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(XLColor.FromHtml(Accent));
        ws.Cell(2, 1).Value = $"Zeitraum {r.From:dd.MM.yyyy} – {r.To:dd.MM.yyyy} · Beträge netto · erstellt am {DateTime.Now:dd.MM.yyyy HH:mm}";
        ws.Cell(2, 1).Style.Font.SetFontColor(XLColor.Gray);

        var kpis = new (string, object)[]
        {
            ("Ausgaben gesamt (netto)", r.Total),
            ("Rechnungen", r.Invoices.Count),
            ("Lieferanten", r.Invoices.Select(i => i.SupplierId).Distinct().Count()),
            ("Arbeiter", r.Rows.Select(x => x.Worker).Where(w => w != SpendingReport.NoWorker).Distinct().Count()),
            ("Verschiedene Produkte", r.Rows.Where(x => x.UnitPrice is not null).Select(x => x.Product).Distinct().Count()),
            ("Nicht kategorisiert", r.Rows.Where(x => x.Category == Categories.Uncategorized).Sum(x => x.Amount)),
            ("Ohne Positionsdetails", r.Rows.Where(x => x.Category == Categories.WithoutPositions).Sum(x => x.Amount)),
        };
        var row = 4;
        foreach (var (label, value) in kpis)
        {
            ws.Cell(row, 1).Value = label;
            var c = ws.Cell(row, 2);
            if (value is decimal d) { c.Value = d; c.Style.NumberFormat.Format = MoneyFormat; }
            else c.Value = Convert.ToInt32(value);
            if (row == 4) { ws.Cell(row, 1).Style.Font.SetBold(); c.Style.Font.SetBold(); }
            row++;
        }

        row += 1;
        row = SummaryTable(ws, row, "Nach Kategorie", "Kategorie",
            r.Rows.GroupBy(x => x.Category).Select(g => (g.Key, g.Sum(x => x.Amount), g.Count())), r.Total, "Positionen");
        row = SummaryTable(ws, row + 1, "Nach Arbeiter", "Arbeiter",
            r.Rows.GroupBy(x => x.Worker).Select(g => (g.Key, g.Sum(x => x.Amount), g.Select(x => x.Invoice.Id).Distinct().Count())), r.Total, "Rechnungen");
        row = SummaryTable(ws, row + 1, "Nach Lieferant", "Lieferant",
            r.Rows.GroupBy(x => x.Supplier).Select(g => (g.Key, g.Sum(x => x.Amount), g.Select(x => x.Invoice.Id).Distinct().Count())), r.Total, "Rechnungen");
        row = SummaryTable(ws, row + 1, "Nach Monat", "Monat",
            r.Rows.GroupBy(x => x.Date.ToString("yyyy-MM")).OrderBy(g => g.Key)
                .Select(g => (g.Key, g.Sum(x => x.Amount), g.Select(x => x.Invoice.Id).Distinct().Count())), r.Total, "Rechnungen", sortByAmount: false);
        SummaryTable(ws, row + 1, "Top 15 Produkte", "Produkt",
            r.Rows.Where(x => x.UnitPrice is not null).GroupBy(x => x.Product)
                .Select(g => (g.Key, g.Sum(x => x.Amount), g.Count())).OrderByDescending(x => x.Item2).Take(15), r.Total, "Käufe");

        ws.Column(1).Width = 48;
        ws.Column(2).Width = 18;
        ws.Column(3).Width = 12;
        ws.Column(4).Width = 12;
    }

    private static int SummaryTable(IXLWorksheet ws, int row, string title, string keyHeader,
        IEnumerable<(string Key, decimal Amount, int Count)> data, decimal total, string countHeader, bool sortByAmount = true)
    {
        ws.Cell(row, 1).Value = title;
        ws.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(12).Font.SetFontColor(XLColor.FromHtml(Accent));
        row++;
        string[] headers = [keyHeader, "Betrag", "Anteil", countHeader];
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(row, i + 1).Value = headers[i];
            ws.Cell(row, i + 1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EAF1F8"));
        }
        row++;
        var first = row;
        foreach (var (key, amount, count) in sortByAmount ? data.OrderByDescending(d => d.Amount) : data)
        {
            ws.Cell(row, 1).Value = key;
            ws.Cell(row, 2).Value = amount;
            ws.Cell(row, 2).Style.NumberFormat.Format = MoneyFormat;
            ws.Cell(row, 3).Value = total == 0 ? 0 : amount / total;
            ws.Cell(row, 3).Style.NumberFormat.Format = "0.0%";
            ws.Cell(row, 4).Value = count;
            row++;
        }
        if (row > first)
            ws.Range(first, 2, row - 1, 2).AddConditionalFormat().DataBar(XLColor.FromHtml("#9CC3E6"), showBarOnly: false).LowestValue().HighestValue();
        return row;
    }

    // ------------------------------------------------------------------ Kategorien

    private static void CategorySheet(IXLWorksheet ws, SpendingReport r)
    {
        string[] h = ["Kategorie", "Produkt", "Einheit", "Menge", "Betrag", "Ø Preis", "Min. Preis", "Max. Preis", "Preisspanne %", "Käufe", "Lieferanten", "Arbeiter"];
        Header(ws, h);
        var row = 2;
        foreach (var cat in r.Rows.GroupBy(x => x.Category).OrderByDescending(g => g.Sum(x => x.Amount)))
        {
            foreach (var p in cat.GroupBy(x => (x.Product, x.Unit)).OrderByDescending(g => g.Sum(x => x.Amount)))
            {
                var prices = p.Where(x => x.UnitPrice is > 0).Select(x => x.UnitPrice!.Value).ToList();
                var c = 1;
                ws.Cell(row, c++).Value = cat.Key;
                ws.Cell(row, c++).Value = p.Key.Product;
                ws.Cell(row, c++).Value = p.Key.Unit ?? "";
                Number(ws.Cell(row, c++), p.Sum(x => x.Quantity ?? 0));
                Money(ws.Cell(row, c++), p.Sum(x => x.Amount));
                Money(ws.Cell(row, c++), prices.Count > 0 ? prices.Average() : null);
                Money(ws.Cell(row, c++), prices.Count > 0 ? prices.Min() : null);
                Money(ws.Cell(row, c++), prices.Count > 0 ? prices.Max() : null);
                Percent(ws.Cell(row, c++), prices.Count > 1 && prices.Min() > 0 ? (prices.Max() - prices.Min()) / prices.Min() * 100 : null, 1000);
                ws.Cell(row, c++).Value = p.Count();
                ws.Cell(row, c++).Value = string.Join(", ", p.Select(x => x.Supplier).Distinct());
                ws.Cell(row, c++).Value = string.Join(", ", p.Select(x => x.Worker).Where(w => w != SpendingReport.NoWorker).Distinct());
                row++;
            }
        }
        Finish(ws, row, h.Length, "Kategorien");
    }

    // ------------------------------------------------------------------ Arbeiter

    private static void WorkerSheet(IXLWorksheet ws, SpendingReport r)
    {
        // Matrix: worker × category
        var categories = r.Rows.GroupBy(x => x.Category).OrderByDescending(g => g.Sum(x => x.Amount)).Select(g => g.Key).ToList();
        var workers = r.Rows.GroupBy(x => x.Worker).OrderByDescending(g => g.Sum(x => x.Amount)).Select(g => g.Key).ToList();

        ws.Cell(1, 1).Value = "Arbeiter";
        for (var i = 0; i < categories.Count; i++) ws.Cell(1, i + 2).Value = categories[i];
        ws.Cell(1, categories.Count + 2).Value = "Gesamt";
        ws.Cell(1, categories.Count + 3).Value = "Rechnungen";
        ws.Row(1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EAF1F8")).Alignment.SetWrapText();

        var row = 2;
        foreach (var w in workers)
        {
            var mine = r.Rows.Where(x => x.Worker == w).ToList();
            ws.Cell(row, 1).Value = w;
            for (var i = 0; i < categories.Count; i++)
            {
                var sum = mine.Where(x => x.Category == categories[i]).Sum(x => x.Amount);
                if (sum != 0) Money(ws.Cell(row, i + 2), sum);
            }
            Money(ws.Cell(row, categories.Count + 2), mine.Sum(x => x.Amount));
            ws.Cell(row, categories.Count + 2).Style.Font.SetBold();
            ws.Cell(row, categories.Count + 3).Value = mine.Select(x => x.Invoice.Id).Distinct().Count();
            row++;
        }
        ws.Cell(row, 1).Value = "Gesamt";
        for (var i = 0; i < categories.Count + 1; i++)
        {
            var sum = i < categories.Count ? r.Rows.Where(x => x.Category == categories[i]).Sum(x => x.Amount) : r.Total;
            Money(ws.Cell(row, i + 2), sum);
        }
        ws.Row(row).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(1);
        ws.Column(1).Width = 26;
        for (var i = 2; i <= categories.Count + 3; i++) ws.Column(i).Width = 16;
        ws.Row(1).Height = 45;

        // Details per worker below the matrix
        row += 3;
        ws.Cell(row, 1).Value = "Einkäufe je Arbeiter";
        ws.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(12).Font.SetFontColor(XLColor.FromHtml(Accent));
        row++;
        string[] h = ["Arbeiter", "Datum", "Lieferant", "Rechnung", "Kategorie", "Produkt", "Menge", "Einheit", "Einzelpreis", "Betrag"];
        var headerRow = row;
        for (var i = 0; i < h.Length; i++) ws.Cell(row, i + 1).Value = h[i];
        row++;
        foreach (var x in r.Rows.OrderBy(x => x.Worker).ThenBy(x => x.Date).ThenBy(x => x.Supplier))
        {
            var c = 1;
            ws.Cell(row, c++).Value = x.Worker;
            Date(ws.Cell(row, c++), x.Date);
            ws.Cell(row, c++).Value = x.Supplier;
            ws.Cell(row, c++).Value = x.Invoice.Data.InvoiceNumber ?? "";
            ws.Cell(row, c++).Value = x.Category;
            ws.Cell(row, c++).Value = x.Product;
            Number(ws.Cell(row, c++), x.Quantity);
            ws.Cell(row, c++).Value = x.Unit ?? "";
            Money(ws.Cell(row, c++), x.UnitPrice);
            Money(ws.Cell(row, c++), x.Amount);
            row++;
        }
        var table = ws.Range(headerRow, 1, Math.Max(row - 1, headerRow + 1), h.Length).CreateTable("ArbeiterDetails");
        table.Theme = XLTableTheme.TableStyleLight9;
    }

    // ------------------------------------------------------------------ Monate

    private static void MonthSheet(IXLWorksheet ws, SpendingReport r)
    {
        var categories = r.Rows.GroupBy(x => x.Category).OrderByDescending(g => g.Sum(x => x.Amount)).Select(g => g.Key).ToList();
        var months = r.Rows.Select(x => new DateOnly(x.Date.Year, x.Date.Month, 1)).Distinct().Order().ToList();

        ws.Cell(1, 1).Value = "Monat";
        for (var i = 0; i < categories.Count; i++) ws.Cell(1, i + 2).Value = categories[i];
        ws.Cell(1, categories.Count + 2).Value = "Gesamt";
        ws.Row(1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EAF1F8")).Alignment.SetWrapText();
        ws.Row(1).Height = 45;

        var row = 2;
        foreach (var m in months)
        {
            var inMonth = r.Rows.Where(x => x.Date.Year == m.Year && x.Date.Month == m.Month).ToList();
            ws.Cell(row, 1).Value = m.ToString("MM/yyyy");
            for (var i = 0; i < categories.Count; i++)
            {
                var sum = inMonth.Where(x => x.Category == categories[i]).Sum(x => x.Amount);
                if (sum != 0) Money(ws.Cell(row, i + 2), sum);
            }
            Money(ws.Cell(row, categories.Count + 2), inMonth.Sum(x => x.Amount));
            ws.Cell(row, categories.Count + 2).Style.Font.SetBold();
            row++;
        }
        ws.Cell(row, 1).Value = "Gesamt";
        for (var i = 0; i < categories.Count + 1; i++)
            Money(ws.Cell(row, i + 2), i < categories.Count ? r.Rows.Where(x => x.Category == categories[i]).Sum(x => x.Amount) : r.Total);
        ws.Row(row).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        if (months.Count > 0)
            ws.Range(2, categories.Count + 2, row - 1, categories.Count + 2).AddConditionalFormat()
                .DataBar(XLColor.FromHtml("#9CC3E6"), showBarOnly: false).LowestValue().HighestValue();
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(1);
        ws.Column(1).Width = 12;
        for (var i = 2; i <= categories.Count + 2; i++) ws.Column(i).Width = 16;
    }

    // ------------------------------------------------------------------ Lieferanten

    private static void SupplierSheet(IXLWorksheet ws, SpendingReport r)
    {
        string[] h = ["Lieferant", "Rechnungen", "Netto", "Brutto", "Anteil", "Hauptkategorie", "Erste Rechnung", "Letzte Rechnung"];
        Header(ws, h);
        var row = 2;
        foreach (var g in r.Invoices.GroupBy(i => i.SupplierName).OrderByDescending(g => g.Sum(SpendingReport.NetOf)))
        {
            var net = g.Sum(SpendingReport.NetOf);
            var main = r.Rows.Where(x => x.Supplier == g.Key && x.Category is not (Categories.WithoutPositions or Categories.Uncategorized))
                .GroupBy(x => x.Category).OrderByDescending(x => x.Sum(y => y.Amount)).Select(x => x.Key).FirstOrDefault() ?? "";
            var c = 1;
            ws.Cell(row, c++).Value = g.Key;
            ws.Cell(row, c++).Value = g.Count();
            Money(ws.Cell(row, c++), net);
            Money(ws.Cell(row, c++), g.Sum(i => i.Data.GrossAmount ?? SpendingReport.NetOf(i)));
            ws.Cell(row, c).Value = r.Total == 0 ? 0 : net / r.Total;
            ws.Cell(row, c++).Style.NumberFormat.Format = "0.0%";
            ws.Cell(row, c++).Value = main;
            Date(ws.Cell(row, c++), g.Min(SpendingReport.EffectiveDate));
            Date(ws.Cell(row, c++), g.Max(SpendingReport.EffectiveDate));
            row++;
        }
        Finish(ws, row, h.Length, "Lieferanten");
    }

    // ------------------------------------------------------------------ Preisvergleich

    private static void PriceSheet(IXLWorksheet ws, SpendingReport r, decimal alertPercent)
    {
        string[] h =
        [
            "Produkt", "Kategorie", "Einheit", "Käufe", "Lieferanten", "Letzter Preis", "Lieferant (letzter)", "Datum (letzter)",
            "Preis vor letzter Änderung", "Datum (vorher)", "Änderung %", "Günstigster Preis", "Lieferant (günstigster)",
            "Letzter über günstigstem %", "Höchster Preis",
        ];
        Header(ws, h);
        var row = 2;
        foreach (var g in r.Groups.Where(g => g.PurchaseCount >= 2)
                     .OrderByDescending(g => g.ChangePercent ?? 0).ThenBy(g => g.Name))
        {
            var c = 1;
            ws.Cell(row, c++).Value = g.Name;
            ws.Cell(row, c++).Value = r.Categories.CategoryOf(g) ?? Categories.Uncategorized;
            ws.Cell(row, c++).Value = g.Unit ?? "";
            ws.Cell(row, c++).Value = g.PurchaseCount;
            ws.Cell(row, c++).Value = g.SupplierCount;
            Money(ws.Cell(row, c++), g.LastPrice);
            ws.Cell(row, c++).Value = g.Last.SupplierName;
            Date(ws.Cell(row, c++), g.Last.EffectiveDate);
            Money(ws.Cell(row, c++), g.Previous?.Line.UnitPrice);
            Date(ws.Cell(row, c++), g.Previous?.EffectiveDate);
            Percent(ws.Cell(row, c++), g.ChangePercent, alertPercent);
            Money(ws.Cell(row, c++), g.Cheapest.Line.UnitPrice);
            ws.Cell(row, c++).Value = g.Cheapest.SupplierName;
            Percent(ws.Cell(row, c++), g.AboveCheapestPercent == 0 ? null : g.AboveCheapestPercent, alertPercent);
            Money(ws.Cell(row, c++), g.MostExpensive.Line.UnitPrice);
            row++;
        }
        Finish(ws, row, h.Length, "Preisvergleich");
    }

    // ------------------------------------------------------------------ Alle Positionen / Rechnungen

    private static void PositionsSheet(IXLWorksheet ws, SpendingReport r, decimal alertPercent)
    {
        string[] h =
        [
            "Datum", "Monat", "Lieferant", "Rechnung", "Arbeiter", "Kategorie", "Produkt", "Bezeichnung auf der Rechnung",
            "Menge", "Einheit", "Einzelpreis", "Betrag", "Preisänderung %", "Positionen geprüft",
        ];
        Header(ws, h);
        var row = 2;
        foreach (var x in r.Rows.OrderByDescending(x => x.Date).ThenBy(x => x.Supplier))
        {
            var c = 1;
            Date(ws.Cell(row, c++), x.Date);
            ws.Cell(row, c++).Value = x.Date.ToString("yyyy-MM");
            ws.Cell(row, c++).Value = x.Supplier;
            ws.Cell(row, c++).Value = x.Invoice.Data.InvoiceNumber ?? "";
            ws.Cell(row, c++).Value = x.Worker;
            ws.Cell(row, c++).Value = x.Category;
            ws.Cell(row, c++).Value = x.Product;
            ws.Cell(row, c++).Value = x.Description;
            Number(ws.Cell(row, c++), x.Quantity);
            ws.Cell(row, c++).Value = x.Unit ?? "";
            Money(ws.Cell(row, c++), x.UnitPrice);
            Money(ws.Cell(row, c++), x.Amount);
            Percent(ws.Cell(row, c++), x.PriceChangePercent, alertPercent);
            ws.Cell(row, c++).Value = x.Verified ? "ja" : "nein";
            row++;
        }
        Finish(ws, row, h.Length, "Positionen");
    }

    private static void InvoicesSheet(IXLWorksheet ws, SpendingReport r)
    {
        string[] h = ["Datum", "Lieferant", "Rechnung", "Typ", "Arbeiter", "Netto", "MwSt", "Brutto", "Zahlungsart", "Positionen", "Datei"];
        Header(ws, h);
        var row = 2;
        foreach (var i in r.Invoices.OrderByDescending(SpendingReport.EffectiveDate))
        {
            var c = 1;
            Date(ws.Cell(row, c++), SpendingReport.EffectiveDate(i));
            ws.Cell(row, c++).Value = i.SupplierName;
            ws.Cell(row, c++).Value = i.Data.InvoiceNumber ?? "";
            ws.Cell(row, c++).Value = i.Data.Kind.ToString();
            ws.Cell(row, c++).Value = string.IsNullOrWhiteSpace(i.Data.Worker) ? "" : SpendingReport.NormalizeWorker(i.Data.Worker);
            Money(ws.Cell(row, c++), SpendingReport.NetOf(i));
            Money(ws.Cell(row, c++), i.Data.TaxAmount);
            Money(ws.Cell(row, c++), i.Data.GrossAmount);
            ws.Cell(row, c++).Value = ExcelExporter.PaymentText(i.Data.PaymentMethod);
            ws.Cell(row, c++).Value = i.Data.Lines.Count == 0 ? "" : $"{i.Data.Lines.Count} {(i.Data.LinesVerified ? "✓" : "?")}";
            var file = ws.Cell(row, c++);
            if (i.IsSaved)
            {
                file.Value = Path.GetFileName(i.FilePath);
                if (File.Exists(i.FilePath)) file.SetHyperlink(new XLHyperlink(new Uri(i.FilePath).AbsoluteUri));
            }
            row++;
        }
        Finish(ws, row, h.Length, "Rechnungen");
    }

    // ------------------------------------------------------------------ helpers

    private static void Header(IXLWorksheet ws, string[] headers)
    {
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
    }

    private static void Finish(IXLWorksheet ws, int nextRow, int columns, string tableName)
    {
        var table = ws.Range(1, 1, Math.Max(nextRow - 1, 2), columns).CreateTable(tableName);
        table.Theme = XLTableTheme.TableStyleLight9;
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(nextRow, 300), 8, 55);
    }

    private static void Money(IXLCell cell, decimal? value)
    {
        if (value is null) return;
        cell.Value = value.Value;
        cell.Style.NumberFormat.Format = value.Value != Math.Round(value.Value, 2) ? "#,##0.00## €;-#,##0.00## €" : MoneyFormat;
    }

    private static void Number(IXLCell cell, decimal? value)
    {
        if (value is null) return;
        cell.Value = value.Value;
        cell.Style.NumberFormat.Format = "#,##0.###";
    }

    private static void Percent(IXLCell cell, decimal? pct, decimal alertPercent)
    {
        if (pct is not { } p) return;
        cell.Value = Math.Round(p, 1);
        cell.Style.NumberFormat.Format = "+0.0;-0.0;0.0";
        if (p > alertPercent) cell.Style.Font.FontColor = XLColor.FromHtml(Red);
        else if (p < 0) cell.Style.Font.FontColor = XLColor.FromHtml(Green);
    }

    private static void Date(IXLCell cell, DateOnly? d)
    {
        if (d is null) return;
        cell.Value = d.Value.ToDateTime(TimeOnly.MinValue);
        cell.Style.DateFormat.Format = "dd.MM.yyyy";
    }
}
