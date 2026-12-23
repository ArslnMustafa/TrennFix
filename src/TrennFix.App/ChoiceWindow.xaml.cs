using System.Windows;

namespace TrennFix.App;

/// <summary>Small dialog: pick a value from a list or type a new one (worker, category).</summary>
public partial class ChoiceWindow : Window
{
    public string Value => Choice.Text.Trim();

    public ChoiceWindow(string title, string prompt, IEnumerable<string> options, string? current, bool allowFreeText = true)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        Choice.ItemsSource = options.Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        Choice.IsEditable = allowFreeText;
        Choice.Text = current ?? "";
        if (!allowFreeText && current is not null) Choice.SelectedItem = current;
        Loaded += (_, _) => Choice.Focus();
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
