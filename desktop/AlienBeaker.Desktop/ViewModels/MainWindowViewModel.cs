using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.Rendering;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AlienBeaker.Desktop.ViewModels;

public sealed class ChatMessageViewModel
{
    public string Role { get; init; } = "AGENT";
    public string Body { get; init; } = string.Empty;
    public string Meta { get; init; } = string.Empty;
    public bool IsUser { get; init; }
    public bool IsError { get; init; }

    public string RoleTag => IsError ? "BUILD ERROR" : (IsUser ? "YOU" : "ALIEN AI");
    public string BubbleBackground => IsError ? "#1b0b0b" : (IsUser ? "#11161d" : "#0b0f14");
    public string BubbleBorder => IsError ? "#d94040" : (IsUser ? "#d99b26" : "#3fa364");
    public string RoleForeground => IsError ? "#f26b6b" : (IsUser ? "#f0b849" : "#56c77e");
    public bool HasMeta => !string.IsNullOrWhiteSpace(Meta);
}

public sealed class BrowserTabViewModel : INotifyPropertyChanged
{
    private string _driveAddr = string.Empty;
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
    private int _slotIdx;
    private int _slotGen = 1;
    private int _navToken = 1;
    private bool _isActive;

    public int TabId { get; init; }
    public List<string> History { get; } = new();
    public int HistoryIndex { get; set; } = -1;
    public bool CanGoBack => HistoryIndex > 0;
    public bool CanGoForward => HistoryIndex >= 0 && HistoryIndex < History.Count - 1;

    public string DriveAddr
    {
        get => _driveAddr;
        set { _driveAddr = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShortAddr)); }
    }

    public string Name { get => _name; set { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); OnPropertyChanged(nameof(TabTooltip)); } }
    public string Version { get => _version; set { _version = value; OnPropertyChanged(); } }
    public int Gen { get => _gen; set { _gen = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); OnPropertyChanged(nameof(TabTooltip)); } }
    public bool Writable { get => _writable; set { _writable = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); OnPropertyChanged(nameof(TabTooltip)); } }
    public string Aml { get => _aml; set { _aml = value; OnPropertyChanged(); } }
    public string AppAln { get => _appAln; set { _appAln = value; OnPropertyChanged(); } }
    public string PngB64 { get => _pngB64; set { _pngB64 = value; OnPropertyChanged(); } }
    public int WasmBytes { get => _wasmBytes; set { _wasmBytes = value; OnPropertyChanged(); } }
    public long FuelUsed { get => _fuelUsed; set { _fuelUsed = value; OnPropertyChanged(); } }
    public long CompileMs { get => _compileMs; set { _compileMs = value; OnPropertyChanged(); } }
    public string ContentRoot { get => _contentRoot; set { _contentRoot = value; OnPropertyChanged(); } }
    public string Template { get => _template; set { _template = value; OnPropertyChanged(); } }
    public string SeededDir { get => _seededDir; set { _seededDir = value; OnPropertyChanged(); } }
    public int SlotIdx { get => _slotIdx; set { _slotIdx = value; OnPropertyChanged(); OnPropertyChanged(nameof(TabHeader)); } }
    public int SlotGen { get => _slotGen; set { _slotGen = value; OnPropertyChanged(); } }
    public int NavToken { get => _navToken; set { _navToken = value; OnPropertyChanged(); } }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TabTopRailBrush));
            OnPropertyChanged(nameof(TabBackground));
            OnPropertyChanged(nameof(TabForeground));
            OnPropertyChanged(nameof(TabBorderBrush));
        }
    }

    public string TabTopRailBrush => IsActive ? "#d99b26" : "#182028";
    public string TabBackground => IsActive ? "#141a21" : "#0b0f14";
    public string TabForeground => IsActive ? "#f0b849" : "#8b9cad";
    public string TabBorderBrush => IsActive ? "#34414f" : "#1e262e";

    public string ShortAddr => DriveAddr.Length >= 16 ? $"{DriveAddr[..12]}..b32.i2p" : DriveAddr;
    public string TabHeader => $"{Name}{(Writable ? " •" : "")}";
    public string TabTooltip => $"Tab {SlotIdx + 1} · {Name} (v{Gen}) · {(Writable ? "Editable local copy" : "Read-only — click CLONE APP to edit")}\n{DriveAddr}";

    public void RecordHistory(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return;
        if (HistoryIndex >= 0 && HistoryIndex < History.Count && string.Equals(History[HistoryIndex], addr, StringComparison.Ordinal))
            return;
        if (HistoryIndex < History.Count - 1)
            History.RemoveRange(HistoryIndex + 1, History.Count - HistoryIndex - 1);
        History.Add(addr);
        HistoryIndex = History.Count - 1;
    }

    public void ApplySnapshot(TabSnapshotPayload snap)
    {
        if (!string.IsNullOrWhiteSpace(snap.DriveAddr)) DriveAddr = snap.DriveAddr;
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
        SlotIdx = snap.ShellSlotIdx;
        if (snap.ShellSlotGen > 0) SlotGen = snap.ShellSlotGen;
        if (snap.ShellNavToken > 0) NavToken = snap.ShellNavToken;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed partial class MainWindowViewModel : INotifyPropertyChanged, IAsyncDisposable, IDisposable
{
    private readonly AlienBackendClient _backend;
    private BrowserTabViewModel? _activeTab;
    private Control? _viewportContent;
    private Bitmap? _activePixelBitmap;
    private FileSystemWatcher? _drivesWatcher;
    private Timer? _watchDebounce;
    private Timer? _pollTimer;
    private readonly Dictionary<string, DateTime> _seenAlnMtime = new(StringComparer.Ordinal);
    private readonly object _watchLock = new();
    private string? _pendingWatchAddr;
    private bool _pendingWatchIsAln;
    private DateTime _ignoreDiskUntilUtc = DateTime.MinValue;
    private int _nextTabId = 1;
    private string _defaultSeedAddr = string.Empty;
    private bool _disposed;

    [GeneratedRegex("^[a-z2-7]{52}\\.b32\\.i2p$", RegexOptions.CultureInvariant)]
    private static partial Regex B32DirRegex();

    private string _addressBarText = string.Empty;
    private string _vibePromptText = string.Empty;
    private string _sourceAlnText = string.Empty;
    private bool _usePixelMode;
    private bool _isDrawerOpen = true;
    private int _sidebarTabIndex; // 0 = Agent Chat (default), 1 = Source (.aln), 2 = MCP Config
    private bool _isBusy;
    private string _i2pStatusText = "I2P: CHECKING...";
    private string _i2pStatusTooltip = "Checking local I2P router at 127.0.0.1:7656...";
    private string _copyMcpButtonLabel = "COPY MCP CONFIG";
    private string _telemetryText = "Ready — sandbox locked";
    private string _bannerText = string.Empty;
    private bool _hasBanner;
    private string _footerFingerprint = "Zero trackers · Regular web blocked";

    public MainWindowViewModel(AlienBackendClient backend)
    {
        _backend = backend;
        ChatMessages.Add(new ChatMessageViewModel
        {
            Role = "Alien AI",
            Body = "Pick a Quick Starter below or tell me what kind of private app you want. I'll automatically clone this page into your own copy, compile it in under a second, and show it live on the left.",
            Meta = "Offline AI ready · Plug in Claude/Cursor in CONNECT AI",
            IsUser = false,
        });
    }

    public ObservableCollection<BrowserTabViewModel> Tabs { get; } = new();
    public ObservableCollection<ChatMessageViewModel> ChatMessages { get; } = new();

    public string DrivesWatchPath => Path.Combine(_backend.RepoRoot, "build", "drives");

    public string McpConfigSnippet =>
        "{\n" +
        "  \"mcpServers\": {\n" +
        "    \"alien-browser\": {\n" +
        "      \"command\": \"alien-browser-mcp\",\n" +
        "      \"args\": []\n" +
        "    }\n" +
        "  }\n" +
        "}";

    public string SkillPackHint =>
        "Live auto-reload folder:\n" + DrivesWatchPath + "\n\n" +
        "Save any <address>.b32.i2p/app.aln file in VS Code or Cursor and Alien Browser recompiles & refreshes automatically.\n" +
        "Agent skill guide: skills/alien-browser/SKILL.md";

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

    public string RenderModeButtonLabel => UsePixelMode ? "RAW PIXELS" : "UI VIEW";
    public string TabSlotSummary => $"TABS {Tabs.Count}/8";
    public bool CanAddTab => Tabs.Count < 8;
    public bool CanGoBack => ActiveTab?.CanGoBack == true;
    public bool CanGoForward => ActiveTab?.CanGoForward == true;

    public string AgentTabTopRail => IsAgentTabActive ? "#d99b26" : "#182028";
    public string SourceTabTopRail => IsSourceTabActive ? "#d99b26" : "#182028";
    public string McpTabTopRail => IsMcpTabActive ? "#d99b26" : "#182028";
    public string AgentTabBg => IsAgentTabActive ? "#141a21" : "#0b0f14";
    public string SourceTabBg => IsSourceTabActive ? "#141a21" : "#0b0f14";
    public string McpTabBg => IsMcpTabActive ? "#141a21" : "#0b0f14";
    public string AgentTabFg => IsAgentTabActive ? "#f0b849" : "#8092a3";
    public string SourceTabFg => IsSourceTabActive ? "#f0b849" : "#8092a3";
    public string McpTabFg => IsMcpTabActive ? "#f0b849" : "#8092a3";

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
            OnPropertyChanged(nameof(AgentTabTopRail));
            OnPropertyChanged(nameof(SourceTabTopRail));
            OnPropertyChanged(nameof(McpTabTopRail));
            OnPropertyChanged(nameof(AgentTabBg));
            OnPropertyChanged(nameof(SourceTabBg));
            OnPropertyChanged(nameof(McpTabBg));
            OnPropertyChanged(nameof(AgentTabFg));
            OnPropertyChanged(nameof(SourceTabFg));
            OnPropertyChanged(nameof(McpTabFg));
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

    public string I2pStatusTooltip
    {
        get => _i2pStatusTooltip;
        private set { _i2pStatusTooltip = value; OnPropertyChanged(); }
    }

    public string CopyMcpButtonLabel
    {
        get => _copyMcpButtonLabel;
        private set { _copyMcpButtonLabel = value; OnPropertyChanged(); }
    }

    public void NotifyMcpConfigCopied()
    {
        CopyMcpButtonLabel = "COPIED TO CLIPBOARD";
        _ = Task.Delay(2000).ContinueWith(_ =>
        {
            if (!_disposed)
                Dispatcher.UIThread.Post(() => CopyMcpButtonLabel = "COPY MCP CONFIG");
        });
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
                ? "I2P: ONLINE"
                : "I2P: LOCAL MODE";
            I2pStatusTooltip = status.SamReachable
                ? $"Connected to local I2P router (SAMv3 {status.SamHost}:{status.SamPort}) — peer sharing active."
                : $"Local mode — no I2P router running on {status.SamHost}:{status.SamPort} yet. Building & editing apps works 100% offline; start i2pd anytime to share with peers.";

            var list = await _backend.ListDrivesAsync(ct);
            Tabs.Clear();
            foreach (var d in list.Drives)
            {
                if (string.IsNullOrEmpty(_defaultSeedAddr)) _defaultSeedAddr = d.DriveAddr;
                Tabs.Add(new BrowserTabViewModel
                {
                    TabId = _nextTabId++,
                    DriveAddr = d.DriveAddr,
                    Name = d.Name,
                    Version = d.Version,
                    Gen = d.Gen,
                    Writable = d.Writable,
                    ContentRoot = d.ContentRoot,
                    SlotIdx = Tabs.Count,
                });
            }
            NotifyTabChrome();

            if (Tabs.Count > 0)
            {
                SetActiveTabVisual(Tabs[0]);
                await NavigateAsync(Tabs[0].DriveAddr, "first-launch", ct);
            }
            StartDrivesWatcher();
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
                ShowError("CLEARNET BLOCKED (PRIVACY SHIELD)",
                    $"Alien Browser blocks regular websites ('{addr}') so your real IP never leaks. Only private .b32.i2p app addresses can open here.");
                return;
            }

            var snap = await _backend.OpenDriveAsync(addr, eventInput, ct);
            UpdateCurrentOrUpsertTab(snap, recordHistory: true);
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

    public async Task NewTabAsync(string? driveAddr = null, CancellationToken ct = default)
    {
        if (Tabs.Count >= 8)
        {
            BannerText = "MAX TABS REACHED (8/8): Close a tab first — Alien Browser isolates up to 8 sandboxed tabs at once.";
            return;
        }
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            var target = !string.IsNullOrWhiteSpace(driveAddr)
                ? driveAddr!
                : (!string.IsNullOrWhiteSpace(_defaultSeedAddr) ? _defaultSeedAddr : (ActiveTab?.DriveAddr ?? string.Empty));
            var snap = await _backend.NewTabAsync(target, "New Tab", "tab-new", ct);
            var tab = new BrowserTabViewModel { TabId = _nextTabId++, DriveAddr = snap.DriveAddr };
            tab.ApplySnapshot(snap);
            tab.RecordHistory(snap.DriveAddr);
            Tabs.Add(tab);
            SetActiveTabVisual(tab);
            RefreshViewport();
            RefreshTelemetry();
            NotifyTabChrome();
        }
        catch (Exception ex)
        {
            ShowError("New Tab Failed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SwitchTabByIdAsync(int tabId, CancellationToken ct = default)
    {
        var idx = -1;
        for (var i = 0; i < Tabs.Count; i++)
        {
            if (Tabs[i].TabId == tabId) { idx = i; break; }
        }
        if (idx < 0) return;
        var tab = Tabs[idx];
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            var snap = await _backend.SwitchTabAsync(idx, tab.DriveAddr, "tab-switch", ct);
            tab.ApplySnapshot(snap);
            SetActiveTabVisual(tab);
            RefreshViewport();
            RefreshTelemetry();
            NotifyTabChrome();
        }
        catch (Exception ex)
        {
            ShowError("Tab Switch Failed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task CloseTabByIdAsync(int tabId, CancellationToken ct = default)
    {
        var idx = -1;
        for (var i = 0; i < Tabs.Count; i++)
        {
            if (Tabs[i].TabId == tabId) { idx = i; break; }
        }
        if (idx < 0) return;
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            await _backend.CloseTabAsync(idx, ct);
            if (Tabs.Count == 1)
            {
                // BrowserShell cleanly respawns slot 0 when closing the final tab
                var seed = !string.IsNullOrWhiteSpace(_defaultSeedAddr) ? _defaultSeedAddr : Tabs[0].DriveAddr;
                var snap = await _backend.OpenDriveAsync(seed, "tab-respawn", ct);
                Tabs[0].History.Clear();
                Tabs[0].HistoryIndex = -1;
                Tabs[0].ApplySnapshot(snap);
                Tabs[0].RecordHistory(snap.DriveAddr);
                SetActiveTabVisual(Tabs[0]);
                RefreshViewport();
                RefreshTelemetry();
                NotifyTabChrome();
                return;
            }

            var wasActive = Tabs[idx] == ActiveTab;
            Tabs.RemoveAt(idx);
            if (wasActive)
            {
                var nextIdx = Math.Clamp(idx, 0, Tabs.Count - 1);
                var nextTab = Tabs[nextIdx];
                var snap = await _backend.SwitchTabAsync(nextIdx, nextTab.DriveAddr, "tab-close-focus", ct);
                nextTab.ApplySnapshot(snap);
                SetActiveTabVisual(nextTab);
                RefreshViewport();
                RefreshTelemetry();
            }
            NotifyTabChrome();
        }
        catch (Exception ex)
        {
            ShowError("Close Tab Failed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task GoBackAsync(CancellationToken ct = default)
    {
        if (ActiveTab is null || !ActiveTab.CanGoBack) return;
        ActiveTab.HistoryIndex--;
        var target = ActiveTab.History[ActiveTab.HistoryIndex];
        await NavigateHistoryEntryAsync(target, "history-back", ct);
    }

    public async Task GoForwardAsync(CancellationToken ct = default)
    {
        if (ActiveTab is null || !ActiveTab.CanGoForward) return;
        ActiveTab.HistoryIndex++;
        var target = ActiveTab.History[ActiveTab.HistoryIndex];
        await NavigateHistoryEntryAsync(target, "history-forward", ct);
    }

    private async Task NavigateHistoryEntryAsync(string addr, string ev, CancellationToken ct)
    {
        BannerText = string.Empty;
        IsBusy = true;
        try
        {
            var snap = await _backend.OpenDriveAsync(addr, ev, ct);
            UpdateCurrentOrUpsertTab(snap, recordHistory: false);
        }
        catch (Exception ex)
        {
            ShowError("History Navigation Error", ex.Message);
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
            TelemetryText = $"Cloned into your own editable copy ({ActiveTab.Name})";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"Cloned this app into your own editable copy (`{ActiveTab.Name}`). Tell me what to build next, or switch to CODE (.ALN) to edit it yourself.",
                Meta = $"New private address: {ActiveTab.ShortAddr} · rev {ActiveTab.Gen}",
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
                Role = "Alien AI",
                Body = $"You're viewing `{t.Name}` (version {t.Gen}) at {t.ShortAddr}. It's a self-contained {Math.Max(1, t.WasmBytes / 1024)} KB sandboxed app that can only draw its own screen, save its own local data, and send encrypted .b32.i2p messages. Click CODE (.ALN) above to inspect or edit it.",
                Meta = $"Locked sandbox · 0 host imports · SHA-256 {(t.ContentRoot.Length >= 12 ? t.ContentRoot[..12] : t.ContentRoot)}..",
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
        _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
        try
        {
            var snap = await _backend.PromptMutateAsync(ActiveTab.DriveAddr, prompt, "agent-live.b32.i2p", ct);
            _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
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
            TelemetryText = $"Built `{snap.Name}` ({Math.Max(1, snap.WasmBytes / 1024)} KB) in {snap.CompileMs} ms · rev {snap.Gen} · Sandbox locked";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"Done! Built and live-reloaded `{snap.Name}` on the left. Try typing in the app or clicking its buttons — or open CODE (.ALN) to customize it further.",
                Meta = $"Template: {snap.Template} · {Math.Max(1, snap.WasmBytes / 1024)} KB app compiled in {snap.CompileMs} ms · Sandbox locked",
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
        _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
        try
        {
            var snap = await _backend.HotReloadAsync(ActiveTab.DriveAddr, SourceAlnText, "source-edit", ct);
            _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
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
            TelemetryText = $"Rebuilt `{snap.Name}` ({Math.Max(1, snap.WasmBytes / 1024)} KB) in {snap.CompileMs} ms · rev {snap.Gen}";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"Your code changes compiled cleanly and updated `{snap.Name}` live (rev {snap.Gen}).",
                Meta = $"{Math.Max(1, snap.WasmBytes / 1024)} KB app · {snap.CompileMs} ms compile · Sandbox locked",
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

    private void SetActiveTabVisual(BrowserTabViewModel tab)
    {
        foreach (var t in Tabs)
            t.IsActive = ReferenceEquals(t, tab);
        _activeTab = tab;
        OnPropertyChanged(nameof(ActiveTab));
        AddressBarText = tab.DriveAddr;
        SourceAlnText = tab.AppAln;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    private void NotifyTabChrome()
    {
        OnPropertyChanged(nameof(TabSlotSummary));
        OnPropertyChanged(nameof(CanAddTab));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    private void UpdateCurrentOrUpsertTab(TabSnapshotPayload snap, bool recordHistory)
    {
        var tab = _activeTab ?? Tabs.FirstOrDefault(t => string.Equals(t.DriveAddr, snap.DriveAddr, StringComparison.Ordinal));
        if (tab is null)
        {
            tab = new BrowserTabViewModel { TabId = _nextTabId++, DriveAddr = snap.DriveAddr };
            Tabs.Add(tab);
        }
        tab.ApplySnapshot(snap);
        if (recordHistory) tab.RecordHistory(snap.DriveAddr);
        SetActiveTabVisual(tab);
        RefreshViewport();
        RefreshTelemetry();
        NotifyTabChrome();
    }

    private void UpsertAndActivateTab(TabSnapshotPayload snap)
    {
        var tab = Tabs.FirstOrDefault(t => string.Equals(t.DriveAddr, snap.DriveAddr, StringComparison.Ordinal));
        if (tab is null)
        {
            tab = new BrowserTabViewModel { TabId = _nextTabId++, DriveAddr = snap.DriveAddr };
            Tabs.Add(tab);
        }
        tab.ApplySnapshot(snap);
        tab.RecordHistory(snap.DriveAddr);
        SetActiveTabVisual(tab);
        RefreshViewport();
        RefreshTelemetry();
        NotifyTabChrome();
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
        var kb = Math.Max(1, ActiveTab.WasmBytes / 1024);
        var buildPart = ActiveTab.CompileMs > 0 ? $" · Built in {ActiveTab.CompileMs} ms" : "";
        TelemetryText = $"Tab {ActiveTab.SlotIdx + 1} · {ActiveTab.Name} (v{ActiveTab.Gen}) · {kb} KB app{buildPart} · Sandbox: Locked";
        var rootShort = ActiveTab.ContentRoot.Length >= 10 ? ActiveTab.ContentRoot[..10] : ActiveTab.ContentRoot;
        FooterFingerprint = $"Zero trackers · Regular web blocked · ID:{rootShort}";
    }

    private void ShowError(string title, string detail)
    {
        BannerText = $"{title}: {detail}";
        ViewportContent = AmlSafeRenderer.RenderErrorBanner(title, detail);
    }

    public async Task SyncExternalDriveAsync(string driveAddr, string sourceLabel = "external MCP", CancellationToken ct = default)
    {
        if (_disposed || !B32DirRegex().IsMatch(driveAddr)) return;
        BannerText = string.Empty;
        try
        {
            var snap = await _backend.SyncDiskDriveAsync(driveAddr, "live-hot-reload", ct);
            if (!snap.Ok) return;
            UpsertAndActivateTab(snap);
            RecordSeenAlnMtime(driveAddr);
            TelemetryText = $"Live Hot-Reload ({sourceLabel}) -> {snap.Name} gen={snap.Gen} | wasm={snap.WasmBytes:N0} B | fuel={snap.FuelUsed:N0}";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien Agent",
                Body = $"Live hot-reloaded `{snap.Name}` (gen {snap.Gen}) from {sourceLabel}!",
                Meta = $"watch: build/drives/{ActiveTab?.ShortAddr} · CRC-32C + SHA-256 verified",
            });
        }
        catch (Exception ex)
        {
            BannerText = $"Live Hot-Reload Warning: {ex.Message}";
        }
    }

    private void StartDrivesWatcher()
    {
        if (_drivesWatcher is not null) return;
        try
        {
            Directory.CreateDirectory(DrivesWatchPath);
            var w = new FileSystemWatcher(DrivesWatchPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            w.Changed += OnDriveFileEvent;
            w.Created += OnDriveFileEvent;
            w.Renamed += (_, e) => OnDriveFileEvent(w, new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.GetDirectoryName(e.FullPath) ?? DrivesWatchPath, Path.GetFileName(e.FullPath)));
            _drivesWatcher = w;
            // Lightweight fallback mtime sweep (handles newly-created Linux inotify subdirs & WSL2 mounts!)
            _pollTimer = new Timer(_ => PollOpenDriveFiles(), null, 400, 400);
        }
        catch
        {
            // Non-fatal if OS inotify limit reached; manual Reload still works
        }
    }

    private void PollOpenDriveFiles()
    {
        if (_disposed || DateTime.UtcNow < _ignoreDiskUntilUtc) return;
        try
        {
            var activeAddr = _activeTab?.DriveAddr;
            if (string.IsNullOrEmpty(activeAddr) || !B32DirRegex().IsMatch(activeAddr)) return;
            var alnPath = Path.Combine(DrivesWatchPath, activeAddr, "app.aln");
            if (!File.Exists(alnPath)) return;
            var mt = File.GetLastWriteTimeUtc(alnPath);
            bool changed = false;
            lock (_watchLock)
            {
                if (_seenAlnMtime.TryGetValue(activeAddr, out var prev))
                {
                    if (mt > prev)
                    {
                        _seenAlnMtime[activeAddr] = mt;
                        changed = true;
                    }
                }
                else
                {
                    _seenAlnMtime[activeAddr] = mt;
                }
            }
            if (changed)
            {
                lock (_watchLock)
                {
                    _pendingWatchAddr = activeAddr;
                    _pendingWatchIsAln = true;
                }
                FlushWatchEvent();
            }
        }
        catch { /* ignore transient file races */ }
    }

    private void OnDriveFileEvent(object sender, FileSystemEventArgs e)
    {
        if (_disposed || DateTime.UtcNow < _ignoreDiskUntilUtc) return;
        var fileName = Path.GetFileName(e.FullPath);
        bool isSlot = fileName.EndsWith(".aosopfs", StringComparison.OrdinalIgnoreCase);
        bool isAln = string.Equals(fileName, "app.aln", StringComparison.OrdinalIgnoreCase);
        if (!isSlot && !isAln) return;

        var parentDir = Path.GetFileName(Path.GetDirectoryName(e.FullPath) ?? string.Empty);
        if (!B32DirRegex().IsMatch(parentDir)) return;

        lock (_watchLock)
        {
            // Prefer AOSOPFS slot sync if both slot + app.aln were written by MCP in the same burst
            if (_pendingWatchAddr == parentDir && !_pendingWatchIsAln && isAln)
            {
                // keep slot sync
            }
            else
            {
                _pendingWatchAddr = parentDir;
                _pendingWatchIsAln = isAln;
            }
            _watchDebounce?.Dispose();
            _watchDebounce = new Timer(_ => FlushWatchEvent(), null, 140, Timeout.Infinite);
        }
    }

    private void FlushWatchEvent()
    {
        string? addr;
        bool isAln;
        lock (_watchLock)
        {
            addr = _pendingWatchAddr;
            isAln = _pendingWatchIsAln;
            _pendingWatchAddr = null;
        }
        if (_disposed || string.IsNullOrEmpty(addr)) return;

        Dispatcher.UIThread.Post(async () =>
        {
            if (_disposed) return;
            if (isAln)
            {
                var alnPath = Path.Combine(DrivesWatchPath, addr, "app.aln");
                if (!File.Exists(alnPath)) return;
                try
                {
                    var text = await File.ReadAllTextAsync(alnPath);
                    if (string.IsNullOrWhiteSpace(text)) return;
                    // Ensure drive is loaded into store before compiling external app.aln edits
                    if (Tabs.All(t => t.DriveAddr != addr))
                    {
                        await SyncExternalDriveAsync(addr, "external disk");
                    }
                    _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
                    var snap = await _backend.HotReloadAsync(addr, text, "ide-save");
                    _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
                    if (!snap.Ok)
                    {
                        BannerText = $"IDE Auto-Compile Error ({snap.Stage}): {snap.Diagnostics}";
                        return;
                    }
                    UpsertAndActivateTab(snap);
                    RecordSeenAlnMtime(addr);
                    TelemetryText = $"IDE Auto-Compiled -> wasm32 {snap.WasmBytes:N0} B in {snap.CompileMs} ms | gen={snap.Gen}";
                    ChatMessages.Add(new ChatMessageViewModel
                    {
                        Role = "Alien Agent",
                        Body = $"Detected save to `app.aln` — compiled & hot-reloaded `{snap.Name}` live (gen {snap.Gen})!",
                        Meta = $"watch: app.aln -> wasm32 {snap.WasmBytes:N0} B in {snap.CompileMs} ms",
                    });
                }
                catch (Exception ex)
                {
                    BannerText = $"IDE Auto-Compile Warning: {ex.Message}";
                }
            }
            else
            {
                await SyncExternalDriveAsync(addr, "external MCP");
            }
        });
    }

    private void RecordSeenAlnMtime(string driveAddr)
    {
        try
        {
            var alnPath = Path.Combine(DrivesWatchPath, driveAddr, "app.aln");
            if (!File.Exists(alnPath)) return;
            var mt = File.GetLastWriteTimeUtc(alnPath);
            lock (_watchLock) { _seenAlnMtime[driveAddr] = mt; }
        }
        catch { /* ignore */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_watchLock)
        {
            _watchDebounce?.Dispose();
            _watchDebounce = null;
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
        _drivesWatcher?.Dispose();
        _drivesWatcher = null;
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
