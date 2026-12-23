using TrennFix.Core.Models;
using TrennFix.Core.Pricing;
using TrennFix.Core.Storage;

namespace TrennFix.Core.Categorization;

/// <summary>A product as it appears in the category list / Excel exchange file.</summary>
public sealed record CategoryItem(
    string Name,
    string? Unit,
    string Suppliers,
    IReadOnlyList<string> OtherSpellings,
    IReadOnlyList<string> DescKeys,
    string? Category,
    string? Source,
    int Purchases);

/// <summary>
/// Category of every purchased product. Categories are stored per (normalised) description, but applied per
/// product group: once "Toner HP 305A" is categorised, "HP 305A Toner schwarz" from another supplier gets the same
/// category without asking again. Priority of the sources: manual (user, Excel import) &gt; ai &gt; rule (keywords).
/// </summary>
public sealed class CategoryService
{
    private readonly InvoiceDatabase _db;
    private Dictionary<string, (string Category, string Source)> _map;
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

    private static int Rank(string source) => source switch
    {
        CategorySources.Manual => 3,
        CategorySources.Ai => 2,
        _ => 1,
    };

    public ProductGroup? GroupOf(long supplierId, InvoiceLine line) =>
        _groupByMember.GetValueOrDefault(ProductCatalog.MemberKey(supplierId, line));

    /// <summary>Category of the group from its strongest source; among equal sources the most frequent one.</summary>
    public (string Category, string Source)? CategoryInfo(IEnumerable<string> descKeys)
    {
        var found = descKeys.Select(k => _map.TryGetValue(k, out var c) ? c : ((string, string)?)null)
            .Where(c => c is not null).Select(c => c!.Value).ToList();
        if (found.Count == 0) return null;
        var best = found.Max(c => Rank(c.Item2));
        var top = found.Where(c => Rank(c.Item2) == best).GroupBy(c => c.Item1).OrderByDescending(x => x.Count()).First();
        return (top.Key, top.First().Item2);
    }

    private static IEnumerable<string> KeysOf(ProductGroup g) => g.Purchases.Select(p => DescKey(p.Line.Description)).Distinct();

    public string? CategoryOf(ProductGroup g) => CategoryInfo(KeysOf(g))?.Category;

    public string? CategoryOf(long supplierId, InvoiceLine line)
    {
        if (GroupOf(supplierId, line) is { } g && CategoryOf(g) is { } gc) return gc;
        return _map.TryGetValue(DescKey(line.Description), out var c) ? c.Category : null;
    }

    /// <summary>The user sets the category of a product – applied to all spellings of it.</summary>
    public void SetManual(ProductGroup g, string category) => Set(KeysOf(g), category, CategorySources.Manual);

    private void Set(IEnumerable<string> keys, string category, string source)
    {
        _db.SetCategories(keys, category, source);
        _map = _db.GetCategories();
    }

    // ------------------------------------------------------------------ product list

    /// <summary>One entry per product group (plus positions that belong to no group, e.g. discounts or freight).</summary>
    public List<CategoryItem> Items(IEnumerable<InvoiceRecord> invoices)
    {
        var items = new Dictionary<string, CategoryItem>();
        foreach (var inv in invoices)
        {
            foreach (var line in inv.Data.Lines)
            {
                if (line.Description.Count(char.IsLetter) < 3) continue;
                if (GroupOf(inv.SupplierId, line) is { } g)
                {
                    if (items.ContainsKey("g:" + g.Key)) continue;
                    var keys = KeysOf(g).ToList();
                    var info = CategoryInfo(keys);
                    items["g:" + g.Key] = new CategoryItem(g.Name, g.Unit,
                        string.Join(", ", g.Purchases.Select(p => p.SupplierName).Distinct()),
                        g.Purchases.Select(p => p.Line.Description).Distinct().Where(d => d != g.Name).ToList(),
                        keys, info?.Category, info?.Source, g.PurchaseCount);
                }
                else
                {
                    var key = DescKey(line.Description);
                    if (items.TryGetValue("d:" + key, out var existing))
                    {
                        items["d:" + key] = existing with { Purchases = existing.Purchases + 1 };
                        continue;
                    }
                    var info = CategoryInfo([key]);
                    items["d:" + key] = new CategoryItem(line.Description, line.Unit, inv.SupplierName, [], [key], info?.Category, info?.Source, 1);
                }
            }
        }
        return items.Values.OrderBy(i => i.Category is null ? 0 : 1).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public int CountMissing(IEnumerable<InvoiceRecord> invoices) => Items(invoices).Count(i => i.Category is null);

    /// <summary>
    /// Asks the categorizer (keywords or AI) for all products without a category. AI also re-checks products that so far
    /// only have a keyword guess. Returns how many got a category.
    /// </summary>
    public async Task<int> CategorizeMissingAsync(ICategorizer categorizer, IReadOnlyList<string> categories,
        IEnumerable<InvoiceRecord> invoices, IProgress<string>? progress, CancellationToken ct, int batchSize = 60)
    {
        var isAi = categorizer.Source == CategorySources.Ai;
        var todo = Items(invoices).Where(i => i.Category is null || isAi && i.Source == CategorySources.Rule).ToList();
        if (todo.Count == 0) return 0;

        // The user's own decisions teach the AI the house rules.
        var examples = isAi
            ? Groups.Select(g => (g.Name, info: CategoryInfo(KeysOf(g))))
                .Where(x => x.info?.Source == CategorySources.Manual)
                .Take(40).Select(x => (x.Name, x.info!.Value.Category)).ToList()
            : [];

        var done = 0;
        for (var start = 0; start < todo.Count; start += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = todo.Skip(start).Take(batchSize).ToList();
            if (isAi) progress?.Report($"KI-Kategorisierung: {start + batch.Count} von {todo.Count} Produkten …");
            var request = batch.Select((p, i) => new CategorizeItem(i, p.Name, p.Unit, p.Suppliers)).ToList();
            var result = await categorizer.CategorizeAsync(request, categories, examples, ct);
            foreach (var (id, category) in result)
            {
                _db.SetCategories(batch[id].DescKeys, category, categorizer.Source);
                done++;
            }
        }
        _map = _db.GetCategories();
        return done;
    }

    // ------------------------------------------------------------------ Excel exchange

    public sealed record ImportResult(int Changed, int Unchanged, IReadOnlyList<string> UnknownCategories);

    /// <summary>
    /// Takes over the categories from an edited exchange file (<see cref="CategoryExchange"/>). Only rows whose category
    /// was changed are stored – as the user's own choice.
    /// </summary>
    public ImportResult Import(IEnumerable<CategoryExchange.Row> rows, IReadOnlyList<string> categories)
    {
        var allowed = new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase);
        var canonical = categories.ToDictionary(c => c, c => c, StringComparer.OrdinalIgnoreCase);
        int changed = 0, unchanged = 0;
        var unknown = new List<string>();
        foreach (var row in rows)
        {
            var cat = row.Category?.Trim();
            if (string.IsNullOrEmpty(cat) || row.DescKeys.Count == 0) continue;
            if (!allowed.Contains(cat))
            {
                if (!unknown.Contains(cat)) unknown.Add(cat);
                continue;
            }
            cat = canonical[cat];
            if (string.Equals(cat, row.PreviousCategory?.Trim(), StringComparison.OrdinalIgnoreCase)) { unchanged++; continue; }
            _db.SetCategories(row.DescKeys, cat, CategorySources.Manual);
            changed++;
        }
        _map = _db.GetCategories();
        return new ImportResult(changed, unchanged, unknown);
    }
}
