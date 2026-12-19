using System.Text.Json;
using AlienBeaker.Desktop.ViewModels;
using Avalonia.Threading;

namespace AlienBeaker.Desktop.Nostr;

/// <summary>
/// Strict whitelisted RPC router bridging authenticated Nostr mobile clients to the local Alien Browser session.
/// Works identically in Avalonia Desktop GUI mode (marshaled onto UIThread) AND headless `--server` mode.
/// NEVER exposes API keys, host filesystem paths, or arbitrary shell execution.
/// </summary>
public sealed class RemoteHostDispatcher
{
    private readonly MainWindowViewModel _vm;
    private readonly bool _useUiThread;

    public RemoteHostDispatcher(MainWindowViewModel vm, bool useUiThread)
    {
        _vm = vm;
        _useUiThread = useUiThread;
    }

    public Task<RemoteRpcResponse> DispatchAsync(RemoteRpcRequest req, CancellationToken ct)
    {
        if (_useUiThread)
            return Dispatcher.UIThread.InvokeAsync(() => ExecuteCoreAsync(req, ct));
        return ExecuteCoreAsync(req, ct);
    }

    private async Task<RemoteRpcResponse> ExecuteCoreAsync(RemoteRpcRequest req, CancellationToken ct)
    {
        try
        {
            switch (req.Method)
            {
                case "remote/ping":
                    return new RemoteRpcResponse(req.Id, true, Result: new
                    {
                        pong = true,
                        version = "0.4.0",
                        ai_status = _vm.AiStatusBadge,
                        i2p_status = _vm.I2pStatusText,
                    });

                case "remote/list_tabs":
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());

                case "remote/ai_status":
                    return new RemoteRpcResponse(req.Id, true, Result: new
                    {
                        ai_status = _vm.AiStatusBadge,
                        local_engine_running = _vm.IsLocalEngineRunning,
                        real_llm_ready = _vm.IsRealLlmReadyWithoutDownload,
                        i2p_status = _vm.I2pStatusText,
                    });

                case "remote/open_drive":
                {
                    var addr = GetStr(req.Params, "drive_addr");
                    if (addr.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                        || addr.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        return new RemoteRpcResponse(req.Id, false, Error: "ERR_CLEARNET_DENIED: only canonical .b32.i2p apps are permitted.");
                    }
                    var ev = GetStr(req.Params, "event_input", "mobile-open");
                    await _vm.NavigateAsync(addr, ev, ct);
                    if (_vm.HasBanner)
                        return new RemoteRpcResponse(req.Id, false, Error: _vm.BannerText);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/new_tab":
                {
                    var addr = GetStr(req.Params, "drive_addr");
                    await _vm.NewTabAsync(string.IsNullOrWhiteSpace(addr) ? null : addr, ct);
                    if (_vm.HasBanner)
                        return new RemoteRpcResponse(req.Id, false, Error: _vm.BannerText);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/switch_tab":
                {
                    var tabId = GetInt(req.Params, "tab_id", -1);
                    if (tabId > 0)
                    {
                        await _vm.SwitchTabByIdAsync(tabId, ct);
                    }
                    else
                    {
                        var idx = GetInt(req.Params, "tab_idx", 0);
                        if (idx >= 0 && idx < _vm.Tabs.Count)
                            await _vm.SwitchTabByIdAsync(_vm.Tabs[idx].TabId, ct);
                    }
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/close_tab":
                {
                    var tabId = GetInt(req.Params, "tab_id", -1);
                    if (tabId > 0)
                        await _vm.CloseTabByIdAsync(tabId, ct);
                    else if (_vm.ActiveTab is not null)
                        await _vm.CloseTabByIdAsync(_vm.ActiveTab.TabId, ct);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/dispatch_event":
                {
                    var payload = GetStr(req.Params, "event");
                    if (string.IsNullOrWhiteSpace(payload))
                        return new RemoteRpcResponse(req.Id, false, Error: "ERR_EMPTY_EVENT");
                    var safe = payload.Replace("\"", "'").Replace("\\", "/");
                    await _vm.DispatchWasmEventAsync(safe, ct);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/fork_drive":
                {
                    var newName = GetStr(req.Params, "name");
                    await _vm.ForkActiveDriveAsync(string.IsNullOrWhiteSpace(newName) ? null : newName, "", ct);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/ai_chat":
                {
                    var prompt = GetStr(req.Params, "prompt");
                    if (string.IsNullOrWhiteSpace(prompt))
                        return new RemoteRpcResponse(req.Id, false, Error: "ERR_EMPTY_PROMPT");
                    await _vm.SendAgentChatAsync(prompt, ct);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                case "remote/quick_starter":
                {
                    var prompt = GetStr(req.Params, "prompt");
                    if (string.IsNullOrWhiteSpace(prompt))
                        return new RemoteRpcResponse(req.Id, false, Error: "ERR_EMPTY_PROMPT");
                    await _vm.RunQuickStarterAsync(prompt, ct);
                    return new RemoteRpcResponse(req.Id, true, Result: BuildStatePayload());
                }

                default:
                    return new RemoteRpcResponse(req.Id, false, Error: $"ERR_METHOD_NOT_ALLOWED: '{req.Method}' is not in the mobile RPC whitelist.");
            }
        }
        catch (Exception ex)
        {
            return new RemoteRpcResponse(req.Id, false, Error: ex.Message);
        }
    }

    private object BuildStatePayload()
    {
        var active = _vm.ActiveTab;
        var tabs = _vm.Tabs.Select(t => new
        {
            tab_id = t.TabId,
            slot_idx = t.SlotIdx,
            drive_addr = t.DriveAddr,
            name = t.Name,
            gen = t.Gen,
            writable = t.Writable,
            is_active = t.IsActive,
        }).ToList();

        var chat = _vm.ChatMessages.TakeLast(24).Select(m => new
        {
            role = m.RoleTag,
            body = m.Body,
            meta = m.Meta,
            is_user = m.IsUser,
            is_error = m.IsError,
        }).ToList();

        return new
        {
            tabs,
            active_tab = active is null ? null : new
            {
                tab_id = active.TabId,
                drive_addr = active.DriveAddr,
                name = active.Name,
                gen = active.Gen,
                writable = active.Writable,
                aml = active.Aml,
                wasm_bytes = active.WasmBytes,
                compile_ms = active.CompileMs,
                can_go_back = active.CanGoBack,
                can_go_forward = active.CanGoForward,
            },
            chat,
            ai_status = _vm.AiStatusBadge,
            i2p_status = _vm.I2pStatusText,
            banner = _vm.BannerText,
            telemetry = _vm.TelemetryText,
        };
    }

    private static string GetStr(JsonElement el, string key, string dflt = "") =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? dflt)
            : dflt;

    private static int GetInt(JsonElement el, string key, int dflt = 0) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v) && v.TryGetInt32(out var n)
            ? n
            : dflt;
}
