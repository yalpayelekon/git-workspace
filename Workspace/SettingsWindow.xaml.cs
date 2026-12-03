using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GitWorkspace.Core;
using Microsoft.Win32;

namespace GitWorkspace;

public partial class SettingsWindow : Window
{
    private readonly AppSettings draft;

    public SettingsWindow(AppSettings? settings = null)
    {
        InitializeComponent();
        draft = (settings ?? AppSettings.Current).Clone();
        PopulateFonts();
        LoadDraft();
        FontFamilyBox.DropDownClosed += (_, _) => ClearComboTextSelection(FontFamilyBox);
        ThemeBox.DropDownClosed += (_, _) => ClearComboTextSelection(ThemeBox);
    }

    private static void ClearComboTextSelection(System.Windows.Controls.ComboBox combo)
    {
        combo.Dispatcher.BeginInvoke(() =>
        {
            var editable = combo.Template?.FindName("PART_EditableTextBox", combo) as System.Windows.Controls.TextBox;
            if (editable == null) return;
            editable.CaretIndex = editable.Text?.Length ?? 0;
            editable.SelectionLength = 0;
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public AppSettings Result => draft;

    private void PopulateFonts()
    {
        var families = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!string.IsNullOrWhiteSpace(draft.FontFamily) &&
            !families.Contains(draft.FontFamily, StringComparer.OrdinalIgnoreCase))
            families.Insert(0, draft.FontFamily);
        FontFamilyBox.ItemsSource = families;
    }

    private void LoadDraft()
    {
        FontFamilyBox.Text = draft.FontFamily;
        FontSizeBox.Text = draft.FontSize.ToString("0.##");
        TabWidthBox.Text = draft.TabWidth.ToString();
        WordWrapBox.IsChecked = draft.WordWrap;
        LineNumbersBox.IsChecked = draft.ShowLineNumbers;

        SelectTheme(draft.Theme);

        HistoryDepthBox.Text = draft.HistoryDepth.ToString();
        PreviewLimitBox.Text = (draft.PreviewLimitBytes / (1024.0 * 1024.0)).ToString("0.##");
        AutoFetchBox.IsChecked = draft.AutoFetch;
        AutoFetchIntervalBox.Text = draft.AutoFetchIntervalMinutes.ToString();

        TerminalFontSizeBox.Text = draft.TerminalFontSize.ToString("0.##");
        TerminalScrollbackBox.Text = draft.TerminalScrollback.ToString();

        GitPathBox.Text = draft.GitPath;
        FlutterPathBox.Text = draft.FlutterPath;
        DartPathBox.Text = draft.DartPath;
        GoplsPathBox.Text = draft.GoplsPath;
        PythonLspPathBox.Text = draft.PythonLspPath;
        TypeScriptLspPathBox.Text = draft.TypeScriptLspPath;
        RustAnalyzerPathBox.Text = draft.RustAnalyzerPath;
        CSharpLspPathBox.Text = draft.CSharpLspPath;
        PhpLspPathBox.Text = draft.PhpLspPath;
        ClangdPathBox.Text = draft.ClangdPath;

        RememberSearchBox.IsChecked = draft.RememberSearchOptions;
    }

    private void SelectTheme(string theme)
    {
        foreach (ComboBoxItem item in ThemeBox.Items)
        {
            if (string.Equals(item.Tag as string, theme, StringComparison.OrdinalIgnoreCase))
            {
                ThemeBox.SelectedItem = item;
                return;
            }
        }
        ThemeBox.SelectedIndex = 0;
    }

    private bool TryApplyDraft()
    {
        if (!TryParseDouble(FontSizeBox.Text, out var fontSize) || fontSize is < 8 or > 48)
        {
            MessageBox.Show(this, "Font size must be between 8 and 48.", Title);
            Tabs.SelectedIndex = 0;
            FontSizeBox.Focus();
            return false;
        }
        if (!TryParseInt(TabWidthBox.Text, out var tabWidth) || tabWidth is < 1 or > 16)
        {
            MessageBox.Show(this, "Tab width must be between 1 and 16.", Title);
            Tabs.SelectedIndex = 0;
            TabWidthBox.Focus();
            return false;
        }
        if (!TryParseInt(HistoryDepthBox.Text, out var history) || history is < 10 or > 5000)
        {
            MessageBox.Show(this, "History depth must be between 10 and 5000.", Title);
            Tabs.SelectedIndex = 2;
            HistoryDepthBox.Focus();
            return false;
        }
        if (!TryParseDouble(PreviewLimitBox.Text, out var previewMb) || previewMb is < 0.25 or > 32)
        {
            MessageBox.Show(this, "Preview size limit must be between 0.25 and 32 MB.", Title);
            Tabs.SelectedIndex = 2;
            PreviewLimitBox.Focus();
            return false;
        }
        if (!TryParseInt(AutoFetchIntervalBox.Text, out var interval) || interval is < 1 or > 120)
        {
            MessageBox.Show(this, "Auto-fetch interval must be between 1 and 120 minutes.", Title);
            Tabs.SelectedIndex = 2;
            AutoFetchIntervalBox.Focus();
            return false;
        }
        if (!TryParseDouble(TerminalFontSizeBox.Text, out var terminalFont) || terminalFont is < 8 or > 48)
        {
            MessageBox.Show(this, "Terminal font size must be between 8 and 48.", Title);
            Tabs.SelectedIndex = 3;
            TerminalFontSizeBox.Focus();
            return false;
        }
        if (!TryParseInt(TerminalScrollbackBox.Text, out var scrollback) || scrollback is < 500 or > 50000)
        {
            MessageBox.Show(this, "Terminal scrollback must be between 500 and 50000.", Title);
            Tabs.SelectedIndex = 3;
            TerminalScrollbackBox.Focus();
            return false;
        }

        draft.FontFamily = string.IsNullOrWhiteSpace(FontFamilyBox.Text) ? "Consolas" : FontFamilyBox.Text.Trim();
        draft.FontSize = fontSize;
        draft.TabWidth = tabWidth;
        draft.WordWrap = WordWrapBox.IsChecked == true;
        draft.ShowLineNumbers = LineNumbersBox.IsChecked == true;
        draft.Theme = (ThemeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Dark";
        draft.HistoryDepth = history;
        draft.PreviewLimitBytes = (int)Math.Round(previewMb * 1024 * 1024);
        draft.AutoFetch = AutoFetchBox.IsChecked == true;
        draft.AutoFetchIntervalMinutes = interval;
        draft.TerminalFontSize = terminalFont;
        draft.TerminalScrollback = scrollback;
        draft.GitPath = GitPathBox.Text;
        draft.FlutterPath = FlutterPathBox.Text;
        draft.DartPath = DartPathBox.Text;
        draft.GoplsPath = GoplsPathBox.Text;
        draft.PythonLspPath = PythonLspPathBox.Text;
        draft.TypeScriptLspPath = TypeScriptLspPathBox.Text;
        draft.RustAnalyzerPath = RustAnalyzerPathBox.Text;
        draft.CSharpLspPath = CSharpLspPathBox.Text;
        draft.PhpLspPath = PhpLspPathBox.Text;
        draft.ClangdPath = ClangdPathBox.Text;
        draft.RememberSearchOptions = RememberSearchBox.IsChecked == true;
        draft.Normalize();
        return true;
    }

    private void OkClick(object sender, RoutedEventArgs e)
    {
        if (!TryApplyDraft()) return;
        DialogResult = true;
        Close();
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BrowseToolClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name } || FindName(name) is not TextBox box) return;
        var dialog = new OpenFileDialog
        {
            Title = "Select executable",
            Filter = "Executables (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (!string.IsNullOrWhiteSpace(box.Text))
        {
            try
            {
                dialog.InitialDirectory = System.IO.Path.GetDirectoryName(box.Text);
                dialog.FileName = System.IO.Path.GetFileName(box.Text);
            }
            catch { }
        }
        if (dialog.ShowDialog(this) == true) box.Text = dialog.FileName;
    }

    private static bool TryParseDouble(string text, out double value)
    {
        var parsed = double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture, out value)
            || double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        if (!parsed || !double.IsFinite(value))
        {
            value = 0;
            return false;
        }
        return true;
    }

    private static bool TryParseInt(string text, out int value) =>
        int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.CurrentCulture, out value)
        || int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out value);
}
