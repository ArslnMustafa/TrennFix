using TrennFix.Core.Models;
using TrennFix.Core.Pricing;
using TrennFix.Core.Storage;

namespace TrennFix.Core.Categorization;

/// <summary>
/// Category of every purchased product. Categories are stored per (normalised) description, but applied per
/// product group: once "Toner HP 305A" is categorised, "HP 305A Toner schwarz" from another supplier gets the same
/// category without asking the AI again. The user's own choice ("manual") always wins.
/// </summary>
public sealed class CategoryService
{
    private readonly InvoiceDatabase _db;
    private Dictionary<string, (string Category, bool Manual)> _map;
    private readonly Dictionary<string, ProductGroup> _groupByMember = [];

    public IReadOnlyList<ProductGroup> Groups { get; }

    public CategoryService(InvoiceDatabase db)
    {
        _db = db;
        _map = db.GetCategories();
        Groups = new ProductCatalog(db.GetPriceHistory(), db.GetProductOverrides()).Groups();
        foreach (var g in Groups)
            foreach (var k in g.MemberKeys)
                _groupByMember[k] = g;
    }

    public static string DescKey(string description) => InvoiceLine.NormalizeDescription(description);

    public ProductGroup? GroupOf(long supplierId, InvoiceLine line) =>
        _groupByMember.GetValueOrDefault(ProductCatalog.MemberKey(supplierId, line));

    /// <summary>Manual category of any spelling in the group, otherwise the most frequent AI category.</summary>
    public string? CategoryOf(ProductGroup g)
    {
        var found = g.Purchases.Select(p => _map.TryGetValue(DescKey(p.Line.Description), out var c) ? c : ((string, bool)?)null)
            .Where(c => c is not null).Select(c => c!.Value).ToList();
        if (found.Count == 0) return null;
        var manual = found.Where(c => c.Item2).Select(c => c.Item1).FirstOrDefault();
        return manual ?? found.GroupBy(c => c.Item1).OrderByDescending(x => x.Count()).First().Key;
    }

    public string? CategoryOf(long supplierId, InvoiceLine line)
    {
        if (GroupOf(supplierId, line) is { } g && CategoryOf(g) is { } gc) return gc;
        return _map.TryGetValue(DescKey(line.Description), out var c) ? c.Category : null;
    }

    /// <summary>The user sets the category of a product – applied to all spellings of it.</summary>
    public void SetManual(ProductGroup g, string category)
    {
        _db.SetCategories(g.Purchases.Select(p => DescKey(p.Line.Description)), category, manual: true);
        _map = _db.GetCategories();
    }

    public void SetManual(string description, string category)
    {
        _db.SetCategories([DescKey(description)], category, manual: true);
        _map = _db.GetCategories();
    }

    private sealed record Pending(string Description, string? Unit, string Supplier, List<string> DescKeys);

    /// <summary>Products (or other positions) that have no category yet – one entry per product group.</summary>
    private List<Pending> FindMissing(IEnumerable<InvoiceRecord> invoices)
    {
        var pending = new Dictionary<string, Pending>();
        foreach (var inv in invoices)
        {
            foreach (var line in inv.Data.Lines)
            {
                if (line.Description.Count(char.IsLetter) < 3) continue;
                if (CategoryOf(inv.SupplierId, line) is not null) continue;
                if (GroupOf(inv.SupplierId, line) is { } g)
                {
                    if (!pending.ContainsKey("g:" + g.Key))
                        pending["g:" + g.Key] = new Pending(g.Name, g.Unit, g.Last.SupplierName,
                            g.Purchases.Select(p => DescKey(p.Line.Description)).Distinct().ToList());
                }
                else
                {
                    var key = DescKey(line.Description);
                    pending.TryAdd("d:" + key, new Pending(line.Description, line.Unit, inv.SupplierName, [key]));
                }
            }
        }
        return pending.Values.ToList();
    }

    public int CountMissing(IEnumerable<InvoiceRecord> invoices) => FindMissing(invoices).Count;

    /// <summary>Asks the categorizer for all products without a category. Returns how many got one.</summary>
    public async Task<int> CategorizeMissingAsync(ICategorizer categorizer, IReadOnlyList<string> categories,
        IEnumerable<InvoiceRecord> invoices, IProgress<string>? progress, CancellationToken ct, int batchSize = 60)
    {
        var missing = FindMissing(invoices);
        if (missing.Count == 0) return 0;

        // The user's earlier decisions teach the AI the house rules.
        var examples = Groups
            .Select(g => (g, c: _map.Where(m => m.Value.Manual && g.Purchases.Any(p => DescKey(p.Line.Description) == m.Key))
                .Select(m => m.Value.Category).FirstOrDefault()))
            .Where(x => x.c is not null)
            .Take(40)
            .Select(x => (x.g.Name, x.c!))
            .ToList();

        var done = 0;
        for (var start = 0; start < missing.Count; start += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = missing.Skip(start).Take(batchSize).ToList();
            progress?.Report($"KI-Kategorisierung: {start + batch.Count} von {missing.Count} Produkten …");
            var items = batch.Select((p, i) => new CategorizeItem(i, p.Description, p.Unit, p.Supplier)).ToList();
            var result = await categorizer.CategorizeAsync(items, categories, examples, ct);
            foreach (var (id, category) in result)
            {
                _db.SetCategories(batch[id].DescKeys, category, manual: false);
                done++;
            }
        }
        _map = _db.GetCategories();
        return done;
    }
}
