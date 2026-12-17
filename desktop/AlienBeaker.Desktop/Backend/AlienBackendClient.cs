using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AlienBeaker.Desktop.Backend;

/// <summary>
/// Strictly zero-network stdio JSON-RPC 2.0 host for the compiled zero-libc Alien daemon
/// (`build/alien-beaker-desktopd`). All I2P SAMv3 networking, WASM sandboxing, AOSOPFS1 storage,
/// and 100ms wasm32 compilation stay strictly inside the Alien child process.
/// </summary>
public sealed class AlienBackendClient : IAsyncDisposable, IDisposable
{
    public const int MaxReplyLineBytes = 4 * 1024 * 1024; // 4 MiB safety cap per JSON-RPC frame

    private readonly string _repoRoot;
    private readonly string _daemonPath;
    private readonly SemaphoreSlim _rpcLock = new(1, 1);
    private readonly object _stderrLock = new();
    private readonly Queue<string> _stderrLines = new();
    private readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private Process? _proc;
    private int _nextId = 1;
    private int _winCompileSeq = 1;
    private bool _disposed;

    public AlienBackendClient(string repoRoot, string? daemonPath = null)
    {
        _repoRoot = Path.GetFullPath(repoRoot);
        _daemonPath = daemonPath ?? ResolveDaemonPath(_repoRoot);
    }

    public static string ResolveDaemonPath(string rootDir)
    {
        var names = OperatingSystem.IsWindows()
            ? new[] { "alien-browser-desktopd.exe", "alien-beaker-desktopd.exe" }
            : new[] { "alien-browser-desktopd", "alien-beaker-desktopd" };

        foreach (var exeName in names)
        {
            var sibling = Path.Combine(rootDir, exeName);
            if (File.Exists(sibling)) return sibling;
            var inBuild = Path.Combine(rootDir, "build", exeName);
            if (File.Exists(inBuild)) return inBuild;
        }
        return Path.Combine(rootDir, "build", names[0]);
    }

    public string RepoRoot => _repoRoot;
    public bool IsRunning => _proc is { HasExited: false };

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning) return;

        if (!File.Exists(_daemonPath))
        {
            throw new FileNotFoundException(
                $"Alien desktop daemon not found at '{_daemonPath}'. Run `make desktop-daemon` first.",
                _daemonPath);
        }

        var psi = new ProcessStartInfo
        {
            FileName = _daemonPath,
            WorkingDirectory = _repoRoot,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!OperatingSystem.IsWindows())
        {
            psi.ArgumentList.Add("--call");
            psi.ArgumentList.Add("xa-cli-main");
        }

        lock (_stderrLock) { _stderrLines.Clear(); }

        _proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start alien-browser-desktopd process.");

        _proc.StandardInput.NewLine = "\n";
        _proc.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data)) return;
            lock (_stderrLock)
            {
                if (_stderrLines.Count >= 24) _stderrLines.Dequeue();
                _stderrLines.Enqueue(e.Data);
            }
        };

        // Drain stderr asynchronously so the child process can never block and crash details are preserved.
        _proc.BeginErrorReadLine();
    }

    private string FormatDaemonCrash(Process proc, string context)
    {
        try { proc.WaitForExit(250); } catch { /* ignore */ }
        var code = proc.HasExited ? proc.ExitCode.ToString() : "running";
        string stderrText;
        lock (_stderrLock)
        {
            stderrText = _stderrLines.Count > 0 ? string.Join(" | ", _stderrLines) : "(no stderr)";
        }
        return $"{context} (daemon={Path.GetFileName(_daemonPath)}, exit={code}, stderr={stderrText})";
    }

    public async Task<BackendRpcResponse> CallAsync(
        string method,
        object? parameters = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsRunning)
        {
            Start();
        }

        await _rpcLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var proc = _proc ?? throw new InvalidOperationException("Backend process is not running.");
            if (proc.HasExited)
            {
                throw new InvalidOperationException(FormatDaemonCrash(proc, "Backend daemon exited unexpectedly"));
            }

            var reqId = Interlocked.Increment(ref _nextId);
            var payload = new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = reqId,
                ["method"] = method,
                ["params"] = parameters ?? new Dictionary<string, object?>(),
            };
            var line = JsonSerializer.Serialize(payload);

            try
            {
                await proc.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
                await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                throw new IOException(FormatDaemonCrash(proc, $"Pipe write failed ({ex.Message})"), ex);
            }

            // Read non-blank JSON-RPC response line with hard memory cap.
            while (true)
            {
                var replyLine = await ReadBoundedLineAsync(proc.StandardOutput, MaxReplyLineBytes, ct)
                    .ConfigureAwait(false);
                if (replyLine is null)
                {
                    throw new IOException(FormatDaemonCrash(proc, "EOF reading JSON-RPC reply from alien-browser-desktopd"));
                }
                if (string.IsNullOrWhiteSpace(replyLine))
                {
                    continue;
                }

                using var doc = JsonDocument.Parse(replyLine);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.Object)
                {
                    var code = errEl.TryGetProperty("code", out var cEl) && cEl.TryGetInt32(out var c) ? c : -32000;
                    var msg = errEl.TryGetProperty("message", out var mEl) ? mEl.GetString() ?? "Unknown RPC error" : "Unknown RPC error";
                    return new BackendRpcResponse(false, null, code, msg);
                }
                if (root.TryGetProperty("result", out var resEl))
                {
                    return new BackendRpcResponse(true, resEl.Clone(), 0, string.Empty);
                }

                return new BackendRpcResponse(false, null, -32603, "Malformed JSON-RPC frame (missing result/error).");
            }
        }
        finally
        {
            _rpcLock.Release();
        }
    }

    public async Task<DriveListPayload> ListDrivesAsync(CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/list_drives", null, ct).ConfigureAwait(false);
        return DeserializeResult<DriveListPayload>(resp);
    }

    public async Task<I2pStatusPayload> GetI2pStatusAsync(CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/i2p_status", null, ct).ConfigureAwait(false);
        return DeserializeResult<I2pStatusPayload>(resp);
    }

    public async Task<TabSnapshotPayload> OpenDriveAsync(string driveAddr, string eventInput = "desktop-open", CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/open_drive", new { drive_addr = driveAddr, event_input = eventInput }, ct)
            .ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    public async Task<TabSnapshotPayload> ForkDriveAsync(string srcAddr, string newName, string keySeed = "", string eventInput = "desktop-fork", CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/fork_drive", new
        {
            src_addr = srcAddr,
            new_name = newName,
            key_seed = keySeed,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    public async Task<TabSnapshotPayload> PromptMutateAsync(string driveAddr, string prompt, string eventInput = "desktop-vibe", CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows())
        {
            var synResp = await CallAsync("desktop/synthesize_prompt", new
            {
                drive_addr = driveAddr,
                prompt,
            }, ct).ConfigureAwait(false);
            var syn = DeserializeResult<SynthesizePromptPayload>(synResp);
            var snap = await HotReloadWindowsAsync(driveAddr, syn.AppAln, "0.2.0-vibe", eventInput, ct).ConfigureAwait(false);
            snap.Template = syn.Template;
            snap.UsedLora = syn.UsedLora;
            snap.LoraAddr = syn.LoraAddr;
            return snap;
        }

        var resp = await CallAsync("desktop/prompt_mutate", new
        {
            drive_addr = driveAddr,
            prompt,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    public async Task<TabSnapshotPayload> HotReloadAsync(string driveAddr, string newAln, string eventInput = "desktop-edit", CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows())
        {
            return await HotReloadWindowsAsync(driveAddr, newAln, "0.2.0-edit", eventInput, ct).ConfigureAwait(false);
        }

        var resp = await CallAsync("desktop/hot_reload", new
        {
            drive_addr = driveAddr,
            new_aln = newAln,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    /// <summary>
    /// Windows-native compile bridge: invokes the bundled native Win64 PE32+ `bin/alien-wasmc.exe`
    /// directly (`UseShellExecute = false`, zero WSL2, zero cmd.exe, zero clearnet), falling back to
    /// `bin/alien-wasm.cmd` only if the native binary is absent. Feeds the resulting zero-import `.wasm`
    /// bytes into `desktop/apply_compiled_wasm` inside `alien-browser-desktopd.exe` for sandbox verification,
    /// PNG rendering, and crash-atomic AOSOPFS1 persistence.
    /// </summary>
    private async Task<TabSnapshotPayload> HotReloadWindowsAsync(
        string driveAddr,
        string newAln,
        string newVersion,
        string eventInput,
        CancellationToken ct)
    {
        var workDir = Path.Combine(_repoRoot, "build", "desktop_work");
        Directory.CreateDirectory(workDir);
        var seq = Interlocked.Increment(ref _winCompileSeq);
        var srcRel = $"build/desktop_work/win_app_{seq}.aln";
        var outRel = $"build/desktop_work/win_app_{seq}.wasm";
        var srcAbs = Path.Combine(_repoRoot, "build", "desktop_work", $"win_app_{seq}.aln");
        var outAbs = Path.Combine(_repoRoot, "build", "desktop_work", $"win_app_{seq}.wasm");
        await File.WriteAllTextAsync(srcAbs, newAln, new UTF8Encoding(false), ct).ConfigureAwait(false);

        var nativeWasmc = Path.Combine(_repoRoot, "bin", "alien-wasmc.exe");
        var cmdShim = Path.Combine(_repoRoot, "bin", "alien-wasm.cmd");
        var sw = Stopwatch.StartNew();
        ProcessStartInfo psi;

        if (File.Exists(nativeWasmc))
        {
            psi = new ProcessStartInfo
            {
                FileName = nativeWasmc,
                WorkingDirectory = _repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add("--target");
            psi.ArgumentList.Add("wasm32-unknown-unknown");
            psi.ArgumentList.Add("-O1");
            psi.ArgumentList.Add("--wasm-embedded");
            psi.ArgumentList.Add("--strict-types");
            psi.ArgumentList.Add("--file");
            psi.ArgumentList.Add(srcRel);
            psi.ArgumentList.Add("--out-obj");
            psi.ArgumentList.Add(outRel);
        }
        else if (File.Exists(cmdShim))
        {
            var libAbs = Path.Combine(_repoRoot, "lib");
            if (!Directory.Exists(libAbs) && !Directory.Exists(Path.Combine(_repoRoot, "build", "lib")))
            {
                Directory.CreateDirectory(libAbs);
            }
            var libRel = Directory.Exists(libAbs) ? "lib" : "build/lib";
            psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                WorkingDirectory = _repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(cmdShim);
            psi.ArgumentList.Add("--target");
            psi.ArgumentList.Add("wasm32-web");
            psi.ArgumentList.Add("-O1");
            psi.ArgumentList.Add("--wasm-embedded");
            psi.ArgumentList.Add("--strict-types");
            psi.ArgumentList.Add("--lib-dir");
            psi.ArgumentList.Add(libRel);
            psi.ArgumentList.Add("--file");
            psi.ArgumentList.Add(srcRel);
            psi.ArgumentList.Add("--out-obj");
            psi.ArgumentList.Add(outRel);
        }
        else
        {
            return new TabSnapshotPayload
            {
                Ok = false,
                Stage = "compile",
                Diagnostics = "Local wasm32 compiler `bin/alien-wasmc.exe` not found.",
            };
        }

        using var cproc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start local wasm32 compiler.");
        var stdoutTask = cproc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = cproc.StandardError.ReadToEndAsync(ct);
        await cproc.WaitForExitAsync(ct).ConfigureAwait(false);
        sw.Stop();

        var stdErr = (await stderrTask.ConfigureAwait(false)).Trim();
        var stdOut = (await stdoutTask.ConfigureAwait(false)).Trim();

        if (cproc.ExitCode != 0 || !File.Exists(outAbs))
        {
            return new TabSnapshotPayload
            {
                Ok = false,
                Stage = "compile",
                CompileMs = sw.ElapsedMilliseconds,
                Diagnostics = !string.IsNullOrEmpty(stdErr) ? stdErr : (!string.IsNullOrEmpty(stdOut) ? stdOut : $"wasm32 compile failed (rc={cproc.ExitCode})."),
            };
        }

        var wasmBytes = await File.ReadAllBytesAsync(outAbs, ct).ConfigureAwait(false);
        var wasmB64 = Convert.ToBase64String(wasmBytes);
        var applyResp = await CallAsync("desktop/apply_compiled_wasm", new
        {
            drive_addr = driveAddr,
            new_version = newVersion,
            new_aln = newAln,
            wasm_b64 = wasmB64,
            compile_ms = sw.ElapsedMilliseconds,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(applyResp);
    }

    public async Task<TabSnapshotPayload> SyncDiskDriveAsync(string driveAddr, string eventInput = "mcp-hot-reload", CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/sync_disk_drive", new
        {
            drive_addr = driveAddr,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    public async Task<TabSnapshotPayload> NewTabAsync(string driveAddr = "", string title = "New Tab", string eventInput = "tab-new", CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/new_tab", new
        {
            drive_addr = driveAddr,
            title,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    public async Task<TabSnapshotPayload> SwitchTabAsync(int tabIdx, string driveAddr, string eventInput = "tab-switch", CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/switch_tab", new
        {
            tab_idx = tabIdx,
            drive_addr = driveAddr,
            event_input = eventInput,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<TabSnapshotPayload>(resp);
    }

    public async Task<CloseTabPayload> CloseTabAsync(int tabIdx, CancellationToken ct = default)
    {
        var resp = await CallAsync("desktop/close_tab", new
        {
            tab_idx = tabIdx,
        }, ct).ConfigureAwait(false);
        return DeserializeResult<CloseTabPayload>(resp);
    }

    private T DeserializeResult<T>(BackendRpcResponse resp)
    {
        if (!resp.Ok || resp.Result is null)
        {
            throw new BackendRpcException(resp.ErrorCode, resp.ErrorMessage);
        }
        return resp.Result.Value.Deserialize<T>(_jsonOpts)
            ?? throw new InvalidOperationException($"Failed to deserialize {typeof(T).Name}.");
    }

    private static async Task<string?> ReadBoundedLineAsync(StreamReader reader, int maxBytes, CancellationToken ct)
    {
        var sb = new StringBuilder(256);
        var buf = new char[1];
        while (true)
        {
            var n = await reader.ReadAsync(buf.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return sb.Length > 0 ? sb.ToString() : null;
            }
            var ch = buf[0];
            if (ch == '\n')
            {
                return sb.ToString();
            }
            if (ch == '\r')
            {
                continue;
            }
            if (sb.Length >= maxBytes)
            {
                throw new InvalidDataException($"JSON-RPC reply exceeded {maxBytes} byte safety limit.");
            }
            sb.Append(ch);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopProcess();
        _rpcLock.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private void StopProcess()
    {
        var proc = _proc;
        _proc = null;
        if (proc is null) return;
        try
        {
            if (!proc.HasExited)
            {
                try { proc.StandardInput.Close(); } catch { /* ignore */ }
                if (!proc.WaitForExit(500))
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1000);
                }
            }
        }
        catch
        {
            // Ignore shutdown races
        }
        finally
        {
            proc.Dispose();
        }
    }
}

public sealed record BackendRpcResponse(bool Ok, JsonElement? Result, int ErrorCode, string ErrorMessage);

public sealed class BackendRpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

public sealed class DriveListPayload
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("active_addr")] public string ActiveAddr { get; set; } = string.Empty;
    [JsonPropertyName("drives")] public List<DriveSummary> Drives { get; set; } = new();
}

public sealed class DriveSummary
{
    [JsonPropertyName("drive_addr")] public string DriveAddr { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("gen")] public int Gen { get; set; }
    [JsonPropertyName("parent_addr")] public string ParentAddr { get; set; } = string.Empty;
    [JsonPropertyName("content_root")] public string ContentRoot { get; set; } = string.Empty;
    [JsonPropertyName("caps_mask")] public long CapsMask { get; set; }
    [JsonPropertyName("writable")] public bool Writable { get; set; }
}

public sealed class I2pStatusPayload
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("sam_host")] public string SamHost { get; set; } = "127.0.0.1";
    [JsonPropertyName("sam_port")] public int SamPort { get; set; } = 7656;
    [JsonPropertyName("sam_reachable")] public bool SamReachable { get; set; }
    [JsonPropertyName("clearnet_policy")] public string ClearnetPolicy { get; set; } = "DENIED";
}

public sealed class TabSnapshotPayload
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("drive_addr")] public string DriveAddr { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("gen")] public int Gen { get; set; }
    [JsonPropertyName("parent_addr")] public string ParentAddr { get; set; } = string.Empty;
    [JsonPropertyName("content_root")] public string ContentRoot { get; set; } = string.Empty;
    [JsonPropertyName("caps_mask")] public long CapsMask { get; set; }
    [JsonPropertyName("writable")] public bool Writable { get; set; }
    [JsonPropertyName("aml")] public string Aml { get; set; } = string.Empty;
    [JsonPropertyName("app_aln")] public string AppAln { get; set; } = string.Empty;
    [JsonPropertyName("wasm_bytes")] public int WasmBytes { get; set; }
    [JsonPropertyName("fuel_used")] public long FuelUsed { get; set; }
    [JsonPropertyName("compile_ms")] public long CompileMs { get; set; }
    [JsonPropertyName("png_bytes")] public int PngBytes { get; set; }
    [JsonPropertyName("png_b64")] public string PngB64 { get; set; } = string.Empty;
    [JsonPropertyName("kv_count")] public int KvCount { get; set; }
    [JsonPropertyName("outbox_count")] public int OutboxCount { get; set; }
    [JsonPropertyName("seeded_dir")] public string SeededDir { get; set; } = string.Empty;
    [JsonPropertyName("template")] public string Template { get; set; } = string.Empty;
    [JsonPropertyName("used_lora")] public bool UsedLora { get; set; }
    [JsonPropertyName("lora_addr")] public string LoraAddr { get; set; } = string.Empty;
    [JsonPropertyName("stage")] public string Stage { get; set; } = string.Empty;
    [JsonPropertyName("diagnostics")] public string Diagnostics { get; set; } = string.Empty;
    [JsonPropertyName("shell_tab_id")] public int ShellTabId { get; set; }
    [JsonPropertyName("shell_slot_idx")] public int ShellSlotIdx { get; set; }
    [JsonPropertyName("shell_slot_gen")] public int ShellSlotGen { get; set; }
    [JsonPropertyName("shell_tab_count")] public int ShellTabCount { get; set; }
    [JsonPropertyName("shell_active_idx")] public int ShellActiveIdx { get; set; }
    [JsonPropertyName("shell_nav_token")] public int ShellNavToken { get; set; }
}

public sealed class CloseTabPayload
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("shell_tab_count")] public int ShellTabCount { get; set; }
    [JsonPropertyName("shell_active_idx")] public int ShellActiveIdx { get; set; }
    [JsonPropertyName("shell_slot_idx")] public int ShellSlotIdx { get; set; }
    [JsonPropertyName("shell_slot_gen")] public int ShellSlotGen { get; set; }
}

public sealed class SynthesizePromptPayload
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("drive_addr")] public string DriveAddr { get; set; } = string.Empty;
    [JsonPropertyName("app_aln")] public string AppAln { get; set; } = string.Empty;
    [JsonPropertyName("template")] public string Template { get; set; } = string.Empty;
    [JsonPropertyName("used_lora")] public bool UsedLora { get; set; }
    [JsonPropertyName("lora_addr")] public string LoraAddr { get; set; } = string.Empty;
}
