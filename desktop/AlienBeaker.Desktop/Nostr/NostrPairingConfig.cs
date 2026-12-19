using System.Text.Json;

namespace AlienBeaker.Desktop.Nostr;

public sealed class PairedDeviceRecord
{
    public string PubKeyHex { get; set; } = string.Empty;
    public string DeviceName { get; set; } = "Mobile Device";
    public DateTimeOffset PairedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;

    public string ShortPubKey => PubKeyHex.Length >= 16 ? $"{PubKeyHex[..8]}..{PubKeyHex[^6..]}" : PubKeyHex;
    public string PairedSummary => $"{DeviceName} · {ShortPubKey}";
}

public sealed class NostrPairingConfig
{
    public static readonly string[] DefaultRelays =
    [
        "wss://relay.damus.io",
        "wss://nos.lol",
    ];

    public bool Enabled { get; set; } = false; // Strictly opt-in by default!
    public string HostLabel { get; set; } = Environment.MachineName;
    public string HostPrivKeyHex { get; set; } = string.Empty;
    public string PrimaryRelayUrl { get; set; } = DefaultRelays[0];
    public string FallbackRelayUrl { get; set; } = DefaultRelays[1];
    public List<PairedDeviceRecord> PairedDevices { get; set; } = new();

    public static string ConfigFilePath
    {
        get
        {
            var baseDir = OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlienBrowser")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "alien-browser");
            return Path.Combine(baseDir, "nostr_pairing.json");
        }
    }

    public static string PairUriFilePath
    {
        get
        {
            var baseDir = OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlienBrowser")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "alien-browser");
            return Path.Combine(baseDir, "pair.uri");
        }
    }

    public byte[] EnsurePrivateKey(string? customPath = null, bool persist = true)
    {
        if (string.IsNullOrWhiteSpace(HostPrivKeyHex) || HostPrivKeyHex.Length != 64)
        {
            var sk = NostrCrypto.GeneratePrivateKey();
            HostPrivKeyHex = Convert.ToHexString(sk).ToLowerInvariant();
            if (persist) Save(customPath);
            return sk;
        }
        return Convert.FromHexString(HostPrivKeyHex);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string HostPubKeyHex => NostrCrypto.GetXOnlyPublicKeyHex(EnsurePrivateKey(persist: false));

    public List<string> GetActiveRelays()
    {
        var list = new List<string>();
        foreach (var raw in new[] { PrimaryRelayUrl, FallbackRelayUrl })
        {
            var u = (raw ?? string.Empty).Trim();
            if (IsAllowedRelayUrl(u) && !list.Exists(x => string.Equals(x, u, StringComparison.OrdinalIgnoreCase)))
                list.Add(u);
        }
        return list;
    }

    public static bool IsAllowedRelayUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (string.Equals(uri.Scheme, "wss", StringComparison.OrdinalIgnoreCase)) return true;
        // Allow ws:// strictly on loopback (127.0.0.1 / localhost) for local testing or self-hosted tunnels
        if (string.Equals(uri.Scheme, "ws", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal)
                || string.Equals(uri.Host, "::1", StringComparison.Ordinal);
        }
        return false;
    }

    public static NostrPairingConfig Load(string? customPath = null)
    {
        var path = customPath ?? ConfigFilePath;
        try
        {
            if (File.Exists(path))
            {
                var cfg = JsonSerializer.Deserialize<NostrPairingConfig>(File.ReadAllText(path));
                if (cfg is not null)
                {
                    if (string.IsNullOrWhiteSpace(cfg.PrimaryRelayUrl)) cfg.PrimaryRelayUrl = DefaultRelays[0];
                    if (string.IsNullOrWhiteSpace(cfg.HostLabel)) cfg.HostLabel = Environment.MachineName;
                    cfg.PairedDevices ??= new();
                    return cfg;
                }
            }
        }
        catch { /* fall back to fresh config */ }
        return new NostrPairingConfig();
    }

    public void Save(string? customPath = null)
    {
        var path = customPath ?? ConfigFilePath;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch { /* ignore in read-only env */ }
    }

    public static void WritePairUriFile(string uri, string? customPath = null)
    {
        var path = customPath ?? PairUriFilePath;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, uri + "\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch { /* ignore */ }
    }
}
