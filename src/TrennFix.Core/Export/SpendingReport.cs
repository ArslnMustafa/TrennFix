using TrennFix.Core.Categorization;
using TrennFix.Core.Models;
using TrennFix.Core.Pricing;
using TrennFix.Core.Storage;

namespace TrennFix.Core.Export;

/// <summary>One booked amount: a position of an invoice, or the part of an invoice without positions.</summary>
public sealed record SpendingRow(
    InvoiceRecord Invoice,
    DateOnly Date,
    string Supplier,
    string Worker,
    string Category,
    string Product,
    string Description,
    decimal? Quantity,
    string? Unit,
    decimal? UnitPrice,
    decimal Amount,
    bool Verified,
    decimal? PriceChangePercent);

/// <summary>
/// Everything the spending analysis needs for one period. Amounts are net. Every invoice is split into its
/// positions; whatever the positions do not cover (no table read, or a difference to the net total) is booked
/// as "Ohne Positionsdetails", so all totals add up to the sum of the invoices.
/// </summary>
public sealed class SpendingReport
{
    public const string NoWorker = "Ohne Arbeiter";

    public DateOnly From { get; }
    public DateOnly To { get; }
    public IReadOnlyList<InvoiceRecord> Invoices { get; }
    public IReadOnlyList<SpendingRow> Rows { get; }
    public IReadOnlyList<ProductGroup> Groups { get; }
    public CategoryService Categories { get; }

    public SpendingReport(InvoiceDatabase db, DateOnly from, DateOnly to)
    {
        From = from;
        To = to;
        Categories = new CategoryService(db);
        Groups = Categories.Groups;

        Invoices = db.GetInvoices()
            .Where(i => i.Status != InvoiceStatus.Duplikat
                        && i.Data.Kind is DocumentKind.Rechnung or DocumentKind.Gutschrift or DocumentKind.Unbekannt)
            .Where(i => EffectiveDate(i) >= from && EffectiveDate(i) <= to)
            .OrderBy(EffectiveDate).ThenBy(i => i.Id)
            .ToList();

        var rows = new List<SpendingRow>();
        foreach (var inv in Invoices)
        {
            var date = EffectiveDate(inv);
            var worker = string.IsNullOrWhiteSpace(inv.Data.Worker) ? NoWorker : NormalizeWorker(inv.Data.Worker);
            var net = NetOf(inv);
            decimal covered = 0;

            foreach (var line in inv.Data.Lines)
            {
                var amount = line.LineTotal ?? 0;
                covered += amount;
                var group = Categories.GroupOf(inv.SupplierId, line);
                rows.Add(new SpendingRow(inv, date, inv.SupplierName, worker,
                    Categories.CategoryOf(inv.SupplierId, line) ?? Categorization.Categories.Uncategorized,
                    group?.Name ?? line.Description, line.Description, line.Quantity, line.Unit, line.UnitPrice, amount,
                    inv.Data.LinesVerified, group is null ? null : ChangeAt(group, inv.Id)));
            }

            var rest = net - covered;
            if (Math.Abs(rest) > 0.05m)
                rows.Add(new SpendingRow(inv, date, inv.SupplierName, worker, Categorization.Categories.WithoutPositions,
                    inv.Data.Lines.Count == 0 ? "(Rechnung ohne erkannte Positionen)" : "(Differenz zu den Positionen)",
                    "", null, null, null, rest, inv.Data.LinesVerified, null));
        }
        Rows = rows;
    }

    public static DateOnly EffectiveDate(InvoiceRecord i) => i.Data.InvoiceDate ?? DateOnly.FromDateTime(i.MailReceived.LocalDateTime);

    public static decimal NetOf(InvoiceRecord i) =>
        i.Data.NetAmount
        ?? (i.Data.GrossAmount is { } g && i.Data.TaxAmount is { } t ? g - t : (decimal?)null)
        ?? i.Data.GrossAmount
        ?? i.Data.Lines.Sum(l => l.LineTotal ?? 0);

    /// <summary>"ali yilmaz", "Ali  Yilmaz" and "ALI YILMAZ" are the same person.</summary>
    public static string NormalizeWorker(string worker)
    {
        var words = worker.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(w => w.Length <= 2 && w.EndsWith('.') ? w.ToUpperInvariant()
            : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }

    /// <summary>Price change of this purchase compared with the previous purchase of the same product.</summary>
    private static decimal? ChangeAt(ProductGroup g, long invoiceId)
    {
        var list = g.Purchases;
        var idx = list.ToList().FindIndex(p => p.InvoiceId == invoiceId);
        if (idx <= 0) return null;
        var now = list[idx].Line.UnitPrice;
        var before = list[idx - 1].Line.UnitPrice;
        return now is { } n && before is > 0 and var b ? Math.Round((n - b) / b * 100m, 1) : (decimal?)null;
    }

    public decimal Total => Rows.Sum(r => r.Amount);
}
