using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GitWorkspace.Core;

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static AppSettings current = Load();

    public static AppSettings Current => current;

    public static event Action? Changed;

    // Editor
    public string FontFamily { get; set; } = "Consolas";
    public double FontSize { get; set; } = 13;
    public bool WordWrap { get; set; }
    public bool ShowLineNumbers { get; set; } = true;
    public int TabWidth { get; set; } = 4;

    // Appearance
    public string Theme { get; set; } = "Dark";

    // Git
    public int HistoryDepth { get; set; } = 150;
    public bool AutoFetch { get; set; }
    public int AutoFetchIntervalMinutes { get; set; } = 5;
    public int PreviewLimitBytes { get; set; } = 2 * 1024 * 1024;

    // Terminal
    public double TerminalFontSize { get; set; } = 13;
    public int TerminalScrollback { get; set; } = 5000;

    // Tool / language-server path overrides (empty = discover on PATH)
    public string GitPath { get; set; } = "";
    public string FlutterPath { get; set; } = "";
    public string DartPath { get; set; } = "";
    public string GoplsPath { get; set; } = "";
    public string PythonLspPath { get; set; } = "";
    public string TypeScriptLspPath { get; set; } = "";
    public string RustAnalyzerPath { get; set; } = "";
    public string CSharpLspPath { get; set; } = "";
    public string PhpLspPath { get; set; } = "";
    public string ClangdPath { get; set; } = "";

    // Search
    public bool RememberSearchOptions { get; set; } = true;
    public bool SearchMatchCase { get; set; }
    public bool SearchWholeWord { get; set; }
    public bool SearchUseRegex { get; set; }
    public string SearchInclude { get; set; } = "";
    public string SearchExclude { get; set; } = "";

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)
        ?? new AppSettings();

    public void Normalize()
    {
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? "Consolas" : FontFamily.Trim();
        FontSize = Math.Clamp(FontSize, 8, 48);
        TabWidth = Math.Clamp(TabWidth, 1, 16);
        Theme = string.Equals(Theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        HistoryDepth = Math.Clamp(HistoryDepth, 10, 5000);
        AutoFetchIntervalMinutes = Math.Clamp(AutoFetchIntervalMinutes, 1, 120);
        PreviewLimitBytes = Math.Clamp(PreviewLimitBytes, 256 * 1024, 32 * 1024 * 1024);
        TerminalFontSize = Math.Clamp(TerminalFontSize, 8, 48);
        TerminalScrollback = Math.Clamp(TerminalScrollback, 500, 50000);
        GitPath = NormalizePath(GitPath);
        FlutterPath = NormalizePath(FlutterPath);
        DartPath = NormalizePath(DartPath);
        GoplsPath = NormalizePath(GoplsPath);
        PythonLspPath = NormalizePath(PythonLspPath);
        TypeScriptLspPath = NormalizePath(TypeScriptLspPath);
        RustAnalyzerPath = NormalizePath(RustAnalyzerPath);
        CSharpLspPath = NormalizePath(CSharpLspPath);
        PhpLspPath = NormalizePath(PhpLspPath);
        ClangdPath = NormalizePath(ClangdPath);
        SearchInclude ??= "";
        SearchExclude ??= "";
    }

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile)) return new AppSettings();
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile), JsonOptions)
                ?? new AppSettings();
            loaded.Normalize();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        settings.Normalize();
        AppPaths.EnsureRoot();
        File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(settings, JsonOptions));
        current = settings.Clone();
        Changed?.Invoke();
    }

    public static void Reload()
    {
        current = Load();
        Changed?.Invoke();
    }

    public static string? OverrideOrNull(string path) =>
        string.IsNullOrWhiteSpace(path) ? null : path.Trim();

    private static string NormalizePath(string? path) => string.IsNullOrWhiteSpace(path) ? "" : path.Trim().Trim('"');
}
