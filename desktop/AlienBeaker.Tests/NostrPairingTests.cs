using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.Nostr;
using AlienBeaker.Desktop.ViewModels;
using Xunit;

namespace AlienBeaker.Tests;

public sealed class NostrPairingTests
{
    [Fact]
    public void Nip44v2_OfficialVector_And_Bip340Schnorr_PassExactVerification()
    {
        // Official NIP-44 v2 conversation_key test vector (sec1=0x00..01, sec2=0x00..02)
        var sec1 = Convert.FromHexString("0000000000000000000000000000000000000000000000000000000000000001");
        var sec2 = Convert.FromHexString("0000000000000000000000000000000000000000000000000000000000000002");
        var pub1 = NostrCrypto.GetXOnlyPublicKey(sec1);
        var pub2 = NostrCrypto.GetXOnlyPublicKey(sec2);

        var conv12 = NostrCrypto.ComputeNip44ConversationKey(sec1, pub2);
        var conv21 = NostrCrypto.ComputeNip44ConversationKey(sec2, pub1);
        Assert.Equal(conv12, conv21);
        Assert.Equal("c41c775356fd92eadc63ff5a0dc1da211b268cbea22316767095b2871ea1412d",
            Convert.ToHexString(conv12).ToLowerInvariant());

        // Official NIP-44 v2 encrypt/decrypt vectors (verified against Python cryptography reference)
        var nonce = Convert.FromHexString("0000000000000000000000000000000000000000000000000000000000000001");
        var payload = NostrCrypto.Nip44Encrypt("a", conv12, nonce);
        Assert.Equal(
            "AgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABee0G5VSK0/9YypIObAtDKfYEAjD35uVkHyB0F4DwrcNaCXlCWZKaArsGrY6M9wnuTMxWfp1RTN9Xga8no+kF5Vsb",
            payload);
        Assert.Equal("a", NostrCrypto.Nip44Decrypt(payload, conv21));

        // Padding boundary vector (33-byte plaintext -> 64-byte padded chunk)
        var nonce2 = Convert.FromHexString("0000000000000000000000000000000000000000000000000000000000000002");
        var payload2 = NostrCrypto.Nip44Encrypt(new string('A', 33), conv12, nonce2);
        Assert.Equal(
            "AgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACG5R7XcV08Bpjv4KXSaGudESAlmQEdUVxq7AuSTcvAnz+eQ0XdN4G60aIWmTRhAvQtGJb1C+xXadZ1qbCmSGOE7zGUPqMWit8/+7MkAaKssXE0UN0XGGgGdkAuhE66Ja8YzA=",
            payload2);
        Assert.Equal(new string('A', 33), NostrCrypto.Nip44Decrypt(payload2, conv21));

        // Tampered ciphertext MUST fail HMAC fail-closed
        var raw = Convert.FromBase64String(payload);
        raw[^1] ^= 0xFF;
        Assert.Throws<CryptographicException>(() => NostrCrypto.Nip44Decrypt(Convert.ToBase64String(raw), conv21));

        // BIP-340 Schnorr Nostr event sign + verify + tamper fail-closed
        var ev = NostrCrypto.CreateSignedEvent(sec1, 24133, new() { new() { "p", Convert.ToHexString(pub2).ToLowerInvariant() } }, payload);
        Assert.True(NostrCrypto.VerifyEvent(ev));
        ev.Content += "x";
        Assert.False(NostrCrypto.VerifyEvent(ev));

        // Short-code pairing envelope round-trip
        var envEnc = NostrCrypto.EncryptWithPairingCode("{\"pk\":\"abc\",\"secret\":\"xyz\"}", "K7M9-P2QX");
        Assert.Equal("{\"pk\":\"abc\",\"secret\":\"xyz\"}", NostrCrypto.DecryptWithPairingCode(envEnc, "k7m9p2qx"));
        Assert.Throws<CryptographicException>(() => NostrCrypto.DecryptWithPairingCode(envEnc, "WRONG-CODE"));
    }

    [Fact]
    public async Task LiveNostrBridge_QrPair_ShortCodePair_RemoteRpc_AndRevokeKillSwitch_E2E()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        await using var relay = new LocalTestNostrRelay();
        await relay.StartAsync();

        var tmpCfg = Path.Combine(Path.GetTempPath(), $"alien_nostr_test_{Guid.NewGuid():N}.json");
        try
        {
            await using var backend = new AlienBackendClient(root);
            using var vm = new MainWindowViewModel(backend, isHeadlessServer: true);
            await vm.InitializeAsync();

            var cfg = new NostrPairingConfig
            {
                Enabled = true,
                HostLabel = "Test-Homelab",
                PrimaryRelayUrl = relay.WsUrl,
                FallbackRelayUrl = string.Empty,
            };
            var dispatcher = new RemoteHostDispatcher(vm, useUiThread: false);
            await using var bridge = new NostrRelayBridge(cfg, dispatcher.DispatchAsync, tmpCfg);
            await bridge.StartAsync();
            Assert.Equal(1, bridge.ConnectedRelayCount);

            // 1. Generate QR + 8-char short code pairing session
            var session = await bridge.GeneratePairingSessionAsync(TimeSpan.FromMinutes(5));
            Assert.StartsWith("alien://pair?v=1&pk=", session.PairUri);
            Assert.Equal(9, session.ShortCode.Length);
            Assert.Contains("█", QrMatrixGenerator.RenderTerminalAscii(session.PairUri));

            // 2. Rogue unpaired phone attempting remote/list_tabs MUST be rejected fail-closed!
            var rogueSk = NostrCrypto.GeneratePrivateKey();
            var rogueResp = await SendMobileRpcAsync(relay.WsUrl, rogueSk, session.HostPubKeyHex, "r1", "remote/list_tabs", new { });
            Assert.False(rogueResp.GetProperty("ok").GetBoolean());
            Assert.Equal("ERR_UNPAIRED_DEVICE", rogueResp.GetProperty("error").GetString());

            // 3. Phone #1 pairs via 8-char short code (fetches & decrypts kind:30078 rendezvous event from relay!)
            var topicTag = NostrCrypto.ComputePairingCodeTopicTag(session.ShortCode);
            var rendezvousEv = await FetchRendezvousEventAsync(relay.WsUrl, topicTag);
            Assert.NotNull(rendezvousEv);
            var envJson = NostrCrypto.DecryptWithPairingCode(rendezvousEv!.Content, session.ShortCode);
            using var envDoc = JsonDocument.Parse(envJson);
            var fetchedSecret = envDoc.RootElement.GetProperty("secret").GetString()!;
            Assert.Equal(session.SecretBase64Url, fetchedSecret);

            var phone1Sk = NostrCrypto.GeneratePrivateKey();
            var phone1Pub = NostrCrypto.GetXOnlyPublicKeyHex(phone1Sk);
            var pairResp = await SendMobileRpcAsync(relay.WsUrl, phone1Sk, session.HostPubKeyHex, "p1", "pair_hello", new
            {
                secret = fetchedSecret,
                device_name = "Pixel-9-Kotlin",
            });
            Assert.True(pairResp.GetProperty("ok").GetBoolean());
            Assert.True(pairResp.GetProperty("result").GetProperty("paired").GetBoolean());
            Assert.Contains("Welcome to Alien Browser", pairResp.GetProperty("result").GetProperty("initial").GetProperty("active_tab").GetProperty("aml").GetString());

            // 4. Reusing the burned one-time secret from another phone MUST fail closed!
            var replayResp = await SendMobileRpcAsync(relay.WsUrl, rogueSk, session.HostPubKeyHex, "p2", "pair_hello", new
            {
                secret = fetchedSecret,
                device_name = "Attacker-Phone",
            });
            Assert.False(replayResp.GetProperty("ok").GetBoolean());
            Assert.Equal("ERR_PAIRING_SECRET_INVALID_OR_EXPIRED", replayResp.GetProperty("error").GetString());

            // 5. Paired Phone #1 clicks button inside Welcome app + tries clearnet URL (blocked!) + opens new tab
            var clickResp = await SendMobileRpcAsync(relay.WsUrl, phone1Sk, session.HostPubKeyHex, "c1", "remote/dispatch_event", new
            {
                @event = "btn:How Privacy Works",
            });
            Assert.True(clickResp.GetProperty("ok").GetBoolean());
            Assert.Contains("PRIVACY & SECURITY", clickResp.GetProperty("result").GetProperty("active_tab").GetProperty("aml").GetString());

            var clearnetResp = await SendMobileRpcAsync(relay.WsUrl, phone1Sk, session.HostPubKeyHex, "c2", "remote/open_drive", new
            {
                drive_addr = "https://google.com",
            });
            Assert.False(clearnetResp.GetProperty("ok").GetBoolean());
            Assert.Contains("ERR_CLEARNET_DENIED", clearnetResp.GetProperty("error").GetString());

            var tabResp = await SendMobileRpcAsync(relay.WsUrl, phone1Sk, session.HostPubKeyHex, "c3", "remote/new_tab", new { });
            Assert.True(tabResp.GetProperty("ok").GetBoolean());
            Assert.Equal(2, tabResp.GetProperty("result").GetProperty("tabs").GetArrayLength());

            // 6. Desktop 1-click REVOKE immediately kills Phone #1's access!
            await bridge.RevokeDeviceAsync(phone1Pub);
            var afterRevoke = await SendMobileRpcAsync(relay.WsUrl, phone1Sk, session.HostPubKeyHex, "c4", "remote/ping", new { });
            Assert.False(afterRevoke.GetProperty("ok").GetBoolean());
            Assert.Equal("ERR_UNPAIRED_DEVICE", afterRevoke.GetProperty("error").GetString());
        }
        finally
        {
            if (File.Exists(tmpCfg)) File.Delete(tmpCfg);
        }
    }

    private static async Task<NostrEvent?> FetchRendezvousEventAsync(string relayUrl, string topicTag)
    {
        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await ws.ConnectAsync(new Uri(relayUrl), cts.Token);
        var req = JsonSerializer.Serialize(new object[]
        {
            "REQ", "fetch-rdv",
            new Dictionary<string, object> { ["kinds"] = new[] { 30078 }, ["#d"] = new[] { topicTag } },
        });
        await ws.SendAsync(Encoding.UTF8.GetBytes(req), WebSocketMessageType.Text, true, cts.Token);

        var buf = new byte[32 * 1024];
        while (!cts.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buf, cts.Token);
            var txt = Encoding.UTF8.GetString(buf, 0, r.Count);
            using var d = JsonDocument.Parse(txt);
            var arr = d.RootElement;
            if (arr[0].GetString() == "EVENT")
                return JsonSerializer.Deserialize<NostrEvent>(arr[2].GetRawText());
            if (arr[0].GetString() == "EOSE")
                return null;
        }
        return null;
    }

    private static async Task<JsonElement> SendMobileRpcAsync(
        string relayUrl, byte[] clientSk, string hostPubHex, string reqId, string method, object @params)
    {
        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await ws.ConnectAsync(new Uri(relayUrl), cts.Token);

        var clientPubHex = NostrCrypto.GetXOnlyPublicKeyHex(clientSk);
        var hostPubBytes = Convert.FromHexString(hostPubHex);
        var convKey = NostrCrypto.ComputeNip44ConversationKey(clientSk, hostPubBytes);

        // Subscribe for host response first
        var subFrame = JsonSerializer.Serialize(new object[]
        {
            "REQ", "mob-" + reqId,
            new Dictionary<string, object> { ["kinds"] = new[] { 24133 }, ["#p"] = new[] { clientPubHex } },
        });
        await ws.SendAsync(Encoding.UTF8.GetBytes(subFrame), WebSocketMessageType.Text, true, cts.Token);

        // Encrypt & send RPC event
        var rpcJson = JsonSerializer.Serialize(new { id = reqId, method, @params });
        var enc = NostrCrypto.Nip44Encrypt(rpcJson, convKey);
        var ev = NostrCrypto.CreateSignedEvent(clientSk, 24133, new() { new() { "p", hostPubHex } }, enc);
        await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new object[] { "EVENT", ev })),
            WebSocketMessageType.Text, true, cts.Token);

        var buf = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (!cts.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, cts.Token);
                ms.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);

            var txt = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            using var d = JsonDocument.Parse(txt);
            var arr = d.RootElement;
            if (arr[0].GetString() != "EVENT") continue;
            var respEv = JsonSerializer.Deserialize<NostrEvent>(arr[2].GetRawText())!;
            if (!string.Equals(respEv.PubKey, hostPubHex, StringComparison.OrdinalIgnoreCase)) continue;
            Assert.True(NostrCrypto.VerifyEvent(respEv));
            var plain = NostrCrypto.Nip44Decrypt(respEv.Content, convKey);
            using var pDoc = JsonDocument.Parse(plain);
            if (pDoc.RootElement.TryGetProperty("id", out var idEl) && idEl.GetString() == reqId)
                return pDoc.RootElement.Clone();
        }
        throw new TimeoutException($"Timed out waiting for Nostr RPC response for {method}");
    }

    /// <summary>
    /// Minimal in-process RFC-6455 loopback Nostr relay supporting NIP-01 REQ/EVENT + kind:30078 replaceable storage.
    /// </summary>
    private sealed class LocalTestNostrRelay : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly ConcurrentDictionary<Guid, (WebSocket Ws, ConcurrentDictionary<string, JsonElement> Subs)> _clients = new();
        private readonly ConcurrentDictionary<string, NostrEvent> _replaceable = new();
        private readonly CancellationTokenSource _cts = new();
        private Task? _acceptLoop;

        public string WsUrl { get; private set; } = string.Empty;

        public Task StartAsync()
        {
            var tl = new TcpListener(IPAddress.Loopback, 0);
            tl.Start();
            int port = ((IPEndPoint)tl.LocalEndpoint).Port;
            tl.Stop();

            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            WsUrl = $"ws://127.0.0.1:{port}/";
            _acceptLoop = Task.Run(AcceptLoopAsync);
            return Task.CompletedTask;
        }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    if (!ctx.Request.IsWebSocketRequest) { ctx.Response.StatusCode = 400; ctx.Response.Close(); continue; }
                    var wsCtx = await ctx.AcceptWebSocketAsync(null);
                    _ = Task.Run(() => ClientLoopAsync(wsCtx.WebSocket));
                }
                catch { break; }
            }
        }

        private async Task ClientLoopAsync(WebSocket ws)
        {
            var id = Guid.NewGuid();
            var subs = new ConcurrentDictionary<string, JsonElement>();
            _clients[id] = (ws, subs);
            var buf = new byte[64 * 1024];
            using var ms = new MemoryStream();
            try
            {
                while (ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(buf, _cts.Token);
                        if (r.MessageType == WebSocketMessageType.Close) return;
                        ms.Write(buf, 0, r.Count);
                    } while (!r.EndOfMessage);

                    var msg = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    using var doc = JsonDocument.Parse(msg);
                    var arr = doc.RootElement;
                    var verb = arr[0].GetString();
                    if (verb == "REQ")
                    {
                        var subId = arr[1].GetString()!;
                        var filter = arr[2].Clone();
                        subs[subId] = filter;
                        foreach (var stored in _replaceable.Values)
                        {
                            if (Matches(stored, filter))
                                await SendAsync(ws, JsonSerializer.Serialize(new object[] { "EVENT", subId, stored }));
                        }
                        await SendAsync(ws, JsonSerializer.Serialize(new object[] { "EOSE", subId }));
                    }
                    else if (verb == "EVENT")
                    {
                        var ev = JsonSerializer.Deserialize<NostrEvent>(arr[1].GetRawText())!;
                        if (ev.Kind == 30078)
                        {
                            var dTag = ev.Tags.FirstOrDefault(t => t.Count >= 2 && t[0] == "d")?[1] ?? "";
                            _replaceable[$"{ev.PubKey}:{dTag}"] = ev;
                        }
                        await SendAsync(ws, JsonSerializer.Serialize(new object[] { "OK", ev.Id, true, "" }));
                        foreach (var c in _clients.Values)
                        {
                            foreach (var s in c.Subs)
                            {
                                if (Matches(ev, s.Value))
                                    await SendAsync(c.Ws, JsonSerializer.Serialize(new object[] { "EVENT", s.Key, ev }));
                            }
                        }
                    }
                }
            }
            catch { }
            finally { _clients.TryRemove(id, out _); ws.Dispose(); }
        }

        private static bool Matches(NostrEvent ev, JsonElement filter)
        {
            if (filter.TryGetProperty("kinds", out var ks) && !ks.EnumerateArray().Any(k => k.GetInt32() == ev.Kind))
                return false;
            if (filter.TryGetProperty("#p", out var ps))
            {
                var pSet = ps.EnumerateArray().Select(x => x.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!ev.Tags.Any(t => t.Count >= 2 && t[0] == "p" && pSet.Contains(t[1]))) return false;
            }
            if (filter.TryGetProperty("#d", out var ds))
            {
                var dSet = ds.EnumerateArray().Select(x => x.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!ev.Tags.Any(t => t.Count >= 2 && t[0] == "d" && dSet.Contains(t[1]))) return false;
            }
            return true;
        }

        private static async Task SendAsync(WebSocket ws, string text)
        {
            if (ws.State != WebSocketState.Open) return;
            await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        }

        public ValueTask DisposeAsync()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            foreach (var c in _clients.Values) { try { c.Ws.Dispose(); } catch { } }
            _cts.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
