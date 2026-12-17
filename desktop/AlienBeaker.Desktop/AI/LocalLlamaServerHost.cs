using System.Diagnostics;
using System.Text;

namespace AlienBeaker.Desktop.AI;

/// <summary>
/// Launches and manages the bundled `llama-server` executable strictly on loopback `127.0.0.1`
/// with safe laptop CPU thread & context caps. Automatically kills the child process on switch or exit.
/// </summary>
public sealed class LocalLlamaServerHost : IDisposable
{
    private readonly string _repoRoot;
    private readonly object _lock = new();
    private readonly Queue<string> _stderrLines = new();
    private Process? _proc;
    private string? _loadedModelPath;
    private int _port;
    private bool _disposed;

    public LocalLlamaServerHost(string repoRoot)
    {
        _repoRoot = Path.GetFullPath(repoRoot);
    }

    public bool IsRunning => _proc is { HasExited: false };
    public string? LoadedModelPath => _loadedModelPath;
    public string BaseUrl => _port > 0 ? $"http://127.0.0.1:{_port}" : string.Empty;

    public string? ResolveServerBinary()
    {
        var exeName = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        var subDir = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";

        var candidates = new[]
        {
            Path.Combine(_repoRoot, "bin", "llama", exeName),
            Path.Combine(_repoRoot, "bin", exeName),
            Path.Combine(AppContext.BaseDirectory, "bin", "llama", exeName),
            Path.Combine(AppContext.BaseDirectory, "bin", exeName),
            Path.Combine(_repoRoot, "vendor", "llama-server", subDir, exeName),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task<string> EnsureStartedAsync(
        string ggufPath,
        int cpuThreads,
        int contextSize,
        Func<string, CancellationToken, Task<bool>> healthProbeAsync,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullModel = Path.GetFullPath(ggufPath);
        if (!File.Exists(fullModel))
            throw new FileNotFoundException($"GGUF model file not found: {fullModel}", fullModel);

        if (IsRunning && string.Equals(_loadedModelPath, fullModel, StringComparison.OrdinalIgnoreCase) && _port > 0)
        {
            if (await healthProbeAsync(BaseUrl, ct))
                return BaseUrl;
        }

        Stop();

        var bin = ResolveServerBinary()
            ?? throw new FileNotFoundException(
                "Bundled llama-server engine not found in bin/llama/. Reinstall Alien Browser or use Ollama/API in SWITCH MODEL.");

        var binDir = Path.GetDirectoryName(bin) ?? _repoRoot;
        var threads = Math.Clamp(cpuThreads, 1, Math.Max(2, Environment.ProcessorCount));
        var ctx = Math.Clamp(contextSize, 1024, 16384);

        // Pick a free loopback port without touching raw sockets
        var startPort = 18421 + (Environment.ProcessId % 30);
        Exception? lastErr = null;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            var port = startPort + attempt;
            var psi = new ProcessStartInfo
            {
                FileName = bin,
                WorkingDirectory = binDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--host");
            psi.ArgumentList.Add("127.0.0.1");
            psi.ArgumentList.Add("--port");
            psi.ArgumentList.Add(port.ToString());
            psi.ArgumentList.Add("-m");
            psi.ArgumentList.Add(fullModel);
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(ctx.ToString());
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add(threads.ToString());
            psi.ArgumentList.Add("-b");
            psi.ArgumentList.Add("256");
            psi.ArgumentList.Add("--no-webui");

            if (!OperatingSystem.IsWindows())
            {
                var existing = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty;
                psi.Environment["LD_LIBRARY_PATH"] = string.IsNullOrEmpty(existing) ? binDir : $"{binDir}:{existing}";
            }

            lock (_lock) { _stderrLines.Clear(); }
            var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to launch bundled llama-server.");

            proc.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.Data)) return;
                lock (_lock)
                {
                    if (_stderrLines.Count >= 32) _stderrLines.Dequeue();
                    _stderrLines.Enqueue(e.Data);
                }
            };
            proc.OutputDataReceived += (_, _) => { };
            proc.BeginErrorReadLine();
            proc.BeginOutputReadLine();

            _proc = proc;
            _port = port;
            _loadedModelPath = fullModel;

            var url = $"http://127.0.0.1:{port}";
            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                if (proc.HasExited)
                {
                    var err = GetRecentStderr();
                    lastErr = new InvalidOperationException($"llama-server exited ({proc.ExitCode}): {err}");
                    break;
                }
                if (await healthProbeAsync(url, ct))
                    return url;
                await Task.Delay(250, ct);
            }

            if (proc.HasExited)
            {
                Stop();
                continue;
            }

            Stop();
            throw new TimeoutException($"Timed out waiting for local llama-server to load '{Path.GetFileName(fullModel)}'. {GetRecentStderr()}");
        }

        throw lastErr ?? new InvalidOperationException("Could not start bundled llama-server.");
    }

    public string GetRecentStderr()
    {
        lock (_lock)
        {
            if (_stderrLines.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            foreach (var ln in _stderrLines.TakeLast(6))
                sb.AppendLine(ln);
            return sb.ToString().Trim();
        }
    }

    public void Stop()
    {
        var p = _proc;
        _proc = null;
        _loadedModelPath = null;
        _port = 0;
        if (p is null) return;
        try
        {
            if (!p.HasExited) p.Kill(entireProcessTree: true);
        }
        catch { /* ignore race */ }
        try { p.Dispose(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
