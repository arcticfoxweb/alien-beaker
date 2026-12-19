using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AlienBeaker.Desktop.Backend;

public sealed record MobileExportRequest(
    string Target,      // "both" | "android" | "ios"
    string AppName,
    string PackageName,
    string Mode,        // "eject" | "codegen"
    string DriveAddr,
    string Aml,
    string TouchAln = "",
    string? OutputBaseDir = null);

public sealed record MobileExportResult(
    bool Ok,
    string AppName,
    string PackageName,
    string Target,
    string Mode,
    string OutputDir,
    long CompileMs,
    IReadOnlyList<string> AndroidFiles,
    IReadOnlyList<string> IosFiles,
    string TouchAlnPath,
    string Error = "");

/// <summary>
/// Pure local AlienTouch Wave-3 native mobile exporter.
/// Spawns bundled `alien-touch-export` (.exe on Windows) over stdio JSON with zero network access,
/// strictly validates every emitted relative path against path traversal, and writes standalone
/// zero-Alien-runtime Android (Kotlin + Jetpack Compose M3) & iOS (Swift 6 + SwiftUI) projects.
/// </summary>
public static class MobileExportService
{
    public static string ResolveExporterBinary(string repoRoot)
    {
        var baseDir = AppContext.BaseDirectory;
        var exeName = OperatingSystem.IsWindows() ? "alien-touch-export.exe" : "alien-touch-export";
        var candidates = new[]
        {
            Path.Combine(repoRoot, "build", exeName),
            Path.Combine(repoRoot, exeName),
            Path.Combine(baseDir, exeName),
            Path.Combine(repoRoot, "bin", exeName),
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        throw new FileNotFoundException(
            $"Native mobile exporter binary '{exeName}' not found. Run `make touch-export-bin` from repo root.");
    }

    public static string SanitizeAppName(string? raw)
    {
        var sb = new StringBuilder(32);
        var cap = true;
        foreach (var ch in raw ?? string.Empty)
        {
            if (ch is >= 'a' and <= 'z')
            {
                sb.Append(cap ? char.ToUpperInvariant(ch) : ch);
                cap = false;
            }
            else if (ch is >= 'A' and <= 'Z')
            {
                sb.Append(ch);
                cap = false;
            }
            else if (ch is >= '0' and <= '9')
            {
                if (sb.Length == 0) sb.Append("App");
                sb.Append(ch);
                cap = false;
            }
            else
            {
                cap = true;
            }
            if (sb.Length >= 32) break;
        }
        return sb.Length >= 2 ? sb.ToString() : "AlienApp";
    }

    public static string DefaultPackageFor(string appName)
    {
        var clean = new string(appName.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(clean) || char.IsDigit(clean[0])) clean = "app" + clean;
        return $"io.alienbrowser.exported.{clean}";
    }

    public static async Task<MobileExportResult> ExportAsync(
        string repoRoot,
        MobileExportRequest req,
        CancellationToken ct = default)
    {
        var bin = ResolveExporterBinary(repoRoot);
        var appName = SanitizeAppName(req.AppName);
        var pkg = string.IsNullOrWhiteSpace(req.PackageName) ? DefaultPackageFor(appName) : req.PackageName.Trim();
        var target = req.Target is "android" or "ios" or "both" ? req.Target : "both";
        var mode = req.Mode is "eject" or "codegen" ? req.Mode : "eject";

        var payload = JsonSerializer.Serialize(new
        {
            target,
            app_name = appName,
            package = pkg,
            mode,
            drive_addr = req.DriveAddr ?? string.Empty,
            aml = req.Aml ?? string.Empty,
            touch_aln = req.TouchAln ?? string.Empty,
        });

        var psi = new ProcessStartInfo
        {
            FileName = bin,
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch {bin}");

        await proc.StandardInput.WriteAsync(payload);
        proc.StandardInput.Close();

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        var stdout = (await stdoutTask).Trim();
        var stderr = (await stderrTask).Trim();

        if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return new MobileExportResult(false, appName, pkg, target, mode, string.Empty, 0,
                Array.Empty<string>(), Array.Empty<string>(), string.Empty,
                $"Exporter failed (exit {proc.ExitCode}): {stderr}");
        }

        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        if (!root.TryGetProperty("ok", out var okEl) || !okEl.GetBoolean())
        {
            var err = root.TryGetProperty("error", out var eEl) ? (eEl.GetString() ?? "Unknown export error") : "Export failed";
            return new MobileExportResult(false, appName, pkg, target, mode, string.Empty, 0,
                Array.Empty<string>(), Array.Empty<string>(), string.Empty, err);
        }

        var finalAppName = root.GetProperty("app_name").GetString() ?? appName;
        var finalPkg = root.GetProperty("package").GetString() ?? pkg;
        var compileMs = root.TryGetProperty("compile_ms", out var msEl) ? msEl.GetInt64() : 0;
        var touchAln = root.TryGetProperty("touch_aln", out var taEl) ? (taEl.GetString() ?? string.Empty) : string.Empty;

        var baseExports = string.IsNullOrWhiteSpace(req.OutputBaseDir)
            ? Path.Combine(repoRoot, "build", "exports")
            : req.OutputBaseDir!;
        var outDir = Path.GetFullPath(Path.Combine(baseExports, finalAppName));
        Directory.CreateDirectory(outDir);

        var touchAlnPath = Path.Combine(outDir, $"{finalAppName}.touch.aln");
        if (!string.IsNullOrWhiteSpace(touchAln))
            await File.WriteAllTextAsync(touchAlnPath, touchAln, new UTF8Encoding(false), ct);

        var androidWritten = new List<string>();
        if (root.TryGetProperty("android_files", out var andArr) && andArr.ValueKind == JsonValueKind.Array && andArr.GetArrayLength() > 0)
        {
            var andRoot = Path.GetFullPath(Path.Combine(outDir, "android"));
            foreach (var item in andArr.EnumerateArray())
            {
                var rel = item.GetProperty("path").GetString() ?? string.Empty;
                var content = item.GetProperty("content").GetString() ?? string.Empty;
                WriteSafeRelativeFile(andRoot, rel, content);
                androidWritten.Add("android/" + rel);
            }
        }

        var iosWritten = new List<string>();
        if (root.TryGetProperty("ios_files", out var iosArr) && iosArr.ValueKind == JsonValueKind.Array && iosArr.GetArrayLength() > 0)
        {
            var iosRoot = Path.GetFullPath(Path.Combine(outDir, "ios"));
            foreach (var item in iosArr.EnumerateArray())
            {
                var rel = item.GetProperty("path").GetString() ?? string.Empty;
                var content = item.GetProperty("content").GetString() ?? string.Empty;
                WriteSafeRelativeFile(iosRoot, rel, content);
                iosWritten.Add("ios/" + rel);
            }
        }

        return new MobileExportResult(
            Ok: true,
            AppName: finalAppName,
            PackageName: finalPkg,
            Target: target,
            Mode: mode,
            OutputDir: outDir,
            CompileMs: compileMs,
            AndroidFiles: androidWritten,
            IosFiles: iosWritten,
            TouchAlnPath: touchAlnPath);
    }

    private static void WriteSafeRelativeFile(string rootDir, string relPath, string content)
    {
        if (string.IsNullOrWhiteSpace(relPath) || relPath.StartsWith('/') || relPath.Contains('\\') || relPath.Contains('\0'))
            throw new InvalidOperationException($"Rejected unsafe export relative path: '{relPath}'");
        var segments = relPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
            throw new InvalidOperationException($"Rejected traversal export path: '{relPath}'");

        var full = Path.GetFullPath(Path.Combine(new[] { rootDir }.Concat(segments).ToArray()));
        var prefix = rootDir.EndsWith(Path.DirectorySeparatorChar) ? rootDir : rootDir + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidOperationException($"Export path escaped sandbox root: '{relPath}'");

        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(full, content, new UTF8Encoding(false));
    }
}
