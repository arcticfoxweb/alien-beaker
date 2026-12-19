using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.ViewModels;

namespace AlienBeaker.Desktop.Nostr;

/// <summary>
/// Headless server runner (`AlienBrowser --server`) for Linux VPS / homelab / background PC hosts.
/// Runs alien-browser-desktopd + local AI + NIP-44 Nostr pairing bridge with zero GUI/X11 dependency,
/// prints an ANSI QR code + `alien://pair?...` URI + 8-char short code, and writes `chmod 600 pair.uri`.
/// </summary>
public static class HeadlessServerRunner
{
    public static async Task<int> RunAsync(string[] args)
    {
        string? customRelay = null;
        string? fallbackRelay = null;
        string? hostName = null;
        string? configPath = null;
        bool noFallback = false;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--relay" && i + 1 < args.Length) customRelay = args[++i];
            else if (args[i] == "--fallback-relay" && i + 1 < args.Length) fallbackRelay = args[++i];
            else if (args[i] == "--no-fallback") noFallback = true;
            else if (args[i] == "--name" && i + 1 < args.Length) hostName = args[++i];
            else if (args[i] == "--config" && i + 1 < args.Length) configPath = args[++i];
        }

        var cfg = NostrPairingConfig.Load(configPath);
        if (!string.IsNullOrWhiteSpace(customRelay)) cfg.PrimaryRelayUrl = customRelay;
        if (noFallback) cfg.FallbackRelayUrl = string.Empty;
        else if (!string.IsNullOrWhiteSpace(fallbackRelay)) cfg.FallbackRelayUrl = fallbackRelay;
        if (!string.IsNullOrWhiteSpace(hostName)) cfg.HostLabel = hostName;
        cfg.Enabled = true;
        cfg.Save(configPath);

        var root = App.ResolveRepoRoot();
        Console.WriteLine($"[ALIEN-BROWSER --server] Root: {root}");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { cts.Cancel(); } catch { } };

        await using var backend = new AlienBackendClient(root);
        using var vm = new MainWindowViewModel(backend, isHeadlessServer: true);
        await vm.InitializeAsync(cts.Token);

        var dispatcher = new RemoteHostDispatcher(vm, useUiThread: false);
        await using var bridge = new NostrRelayBridge(cfg, dispatcher.DispatchAsync, configPath);
        bridge.StatusChanged += s => Console.WriteLine($"[NOSTR] {s}");
        bridge.DevicePaired += dev => Console.WriteLine($"[PAIRED] {dev.DeviceName} ({dev.ShortPubKey}) connected!");

        await bridge.StartAsync(cts.Token);
        var session = await bridge.GeneratePairingSessionAsync(TimeSpan.FromMinutes(15));

        Console.WriteLine();
        Console.WriteLine("======================================================================");
        Console.WriteLine($" ALIEN BROWSER HEADLESS SERVER :: {cfg.HostLabel}");
        Console.WriteLine("======================================================================");
        Console.WriteLine(QrMatrixGenerator.RenderTerminalAscii(session.PairUri));
        Console.WriteLine($" Pairing Code (15m) : {session.ShortCode}");
        Console.WriteLine($" Primary Relay      : {session.RelayUrl}");
        Console.WriteLine($" Host PubKey        : {session.HostPubKeyHex}");
        Console.WriteLine($" Pair URI File      : {NostrPairingConfig.PairUriFilePath} (chmod 600)");
        Console.WriteLine($" Pairing URI        : {session.PairUri}");
        Console.WriteLine("======================================================================");
        Console.WriteLine("Scan the QR code or enter the pairing code in Alien Browser Mobile (Kotlin).");
        Console.WriteLine("Press Ctrl+C to stop cleanly.");

        try
        {
            await Task.Delay(Timeout.Infinite, cts.Token);
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("[ALIEN-BROWSER --server] Shutting down cleanly...");
        }
        return 0;
    }
}
