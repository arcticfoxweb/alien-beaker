using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AlienBeaker.Desktop.AI;
using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.Nostr;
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
    private readonly bool _isHeadlessServer;
    private readonly AlienAiClient _aiClient = new();
    private readonly LocalLlamaServerHost _llamaHost;
    private readonly AiSettings _aiSettings;
    private readonly NostrPairingConfig _nostrConfig;
    private NostrRelayBridge? _nostrBridge;
    private Bitmap? _pairQrBitmap;
    private readonly List<AiChatTurn> _llmHistory = new();
    private CancellationTokenSource? _downloadCts;
    private string _cheatsheetCache = string.Empty;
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
    private bool _isModelPickerOpen;
    private bool _isDownloadingModel;
    private double _downloadPercent;
    private string _downloadStatusText = string.Empty;
    private string _localScanStatus = "Click SCAN LOCAL to detect Ollama or LM Studio on 127.0.0.1";
    private string _cloudSaveStatus = string.Empty;
    private string _aiStatusBadge = "LOCAL 1.5B · READY TO DOWNLOAD";
    private string _aiStatusForeground = "#f0b849";
    private bool _showQuickDownloadBtn = true;
    private string _quickDownloadBtnLabel = "GET 1.5B AI";
    private bool _isPairModalOpen;
    private bool _isExportModalOpen;
    private string _exportTarget = "both";
    private string _exportMode = "eject";
    private string _exportAppName = "WelcomeApp";
    private string _exportPackageName = "io.alienbrowser.exported.welcomeapp";
    private string _exportStatusText = "Export any Alien app straight to zero-runtime Android (Compose) & iOS (Swift 6 SwiftUI) in <10 ms.";
    private string _exportOutputDir = string.Empty;
    private string _copyExportPathLabel = "COPY PATH";
    private bool _exportSucceeded;
    private string _nostrStatusText = "Mobile Pairing OFF (Opt-In)";
    private string _pairShortCode = "---- ----";
    private string _pairUriText = string.Empty;
    private string _copyPairUriLabel = "COPY PAIR URI";
    private string _telemetryText = "Ready — sandbox locked";
    private string _bannerText = string.Empty;
    private bool _hasBanner;
    private string _footerFingerprint = "Zero trackers · Regular web blocked";

    public MainWindowViewModel(AlienBackendClient backend, bool isHeadlessServer = false)
    {
        _backend = backend;
        _isHeadlessServer = isHeadlessServer;
        _llamaHost = new LocalLlamaServerHost(backend.RepoRoot);
        _aiSettings = AiSettings.Load();
        _nostrConfig = NostrPairingConfig.Load();
        SyncPairedDevicesCollection();
        LoadCheatsheet();
        RefreshAiUiState();
        ChatMessages.Add(new ChatMessageViewModel
        {
            Role = "Alien AI",
            Body = IsRealLlmReadyWithoutDownload
                ? "Ready! Chat with me normally or describe any private app you want to build — I'll write the Alien code, compile it, and load it live on the left."
                : "Hey! Click GET 1.5B AI above for our fast built-in laptop coder (~940 MB, runs 100% offline), click SWITCH MODEL to connect Ollama / an API key, or try an offline Quick Starter below right now.",
            Meta = "Built-in local AI · Ollama / LM Studio · Cloud API · External MCP",
            IsUser = false,
        });
    }

    public ObservableCollection<BrowserTabViewModel> Tabs { get; } = new();
    public ObservableCollection<ChatMessageViewModel> ChatMessages { get; } = new();
    public ObservableCollection<string> DiscoveredLocalModels { get; } = new();
    public ObservableCollection<PairedDeviceRecord> PairedDevices { get; } = new();
    public ObservableCollection<string> ExportedFileList { get; } = new();

    public bool IsExportModalOpen
    {
        get => _isExportModalOpen;
        set
        {
            if (_isExportModalOpen == value) return;
            _isExportModalOpen = value;
            if (value)
            {
                _isPairModalOpen = false;
                OnPropertyChanged(nameof(IsPairModalOpen));
                SyncExportDefaultsFromActiveTab();
            }
            OnPropertyChanged();
        }
    }

    public string ExportAppName
    {
        get => _exportAppName;
        set { _exportAppName = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string ExportPackageName
    {
        get => _exportPackageName;
        set { _exportPackageName = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string ExportStatusText
    {
        get => _exportStatusText;
        private set { _exportStatusText = value; OnPropertyChanged(); }
    }

    public string ExportOutputDir
    {
        get => _exportOutputDir;
        private set { _exportOutputDir = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasExportOutput)); }
    }

    public bool HasExportOutput => !string.IsNullOrWhiteSpace(_exportOutputDir);

    public bool ExportSucceeded
    {
        get => _exportSucceeded;
        private set { _exportSucceeded = value; OnPropertyChanged(); OnPropertyChanged(nameof(ExportStatusFg)); }
    }

    public string ExportStatusFg => _exportSucceeded ? "#56c77e" : "#f0b849";

    public string CopyExportPathLabel
    {
        get => _copyExportPathLabel;
        private set { _copyExportPathLabel = value; OnPropertyChanged(); }
    }

    public string ExportTargetBothBg => _exportTarget == "both" ? "#1f190b" : "#11161d";
    public string ExportTargetAndroidBg => _exportTarget == "android" ? "#1f190b" : "#11161d";
    public string ExportTargetIosBg => _exportTarget == "ios" ? "#1f190b" : "#11161d";
    public string ExportModeEjectBg => _exportMode == "eject" ? "#0b1c12" : "#11161d";
    public string ExportModeCodegenBg => _exportMode == "codegen" ? "#0b1c12" : "#11161d";

    public void SelectExportTarget(string target)
    {
        _exportTarget = target is "android" or "ios" or "both" ? target : "both";
        OnPropertyChanged(nameof(ExportTargetBothBg));
        OnPropertyChanged(nameof(ExportTargetAndroidBg));
        OnPropertyChanged(nameof(ExportTargetIosBg));
    }

    public void SelectExportMode(string mode)
    {
        _exportMode = mode is "eject" or "codegen" ? mode : "eject";
        OnPropertyChanged(nameof(ExportModeEjectBg));
        OnPropertyChanged(nameof(ExportModeCodegenBg));
    }

    public void SyncExportDefaultsFromActiveTab()
    {
        var name = MobileExportService.SanitizeAppName(ActiveTab?.Name ?? "AlienApp");
        if (name.Equals("Welcome", StringComparison.OrdinalIgnoreCase)) name = "WelcomeApp";
        ExportAppName = name;
        ExportPackageName = MobileExportService.DefaultPackageFor(name);
    }

    public void NotifyExportPathCopied()
    {
        CopyExportPathLabel = "COPIED";
        _ = Task.Delay(1800).ContinueWith(_ =>
        {
            if (!_disposed) Dispatcher.UIThread.Post(() => CopyExportPathLabel = "COPY PATH");
        });
    }

    public async Task<MobileExportResult> ExportActiveAppToMobileAsync(CancellationToken ct = default)
    {
        var tab = ActiveTab;
        if (tab is null || string.IsNullOrWhiteSpace(tab.Aml))
        {
            ExportSucceeded = false;
            ExportStatusText = "No active Alien app loaded to export.";
            return new MobileExportResult(false, ExportAppName, ExportPackageName, _exportTarget, _exportMode,
                string.Empty, 0, Array.Empty<string>(), Array.Empty<string>(), string.Empty, ExportStatusText);
        }

        IsBusy = true;
        ExportSucceeded = false;
        ExportStatusText = $"Compiling native {_exportTarget.ToUpperInvariant()} via AlienTouch Wave-3...";
        try
        {
            var isNativeTouch = !string.IsNullOrWhiteSpace(tab.AppAln) && tab.AppAln.Contains("(def view", StringComparison.Ordinal);
            var req = new MobileExportRequest(
                Target: _exportTarget,
                AppName: ExportAppName,
                PackageName: ExportPackageName,
                Mode: _exportMode,
                DriveAddr: tab.DriveAddr,
                Aml: tab.Aml,
                TouchAln: isNativeTouch ? tab.AppAln : string.Empty);

            var res = await MobileExportService.ExportAsync(_backend.RepoRoot, req, ct);
            ExportedFileList.Clear();
            if (!res.Ok)
            {
                ExportSucceeded = false;
                ExportStatusText = $"Export failed: {res.Error}";
                return res;
            }

            foreach (var f in res.AndroidFiles) ExportedFileList.Add(f);
            foreach (var f in res.IosFiles) ExportedFileList.Add(f);
            ExportOutputDir = res.OutputDir;
            ExportSucceeded = true;
            ExportStatusText = $"Exported '{res.AppName}' in {res.CompileMs} ms · {res.AndroidFiles.Count} Android Compose + {res.IosFiles.Count} iOS SwiftUI files";
            TelemetryText = $"AlienTouch Wave-3 Export -> {res.AndroidFiles.Count} Android + {res.IosFiles.Count} iOS files in {res.CompileMs} ms";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"Exported `{tab.Name}` to native standalone mobile projects in {res.CompileMs} ms! ({res.AndroidFiles.Count} Android Jetpack Compose + {res.IosFiles.Count} iOS Swift 6 SwiftUI files)",
                Meta = res.OutputDir,
            });
            return res;
        }
        catch (Exception ex)
        {
            ExportSucceeded = false;
            ExportStatusText = $"Export error: {ex.Message}";
            return new MobileExportResult(false, ExportAppName, ExportPackageName, _exportTarget, _exportMode,
                string.Empty, 0, Array.Empty<string>(), Array.Empty<string>(), string.Empty, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool IsPairModalOpen
    {
        get => _isPairModalOpen;
        set { _isPairModalOpen = value; OnPropertyChanged(); }
    }

    public bool IsMobileBridgeRunning => _nostrBridge?.IsRunning == true;
    public string PairMobileButtonLabel => IsMobileBridgeRunning ? $"MOBILE: ON ({PairedDevices.Count})" : "PAIR MOBILE";
    public string PairMobileButtonBg => IsMobileBridgeRunning ? "#0b1c12" : "#131920";
    public string PairMobileButtonFg => IsMobileBridgeRunning ? "#56c77e" : "#c5d0da";
    public string PairMobileButtonBorder => IsMobileBridgeRunning ? "#2f7a4b" : "#263038";
    public string ToggleMobileBridgeLabel => IsMobileBridgeRunning ? "STOP MOBILE BRIDGE" : "ENABLE & GENERATE QR";

    public string NostrStatusText
    {
        get => _nostrStatusText;
        private set { _nostrStatusText = value; OnPropertyChanged(); }
    }

    public string PairShortCode
    {
        get => _pairShortCode;
        private set { _pairShortCode = value; OnPropertyChanged(); }
    }

    public string PairUriText
    {
        get => _pairUriText;
        private set { _pairUriText = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasActivePairQr)); }
    }

    public bool HasActivePairQr => !string.IsNullOrWhiteSpace(_pairUriText) && _pairQrBitmap is not null;

    public Bitmap? PairQrBitmap
    {
        get => _pairQrBitmap;
        private set
        {
            var prev = _pairQrBitmap;
            _pairQrBitmap = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasActivePairQr));
            prev?.Dispose();
        }
    }

    public string CopyPairUriLabel
    {
        get => _copyPairUriLabel;
        private set { _copyPairUriLabel = value; OnPropertyChanged(); }
    }

    public string NostrPrimaryRelay
    {
        get => _nostrConfig.PrimaryRelayUrl;
        set { _nostrConfig.PrimaryRelayUrl = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string NostrFallbackRelay
    {
        get => _nostrConfig.FallbackRelayUrl;
        set { _nostrConfig.FallbackRelayUrl = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string NostrHostLabel
    {
        get => _nostrConfig.HostLabel;
        set { _nostrConfig.HostLabel = value ?? string.Empty; OnPropertyChanged(); }
    }

    public bool HasPairedDevices => PairedDevices.Count > 0;

    public void NotifyPairUriCopied()
    {
        CopyPairUriLabel = "COPIED PAIR URI";
        _ = Task.Delay(2000).ContinueWith(_ =>
        {
            if (!_disposed && !_isHeadlessServer)
                Dispatcher.UIThread.Post(() => CopyPairUriLabel = "COPY PAIR URI");
        });
    }

    public async Task ToggleMobileBridgeAsync()
    {
        if (IsMobileBridgeRunning)
        {
            await StopMobileBridgeAsync();
            return;
        }
        await StartMobileBridgeAndGenerateQrAsync();
    }

    public async Task StartMobileBridgeAndGenerateQrAsync()
    {
        try
        {
            _nostrConfig.Enabled = true;
            _nostrConfig.Save();

            if (_nostrBridge is null)
            {
                var dispatcher = new RemoteHostDispatcher(this, useUiThread: !_isHeadlessServer);
                _nostrBridge = new NostrRelayBridge(_nostrConfig, dispatcher.DispatchAsync);
                _nostrBridge.StatusChanged += s =>
                {
                    if (_isHeadlessServer) { NostrStatusText = s; NotifyMobileUi(); }
                    else Dispatcher.UIThread.Post(() => { NostrStatusText = s; NotifyMobileUi(); });
                };
                _nostrBridge.PairedDevicesChanged += () =>
                {
                    if (_isHeadlessServer) SyncPairedDevicesCollection();
                    else Dispatcher.UIThread.Post(SyncPairedDevicesCollection);
                };
                _nostrBridge.DevicePaired += dev =>
                {
                    if (!_isHeadlessServer)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            NostrStatusText = $"Paired {dev.DeviceName} ({dev.ShortPubKey})!";
                            ChatMessages.Add(new ChatMessageViewModel
                            {
                                Role = "Alien AI",
                                Body = $"Mobile device `{dev.DeviceName}` paired over NIP-44 Nostr!",
                                Meta = $"pubkey: {dev.ShortPubKey} · Revoke anytime in PAIR MOBILE",
                            });
                            NotifyMobileUi();
                        });
                    }
                };
            }

            if (!_nostrBridge.IsRunning)
                await _nostrBridge.StartAsync();

            await RefreshPairingCodeAsync();
            NotifyMobileUi();
        }
        catch (Exception ex)
        {
            NostrStatusText = $"Bridge error: {ex.Message}";
            NotifyMobileUi();
        }
    }

    public async Task RefreshPairingCodeAsync()
    {
        if (_nostrBridge is null || !_nostrBridge.IsRunning)
        {
            await StartMobileBridgeAndGenerateQrAsync();
            return;
        }
        var session = await _nostrBridge.GeneratePairingSessionAsync(TimeSpan.FromMinutes(5));
        PairShortCode = session.ShortCode;
        PairUriText = session.PairUri;
        if (!_isHeadlessServer)
            PairQrBitmap = QrMatrixGenerator.RenderAvaloniaBitmap(session.PairUri, pixelsPerModule: 6, quietZone: 2);
        NostrStatusText = $"Ready to pair (5m TTL) · {_nostrBridge.ConnectedRelayCount} relay(s)";
        NotifyMobileUi();
    }

    public async Task ApplyNostrRelaysAsync()
    {
        if (!NostrPairingConfig.IsAllowedRelayUrl(NostrPrimaryRelay))
        {
            NostrStatusText = "Primary relay must use wss:// (or ws://127.0.0.1 for local testing).";
            return;
        }
        _nostrConfig.Save();
        if (IsMobileBridgeRunning)
        {
            await _nostrBridge!.StopAsync();
            await _nostrBridge.StartAsync();
            await RefreshPairingCodeAsync();
        }
        else
        {
            NostrStatusText = "Relays saved. Click ENABLE & GENERATE QR to start bridge.";
        }
        NotifyMobileUi();
    }

    public async Task StopMobileBridgeAsync()
    {
        _nostrConfig.Enabled = false;
        _nostrConfig.Save();
        if (_nostrBridge is not null)
            await _nostrBridge.StopAsync();
        PairUriText = string.Empty;
        PairShortCode = "---- ----";
        PairQrBitmap = null;
        NostrStatusText = "Mobile Pairing OFF (Opt-In)";
        NotifyMobileUi();
    }

    public async Task RevokePairedDeviceAsync(string pubKeyHex)
    {
        if (_nostrBridge is not null)
        {
            await _nostrBridge.RevokeDeviceAsync(pubKeyHex);
        }
        else
        {
            _nostrConfig.PairedDevices.RemoveAll(d => string.Equals(d.PubKeyHex, pubKeyHex, StringComparison.OrdinalIgnoreCase));
            _nostrConfig.Save();
            SyncPairedDevicesCollection();
        }
        NostrStatusText = "Device revoked immediately.";
        NotifyMobileUi();
    }

    public void LoadOfflinePairingPreview(string shortCode, string pairUri)
    {
        PairShortCode = shortCode;
        PairUriText = pairUri;
        PairQrBitmap = QrMatrixGenerator.RenderAvaloniaBitmap(pairUri, pixelsPerModule: 6, quietZone: 2);
        NostrStatusText = "Ready to pair (5m TTL) · 2 relay(s)";
        IsPairModalOpen = true;
        NotifyMobileUi();
    }

    private void SyncPairedDevicesCollection()
    {
        PairedDevices.Clear();
        foreach (var d in _nostrConfig.PairedDevices) PairedDevices.Add(d);
        OnPropertyChanged(nameof(HasPairedDevices));
        NotifyMobileUi();
    }

    private void NotifyMobileUi()
    {
        OnPropertyChanged(nameof(IsMobileBridgeRunning));
        OnPropertyChanged(nameof(PairMobileButtonLabel));
        OnPropertyChanged(nameof(PairMobileButtonBg));
        OnPropertyChanged(nameof(PairMobileButtonFg));
        OnPropertyChanged(nameof(PairMobileButtonBorder));
        OnPropertyChanged(nameof(ToggleMobileBridgeLabel));
        OnPropertyChanged(nameof(HasPairedDevices));
    }

    private void LoadCheatsheet()
    {
        try
        {
            var p = Path.Combine(_backend.RepoRoot, "docs", "ALIEN_LLM_CHEATSHEET.md");
            if (File.Exists(p)) _cheatsheetCache = File.ReadAllText(p);
        }
        catch { /* optional */ }
    }

    public bool IsRealLlmReadyWithoutDownload => _aiSettings.Provider switch
    {
        AiProviderKind.BuiltInLocal => ModelCatalog.ResolveActiveGgufPath(_aiSettings, _backend.RepoRoot) is not null,
        AiProviderKind.LocalServer => !string.IsNullOrWhiteSpace(_aiSettings.LocalServerUrl),
        AiProviderKind.CloudApi => !string.IsNullOrWhiteSpace(_aiSettings.CloudApiKey),
        _ => false,
    };

    public bool IsModelPickerOpen
    {
        get => _isModelPickerOpen;
        set { _isModelPickerOpen = value; OnPropertyChanged(); OnPropertyChanged(nameof(ModelPickerToggleLabel)); }
    }

    public string ModelPickerToggleLabel => IsModelPickerOpen ? "HIDE PICKER" : "SWITCH MODEL";

    public string AiStatusBadge
    {
        get => _aiStatusBadge;
        private set { _aiStatusBadge = value; OnPropertyChanged(); }
    }

    public string AiStatusForeground
    {
        get => _aiStatusForeground;
        private set { _aiStatusForeground = value; OnPropertyChanged(); }
    }

    public bool ShowQuickDownloadBtn
    {
        get => _showQuickDownloadBtn;
        private set { _showQuickDownloadBtn = value; OnPropertyChanged(); }
    }

    public string QuickDownloadBtnLabel
    {
        get => _quickDownloadBtnLabel;
        private set { _quickDownloadBtnLabel = value; OnPropertyChanged(); }
    }

    public bool IsDownloadingModel
    {
        get => _isDownloadingModel;
        private set { _isDownloadingModel = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShowQuickDownloadBtn)); }
    }

    public double DownloadPercent
    {
        get => _downloadPercent;
        private set { _downloadPercent = value; OnPropertyChanged(); }
    }

    public string DownloadStatusText
    {
        get => _downloadStatusText;
        private set { _downloadStatusText = value; OnPropertyChanged(); }
    }

    public bool IsProviderBuiltIn => _aiSettings.Provider == AiProviderKind.BuiltInLocal;
    public bool IsProviderLocalServer => _aiSettings.Provider == AiProviderKind.LocalServer;
    public bool IsProviderCloudApi => _aiSettings.Provider == AiProviderKind.CloudApi;
    public bool IsProviderMcp => _aiSettings.Provider == AiProviderKind.ExternalMcp;

    public string BuiltInModeBg => IsProviderBuiltIn ? "#1f190b" : "#11161d";
    public string LocalServerModeBg => IsProviderLocalServer ? "#1f190b" : "#11161d";
    public string CloudApiModeBg => IsProviderCloudApi ? "#1f190b" : "#11161d";
    public string McpModeBg => IsProviderMcp ? "#1f190b" : "#11161d";

    public bool IsBuiltIn15BSelected => string.Equals(_aiSettings.BuiltInModelId, "alien-coder-1.5b", StringComparison.OrdinalIgnoreCase);
    public bool IsBuiltIn3BSelected => string.Equals(_aiSettings.BuiltInModelId, "alien-coder-3b", StringComparison.OrdinalIgnoreCase);
    public bool IsBuiltInCustomSelected => string.Equals(_aiSettings.BuiltInModelId, "custom", StringComparison.OrdinalIgnoreCase);

    public string Model15BBorder => IsBuiltIn15BSelected ? "#d99b26" : "#263038";
    public string Model3BBorder => IsBuiltIn3BSelected ? "#d99b26" : "#263038";
    public string ModelCustomBorder => IsBuiltInCustomSelected ? "#d99b26" : "#263038";

    public string BuiltInActionLabel
    {
        get
        {
            if (IsDownloadingModel) return "DOWNLOADING...";
            var path = ModelCatalog.ResolveActiveGgufPath(_aiSettings, _backend.RepoRoot);
            if (path is null)
            {
                if (IsBuiltInCustomSelected) return "SELECT VALID .GGUF PATH";
                var entry = ModelCatalog.GetById(_aiSettings.BuiltInModelId);
                return $"DOWNLOAD {entry.Id.Replace("alien-coder-", "").ToUpperInvariant()} ({entry.SizeLabel})";
            }
            return _llamaHost.IsRunning && string.Equals(_llamaHost.LoadedModelPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                ? "ENGINE RUNNING (RELOAD)"
                : "START LOCAL ENGINE";
        }
    }

    public bool IsLocalEngineRunning => _llamaHost.IsRunning;
    public string LaptopSafetyHint => $"Laptop guard: {_aiSettings.CpuThreads} CPU threads · {_aiSettings.ContextSize} ctx · 127.0.0.1 only";

    public string CustomGgufPath
    {
        get => _aiSettings.CustomGgufPath;
        set { _aiSettings.CustomGgufPath = value ?? string.Empty; _aiSettings.Save(); OnPropertyChanged(); RefreshAiUiState(); }
    }

    public string LocalServerUrl
    {
        get => _aiSettings.LocalServerUrl;
        set { _aiSettings.LocalServerUrl = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string LocalServerModel
    {
        get => _aiSettings.LocalServerModel;
        set { _aiSettings.LocalServerModel = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string LocalScanStatus
    {
        get => _localScanStatus;
        private set { _localScanStatus = value; OnPropertyChanged(); }
    }

    public string CloudEndpointUrl
    {
        get => _aiSettings.CloudEndpointUrl;
        set { _aiSettings.CloudEndpointUrl = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string CloudApiKey
    {
        get => _aiSettings.CloudApiKey;
        set { _aiSettings.CloudApiKey = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string CloudModel
    {
        get => _aiSettings.CloudModel;
        set { _aiSettings.CloudModel = value ?? string.Empty; OnPropertyChanged(); }
    }

    public string CloudSaveStatus
    {
        get => _cloudSaveStatus;
        private set { _cloudSaveStatus = value; OnPropertyChanged(); }
    }

    public void SelectAiProvider(AiProviderKind kind)
    {
        _aiSettings.Provider = kind;
        _aiSettings.Save();
        if (kind != AiProviderKind.BuiltInLocal) _llamaHost.Stop();
        RefreshAiUiState();
    }

    public void SelectBuiltInModel(string modelId)
    {
        _aiSettings.Provider = AiProviderKind.BuiltInLocal;
        _aiSettings.BuiltInModelId = modelId;
        _aiSettings.Save();
        RefreshAiUiState();
    }

    public void ApplyLocalServerPreset(string url, string defaultModel)
    {
        _aiSettings.Provider = AiProviderKind.LocalServer;
        LocalServerUrl = url;
        if (string.IsNullOrWhiteSpace(LocalServerModel)) LocalServerModel = defaultModel;
        _aiSettings.Save();
        RefreshAiUiState();
    }

    public void SaveLocalServerConfig()
    {
        try
        {
            AlienAiClient.EnsureLoopbackOnly(LocalServerUrl);
            _aiSettings.Provider = AiProviderKind.LocalServer;
            _aiSettings.Save();
            LocalScanStatus = $"Saved! Using {LocalServerModel} @ {LocalServerUrl}";
            RefreshAiUiState();
        }
        catch (Exception ex)
        {
            LocalScanStatus = ex.Message;
        }
    }

    public async Task ScanLocalServerModelsAsync(CancellationToken ct = default)
    {
        LocalScanStatus = $"Scanning {LocalServerUrl}...";
        try
        {
            var models = await _aiClient.DiscoverLocalModelsAsync(LocalServerUrl, ct);
            DiscoveredLocalModels.Clear();
            foreach (var m in models) DiscoveredLocalModels.Add(m);
            if (models.Count > 0)
            {
                var preferred = models.FirstOrDefault(m => m.Contains("alien", StringComparison.OrdinalIgnoreCase))
                    ?? models.FirstOrDefault(m => m.Contains("coder", StringComparison.OrdinalIgnoreCase))
                    ?? models[0];
                LocalServerModel = preferred;
                _aiSettings.Provider = AiProviderKind.LocalServer;
                _aiSettings.Save();
                LocalScanStatus = $"Found {models.Count} local model(s) — selected '{preferred}'";
            }
            else
            {
                LocalScanStatus = $"No server responding at {LocalServerUrl}. Start Ollama/LM Studio or use Built-in Local.";
            }
            RefreshAiUiState();
        }
        catch (Exception ex)
        {
            LocalScanStatus = ex.Message;
        }
    }

    public void SelectCloudPreset(CloudApiPreset preset)
    {
        _aiSettings.CloudPreset = preset;
        var (ep, mdl) = AiSettings.GetCloudPresetDefaults(preset);
        CloudEndpointUrl = ep;
        CloudModel = mdl;
        _aiSettings.Save();
        CloudSaveStatus = $"Preset: {preset} — paste your API key and click SAVE.";
        RefreshAiUiState();
    }

    public void SaveCloudApiConfig()
    {
        if (string.IsNullOrWhiteSpace(CloudApiKey))
        {
            CloudSaveStatus = "Paste an API key first.";
            return;
        }
        if (!Uri.TryCreate(CloudEndpointUrl, UriKind.Absolute, out var u) || u.Scheme != "https")
        {
            CloudSaveStatus = "Cloud endpoint must start with https://";
            return;
        }
        _aiSettings.Provider = AiProviderKind.CloudApi;
        _aiSettings.Save();
        _llamaHost.Stop();
        CloudSaveStatus = $"Saved! Using {CloudModel} ({_aiSettings.CloudPreset}).";
        RefreshAiUiState();
    }

    public void StopBuiltInEngine()
    {
        _llamaHost.Stop();
        RefreshAiUiState();
        ChatMessages.Add(new ChatMessageViewModel
        {
            Role = "Alien AI",
            Body = "Stopped the local AI engine and freed RAM.",
            Meta = "Click START LOCAL ENGINE or send a message to boot it again anytime.",
        });
    }

    public void CancelModelDownload()
    {
        _downloadCts?.Cancel();
    }

    public async Task DownloadOrStartBuiltInModelAsync()
    {
        if (IsDownloadingModel) return;
        _aiSettings.Provider = AiProviderKind.BuiltInLocal;
        _aiSettings.Save();

        var existing = ModelCatalog.ResolveActiveGgufPath(_aiSettings, _backend.RepoRoot);
        if (existing is null)
        {
            if (IsBuiltInCustomSelected)
            {
                BannerText = "Custom GGUF file not found — check the file path in SWITCH MODEL.";
                return;
            }
            var entry = ModelCatalog.GetById(_aiSettings.BuiltInModelId);
            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            IsDownloadingModel = true;
            DownloadPercent = 0;
            DownloadStatusText = $"Preparing download for {entry.DisplayName}...";
            RefreshAiUiState();
            try
            {
                var prog = new Progress<ModelDownloadProgress>(p =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        DownloadPercent = p.Percent;
                        DownloadStatusText = p.StatusText;
                    });
                });
                existing = await _aiClient.DownloadBuiltInModelAsync(entry, prog, _downloadCts.Token);
                ChatMessages.Add(new ChatMessageViewModel
                {
                    Role = "Alien AI",
                    Body = $"Downloaded and SHA-256 verified **{entry.DisplayName}**! Starting local engine...",
                    Meta = existing,
                });
            }
            catch (OperationCanceledException)
            {
                DownloadStatusText = "Download cancelled.";
                return;
            }
            catch (Exception ex)
            {
                DownloadStatusText = $"Download failed: {ex.Message}";
                ChatMessages.Add(new ChatMessageViewModel
                {
                    Role = "Alien AI",
                    Body = $"Model download failed: {ex.Message}",
                    IsError = true,
                });
                return;
            }
            finally
            {
                IsDownloadingModel = false;
                RefreshAiUiState();
            }
        }

        // Start bundled llama-server with safe laptop caps
        IsBusy = true;
        DownloadStatusText = $"Loading {Path.GetFileName(existing)} into local llama-server...";
        try
        {
            var baseUrl = await _llamaHost.EnsureStartedAsync(
                existing, _aiSettings.CpuThreads, _aiSettings.ContextSize,
                _aiClient.ProbeLlamaHealthAsync);
            DownloadStatusText = string.Empty;
            IsModelPickerOpen = false;
            RefreshAiUiState();
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = "Local AI engine is online and ready! Talk to me normally or ask me to build any custom Alien app.",
                Meta = $"{Path.GetFileName(existing)} · {baseUrl} · {_aiSettings.CpuThreads} threads",
            });
        }
        catch (Exception ex)
        {
            DownloadStatusText = $"Engine failed: {ex.Message}";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"Could not start local AI engine: {ex.Message}",
                IsError = true,
            });
        }
        finally
        {
            IsBusy = false;
            RefreshAiUiState();
        }
    }

    public void RefreshAiUiState()
    {
        var gguf = ModelCatalog.ResolveActiveGgufPath(_aiSettings, _backend.RepoRoot);
        var entry = ModelCatalog.GetById(_aiSettings.BuiltInModelId);
        var shortTag = IsBuiltInCustomSelected ? "CUSTOM" : (IsBuiltIn3BSelected ? "3B" : "1.5B");

        switch (_aiSettings.Provider)
        {
            case AiProviderKind.BuiltInLocal:
                if (_llamaHost.IsRunning)
                {
                    AiStatusBadge = $"LOCAL {shortTag} · ONLINE";
                    AiStatusForeground = "#56c77e";
                    ShowQuickDownloadBtn = false;
                }
                else if (gguf is not null)
                {
                    AiStatusBadge = $"LOCAL {shortTag} · READY (IDLE)";
                    AiStatusForeground = "#56c77e";
                    ShowQuickDownloadBtn = false;
                }
                else
                {
                    AiStatusBadge = $"LOCAL {shortTag} · NOT DOWNLOADED";
                    AiStatusForeground = "#f0b849";
                    ShowQuickDownloadBtn = !IsDownloadingModel && !IsBuiltInCustomSelected;
                    QuickDownloadBtnLabel = $"GET {shortTag} AI";
                }
                break;

            case AiProviderKind.LocalServer:
                AiStatusBadge = $"LOCAL SERVER · {_aiSettings.LocalServerModel}";
                AiStatusForeground = "#56c77e";
                ShowQuickDownloadBtn = false;
                break;

            case AiProviderKind.CloudApi:
                var hasKey = !string.IsNullOrWhiteSpace(_aiSettings.CloudApiKey);
                AiStatusBadge = hasKey ? $"API · {_aiSettings.CloudPreset}" : "API · KEY NEEDED";
                AiStatusForeground = hasKey ? "#56c77e" : "#f0b849";
                ShowQuickDownloadBtn = false;
                break;

            case AiProviderKind.ExternalMcp:
                AiStatusBadge = "EXTERNAL MCP (CONNECT AI)";
                AiStatusForeground = "#9aaab8";
                ShowQuickDownloadBtn = false;
                break;
        }

        OnPropertyChanged(nameof(IsProviderBuiltIn));
        OnPropertyChanged(nameof(IsProviderLocalServer));
        OnPropertyChanged(nameof(IsProviderCloudApi));
        OnPropertyChanged(nameof(IsProviderMcp));
        OnPropertyChanged(nameof(BuiltInModeBg));
        OnPropertyChanged(nameof(LocalServerModeBg));
        OnPropertyChanged(nameof(CloudApiModeBg));
        OnPropertyChanged(nameof(McpModeBg));
        OnPropertyChanged(nameof(IsBuiltIn15BSelected));
        OnPropertyChanged(nameof(IsBuiltIn3BSelected));
        OnPropertyChanged(nameof(IsBuiltInCustomSelected));
        OnPropertyChanged(nameof(Model15BBorder));
        OnPropertyChanged(nameof(Model3BBorder));
        OnPropertyChanged(nameof(ModelCustomBorder));
        OnPropertyChanged(nameof(BuiltInActionLabel));
        OnPropertyChanged(nameof(IsLocalEngineRunning));
        OnPropertyChanged(nameof(IsRealLlmReadyWithoutDownload));
    }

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
            _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            var snap = await _backend.ForkDriveAsync(ActiveTab.DriveAddr, forkName, keySeed, "forked-local", ct);
            _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            UpsertAndActivateTab(snap);
            RecordSeenAlnMtime(snap.DriveAddr);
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

    public async Task RunQuickStarterAsync(string starterPrompt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(starterPrompt) || ActiveTab is null) return;
        if (starterPrompt.Contains("explain", StringComparison.OrdinalIgnoreCase))
        {
            await SendAgentChatAsync(starterPrompt, ct);
            return;
        }

        // If user already has a real LLM running or configured (Ollama / Cloud API), let the real AI build it;
        // otherwise give instant 100% offline starter gratification!
        if (_llamaHost.IsRunning || _aiSettings.Provider == AiProviderKind.LocalServer
            || (_aiSettings.Provider == AiProviderKind.CloudApi && !string.IsNullOrWhiteSpace(_aiSettings.CloudApiKey)))
        {
            await SendAgentChatAsync(starterPrompt, ct);
            return;
        }

        ChatMessages.Add(new ChatMessageViewModel { Role = "You", Body = starterPrompt, IsUser = true });
        if (!ActiveTab.Writable)
        {
            await ForkActiveDriveAsync(DeriveStarterName(starterPrompt), "", ct);
            if (ActiveTab is null || !ActiveTab.Writable) return;
        }
        await MutateWithPromptInternalAsync(starterPrompt, ct);
    }

    private static string DeriveStarterName(string prompt)
    {
        var low = prompt.ToLowerInvariant();
        if (low.Contains("chat")) return "encrypted_chat";
        if (low.Contains("note") || low.Contains("vault")) return "private_notes";
        if (low.Contains("board") || low.Contains("feed")) return "anon_board";
        var stop = new HashSet<string>(StringComparer.Ordinal)
        {
            "build", "make", "create", "write", "design", "me", "a", "an", "the", "dark", "light",
            "theme", "mode", "app", "ui", "with", "and", "for", "of", "to", "in", "on", "my", "private", "offline",
        };
        var words = Regex.Matches(low, "[a-z0-9]+")
            .Select(m => m.Value)
            .Where(w => w.Length >= 2 && !stop.Contains(w))
            .Take(2)
            .ToList();
        return words.Count > 0 ? string.Join("_", words) : "my_alien_app";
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

        // Fast local inspection when user clicks EXPLAIN APP (never modifies the page)
        if (string.Equals(prompt, "Explain this app", StringComparison.OrdinalIgnoreCase))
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

        // Check if we have a real LLM ready (Built-in GGUF on disk, Local Server, or Cloud API Key)
        if (!IsRealLlmReadyWithoutDownload)
        {
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = AlienAiClient.BuildNoModelConfiguredReply(prompt, _aiSettings),
                Meta = "No AI model active — page left untouched · Click GET 1.5B AI or SWITCH MODEL above",
            });
            return;
        }

        IsBusy = true;
        BannerText = string.Empty;
        try
        {
            string? localBaseUrl = null;
            if (_aiSettings.Provider == AiProviderKind.BuiltInLocal)
            {
                var gguf = ModelCatalog.ResolveActiveGgufPath(_aiSettings, _backend.RepoRoot)!;
                TelemetryText = $"Starting local AI ({Path.GetFileName(gguf)})...";
                localBaseUrl = await _llamaHost.EnsureStartedAsync(
                    gguf, _aiSettings.CpuThreads, _aiSettings.ContextSize, _aiClient.ProbeLlamaHealthAsync, ct);
                RefreshAiUiState();
            }

            // Attach current app source ONLY when modifying an existing user-cloned app (keeps system prompt KV-cache hot!)
            var lowPrompt = prompt.ToLowerInvariant();
            var wantsModify = ActiveTab.Writable
                && (lowPrompt.Contains("change") || lowPrompt.Contains("edit") || lowPrompt.Contains("modify")
                    || lowPrompt.Contains("update") || lowPrompt.Contains("add ") || lowPrompt.Contains("fix")
                    || lowPrompt.Contains("tweak") || lowPrompt.Contains("this app") || lowPrompt.Contains("current"));
            var userTurnContent = wantsModify && !string.IsNullOrWhiteSpace(ActiveTab.AppAln)
                ? $"{prompt}\n\nCurrent `{ActiveTab.Name}` source:\n```alien\n{(ActiveTab.AppAln.Length > 2400 ? ActiveTab.AppAln[..2400] : ActiveTab.AppAln)}\n```"
                : prompt;

            _llmHistory.Add(new AiChatTurn("user", userTurnContent));
            while (_llmHistory.Count > 10) _llmHistory.RemoveAt(0);

            var sysPrompt = AlienAiClient.BuildSystemPrompt(_cheatsheetCache);
            TelemetryText = "Alien AI thinking...";
            var reply = await _aiClient.ChatAsync(_aiSettings, localBaseUrl, _llmHistory, sysPrompt, ct);

            if (string.IsNullOrWhiteSpace(reply.AlienCode))
            {
                // Pure conversational reply — NEVER overwrite or touch the open page!
                _llmHistory.Add(new AiChatTurn("assistant", reply.ChatMessage));
                ChatMessages.Add(new ChatMessageViewModel
                {
                    Role = "Alien AI",
                    Body = reply.ChatMessage,
                    Meta = reply.ProviderLabel,
                });
                RefreshTelemetry();
                return;
            }

            // Real code generated -> auto-clone read-only pages, then compile with up to 3 self-fix attempts!
            if (!ActiveTab.Writable)
            {
                await ForkActiveDriveAsync(DeriveStarterName(prompt), "", ct);
                if (ActiveTab is null || !ActiveTab.Writable) return;
            }

            var currentCode = reply.AlienCode!;
            var currentProse = reply.ChatMessage;
            TabSnapshotPayload? lastSnap = null;

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                TelemetryText = attempt == 1
                    ? "Compiling generated Alien app to WebAssembly..."
                    : $"Auto-fixing compiler error (attempt {attempt}/3)...";

                _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
                lastSnap = await _backend.HotReloadAsync(ActiveTab.DriveAddr, currentCode, "ai-build", ct);
                _ignoreDiskUntilUtc = DateTime.UtcNow.AddMilliseconds(600);

                if (lastSnap.Ok)
                {
                    UpsertAndActivateTab(lastSnap);
                    RecordSeenAlnMtime(lastSnap.DriveAddr);
                    _llmHistory.Add(new AiChatTurn("assistant", $"{currentProse}\n```alien\n{currentCode}\n```"));
                    TelemetryText = $"Built `{lastSnap.Name}` ({Math.Max(1, lastSnap.WasmBytes / 1024)} KB) in {lastSnap.CompileMs} ms · rev {lastSnap.Gen}";
                    ChatMessages.Add(new ChatMessageViewModel
                    {
                        Role = "Alien AI",
                        Body = currentProse,
                        Meta = $"{reply.ProviderLabel} · {Math.Max(1, lastSnap.WasmBytes / 1024)} KB compiled in {lastSnap.CompileMs} ms{(attempt > 1 ? $" · auto-fixed on try {attempt}" : "")}",
                    });
                    return;
                }

                if (attempt == 3) break;

                // Feed exact compiler diagnostic back to the LLM for automatic repair!
                var repairTurns = new List<AiChatTurn>(_llmHistory)
                {
                    new("assistant", $"```alien\n{currentCode}\n```"),
                    new("user",
                        $"The Alien compiler rejected that code at stage `{lastSnap.Stage}`:\n{lastSnap.Diagnostics}\n\n" +
                        "Fix ONLY the compiler error and output the complete corrected ```alien code block."),
                };
                var repaired = await _aiClient.ChatAsync(_aiSettings, localBaseUrl, repairTurns, sysPrompt, ct);
                if (string.IsNullOrWhiteSpace(repaired.AlienCode)) break;
                currentCode = repaired.AlienCode!;
                if (!string.IsNullOrWhiteSpace(repaired.ChatMessage)) currentProse = repaired.ChatMessage;
            }

            BannerText = $"Compiler ({lastSnap?.Stage}): {lastSnap?.Diagnostics}";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"I generated code for that, but the Alien compiler caught an error after 3 tries ({lastSnap?.Stage}): {lastSnap?.Diagnostics}",
                Meta = $"{reply.ProviderLabel} · Check CODE (.ALN) or try phrasing it simpler",
                IsError = true,
            });
        }
        catch (Exception ex)
        {
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"AI request failed: {ex.Message}",
                Meta = "Click SWITCH MODEL to check your local engine, Ollama URL, or API key",
                IsError = true,
            });
        }
        finally
        {
            IsBusy = false;
            RefreshAiUiState();
        }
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
                    Role = "Alien AI",
                    Body = $"Build failed at `{snap.Stage}`: {snap.Diagnostics}",
                    Meta = $"compile={snap.CompileMs} ms",
                    IsError = true,
                });
                return;
            }
            UpsertAndActivateTab(snap);
            RecordSeenAlnMtime(snap.DriveAddr);
            TelemetryText = $"Built `{snap.Name}` ({Math.Max(1, snap.WasmBytes / 1024)} KB) in {snap.CompileMs} ms · rev {snap.Gen} · Sandbox locked";
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
                Body = $"Built offline starter `{snap.Name}` on the left! Click GET 1.5B AI or SWITCH MODEL above whenever you want full freeform AI chat & custom apps.",
                Meta = $"Offline Starter ({snap.Template}) · {Math.Max(1, snap.WasmBytes / 1024)} KB compiled in {snap.CompileMs} ms",
            });
        }
        catch (Exception ex)
        {
            ShowError("Starter Build Failed", ex.Message);
            ChatMessages.Add(new ChatMessageViewModel
            {
                Role = "Alien AI",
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
            RecordSeenAlnMtime(snap.DriveAddr);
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
        if (ActiveTab is null || _isHeadlessServer) return;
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
        if (!_isHeadlessServer)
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
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _nostrBridge?.Dispose();
        _nostrBridge = null;
        _pairQrBitmap?.Dispose();
        _pairQrBitmap = null;
        _llamaHost.Dispose();
        _aiClient.Dispose();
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
