package io.alienbrowser.android

import android.content.Intent
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import io.alienbrowser.android.ui.BrowserScreen
import io.alienbrowser.android.ui.PairScreen
import io.alienbrowser.nostr.NostrBridgeClient
import io.alienbrowser.state.AlienRemoteStore

class MainActivity : ComponentActivity() {
    private lateinit var prefs: HostSessionPrefs
    private lateinit var store: AlienRemoteStore

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        prefs = HostSessionPrefs(applicationContext)
        val privKey = prefs.loadOrCreatePrivateKey()
        val deviceLabel = "${Build.MANUFACTURER} ${Build.MODEL}".trim().ifBlank { "Android Mobile" }
        val client = NostrBridgeClient(privKey, deviceLabel)

        store = AlienRemoteStore(
            client = client,
            onHostPaired = { host -> prefs.savePairedHost(host) },
        )

        val deepLinkUri = intent?.dataString
        if (!deepLinkUri.isNullOrBlank() && deepLinkUri.startsWith("alien://pair?", ignoreCase = true)) {
            store.pairWithQrUri(deepLinkUri)
        } else {
            prefs.loadPairedHost()?.let { saved -> store.restoreSavedHost(saved) }
        }

        val pubShort = "${client.clientPubKeyHex.take(8)}..${client.clientPubKeyHex.takeLast(6)}"

        setContent {
            val uiState by store.state.collectAsState()
            if (uiState.pairedHost == null) {
                PairScreen(
                    state = uiState,
                    clientPubKeyShort = pubShort,
                    onPairUri = { store.pairWithQrUri(it) },
                    onPairShortCode = { code, relay -> store.pairWithShortCode(code, relay) },
                    onRelayChanged = { store.updateCustomRelay(it) },
                )
            } else {
                BrowserScreen(
                    state = uiState,
                    onOpenDrive = { store.openDrive(it) },
                    onNewTab = { store.newTab() },
                    onSwitchTab = { store.switchTab(it) },
                    onCloseTab = { store.closeTab(it) },
                    onRefresh = { store.refreshTabs() },
                    onFork = { store.forkActiveDrive() },
                    onDispatchEvent = { store.dispatchWasmEvent(it) },
                    onToggleAiDrawer = { store.toggleAiDrawer() },
                    onSendAiChat = { store.sendAiChat(it) },
                    onQuickStarter = { store.runQuickStarter(it) },
                    onDisconnect = { store.disconnectHost() },
                )
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        val uri = intent.dataString
        if (!uri.isNullOrBlank() && uri.startsWith("alien://pair?", ignoreCase = true)) {
            store.pairWithQrUri(uri)
        }
    }
}
