package io.alienbrowser.android.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.alienbrowser.state.AlienRemoteUiState

@Composable
fun PairScreen(
    state: AlienRemoteUiState,
    clientPubKeyShort: String,
    onPairUri: (String) -> Unit,
    onPairShortCode: (String, String) -> Unit,
    onRelayChanged: (String) -> Unit,
) {
    var showScanner by remember { mutableStateOf(false) }
    var shortCode by remember { mutableStateOf("") }
    var manualUri by remember { mutableStateOf("") }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(Tactical.Obsidian)
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        // Header bar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .border(1.dp, Tactical.AmberBorder, Tactical.Sharp)
                .padding(12.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column {
                Text("ALIEN//BROWSER MOBILE", style = Tactical.MonoTitle)
                Text("NOSTR NIP-44 E2E COMPANION · v0.4.0", style = Tactical.MonoSmall)
            }
            Box(
                modifier = Modifier
                    .background(Tactical.GreenDark)
                    .border(1.dp, Tactical.GreenBorder, Tactical.Sharp)
                    .padding(horizontal = 8.dp, vertical = 4.dp),
            ) {
                Text("ZERO WASM", style = Tactical.MonoSmall.copy(color = Tactical.Green, fontWeight = FontWeight.Bold))
            }
        }

        // Status / Error Banner
        if (state.errorBanner.isNotBlank()) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(Tactical.RedDark)
                    .border(1.dp, Tactical.Red, Tactical.Sharp)
                    .padding(10.dp),
            ) {
                Text(state.errorBanner, style = Tactical.MonoBody.copy(color = Tactical.Red))
            }
        }

        Box(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.CardBg)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .padding(12.dp),
        ) {
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text("HOW IT WORKS", style = Tactical.MonoHeader)
                Text(
                    "1. Open Alien Browser on your PC/Server and click PAIR MOBILE (or run `AlienBrowser --server`).\n" +
                        "2. Scan the QR code or type the 8-char code below.\n" +
                        "3. All I2P networking, AI builds, and WASM sandboxes stay on your host — zero port forwarding.",
                    style = Tactical.MonoBody,
                )
            }
        }

        // Option 1: Live QR Scanner
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text("OPTION 1 :: SCAN DESKTOP QR", style = Tactical.MonoHeader)
                Box(
                    modifier = Modifier
                        .background(if (showScanner) Tactical.AmberDark else Tactical.GreenDark)
                        .border(1.dp, if (showScanner) Tactical.AmberBorder else Tactical.GreenBorder, Tactical.Sharp)
                        .clickable(enabled = !state.isBusy) { showScanner = !showScanner }
                        .padding(horizontal = 12.dp, vertical = 8.dp),
                ) {
                    Text(
                        if (showScanner) "HIDE CAMERA" else "OPEN QR SCANNER",
                        style = Tactical.MonoHeader.copy(
                            color = if (showScanner) Tactical.Amber else Tactical.Green,
                        ),
                    )
                }
            }
            if (showScanner) {
                QrScannerPanel(
                    onQrScanned = { scanned ->
                        showScanner = false
                        onPairUri(scanned)
                    },
                    onClose = { showScanner = false },
                )
            }
        }

        // Option 2: 8-Char Short Code
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text("OPTION 2 :: 8-CHAR PAIRING CODE", style = Tactical.MonoHeader)
            TacticalTextBox(
                value = shortCode,
                onValueChange = { shortCode = it.uppercase().take(12) },
                placeholder = "K7M9-P2QX",
                largeCode = true,
            )
            Text("NOSTR RELAY (PUBLIC DEFAULT OR SELF-HOSTED WSS://)", style = Tactical.MonoSmall)
            TacticalTextBox(
                value = state.customRelayInput,
                onValueChange = onRelayChanged,
                placeholder = "wss://relay.damus.io",
            )
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(Tactical.AmberDark)
                    .border(1.dp, Tactical.AmberBorder, Tactical.Sharp)
                    .clickable(enabled = !state.isBusy && shortCode.isNotBlank()) {
                        onPairShortCode(shortCode, state.customRelayInput)
                    }
                    .padding(vertical = 12.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    if (state.isBusy) "PAIRING OVER NOSTR..." else "PAIR WITH 8-CHAR CODE",
                    style = Tactical.MonoHeader.copy(color = Tactical.Amber),
                )
            }
        }

        // Option 3: Paste alien://pair URI
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text("OPTION 3 :: PASTE ALIEN://PAIR URI", style = Tactical.MonoHeader)
            TacticalTextBox(
                value = manualUri,
                onValueChange = { manualUri = it },
                placeholder = "alien://pair?v=1&pk=...&relay=wss://...",
            )
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(Tactical.CardBg)
                    .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                    .clickable(enabled = !state.isBusy && manualUri.isNotBlank()) {
                        onPairUri(manualUri)
                    }
                    .padding(vertical = 10.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text("CONNECT VIA URI", style = Tactical.MonoHeader.copy(color = Tactical.TextPrimary))
            }
        }

        Spacer(Modifier.height(4.dp))
        Text(
            "STATUS: ${state.statusLine} · DEVICE KEY: $clientPubKeyShort",
            style = Tactical.MonoSmall,
        )
    }
}

@Composable
fun TacticalTextBox(
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    modifier: Modifier = Modifier,
    largeCode: Boolean = false,
) {
    Box(
        modifier = modifier
            .fillMaxWidth()
            .background(Tactical.InputBg)
            .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
            .padding(horizontal = 10.dp, vertical = 10.dp),
    ) {
        if (value.isEmpty()) {
            Text(
                placeholder,
                style = if (largeCode) {
                    Tactical.MonoTitle.copy(color = Tactical.TextMuted.copy(alpha = 0.5f), letterSpacing = 3.sp)
                } else {
                    Tactical.MonoBody.copy(color = Tactical.TextMuted)
                },
            )
        }
        BasicTextField(
            value = value,
            onValueChange = onValueChange,
            singleLine = true,
            textStyle = if (largeCode) {
                Tactical.MonoTitle.copy(color = Tactical.Amber, letterSpacing = 3.sp)
            } else {
                Tactical.MonoBody
            },
            cursorBrush = SolidColor(Tactical.Amber),
            modifier = Modifier.fillMaxWidth(),
        )
    }
}
