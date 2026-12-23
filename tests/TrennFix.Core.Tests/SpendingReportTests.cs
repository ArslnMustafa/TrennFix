using System.Runtime.CompilerServices;
using ClosedXML.Excel;
using TrennFix.Core.Categorization;
using TrennFix.Core.Export;
using TrennFix.Core.Mail;
using TrennFix.Core.Scanning;
using TrennFix.Core.Storage;

namespace TrennFix.Core.Tests;

public sealed class SpendingReportTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("trennfix-report-test");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _dir.Delete(true);
    }

    /// <summary>Stands in for Claude: answers by keyword and records what it was asked.</summary>
    private sealed class FakeCategorizer : ICategorizer
    {
        public string Source => CategorySources.Ai;
        public List<string> Asked { get; } = [];
        public List<(string, string)> ExamplesSeen { get; } = [];

        public Task<Dictionary<int, string>> CategorizeAsync(IReadOnlyList<CategorizeItem> items, IReadOnlyList<string> categories,
            IReadOnlyList<(string Description, string Category)> examples, CancellationToken ct)
        {
            ExamplesSeen.AddRange(examples);
            var result = new Dictionary<int, string>();
            foreach (var i in items)
            {
                Asked.Add(i.Description);
                var d = i.Description.ToLowerInvariant();
                result[i.Id] = d.Contains("papier") || d.Contains("toner") || d.Contains("ordner") ? "Büro & IT"
                    : d.Contains("schraube") || d.Contains("dübel") ? "Befestigungstechnik (Schrauben, Dübel, Nägel)"
                    : d.Contains("kabel") || d.Contains("leitung") ? "Elektromaterial"
                    : "Sonstiges";
            }
            return Task.FromResult(result);
        }
    }

    private sealed class FakeMailbox(List<MailItem> items) : IMailSource
    {
        public string DisplayName => "Test";
        public Task ConnectAsync(CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public async IAsyncEnumerable<MailItem> GetMessagesAsync(DateTimeOffset since, DateTimeOffset? until, [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var m in items) { await Task.Yield(); yield return m; }
        }
    }

    private sealed class SyncProgress<T>(Action<T> a) : IProgress<T> { public void Report(T v) => a(v); }

    private static MailItem Mail(string id, string from, int daysAgo, string text) => new()
    {
        MessageId = id, Subject = "Rechnung", FromAddress = from, FromName = "", Received = DateTimeOffset.UtcNow.AddDays(-daysAgo),
        Attachments = [new MailAttachment(id + ".pdf", "application/pdf", PdfTestHelper.CreatePdf(text))],
    };

    private const string Baumarkt = """
        Baumarkt Kaya GmbH · Industriestr. 9 · 45127 Essen

        Rechnung
        Rechnungsnummer: BK-{NR}
        Rechnungsdatum: {DATE}
        Arbeiter: {WORKER}

        Pos   Bezeichnung                         Menge   ME      Einzelpreis      Gesamt
        1     Spax Schraube 4x40 verzinkt          200   Stk          0,05          10,00
        2     Mantelleitung NYM-J 3x1,5 mm²         50   m            {PRICE}        {CABLE}

                                                         Nettobetrag              {NET} €
                                                         MwSt. 19 %               {TAX} €
                                                         Gesamtbetrag             {GROSS} €

        Zahlbar innerhalb von 14 Tagen.  IBAN DE90 1004 0000 0123 4567 89
        """;

    private static string Invoice(string nr, string date, string worker, decimal cablePrice)
    {
        var cable = cablePrice * 50;
        var net = 10m + cable;
        var tax = Math.Round(net * 0.19m, 2);
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        return Baumarkt.Replace("{NR}", nr).Replace("{DATE}", date).Replace("{WORKER}", worker)
            .Replace("{PRICE}", cablePrice.ToString("0.00", de)).Replace("{CABLE}", cable.ToString("0.00", de))
            .Replace("{NET}", net.ToString("0.00", de)).Replace("{TAX}", tax.ToString("0.00", de))
            .Replace("{GROSS}", (net + tax).ToString("0.00", de));
    }

    [Fact]
    public async Task Categorizes_products_and_builds_spending_report_by_worker_category_and_month()
    {
        var settings = new AppSettings
        {
            ArchiveRoot = Path.Combine(_dir.FullName, "Rechnungen"),
            InitialScanFrom = DateTimeOffset.UtcNow.AddDays(-400),
            OwnCompanyNames = [SampleInvoices.OwnCompany],
            OwnIbans = [SampleInvoices.OwnIban],
            SaveOriginalMail = false,
        };
        var mails = new List<MailItem>
        {
            Mail("<1>", "rechnung@baumarkt-kaya.de", 200, Invoice("1", "05.06.2026", "Ali Yilmaz", 0.60m)),
            Mail("<2>", "rechnung@baumarkt-kaya.de", 100, Invoice("2", "10.09.2026", "ALI YILMAZ", 0.66m)),
            Mail("<3>", "rechnung@baumarkt-kaya.de", 20, Invoice("3", "01.12.2026", "Mehmet Kaya", 0.66m)),
            Mail("<4>", "rechnung@buero-schneider.de", 30, SampleInvoices.Ueberweisung), // no worker on it
        };

        using var db = new InvoiceDatabase(settings.DatabasePath);
        await new ScanService(settings, db, null, _ => { })
            .RunAsync(new FakeMailbox(mails), settings.InitialScanFrom, null, new SyncProgress<ScanEvent>(_ => { }), CancellationToken.None);

        var invoices = db.GetInvoices();
        Assert.Equal(4, invoices.Count);
        Assert.Equal("Ali Yilmaz", invoices.Single(i => i.Data.InvoiceNumber == "BK-1").Data.Worker);
        Assert.All(invoices.Where(i => i.Data.InvoiceNumber!.StartsWith("BK")), i => Assert.True(i.Data.LinesVerified));

        // ---- AI categorisation: one question per product, not per purchase
        var ai = new FakeCategorizer();
        var cats = new CategoryService(db);
        Assert.Equal(4, cats.CountMissing(invoices)); // screw, cable, paper, toner
        var assigned = await cats.CategorizeMissingAsync(ai, Categories.Default, invoices, null, CancellationToken.None);
        Assert.Equal(4, assigned);
        Assert.Equal(4, ai.Asked.Count);

        // user corrects a category → wins over the AI, and teaches the next AI call
        var cableGroup = cats.Groups.Single(g => g.Name.StartsWith("Mantelleitung"));
        cats.SetManual(cableGroup, "Metall & Stahl");
        cats = new CategoryService(db);
        Assert.Equal("Metall & Stahl", cats.CategoryOf(cableGroup));
        await cats.CategorizeMissingAsync(ai, Categories.Default, invoices, null, CancellationToken.None);
        Assert.Equal(4, ai.Asked.Count); // nothing left to ask
        Assert.Equal("Metall & Stahl", new CategoryService(db).CategoryOf(cableGroup));

        // ---- report for the last year
        // ---- Excel exchange: export → someone fills in the file (here: changes paper to "Sonstiges") → import
        var exchange = Path.Combine(_dir.FullName, "kategorien.xlsx");
        CategoryExchange.Export(new CategoryService(db).Items(invoices), Categories.Default, exchange);
        using (var edit = new XLWorkbook(exchange))
        {
            var sheet = edit.Worksheet("Produkte");
            var paperRow = sheet.Column(2).CellsUsed().First(c => c.GetString().StartsWith("Kopierpapier")).Address.RowNumber;
            Assert.Equal("Büro & IT", sheet.Cell(paperRow, 7).GetString()); // pre-filled with the current category
            sheet.Cell(paperRow, 7).Value = "sonstiges";                      // case does not matter
            sheet.Cell(paperRow + 1, 7).Value = "Erfundene Kategorie";
            edit.Save();
        }
        var imported = new CategoryService(db).Import(CategoryExchange.Read(exchange), Categories.Default);
        Assert.Equal(1, imported.Changed);
        Assert.Equal(["Erfundene Kategorie"], imported.UnknownCategories);
        var paperGroup = new CategoryService(db).Groups.Single(g => g.Name.StartsWith("Kopierpapier"));
        Assert.Equal("Sonstiges", new CategoryService(db).CategoryOf(paperGroup));

        var report = new SpendingReport(db, DateOnly.FromDateTime(DateTime.Today.AddYears(-1)), DateOnly.FromDateTime(DateTime.Today));
        var expectedTotal = invoices.Sum(SpendingReport.NetOf);
        Assert.Equal(expectedTotal, report.Total);              // categories add up to the invoices
        Assert.DoesNotContain(report.Rows, r => r.Category == Categories.Uncategorized);

        var byWorker = report.Rows.GroupBy(r => r.Worker).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        Assert.Equal(10m + 30m + 10m + 33m, byWorker["Ali Yilmaz"]); // "ALI YILMAZ" is the same person
        Assert.Equal(10m + 33m, byWorker["Mehmet Kaya"]);
        Assert.Equal(227.90m, byWorker[SpendingReport.NoWorker]);

        var cable = report.Rows.Where(r => r.Product.StartsWith("Mantelleitung")).OrderBy(r => r.Date).ToList();
        Assert.Equal(3, cable.Count);
        Assert.Null(cable[0].PriceChangePercent);
        Assert.Equal(10.0m, cable[1].PriceChangePercent); // 0,60 → 0,66
        Assert.Equal(0m, cable[2].PriceChangePercent);

        var path = Path.Combine(_dir.FullName, "analyse.xlsx");
        SpendingReportExporter.Export(report, path, 3m);
        using var wb = new XLWorkbook(path);
        Assert.Equal(["Übersicht", "Kategorien", "Arbeiter", "Monate", "Lieferanten", "Preisvergleich", "Alle Positionen", "Rechnungen"],
            wb.Worksheets.Select(w => w.Name));
        Assert.Equal((double)expectedTotal, wb.Worksheet("Übersicht").Cell(4, 2).GetDouble(), 2);
        var workers = wb.Worksheet("Arbeiter");
        // sorted by amount: the Büro invoice without a worker is the largest block
        Assert.Equal([SpendingReport.NoWorker, "Ali Yilmaz", "Mehmet Kaya", "Gesamt"],
            Enumerable.Range(2, 4).Select(r => workers.Cell(r, 1).GetString()));
        Assert.Contains(wb.Worksheet("Preisvergleich").Column(1).CellsUsed(), c => c.GetString().StartsWith("Mantelleitung"));
    }
}

public sealed class CategoryPriorityTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("trennfix-cat-test");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _dir.Delete(true);
    }

    [Fact]
    public void Manual_beats_ai_beats_keyword_rule()
    {
        using var db = new InvoiceDatabase(Path.Combine(_dir.FullName, "t.db"));
        db.SetCategories(["a"], "Holz & Holzwerkstoffe", CategorySources.Rule);
        db.SetCategories(["a"], "Metall & Stahl", CategorySources.Ai);           // ai overwrites rule
        Assert.Equal(("Metall & Stahl", CategorySources.Ai), db.GetCategories()["a"]);
        db.SetCategories(["a"], "Glas", CategorySources.Rule);                   // rule does not overwrite ai
        Assert.Equal("Metall & Stahl", db.GetCategories()["a"].Category);
        db.SetCategories(["a"], "Sonstiges", CategorySources.Manual);
        db.SetCategories(["a"], "Glas", CategorySources.Ai);                     // ai does not overwrite the user
        Assert.Equal(("Sonstiges", CategorySources.Manual), db.GetCategories()["a"]);
    }
}
