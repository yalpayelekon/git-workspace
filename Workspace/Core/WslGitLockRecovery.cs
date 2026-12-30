using System.IO;
using System.Reflection;
using System.Text;

namespace GitWorkspace.Core;

internal static class WslGitLockRecovery
{
    internal static async Task<string?> PrepareAsync(string root, string gitPaths, Action<string> log, CancellationToken cancellation)
    {
        if (!Processes.TryWslPath(root, out var distribution, out _)) return "Not a WSL checkout.";
        var paths = gitPaths.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(path => path.TrimEnd('\r')).ToArray();
        if (paths.Length != GitLockRecovery.GitPaths.Length || paths.Any(path => !path.StartsWith('/') || path.Contains('\0')))
            return "WSL lock recovery could not resolve the Git lock paths safely.";
        try
        {
            var active = GitLockRecovery.ActiveGitProcess();
            if (active != null) return "WSL lock recovery: " + active;
            var wsl = Path.Combine(Environment.SystemDirectory, "wsl.exe");
            var id = await Processes.RunAsync(wsl, ["--distribution", distribution, "--exec", "id", "-u"], Environment.SystemDirectory, cancellation);
            if (id.ExitCode != 0 || !uint.TryParse(id.Output.Trim(), out var uid))
                return "WSL lock recovery could not identify the distribution user.";
            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("GitWorkspace.Assets.wsl-lock-recovery.py")
                ?? throw new IOException("WSL lock recovery helper is missing.");
            using var reader = new StreamReader(resource, Encoding.UTF8);
            var script = await reader.ReadToEndAsync(cancellation);
            var args = new[] { "--distribution", distribution, "--user", "root", "--cd", "/", "--exec", "python3", "-I", "-c", script, uid.ToString(), "-" }.Concat(paths);
            var result = await Processes.RunAsync(wsl, args, Environment.SystemDirectory, cancellation);
            if (result.ExitCode == 42 && !result.Truncated)
            {
                if (!string.IsNullOrWhiteSpace(result.Error)) log(result.Error.Trim());
                const string marker = "WSL_FALLBACK:";
                var line = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(value => value.StartsWith(marker, StringComparison.Ordinal));
                if (line == null) return "WSL lock recovery did not identify the lock for the Windows fallback.";
                var linuxPath = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(line[marker.Length..].Trim()));
                if (!linuxPath.StartsWith('/') || linuxPath.Contains('\0')) return "Invalid WSL lock path.";
                var translated = await Processes.RunAsync(wsl, ["--distribution", distribution, "--exec", "wslpath", "-w", linuxPath], Environment.SystemDirectory, cancellation);
                if (translated.ExitCode != 0 || translated.Truncated) return "Could not translate the WSL lock path for Windows recovery.";
                var windowsPath = translated.Output.TrimEnd('\r', '\n');
                if (!Path.IsPathFullyQualified(windowsPath) || windowsPath.StartsWith(@"\\", StringComparison.Ordinal))
                    return "The lock is not on a local Windows drive; it was left intact.";
                var drive = new DriveInfo(Path.GetPathRoot(windowsPath)!);
                if (drive.DriveType != DriveType.Fixed || !drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    return "Windows fallback requires a local NTFS drive; the lock was left intact.";
                string? CheckLinux()
                {
                    var scanArgs = new[] { "--distribution", distribution, "--user", "root", "--cd", "/", "--exec", "python3", "-I", "-c", script, uid.ToString(), "@scan", linuxPath };
                    var scan = Processes.RunAsync(wsl, scanArgs, Environment.SystemDirectory, cancellation).GetAwaiter().GetResult();
                    return scan.ExitCode == 0 && !scan.Truncated ? null : "WSL process inspection failed: " + scan.Display;
                }
                return await GitLockRecovery.PrepareSingleAsync(windowsPath, log, CheckLinux, cancellation);
            }
            if (!string.IsNullOrWhiteSpace(result.Output)) log(result.Output.Trim());
            if (result.ExitCode != 0 || result.Truncated)
                return "WSL lock recovery could not verify safe access: " + result.Display;
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "WSL lock recovery could not verify safe access: " + ex.Message;
        }
    }
}
