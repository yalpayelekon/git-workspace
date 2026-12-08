using System.IO;
using System.Text;

namespace GitWorkspace.Core;

public enum FilePreviewKind
{
    Text,
    Image,
    Pdf,
}

public sealed record FilePreview(string Text, bool IsText, FilePreviewKind Kind = FilePreviewKind.Text, string? AbsolutePath = null)
{
    public bool IsMedia => Kind is FilePreviewKind.Image or FilePreviewKind.Pdf;
}

public static class Files
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp",
    };

    public static int PreviewLimit => Math.Clamp(AppSettings.Current.PreviewLimitBytes, 256 * 1024, 32 * 1024 * 1024);

    public static string PreviewLimitLabel
    {
        get
        {
            var mb = PreviewLimit / (1024.0 * 1024.0);
            return mb >= 10 ? $"{mb:0} MB" : $"{mb:0.##} MB";
        }
    }

    public static string ExceedsPreviewLimitMessage(string subject) =>
        $"{subject} exceeds the {PreviewLimitLabel} preview limit.";

    public static FilePreviewKind DetectKind(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return FilePreviewKind.Pdf;
        if (ImageExtensions.Contains(extension)) return FilePreviewKind.Image;
        return FilePreviewKind.Text;
    }

    public static async Task<FilePreview> ReadAsync(string path)
    {
        try
        {
            var absolute = Path.GetFullPath(path);
            var kind = DetectKind(absolute);
            if (kind is FilePreviewKind.Image or FilePreviewKind.Pdf)
            {
                // Media viewers stream from disk; do not apply the text preview size cap.
                if (!File.Exists(absolute)) return new("Unable to read file: file not found.", false);
                return new("", false, kind, absolute);
            }

            var limit = PreviewLimit;
            // Bound the read itself, including files that grow after the length check.
            await using var file = new FileStream(absolute, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length > limit) return new(ExceedsPreviewLimitMessage("File"), false);
            var bytes = new byte[limit + 1];
            var length = 0;
            while (length < bytes.Length)
            {
                var read = await file.ReadAsync(bytes.AsMemory(length));
                if (read == 0) break;
                length += read;
            }
            if (length > limit) return new(ExceedsPreviewLimitMessage("File"), false);
            Encoding encoding = new UTF8Encoding(false, true);
            var offset = 0;
            if (length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191) offset = 3;
            else if (length >= 2 && bytes[0] == 255 && bytes[1] == 254) { encoding = Encoding.Unicode; offset = 2; }
            else if (length >= 2 && bytes[0] == 254 && bytes[1] == 255) { encoding = Encoding.BigEndianUnicode; offset = 2; }
            else if (Array.IndexOf(bytes, (byte)0, 0, length) >= 0) return new("Binary file: text preview is unavailable.", false);
            return new(encoding.GetString(bytes, offset, length - offset), true);
        }
        catch (DecoderFallbackException) { return new("This file is not UTF-8 or BOM-marked UTF-16 text.", false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new($"Unable to read file: {ex.Message}", false); }
    }

    public static async Task WriteAsync(string path, string text)
    {
        var normalized = text.Replace("\r\n", "\n");
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(normalized);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await file.WriteAsync(bytes);
        await file.FlushAsync();
    }
}
