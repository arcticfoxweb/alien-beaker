using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.Rendering;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace AlienBeaker.Desktop.ViewModels;

public sealed class ChatMessageViewModel
{
    public string Role { get; init; } = "Agent";
    public string Body { get; init; } = string.Empty;
    public string Meta { get; init; } = string.Empty;
    public bool IsUser { get; init; }
    public bool IsError { get; init; }

    public string BubbleBackground => IsError ? "#2d1117" : (IsUser ? "#1e293b" : "#141b26");
    public string BubbleBorder => IsError ? "#f85149" : (IsUser ? "#38bdf8" : "#7c3aed");
    public string RoleForeground => IsError ? "#ff7b72" : (IsUser ? "#7dd3fc" : "#c4b5fd");
    public bool HasMeta => !string.IsNullOrWhiteSpace(Meta);
}

public sealed class BrowserTabViewModel : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _version = string.Empty;
    private int _gen;
    private bool _writable;
    private string _aml = string.Empty;
    private string _appAln = string.Empty;
    private string _pngB64 = string.Empty;
    private int _wasmBytes;
    private long _fuelUsed;
    private long _compileMs;
    private string _contentRoot = string.Empty;
    private string _template = string.Empty;
    private string _seededDir = string.Empty;

    public string DriveAddr { get; init; } = string.Empty;

    public string Name { get => _name; set { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); } }
    public string Version { get => _version; set { _version = value; OnPropertyChanged(); } }
    public int Gen { get => _gen; set { _gen = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); } }
    public bool Writable { get => _writable; set { _writable = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); } }
    public string Aml { get => _aml; set { _aml = value; OnPropertyChanged(); } }
    public string AppAln { get => _appAln; set { _appAln = value; OnPropertyChanged(); } }
    public string PngB64 { get => _pngB64; set { _pngB64 = value; OnPropertyChanged(); } }
    public int WasmBytes { get => _wasmBytes; set { _wasmBytes = value; OnPropertyChanged(); } }
    public long FuelUsed { get => _fuelUsed; set { _fuelUsed = value; OnPropertyChanged(); } }
    public long CompileMs { get => _compileMs; set { _compileMs = value; OnPropertyChanged(); } }
    public string ContentRoot { get => _contentRoot; set { _contentRoot = value; OnPropertyChanged(); } }
    public string Template { get => _template; set { _template = value; OnPropertyChanged(); } }
    public string SeededDir { get => _seededDir; set { _seededDir = value; OnPropertyChanged(); } }

    public string ShortAddr => DriveAddr.Length >= 16 ? $"{DriveAddr[..12]}..b32.i2p" : DriveAddr;
    public string TabHeader => $"{Name} g{Gen}{(Writable ? " *" : "")}";

    public void ApplySnapshot(TabSnapshotPayload snap)
    {
        Name = snap.Name;
        Version = snap.Version;
        Gen = snap.Gen;
        Writable = snap.Writable;
        Aml = snap.Aml;
        AppAln = snap.AppAln;
        PngB64 = snap.PngB64;
        WasmBytes = snap.WasmBytes;
        FuelUsed = snap.FuelUsed;
        if (snap.CompileMs > 0) CompileMs = snap.CompileMs;
        ContentRoot = snap.ContentRoot;
        if (!string.IsNullOrEmpty(snap.Template)) Template = snap.Template;
        if (!string.IsNullOrEmpty(snap.SeededDir)) SeededDir = snap.SeededDir;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class MainWindowViewModel : INotifyPropertyChanged, IAsyncDisposable, IDisposable
{
    private readonly AlienBackendClient _backend;
    private BrowserTabViewModel? _activeTab;
    private Control? _viewportContent;
    private Bitmap? _activePixelBitmap;

    private string _addressBarText = string.Empty;
    private string _vibePromptText = string.Empty;
    private string _sourceAlnText = string.Empty;
    private bool _usePixelMode;
    private bool _isDrawerOpen = true;
    private int _sidebarTabIndex; // 0 = Agent Chat (default), 1 = Source (.aln), 2 = MCP Config
    private bool _isBusy;
    private string _i2pStatusText = "I2P SAMv3 127.0.0.1:7656 · PROBE";
    private string _telemetryText = "Ready — zero-import WASM sandbox";
    private string _bannerText = string.Empty;
    private bool _hasBanner;
    private string _footerFingerprint = "SHA-256: —";

    public MainWindowViewModel(AlienBackendClient backend)
    {
        _backend = backend;
        ChatMessages.Add(new ChatMessageViewModel
        {
            Role = "Alien Agent",
            Body = "Welcome to Alien Browser! This sidebar works like Cursor for decentralized .b32.i2p WASM apps. Ask me to turn the current page into a dark encrypted I2P chat, a P2P notes vault, or an anonymous board — I'll auto-fork if needed, compile to zero-import wasm32 in ~100ms, and hot-reload live.",
            Meta = "Offline Q8_0 + .b32.i2p LoRA ready · MCP: alien-browser-mcp",
            IsUser = false,
        });
    }

    public ObservableCollection<BrowserTabViewModel> Tabs { get; } = new();
    public ObservableCollection<ChatMessageViewModel> ChatMessages { get; } = new();

    public string McpConfigSnippet =>
        "{\n" +
        "  \"mcpServers\": {\n" +
        "    \"alien-browser\": {\n" +
        "      \"command\": \"alien-browser-mcp\",\n" +
        "      \"args\": []\n" +
        "    }\n" +
        "  }\n" +
        "}";

    public BrowserTabViewModel? ActiveTab
    {
        get => _activeTab;
        set
        {
            if (_activeTab == value) return;
            _activeTab = value;
            OnPropertyChanged();
            if (value is not null)
            {
                AddressBarText = value.DriveAddr;
                SourceAlnText = value.AppAln;
                RefreshViewport();
                RefreshTelemetry();
            }
        }
    }

    public Control? ViewportContent
    {
        get => _viewportContent;
        private set { _viewportContent = value; OnPropertyChanged(); }
    }

    public string AddressBarText
    {
        get => _addressBarText;
        set { _addressBarText = value; OnPropertyChanged(); }
    }

    public string VibePromptText
    {
        get => _vibePromptText;
        set { _vibePromptText = value; OnPropertyChanged(); }
    }

    public string SourceAlnText
    {
        get => _sourceAlnText;
        set { _sourceAlnText = value; OnPropertyChanged(); }
    }

    public bool UsePixelMode
    {
        get => _usePixelMode;
        set
        {
            if (_usePixelMode == value) return;
            _usePixelMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RenderModeButtonLabel));
            RefreshViewport();
        }
    }

    public string RenderModeButtonLabel => UsePixelMode ? "View: Alien Pixels" : "View: Native AML";

    public bool IsDrawerOpen
    {
        get => _isDrawerOpen;
        set { _isDrawerOpen = value; OnPropertyChanged(); }
    }

    public int SidebarTabIndex
    {
        get => _sidebarTabIndex;
        set
        {
            if (_sidebarTabIndex == value) return;
            _sidebarTabIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAgentTabActive));
            OnPropertyChanged(nameof(IsSourceTabActive));
            OnPropertyChanged(nameof(IsMcpTabActive));
        }
    }

    public bool IsAgentTabActive => _sidebarTabIndex == 0;
    public bool IsSourceTabActive => _sidebarTabIndex == 1;
    public bool IsMcpTabActive => _sidebarTabIndex == 2;

    public bool IsBusy
    {
        get => _isBusy;
        private set { _isBusy = value; OnPropertyChanged(); }
    }

    public string I2pStatusText
    {
        get => _i2pStatusText;
        private set { _i2pStatusText = value; OnPropertyChanged(); }
    }

    public string TelemetryText
    {
        get => _telemetryText;
        private set { _telemetryText = value; OnPropertyChanged(); }
    }

    public string BannerText
    {
        get => _bannerText;
        private set
        {
            _bannerText = value;
            HasBanner = !string.IsNullOrWhiteSpace(value);
            OnPropertyChanged();
        }
    }

    public bool HasBanner
    {
        get => _hasBanner;
        private set { _hasBanner = value; OnPropertyChanged(); }
    }

    public string FooterFingerprint
    {
        get => _footerFingerprint;
        private set { _footerFingerprint = value; OnPropertyChanged(); }
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        IsBusy = true;
        try
        {
            _backend.Start();
            var status = await _backend.GetI2pStatusAsync(ct);
            I2pStatusText = status.SamReachable
                ? $"I2P SAMv3 {status.SamHost}:{status.SamPort} · LIVE"
                : $"I2P SAMv3 {status.SamHost}:{status.SamPort} · LOCAL";

            var list = await _backend.ListDrivesAsync(ct);
            Tabs.Clear();
            foreach (var d in list.Drives)
            {
                Tabs.Add(new BrowserTabViewModel
                {
                    DriveAddr = d.DriveAddr,
                    Name = d.Name,
                    Version = d.Version,
                    Gen = d.Gen,
                    Writable = d.Writable,
                    ContentRoot = d.ContentRoot,
                });
            }

            if (Tabs.Count > 0)
            {
                await NavigateAsync(Tabs[0].DriveAddr, "first-launch", ct);
            }
        }
        catch (Exception ex)
        {
            ShowError("Startup Failed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task NavigateAsync(string rawAddr, string eventInput = "desktop-open", CancellationToken ct = default)
    {
        var addr = (rawAddr ?? string.Empty).Trim();
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            if (addr.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || addr.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                ShowError("CLEARNET BLOCKED (Fail-Closed)",
                    $"Alien Browser refuses clearnet URLs ('{addr}'). Only canonical 52-char .b32.i2p drives are permitted.");
                return;
            }

            var snap = await _backend.OpenDriveAsync(addr, eventInput, ct);
            UpsertAndActivateTab(snap);
        }
        catch (BackendRpcException ex)
        {
            ShowError("Navigation Blocked", ex.Message);
        }
        catch (Exception ex)
        {
            ShowError("Navigation Error", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        if (ActiveTab is null) return;
        await NavigateAsync(ActiveTab.DriveAddr, "desktop-reload", ct);
    }

    public async Task ForkActiveDriveAsync(string? newName = null, string keySeed = "", CancellationToken ct = default)
    {
        if (ActiveTab is null) return;
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            var forkName = string.IsNullOrWhiteSpace(newName) ? $"{ActiveTab.Name}_fork" : newName.Trim();
            var snap = await _backend.ForkDriveAsync(ActiveTab.DriveAddr, forkName, keySeed, "forked-local", ct);
            UpsertAndActivateTab(snap);
            TelemetryText = $"Forked -> {ActiveTab.ShortAddr} (writable local .b32.i2p drive)";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien Agent",
                Body = $"Forked into writable local drive `{ActiveTab.Name}` ({ActiveTab.ShortAddr}). Tell me what to build or switch to the Source tab to edit `app.aln` directly.",
                Meta = $"tool: fork_drive · gen={ActiveTab.Gen} · writable=true",
            });
        }
        catch (Exception ex)
        {
            ShowError("Fork Failed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SendAgentChatAsync(string? overridePrompt = null, CancellationToken ct = default)
    {
        var prompt = (overridePrompt ?? VibePromptText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(prompt) || ActiveTab is null) return;

        VibePromptText = string.Empty;
        ChatMessages.Add(new ChatMessageViewModel
        {
            Role = "You",
            Body = prompt,
            IsUser = true,
        });

        // Handle "explain" locally with rich inspection of the active .b32.i2p drive
        if (prompt.Contains("explain", StringComparison.OrdinalIgnoreCase))
        {
            var t = ActiveTab;
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien Agent",
                Body = $"Active app `{t.Name}` (v{t.Version}, gen {t.Gen}) lives at {t.DriveAddr}. Its zero-import WASM binary is {t.WasmBytes:N0} B, last render used {t.FuelUsed:N0} fuel, and only 3 capabilities are permitted (ui_patch_aml, drive_kv_rw, i2p_msg). Click the Source (.aln) tab to inspect or edit the code directly.",
                Meta = $"tool: inspect_drive · SHA-256 {(t.ContentRoot.Length >= 12 ? t.ContentRoot[..12] : t.ContentRoot)}..",
            });
            return;
        }

        // Auto-fork read-only drives so chatting works with zero friction!
        if (!ActiveTab.Writable)
        {
            await ForkActiveDriveAsync($"{ActiveTab.Name}_mod", "", ct);
            if (ActiveTab is null || !ActiveTab.Writable) return;
        }

        await MutateWithPromptInternalAsync(prompt, ct);
    }

    public async Task PromptMutateAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(VibePromptText)) return;
        await SendAgentChatAsync(VibePromptText, ct);
    }

    private async Task MutateWithPromptInternalAsync(string prompt, CancellationToken ct)
    {
        if (ActiveTab is null) return;
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            var snap = await _backend.PromptMutateAsync(ActiveTab.DriveAddr, prompt, "agent-live.b32.i2p", ct);
            if (!snap.Ok)
            {
                BannerText = $"Compiler ({snap.Stage}): {snap.Diagnostics}";
                ChatMessages.Add(new ChatMessageViewModel
                {
                    Role = "Alien Agent",
                    Body = $"Build failed at `{snap.Stage}`: {snap.Diagnostics}",
                    Meta = $"compile={snap.CompileMs} ms",
                    IsError = true,
                });
                return;
            }
            UpsertAndActivateTab(snap);
            TelemetryText = $"Q8_0+LoRA ({snap.Template}) -> wasm32 {snap.WasmBytes:N0} B in {snap.CompileMs} ms | fuel={snap.FuelUsed:N0} | gen={snap.Gen}";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien Agent",
                Body = $"Compiled and hot-reloaded `{snap.Name}` using `{snap.Template}`! Verified 0 host imports in the WASM sandbox and saved crash-atomic AOSOPFS1 gen {snap.Gen}.",
                Meta = $"Q8_0+LoRA -> wasm32 {snap.WasmBytes:N0} B in {snap.CompileMs} ms · fuel={snap.FuelUsed:N0} · 0 imports",
            });
        }
        catch (Exception ex)
        {
            ShowError("Agent Build Failed", ex.Message);
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien Agent",
                Body = ex.Message,
                IsError = true,
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task HotReloadSourceAsync(CancellationToken ct = default)
    {
        if (ActiveTab is null) return;
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            var snap = await _backend.HotReloadAsync(ActiveTab.DriveAddr, SourceAlnText, "source-edit", ct);
            if (!snap.Ok)
            {
                BannerText = $"Compile Error ({snap.Stage}, {snap.CompileMs} ms): {snap.Diagnostics}";
                ChatMessages.Add(new ChatMessageViewModel
                {
                    Role = "Alien Agent",
                    Body = $"Source edit failed ({snap.Stage}): {snap.Diagnostics}",
                    Meta = $"compile={snap.CompileMs} ms",
                    IsError = true,
                });
                return;
            }
            UpsertAndActivateTab(snap);
            TelemetryText = $"Hot-Reloaded -> wasm32 {snap.WasmBytes:N0} B in {snap.CompileMs} ms | fuel={snap.FuelUsed:N0} | gen={snap.Gen}";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien Agent",
                Body = $"Manual `.aln` edit compiled & hot-reloaded cleanly (gen {snap.Gen}).",
                Meta = $"wasm32 {snap.WasmBytes:N0} B in {snap.CompileMs} ms · fuel={snap.FuelUsed:N0}",
            });
        }
        catch (Exception ex)
        {
            ShowError("Hot-Reload Failed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task DispatchWasmEventAsync(string eventPayload, CancellationToken ct = default)
    {
        if (ActiveTab is null) return;
        await NavigateAsync(ActiveTab.DriveAddr, eventPayload, ct);
    }

    private void UpsertAndActivateTab(TabSnapshotPayload snap)
    {
        var tab = Tabs.FirstOrDefault(t => string.Equals(t.DriveAddr, snap.DriveAddr, StringComparison.Ordinal));
        if (tab is null)
        {
            tab = new BrowserTabViewModel { DriveAddr = snap.DriveAddr };
            Tabs.Add(tab);
        }
        tab.ApplySnapshot(snap);
        _activeTab = tab;
        OnPropertyChanged(nameof(ActiveTab));
        AddressBarText = tab.DriveAddr;
        SourceAlnText = tab.AppAln;
        RefreshViewport();
        RefreshTelemetry();
    }

    public void RefreshViewport()
    {
        if (ActiveTab is null) return;
        try
        {
            if (UsePixelMode)
            {
                var (view, bmp) = AmlSafeRenderer.RenderPixelBuffer(ActiveTab.PngB64);
                var prev = _activePixelBitmap;
                _activePixelBitmap = bmp;
                ViewportContent = view;
                prev?.Dispose();
            }
            else
            {
                ViewportContent = AmlSafeRenderer.RenderNative(ActiveTab.Aml, ev =>
                {
                    _ = DispatchWasmEventAsync(ev);
                });
            }
        }
        catch (Exception ex)
        {
            ViewportContent = AmlSafeRenderer.RenderErrorBanner("AML / Render Guard Triggered", ex.Message);
        }
    }

    private void RefreshTelemetry()
    {
        if (ActiveTab is null) return;
        TelemetryText = $"wasm={ActiveTab.WasmBytes:N0} B | compile={ActiveTab.CompileMs} ms | fuel={ActiveTab.FuelUsed:N0} | gen={ActiveTab.Gen} | 0 Host Imports";
        var rootShort = ActiveTab.ContentRoot.Length >= 16 ? ActiveTab.ContentRoot[..16] : ActiveTab.ContentRoot;
        FooterFingerprint = $"SHA-256: {rootShort}.. | CAPS: ui_patch_aml · drive_kv_rw · i2p_msg | Clearnet: DENIED";
    }

    private void ShowError(string title, string detail)
    {
        BannerText = $"{title}: {detail}";
        ViewportContent = AmlSafeRenderer.RenderErrorBanner(title, detail);
    }

    public void Dispose()
    {
        _activePixelBitmap?.Dispose();
        _backend.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
