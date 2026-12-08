using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using GitWorkspace.Core;

namespace GitWorkspace;

public sealed class DocumentView : TabControl, IDisposable
{
    private readonly TabItem fileTab;
    private readonly TextEditor file = FileEditor(), staged = Editor(), unstaged = Editor();
    private readonly Image imageView = new() { Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
    private readonly ScrollViewer imageScroller;
    private readonly DiagnosticRenderer diagnostics = new();
    private WebView2? pdfView;
    private Task? pdfInitialization;
    private bool suppressTextChanged;
    private bool disposed;
    private int mediaGeneration;
    private string cleanText = "";
    private string cleanHash = HashText("");
    private DateTime cleanWriteTimeUtc = DateTime.MinValue;
    public string RelativePath { get; private set; }
    public bool IsDirty { get; private set; }
    public bool CanEdit { get; private set; }
    public bool DiskChangedWhileDirty { get; private set; }
    public string CleanHash => cleanHash;
    public DateTime CleanWriteTimeUtc => cleanWriteTimeUtc;
    public string CurrentText => file.Text;
    public TextEditor FileEditorControl => file;
    public event Action? DirtyChanged;
    public event Action? ContentChanged;

    public DocumentView(string path)
    {
        RelativePath = path;
        imageScroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Grid { Children = { imageView } },
            Padding = new Thickness(8),
        };
        ApplyEditorSettings();
        file.TextArea.TextView.BackgroundRenderers.Add(diagnostics);
        file.TextChanged += (_, _) =>
        {
            if (suppressTextChanged || !CanEdit) return;
            var dirty = !string.Equals(file.Text, cleanText, StringComparison.Ordinal);
            if (dirty != IsDirty)
            {
                IsDirty = dirty;
                if (!dirty) DiskChangedWhileDirty = false;
                DirtyChanged?.Invoke();
            }
            if (IsDirty) ContentChanged?.Invoke();
        };
        fileTab = new TabItem { Header = "File", Content = file };
        Items.Add(fileTab);
        Items.Add(new TabItem { Header = "Staged diff", Content = staged });
        Items.Add(new TabItem { Header = "Working tree diff", Content = unstaged });
        staged.TextArea.TextView.LineTransformers.Add(new DiffColors());
        unstaged.TextArea.TextView.LineTransformers.Add(new DiffColors());
    }

    public void Update(FilePreview preview, string stagedText, string unstagedText, bool selectDiff, DateTime writeTimeUtc = default)
    {
        staged.Text = stagedText.Replace("\r\n", "\n");
        unstaged.Text = unstagedText.Replace("\r\n", "\n");
        if (selectDiff) SelectedIndex = stagedText is not "No staged changes." && !stagedText.StartsWith("Untracked") ? 1 : 2;

        // Callers refresh diffs above; skip replacing the File buffer while dirty.
        if (IsDirty) return;

        ApplyFilePreview(preview, writeTimeUtc);
    }

    public void UpdateDiffsOnly(string stagedText, string unstagedText)
    {
        staged.Text = stagedText.Replace("\r\n", "\n");
        unstaged.Text = unstagedText.Replace("\r\n", "\n");
    }

    public void NoteDiskChangedWhileDirty()
    {
        if (!IsDirty || DiskChangedWhileDirty) return;
        DiskChangedWhileDirty = true;
        DirtyChanged?.Invoke();
    }

    public void MarkClean(string savedText, DateTime writeTimeUtc)
    {
        var normalized = savedText.Replace("\r\n", "\n");
        suppressTextChanged = true;
        try
        {
            ShowTextEditor();
            if (!string.Equals(file.Text, normalized, StringComparison.Ordinal))
                file.Text = normalized;
            cleanText = normalized;
            cleanHash = HashText(normalized);
            cleanWriteTimeUtc = writeTimeUtc;
            CanEdit = true;
            file.IsReadOnly = false;
            IsDirty = false;
            DiskChangedWhileDirty = false;
        }
        finally { suppressTextChanged = false; }
        DirtyChanged?.Invoke();
    }

    public void RevertToDisk(FilePreview preview, DateTime writeTimeUtc)
    {
        IsDirty = false;
        DiskChangedWhileDirty = false;
        ApplyFilePreview(preview, writeTimeUtc);
        DirtyChanged?.Invoke();
    }

    private void ApplyFilePreview(FilePreview preview, DateTime writeTimeUtc)
    {
        cleanWriteTimeUtc = writeTimeUtc == default ? DateTime.MinValue : writeTimeUtc;
        IsDirty = false;
        DiskChangedWhileDirty = false;
        cleanText = "";
        cleanHash = HashText("");

        if (preview.Kind == FilePreviewKind.Image && !string.IsNullOrEmpty(preview.AbsolutePath))
        {
            CanEdit = false;
            ShowImage(preview.AbsolutePath);
            return;
        }

        if (preview.Kind == FilePreviewKind.Pdf && !string.IsNullOrEmpty(preview.AbsolutePath))
        {
            CanEdit = false;
            _ = ShowPdfAsync(preview.AbsolutePath);
            return;
        }

        var normalized = preview.Text.Replace("\r\n", "\n");
        suppressTextChanged = true;
        try
        {
            CanEdit = preview.IsText;
            ShowTextEditor();
            file.IsReadOnly = !CanEdit;
            if (!string.Equals(file.Text, normalized, StringComparison.Ordinal))
                file.Text = normalized;
            cleanText = CanEdit ? normalized : "";
            cleanHash = HashText(cleanText);
        }
        finally { suppressTextChanged = false; }
        file.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    private void ShowTextEditor()
    {
        mediaGeneration++;
        imageView.Source = null;
        if (!ReferenceEquals(fileTab.Content, file))
            fileTab.Content = file;
    }

    private void ShowImage(string absolutePath)
    {
        mediaGeneration++;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.UriSource = new Uri(absolutePath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            imageView.Source = bitmap;
            fileTab.Content = imageScroller;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            ShowTextEditor();
            CanEdit = false;
            file.IsReadOnly = true;
            file.Text = $"Unable to preview image: {ex.Message}";
        }
    }

    private async Task ShowPdfAsync(string absolutePath)
    {
        var generation = ++mediaGeneration;
        try
        {
            pdfView ??= CreatePdfView();
            fileTab.Content = pdfView;
            pdfInitialization ??= InitializePdfViewAsync(pdfView);
            await pdfInitialization;

            if (disposed || generation != mediaGeneration || pdfView.CoreWebView2 == null) return;
            pdfView.CoreWebView2.Navigate(new Uri(absolutePath, UriKind.Absolute).AbsoluteUri);
        }
        catch (Exception ex)
        {
            if (disposed || generation != mediaGeneration) return;
            ShowTextEditor();
            CanEdit = false;
            file.IsReadOnly = true;
            file.Text = $"Unable to preview PDF: {ex.Message}";
        }
    }

    private static async Task InitializePdfViewAsync(WebView2 view)
    {
        await view.EnsureCoreWebView2Async();
        var core = view.CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
    }

    private static WebView2 CreatePdfView()
    {
        AppPaths.EnsureRoot();
        return new WebView2
        {
            CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = Path.Combine(AppPaths.RootDirectory, "WebView2-Media"),
            },
        };
    }

    public void SetDiagnostics(IReadOnlyList<Problem> problems)
    {
        diagnostics.Problems = problems;
        file.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    public void GoTo(int line, int column)
    {
        SelectedIndex = 0;
        if (!ReferenceEquals(fileTab.Content, file)) return;
        line = Math.Clamp(line, 1, file.Document.LineCount);
        column = Math.Clamp(column, 1, file.Document.GetLineByNumber(line).Length + 1);
        file.TextArea.Caret.Location = new(line, column);
        file.ScrollTo(line, column); file.Focus();
    }

    public void Retarget(string path) => RelativePath = path;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        mediaGeneration++;
        imageView.Source = null;
        if (pdfView != null)
        {
            pdfView.Dispose();
            pdfView = null;
        }
    }

    public static string HashText(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")));
        return Convert.ToHexString(bytes);
    }

    private static TextEditor FileEditor()
    {
        var editor = new TextEditor
        {
            Text = "",
            IsReadOnly = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new(8)
        };
        ApplyEditorSettings(editor);
        return editor;
    }

    public static TextEditor Editor(string text = "")
    {
        var editor = new TextEditor
        {
            Text = text.Replace("\r\n", "\n"),
            IsReadOnly = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new(8)
        };
        ApplyEditorSettings(editor);
        return editor;
    }

    public static TextEditor DiffEditor(string text)
    {
        var editor = Editor(text);
        editor.TextArea.TextView.LineTransformers.Add(new DiffColors());
        return editor;
    }

    public static void ApplyEditorSettings(TextEditor editor, AppSettings? settings = null)
    {
        settings ??= AppSettings.Current;
        editor.FontFamily = new FontFamily(settings.FontFamily);
        editor.FontSize = settings.FontSize;
        editor.WordWrap = settings.WordWrap;
        editor.ShowLineNumbers = settings.ShowLineNumbers;
        editor.Options.IndentationSize = settings.TabWidth;
        var light = string.Equals(settings.Theme, "Light", StringComparison.OrdinalIgnoreCase);
        editor.Background = new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 30, 30));
        editor.Foreground = new SolidColorBrush(light ? Color.FromRgb(30, 30, 30) : Color.FromRgb(212, 212, 212));
        editor.LineNumbersForeground = new SolidColorBrush(light ? Color.FromRgb(110, 110, 110) : Color.FromRgb(176, 176, 176));
    }

    public void ApplyEditorSettings(AppSettings? settings = null)
    {
        settings ??= AppSettings.Current;
        ApplyEditorSettings(file, settings);
        ApplyEditorSettings(staged, settings);
        ApplyEditorSettings(unstaged, settings);
        var light = string.Equals(settings.Theme, "Light", StringComparison.OrdinalIgnoreCase);
        imageScroller.Background = new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 30, 30));
    }

    private sealed class DiffColors : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(ICSharpCode.AvalonEdit.Document.DocumentLine line)
        {
            var text = CurrentContext.Document.GetText(line);
            var brush = text.StartsWith('+') ? Brushes.LightGreen : text.StartsWith('-') ? Brushes.LightCoral : text.StartsWith("@@") ? Brushes.LightSkyBlue : null;
            if (brush != null) ChangeLinePart(line.Offset, line.EndOffset, element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }

    private sealed class DiagnosticRenderer : IBackgroundRenderer
    {
        public IReadOnlyList<Problem> Problems { get; set; } = Array.Empty<Problem>();
        public KnownLayer Layer => KnownLayer.Selection;
        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Problems.Count == 0 || textView.Document == null) return;
            textView.EnsureVisualLines();
            foreach (var problem in Problems)
            {
                var lineNumber = Math.Clamp(problem.Line, 1, textView.Document.LineCount);
                var line = textView.Document.GetLineByNumber(lineNumber);
                var column = Math.Clamp(problem.Column, 1, line.Length + 1);
                var start = line.Offset + column - 1;
                var end = Math.Min(line.EndOffset, start + Math.Max(1, Math.Min(24, line.EndOffset - start)));
                if (end <= start) end = Math.Min(line.EndOffset, start + 1);
                if (start >= line.EndOffset && line.Length > 0) { start = line.EndOffset - 1; end = line.EndOffset; }
                var brush = problem.Severity.Equals("error", StringComparison.OrdinalIgnoreCase) ? Brushes.IndianRed
                    : problem.Severity.Equals("warning", StringComparison.OrdinalIgnoreCase) ? Brushes.Goldenrod
                    : Brushes.DodgerBlue;
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new ICSharpCode.AvalonEdit.Document.TextSegment { StartOffset = start, EndOffset = end }))
                {
                    var y = rect.Bottom - 1.5;
                    var geometry = new StreamGeometry();
                    using (var context = geometry.Open())
                    {
                        context.BeginFigure(new Point(rect.Left, y), false, false);
                        var up = true;
                        for (var x = rect.Left; x < rect.Right; x += 3)
                        {
                            context.LineTo(new Point(x, up ? y - 2 : y + 1), true, false);
                            up = !up;
                        }
                    }
                    geometry.Freeze();
                    drawingContext.DrawGeometry(null, new Pen(brush, 1.2), geometry);
                }
            }
        }
    }
}
