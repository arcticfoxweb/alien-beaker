using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlienBeaker.Desktop.Nostr;

public sealed record ActivePairingSession(
    string PairUri,
    string ShortCode,
    string SecretBase64Url,
    string RelayUrl,
    string HostPubKeyHex,
    DateTimeOffset ExpiresAtUtc);

public sealed record RemoteRpcRequest(
    string Id,
    string Method,
    JsonElement Params,
    string ClientPubKeyHex);

public sealed record RemoteRpcResponse(
    string Id,
    bool Ok,
    object? Result = null,
    string? Error = null);

/// <summary>
/// Strictly opt-in, isolated Nostr NIP-44 mobile pairing & remote-control bridge.
/// This is the ONLY class in AlienBeaker.Desktop allowed to use ClientWebSocket (enforced by SecurityInvariantTests).
///   - Listens on kind:24133 ephemeral RPC events addressed to host pubkey.
///   - Publishes 5-minute TTL encrypted short-code rendezvous envelope on kind:30078 (wiped on claim/expiry).
///   - Verifies BIP-340 Schnorr signature + NIP-44 v2 HMAC + paired-device allowlist BEFORE invoking any RPC handler.
/// </summary>
public sealed class NostrRelayBridge : IAsyncDisposable, IDisposable
{
    public const int RpcEventKind = 24133;
    public const int RendezvousEventKind = 30078;

    private static readonly char[] CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();

    private readonly NostrPairingConfig _config;
    private readonly Func<RemoteRpcRequest, CancellationToken, Task<RemoteRpcResponse>> _rpcHandler;
    private readonly string? _configPathOverride;
    private readonly object _stateLock = new();
    private readonly ConcurrentDictionary<string, ClientWebSocket> _sockets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenEventIds = new(StringComparer.Ordinal);
    private CancellationTokenSource? _cts;
    private readonly List<Task> _relayLoops = new();
    private ActivePairingSession? _activePairing;
    private string? _activePairingTopicTag;
    private bool _disposed;

    public NostrRelayBridge(
        NostrPairingConfig config,
        Func<RemoteRpcRequest, CancellationToken, Task<RemoteRpcResponse>> rpcHandler,
        string? configPathOverride = null)
    {
        _config = config;
        _rpcHandler = rpcHandler;
        _configPathOverride = configPathOverride;
    }

    public NostrPairingConfig Config => _config;
    public bool IsRunning => _cts is { IsCancellationRequested: false };
    public int ConnectedRelayCount => _sockets.Values.Count(s => s.State == WebSocketState.Open);
    public ActivePairingSession? CurrentPairing => _activePairing;

    public event Action<string>? StatusChanged;
    public event Action? PairedDevicesChanged;
    public event Action<PairedDeviceRecord>? DevicePaired;

    public async Task StartAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await StopAsync();

        _config.EnsurePrivateKey(_configPathOverride);
        var relays = _config.GetActiveRelays();
        if (relays.Count == 0)
            throw new InvalidOperationException("No valid Nostr relay URL configured (must be wss:// or loopback ws://).");

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        StatusChanged?.Invoke($"Connecting to {relays.Count} Nostr relay(s)...");

        foreach (var relay in relays)
        {
            _relayLoops.Add(Task.Run(() => RelayLoopAsync(relay, _cts.Token), _cts.Token));
        }

        // Wait briefly for first relay connection (up to 3s) so immediate PublishPairing works smoothly
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (ConnectedRelayCount == 0 && DateTime.UtcNow < deadline && !_cts.IsCancellationRequested)
        {
            await Task.Delay(100, _cts.Token);
        }
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }

        foreach (var kv in _sockets)
        {
            try
            {
                if (kv.Value.State == WebSocketState.Open)
                    await kv.Value.CloseAsync(WebSocketCloseStatus.NormalClosure, "shutdown", CancellationToken.None);
            }
            catch { }
            try { kv.Value.Dispose(); } catch { }
        }
        _sockets.Clear();

        if (_relayLoops.Count > 0)
        {
            try { await Task.WhenAll(_relayLoops).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            _relayLoops.Clear();
        }
        cts?.Dispose();
        StatusChanged?.Invoke("Mobile Pairing OFF");
    }

    public async Task<ActivePairingSession> GeneratePairingSessionAsync(TimeSpan? ttl = null)
    {
        var priv = _config.EnsurePrivateKey(_configPathOverride);
        var hostPub = NostrCrypto.GetXOnlyPublicKeyHex(priv);
        var relays = _config.GetActiveRelays();
        var primaryRelay = relays.FirstOrDefault() ?? NostrPairingConfig.DefaultRelays[0];

        var secretBytes = RandomNumberGenerator.GetBytes(24);
        var secretB64 = Convert.ToBase64String(secretBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var code = GenerateShortCode();
        var expires = DateTimeOffset.UtcNow.Add(ttl ?? TimeSpan.FromMinutes(5));

        var pairUri =
            $"alien://pair?v=1&pk={hostPub}" +
            $"&relay={Uri.EscapeDataString(primaryRelay)}" +
            $"&secret={Uri.EscapeDataString(secretB64)}" +
            $"&name={Uri.EscapeDataString(_config.HostLabel)}";

        var session = new ActivePairingSession(pairUri, code, secretB64, primaryRelay, hostPub, expires);
        var topicTag = NostrCrypto.ComputePairingCodeTopicTag(code);

        lock (_stateLock)
        {
            _activePairing = session;
            _activePairingTopicTag = topicTag;
        }

        if (_configPathOverride is null)
            NostrPairingConfig.WritePairUriFile(pairUri);

        // Publish encrypted 5-minute rendezvous envelope on kind:30078 so phone can pair by 8-char short code!
        var envJson = JsonSerializer.Serialize(new
        {
            v = 1,
            pk = hostPub,
            relay = primaryRelay,
            secret = secretB64,
            name = _config.HostLabel,
            exp = expires.ToUnixTimeSeconds(),
        });
        var enc = NostrCrypto.EncryptWithPairingCode(envJson, code);
        var tags = new List<List<string>>
        {
            new() { "d", topicTag },
            new() { "expiration", expires.ToUnixTimeSeconds().ToString() },
        };
        var ev = NostrCrypto.CreateSignedEvent(priv, RendezvousEventKind, tags, enc);
        await BroadcastEventAsync(ev);

        return session;
    }

    public async Task RevokeDeviceAsync(string pubKeyHex)
    {
        PairedDeviceRecord? removed = null;
        lock (_stateLock)
        {
            removed = _config.PairedDevices.FirstOrDefault(
                d => string.Equals(d.PubKeyHex, pubKeyHex, StringComparison.OrdinalIgnoreCase));
            if (removed is not null)
            {
                _config.PairedDevices.Remove(removed);
                _config.Save(_configPathOverride);
            }
        }

        if (removed is not null)
        {
            PairedDevicesChanged?.Invoke();
            try
            {
                await SendEncryptedResponseAsync(removed.PubKeyHex, new RemoteRpcResponse("revoked", false, Error: "ERR_DEVICE_REVOKED"));
            }
            catch { /* best-effort push */ }
        }
    }

    private async Task RelayLoopAsync(string relayUrl, CancellationToken ct)
    {
        int backoffMs = 500;
        var hostPub = _config.HostPubKeyHex;

        while (!ct.IsCancellationRequested)
        {
            ClientWebSocket? ws = null;
            try
            {
                ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                await ws.ConnectAsync(new Uri(relayUrl), ct);
                _sockets[relayUrl] = ws;
                backoffMs = 500;
                StatusChanged?.Invoke($"Mobile Bridge ONLINE ({ConnectedRelayCount} relay{(ConnectedRelayCount == 1 ? "" : "s")})");

                // Subscribe to ephemeral RPC events targeting our host pubkey
                var subId = "ab-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
                var since = DateTimeOffset.UtcNow.AddSeconds(-30).ToUnixTimeSeconds();
                var reqFrame = JsonSerializer.Serialize(new object[]
                {
                    "REQ",
                    subId,
                    new Dictionary<string, object>
                    {
                        ["kinds"] = new[] { RpcEventKind },
                        ["#p"] = new[] { hostPub },
                        ["since"] = since,
                    },
                });
                await SendTextAsync(ws, reqFrame, ct);

                // Re-broadcast active pairing envelope if one is still live
                if (_activePairing is { } ap && ap.ExpiresAtUtc > DateTimeOffset.UtcNow && _activePairingTopicTag is { } tt)
                {
                    var envJson = JsonSerializer.Serialize(new
                    {
                        v = 1,
                        pk = ap.HostPubKeyHex,
                        relay = ap.RelayUrl,
                        secret = ap.SecretBase64Url,
                        name = _config.HostLabel,
                        exp = ap.ExpiresAtUtc.ToUnixTimeSeconds(),
                    });
                    var enc = NostrCrypto.EncryptWithPairingCode(envJson, ap.ShortCode);
                    var ev = NostrCrypto.CreateSignedEvent(
                        _config.EnsurePrivateKey(),
                        RendezvousEventKind,
                        new List<List<string>> { new() { "d", tt }, new() { "expiration", ap.ExpiresAtUtc.ToUnixTimeSeconds().ToString() } },
                        enc);
                    await SendTextAsync(ws, JsonSerializer.Serialize(new object[] { "EVENT", ev }), ct);
                }

                await ReadLoopAsync(ws, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                StatusChanged?.Invoke($"Relay reconnect ({relayUrl}): {ex.Message}");
            }
            finally
            {
                _sockets.TryRemove(relayUrl, out _);
                try { ws?.Dispose(); } catch { }
            }

            if (ct.IsCancellationRequested) break;
            try { await Task.Delay(backoffMs, ct); } catch { break; }
            backoffMs = Math.Min(backoffMs * 2, 15_000);
        }
    }

    private async Task ReadLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult res;
            do
            {
                res = await ws.ReceiveAsync(buf, ct);
                if (res.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buf, 0, res.Count);
                if (ms.Length > 512 * 1024) return; // hard 512 KiB frame cap
            } while (!res.EndOfMessage);

            if (res.MessageType != WebSocketMessageType.Text) continue;
            var msg = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            _ = Task.Run(() => HandleRelayFrameAsync(msg, ct), ct);
        }
    }

    private async Task HandleRelayFrameAsync(string frame, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(frame);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 3) return;
            if (root[0].GetString() != "EVENT") return;

            var ev = JsonSerializer.Deserialize<NostrEvent>(root[2].GetRawText());
            if (ev is null || ev.Kind != RpcEventKind) return;

            // Deduplicate across multi-relay fanout
            if (!_seenEventIds.TryAdd(ev.Id, DateTimeOffset.UtcNow)) return;
            PruneSeenEvents();

            // Hard crypto gate: verify exact event ID + BIP-340 Schnorr signature FIRST
            if (!NostrCrypto.VerifyEvent(ev)) return;

            // Reject stale replay events (> 5 min clock skew)
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (Math.Abs(now - ev.CreatedAt) > 300) return;

            var hostPriv = _config.EnsurePrivateKey();
            var clientPubBytes = Convert.FromHexString(ev.PubKey);
            var convKey = NostrCrypto.ComputeNip44ConversationKey(hostPriv, clientPubBytes);
            var decrypted = NostrCrypto.Nip44Decrypt(ev.Content, convKey);

            using var rpcDoc = JsonDocument.Parse(decrypted);
            var r = rpcDoc.RootElement;
            var reqId = r.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "0") : "0";
            var method = r.TryGetProperty("method", out var mEl) ? (mEl.GetString() ?? string.Empty) : string.Empty;
            var paramsEl = r.TryGetProperty("params", out var pEl) ? pEl.Clone() : JsonDocument.Parse("{}").RootElement;

            if (string.Equals(method, "pair_hello", StringComparison.Ordinal))
            {
                await HandlePairHelloAsync(reqId, ev.PubKey, paramsEl, convKey);
                return;
            }

            // Strictly enforce paired device allowlist for ALL other RPCs!
            PairedDeviceRecord? paired;
            lock (_stateLock)
            {
                paired = _config.PairedDevices.FirstOrDefault(
                    d => string.Equals(d.PubKeyHex, ev.PubKey, StringComparison.OrdinalIgnoreCase));
                if (paired is not null)
                    paired.LastSeenUtc = DateTimeOffset.UtcNow;
            }
            if (paired is null)
            {
                await SendEncryptedResponseAsync(ev.PubKey, new RemoteRpcResponse(reqId, false, Error: "ERR_UNPAIRED_DEVICE"), convKey);
                return;
            }

            var req = new RemoteRpcRequest(reqId, method, paramsEl, ev.PubKey);
            var resp = await _rpcHandler(req, ct);
            await SendEncryptedResponseAsync(ev.PubKey, resp, convKey);
        }
        catch
        {
            // Fail closed on malformed/forged relay traffic
        }
    }

    private async Task HandlePairHelloAsync(string reqId, string clientPubHex, JsonElement paramsEl, byte[] convKey)
    {
        var suppliedSecret = paramsEl.TryGetProperty("secret", out var sEl) ? (sEl.GetString() ?? string.Empty) : string.Empty;
        var deviceName = paramsEl.TryGetProperty("device_name", out var nEl) ? (nEl.GetString() ?? "Mobile Device") : "Mobile Device";
        if (deviceName.Length > 48) deviceName = deviceName[..48];

        ActivePairingSession? session;
        string? topicToWipe = null;
        PairedDeviceRecord? added = null;

        lock (_stateLock)
        {
            session = _activePairing;
            if (session is null || session.ExpiresAtUtc < DateTimeOffset.UtcNow)
            {
                session = null;
            }
            else
            {
                var a = Encoding.UTF8.GetBytes(session.SecretBase64Url);
                var b = Encoding.UTF8.GetBytes(suppliedSecret);
                if (a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b))
                {
                    // Single-use secret verified! Burn immediately & allowlist device pubkey.
                    topicToWipe = _activePairingTopicTag;
                    _activePairing = null;
                    _activePairingTopicTag = null;

                    var existing = _config.PairedDevices.FirstOrDefault(
                        d => string.Equals(d.PubKeyHex, clientPubHex, StringComparison.OrdinalIgnoreCase));
                    if (existing is not null)
                    {
                        existing.DeviceName = deviceName;
                        existing.LastSeenUtc = DateTimeOffset.UtcNow;
                        added = existing;
                    }
                    else
                    {
                        added = new PairedDeviceRecord
                        {
                            PubKeyHex = clientPubHex.ToLowerInvariant(),
                            DeviceName = deviceName,
                            PairedAtUtc = DateTimeOffset.UtcNow,
                            LastSeenUtc = DateTimeOffset.UtcNow,
                        };
                        _config.PairedDevices.Add(added);
                    }
                    _config.Save(_configPathOverride);
                }
            }
        }

        if (added is null)
        {
            await SendEncryptedResponseAsync(clientPubHex, new RemoteRpcResponse(reqId, false, Error: "ERR_PAIRING_SECRET_INVALID_OR_EXPIRED"), convKey);
            return;
        }

        // Wipe the 5-minute short-code rendezvous envelope from relays now that pairing succeeded
        if (!string.IsNullOrEmpty(topicToWipe))
        {
            var wipeEv = NostrCrypto.CreateSignedEvent(
                _config.EnsurePrivateKey(_configPathOverride),
                RendezvousEventKind,
                new List<List<string>> { new() { "d", topicToWipe } },
                string.Empty);
            _ = BroadcastEventAsync(wipeEv);
        }

        PairedDevicesChanged?.Invoke();
        DevicePaired?.Invoke(added);

        // Fetch initial tab list right away so mobile renders immediately upon pairing!
        var initResp = await _rpcHandler(
            new RemoteRpcRequest(reqId, "remote/list_tabs", JsonDocument.Parse("{}").RootElement, clientPubHex),
            CancellationToken.None);

        await SendEncryptedResponseAsync(
            clientPubHex,
            new RemoteRpcResponse(reqId, true, Result: new
            {
                paired = true,
                host_label = _config.HostLabel,
                host_pubkey = _config.HostPubKeyHex,
                initial = initResp.Result,
            }),
            convKey);
    }

    public async Task SendEncryptedResponseAsync(string clientPubKeyHex, RemoteRpcResponse response, byte[]? cachedConvKey = null)
    {
        var hostPriv = _config.EnsurePrivateKey();
        var convKey = cachedConvKey ?? NostrCrypto.ComputeNip44ConversationKey(hostPriv, Convert.FromHexString(clientPubKeyHex));
        var payloadJson = JsonSerializer.Serialize(new
        {
            id = response.Id,
            ok = response.Ok,
            result = response.Result,
            error = response.Error,
        });
        var enc = NostrCrypto.Nip44Encrypt(payloadJson, convKey);
        var tags = new List<List<string>> { new() { "p", clientPubKeyHex.ToLowerInvariant() } };
        var ev = NostrCrypto.CreateSignedEvent(hostPriv, RpcEventKind, tags, enc);
        await BroadcastEventAsync(ev);
    }

    private async Task BroadcastEventAsync(NostrEvent ev)
    {
        var frame = JsonSerializer.Serialize(new object[] { "EVENT", ev });
        foreach (var kv in _sockets)
        {
            if (kv.Value.State == WebSocketState.Open)
            {
                try { await SendTextAsync(kv.Value, frame, CancellationToken.None); }
                catch { /* individual relay failure non-fatal */ }
            }
        }
    }

    private static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static string GenerateShortCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(8);
        var chars = new char[9];
        for (int i = 0; i < 4; i++) chars[i] = CodeAlphabet[bytes[i] % CodeAlphabet.Length];
        chars[4] = '-';
        for (int i = 0; i < 4; i++) chars[5 + i] = CodeAlphabet[bytes[4 + i] % CodeAlphabet.Length];
        return new string(chars);
    }

    private void PruneSeenEvents()
    {
        if (_seenEventIds.Count < 256) return;
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-10);
        foreach (var kv in _seenEventIds)
        {
            if (kv.Value < cutoff) _seenEventIds.TryRemove(kv.Key, out _);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync();
    }
}
