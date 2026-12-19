package io.alienbrowser.state

import io.alienbrowser.aml.AmlDocument
import io.alienbrowser.aml.AmlParseException
import io.alienbrowser.aml.AmlParser
import io.alienbrowser.nostr.NostrBridgeClient
import io.alienbrowser.nostr.PairedHostProfile
import io.alienbrowser.nostr.PairingUriParser
import io.alienbrowser.nostr.RemoteActiveTab
import io.alienbrowser.nostr.RemoteChatMessage
import io.alienbrowser.nostr.RemoteHostStatePayload
import io.alienbrowser.nostr.RemoteTabInfo
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

data class AlienRemoteUiState(
    val pairedHost: PairedHostProfile? = null,
    val isBusy: Boolean = false,
    val statusLine: String = "NOT PAIRED — SCAN DESKTOP QR OR ENTER 8-CHAR CODE",
    val errorBanner: String = "",
    val tabs: List<RemoteTabInfo> = emptyList(),
    val activeTab: RemoteActiveTab? = null,
    val parsedAml: AmlDocument? = null,
    val amlParseError: String = "",
    val chatMessages: List<RemoteChatMessage> = emptyList(),
    val aiStatus: String = "REMOTE AI",
    val i2pStatus: String = "I2P: HOST",
    val telemetry: String = "",
    val isAiDrawerOpen: Boolean = false,
    val customRelayInput: String = PairingUriParser.DEFAULT_RELAYS[0],
)

/**
 * Shared KMP state holder used by both Android Jetpack Compose and iOS SwiftUI.
 */
class AlienRemoteStore(
    private val client: NostrBridgeClient,
    private val onHostPaired: (PairedHostProfile?) -> Unit = {},
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
) {
    private val _state = MutableStateFlow(AlienRemoteUiState())
    val state: StateFlow<AlienRemoteUiState> = _state.asStateFlow()

    val clientPubKeyHex: String get() = client.clientPubKeyHex

    fun restoreSavedHost(host: PairedHostProfile) {
        _state.update {
            it.copy(
                pairedHost = host,
                statusLine = "RECONNECTING TO ${host.hostName.uppercase()}...",
                errorBanner = "",
            )
        }
        refreshTabs()
    }

    fun updateCustomRelay(url: String) {
        _state.update { it.copy(customRelayInput = url) }
    }

    fun toggleAiDrawer(open: Boolean? = null) {
        _state.update { it.copy(isAiDrawerOpen = open ?: !it.isAiDrawerOpen) }
    }

    fun clearBanner() {
        _state.update { it.copy(errorBanner = "") }
    }

    fun disconnectHost() {
        onHostPaired(null)
        _state.value = AlienRemoteUiState(
            customRelayInput = _state.value.customRelayInput,
            statusLine = "DISCONNECTED — PAIR A NEW HOST ANYTIME",
        )
    }

    fun pairWithQrUri(uri: String) {
        scope.launch {
            _state.update { it.copy(isBusy = true, errorBanner = "", statusLine = "PAIRING OVER NIP-44 NOSTR...") }
            try {
                val res = client.pairByUri(uri)
                onHostPaired(res.host)
                applyRemoteState(res.host, res.initialState, "PAIRED :: ${res.host.hostName.uppercase()}")
            } catch (t: Throwable) {
                _state.update {
                    it.copy(
                        isBusy = false,
                        errorBanner = t.message ?: "QR pairing failed.",
                        statusLine = "PAIRING FAILED",
                    )
                }
            }
        }
    }

    fun pairWithShortCode(code: String, customRelay: String? = null) {
        scope.launch {
            _state.update { it.copy(isBusy = true, errorBanner = "", statusLine = "LOOKING UP CODE ON NOSTR RELAY...") }
            try {
                val relays = buildList {
                    if (!customRelay.isNullOrBlank()) add(customRelay.trim())
                    addAll(PairingUriParser.DEFAULT_RELAYS)
                }.distinct()
                val res = client.pairByShortCode(code, relays)
                onHostPaired(res.host)
                applyRemoteState(res.host, res.initialState, "PAIRED :: ${res.host.hostName.uppercase()}")
            } catch (t: Throwable) {
                _state.update {
                    it.copy(
                        isBusy = false,
                        errorBanner = t.message ?: "Short-code pairing failed.",
                        statusLine = "PAIRING FAILED",
                    )
                }
            }
        }
    }

    fun refreshTabs() = runHostAction("remote/list_tabs")

    fun openDrive(addr: String) {
        val trimmed = addr.trim()
        if (trimmed.startsWith("http://", ignoreCase = true) || trimmed.startsWith("https://", ignoreCase = true)) {
            _state.update {
                it.copy(
                    errorBanner = "CLEARNET BLOCKED (PRIVACY SHIELD): Regular http/https websites cannot open in Alien Browser. Use a .b32.i2p address.",
                )
            }
            return
        }
        runHostAction("remote/open_drive", buildJsonObject { put("drive_addr", trimmed) })
    }

    fun newTab() = runHostAction("remote/new_tab")

    fun switchTab(tabId: Int) = runHostAction("remote/switch_tab", buildJsonObject { put("tab_id", tabId) })

    fun closeTab(tabId: Int) = runHostAction("remote/close_tab", buildJsonObject { put("tab_id", tabId) })

    fun dispatchWasmEvent(eventPayload: String) =
        runHostAction("remote/dispatch_event", buildJsonObject { put("event", eventPayload) })

    fun forkActiveDrive(name: String = "") =
        runHostAction("remote/fork_drive", buildJsonObject { put("name", name) })

    fun sendAiChat(prompt: String) {
        val clean = prompt.trim()
        if (clean.isEmpty()) return
        runHostAction("remote/ai_chat", buildJsonObject { put("prompt", clean) }, timeoutMs = 60_000L)
    }

    fun runQuickStarter(prompt: String) =
        runHostAction("remote/quick_starter", buildJsonObject { put("prompt", prompt) }, timeoutMs = 30_000L)

    private fun runHostAction(
        method: String,
        params: kotlinx.serialization.json.JsonObject = buildJsonObject {},
        timeoutMs: Long = 25_000L,
    ) {
        val host = _state.value.pairedHost ?: return
        scope.launch {
            _state.update { it.copy(isBusy = true, errorBanner = "") }
            try {
                val payload = client.callStateRpc(host, method, params, timeoutMs)
                applyRemoteState(host, payload, "CONNECTED :: ${host.hostName.uppercase()}")
            } catch (t: Throwable) {
                val msg = t.message ?: "Host RPC error"
                if (msg.contains("ERR_UNPAIRED_DEVICE") || msg.contains("ERR_DEVICE_REVOKED")) {
                    onHostPaired(null)
                    _state.value = AlienRemoteUiState(
                        customRelayInput = _state.value.customRelayInput,
                        errorBanner = "HOST REVOKED ACCESS — Pair again on Desktop to reconnect.",
                        statusLine = "ACCESS REVOKED",
                    )
                } else {
                    _state.update { it.copy(isBusy = false, errorBanner = msg) }
                }
            }
        }
    }

    private fun applyRemoteState(host: PairedHostProfile, payload: RemoteHostStatePayload, status: String) {
        var doc: AmlDocument? = null
        var parseErr = ""
        val rawAml = payload.activeTab?.aml.orEmpty()
        if (rawAml.isNotBlank()) {
            try {
                doc = AmlParser.parse(rawAml)
            } catch (e: AmlParseException) {
                parseErr = "AML SANDBOX REJECTED: ${e.message}"
            }
        }
        _state.update {
            it.copy(
                pairedHost = host,
                isBusy = false,
                statusLine = status,
                errorBanner = payload.banner.ifBlank { parseErr },
                tabs = payload.tabs,
                activeTab = payload.activeTab,
                parsedAml = doc,
                amlParseError = parseErr,
                chatMessages = payload.chat,
                aiStatus = payload.aiStatus.ifBlank { "REMOTE AI" },
                i2pStatus = payload.i2pStatus.ifBlank { "I2P: HOST" },
                telemetry = payload.telemetry,
            )
        }
    }
}
