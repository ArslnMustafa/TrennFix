using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using TrennFix.App.Services;
using TrennFix.Core.Categorization;
using TrennFix.Core.Export;
using TrennFix.Core.Scanning;
using TrennFix.Core.Storage;

namespace TrennFix.App;

public partial class AnalysisWindow : Window
{
    private readonly InvoiceDatabase _db;
    private readonly AppSettings _settings;
    private CancellationTokenSource? _cts;

    public AnalysisWindow(InvoiceDatabase db, AppSettings settings)
    {
        InitializeComponent();
        _db = db;
        _settings = settings;
        ToDate.SelectedDate = DateTime.Today;
        FromDate.SelectedDate = DateTime.Today.AddYears(-1).AddDays(1);
        AiHint.Text = AiSetup.IsConfigured(settings)
            ? $"Es werden nur Produktbezeichnungen, Einheiten und Lieferantennamen an die KI ({AiCategorizer.Model}) gesendet – keine Preise, Bankdaten oder Namen von Arbeitern."
            : "Kein API-Schlüssel hinterlegt (Einstellungen → KI & Kategorien). Ohne KI erscheinen neue Produkte als \"Nicht kategorisiert\".";
        UseAi.IsEnabled = AiSetup.IsConfigured(settings);
        UseAi.IsChecked = UseAi.IsEnabled;
        Closing += (_, e) => { if (_cts is not null) { _cts.Cancel(); e.Cancel = true; } };
        UpdateInfo();
    }

    private (DateOnly From, DateOnly To) Period() =>
        (DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today.AddYears(-1)), DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today));

    private void OnPeriodChanged(object? sender, EventArgs e) => UpdateInfo();

    private void UpdateInfo()
    {
        if (InfoText is null || FromDate.SelectedDate is null || ToDate.SelectedDate is null) return;
        var (from, to) = Period();
        var invoices = _db.GetInvoices().Where(i => SpendingReport.EffectiveDate(i) >= from && SpendingReport.EffectiveDate(i) <= to).ToList();
        var missing = new CategoryService(_db).CountMissing(invoices);
        InfoText.Text = $"{invoices.Count} Rechnungen im Zeitraum · {invoices.Sum(i => i.Data.Lines.Count)} Positionen · {missing} Produkte noch ohne Kategorie";
    }

    private void OnLastYear(object sender, RoutedEventArgs e) => SetPeriod(DateTime.Today.AddYears(-1).AddDays(1), DateTime.Today);
    private void OnThisYear(object sender, RoutedEventArgs e) => SetPeriod(new DateTime(DateTime.Today.Year, 1, 1), DateTime.Today);
    private void OnLastYearCalendar(object sender, RoutedEventArgs e) =>
        SetPeriod(new DateTime(DateTime.Today.Year - 1, 1, 1), new DateTime(DateTime.Today.Year - 1, 12, 31));

    private void SetPeriod(DateTime from, DateTime to)
    {
        FromDate.SelectedDate = from;
        ToDate.SelectedDate = to;
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        var (from, to) = Period();
        if (to < from) { MessageBox.Show(this, "Das Bis-Datum liegt vor dem Von-Datum.", Title); return; }

        var dlg = new SaveFileDialog
        {
            Filter = "Excel-Datei (*.xlsx)|*.xlsx",
            FileName = $"Ausgabenanalyse_{from:yyyy-MM-dd}_bis_{to:yyyy-MM-dd}.xlsx",
        };
        if (dlg.ShowDialog(this) != true) return;

        _cts = new CancellationTokenSource();
        CreateButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        var progress = new Progress<string>(t => ProgressText.Text = t);
        try
        {
            var useAi = UseAi.IsChecked == true;
            var ct = _cts.Token;
            await Task.Run(async () =>
            {
                if (useAi)
                {
                    var invoices = _db.GetInvoices().Where(i => SpendingReport.EffectiveDate(i) >= from && SpendingReport.EffectiveDate(i) <= to);
                    var n = await new CategoryService(_db).CategorizeMissingAsync(AiSetup.Create(_settings), _settings.ProductCategories,
                        invoices, progress, ct);
                    ((IProgress<string>)progress).Report($"{n} Produkte per KI eingeordnet.");
                }
                ((IProgress<string>)progress).Report("Excel-Datei wird erstellt …");
                SpendingReportExporter.Export(new SpendingReport(_db, from, to), dlg.FileName, _settings.PriceAlertPercent);
            }, ct);
            ProgressText.Text = "Fertig: " + dlg.FileName;
            Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "Abgebrochen.";
        }
        catch (Exception ex)
        {
            ProgressText.Text = "";
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            CreateButton.IsEnabled = true;
            Progress.Visibility = Visibility.Collapsed;
            UpdateInfo();
        }
    }
}
