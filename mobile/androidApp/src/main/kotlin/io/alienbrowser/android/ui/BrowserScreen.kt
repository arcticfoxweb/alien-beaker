package io.alienbrowser.android.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.alienbrowser.state.AlienRemoteUiState

@Composable
fun BrowserScreen(
    state: AlienRemoteUiState,
    onOpenDrive: (String) -> Unit,
    onNewTab: () -> Unit,
    onSwitchTab: (Int) -> Unit,
    onCloseTab: (Int) -> Unit,
    onRefresh: () -> Unit,
    onFork: () -> Unit,
    onDispatchEvent: (String) -> Unit,
    onToggleAiDrawer: () -> Unit,
    onSendAiChat: (String) -> Unit,
    onQuickStarter: (String) -> Unit,
    onDisconnect: () -> Unit,
) {
    var addrDraft by remember { mutableStateOf("") }
    var aiPrompt by remember { mutableStateOf("") }

    LaunchedEffect(state.activeTab?.driveAddr) {
        addrDraft = state.activeTab?.driveAddr.orEmpty()
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(Tactical.Obsidian),
    ) {
        // 1. Top Tactical Status Bar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .padding(horizontal = 10.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Row(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text("ALIEN//MOB", style = Tactical.MonoHeader.copy(color = Tactical.Amber))
                Box(
                    modifier = Modifier
                        .background(Tactical.GreenDark)
                        .border(1.dp, Tactical.GreenBorder, Tactical.Sharp)
                        .padding(horizontal = 6.dp, vertical = 2.dp),
                ) {
                    Text(
                        "I2P ONLY · SAFE",
                        style = Tactical.MonoSmall.copy(color = Tactical.Green, fontWeight = FontWeight.Bold),
                    )
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                Text(
                    state.pairedHost?.hostName?.uppercase()?.take(14) ?: "HOST",
                    style = Tactical.MonoSmall.copy(color = Tactical.TextPrimary),
                )
                Box(
                    modifier = Modifier
                        .background(Tactical.RedDark)
                        .border(1.dp, Tactical.Red, Tactical.Sharp)
                        .clickable { onDisconnect() }
                        .padding(horizontal = 6.dp, vertical = 2.dp),
                ) {
                    Text("UNPAIR", style = Tactical.MonoSmall.copy(color = Tactical.Red, fontWeight = FontWeight.Bold))
                }
            }
        }

        // 2. Tab Strip
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.Obsidian)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 6.dp, vertical = 4.dp),
            horizontalArrangement = Arrangement.spacedBy(4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            for (tab in state.tabs) {
                val active = tab.tabId == state.activeTab?.tabId || tab.isActive
                Row(
                    modifier = Modifier
                        .background(if (active) Tactical.AmberDark else Tactical.PanelBg)
                        .border(1.dp, if (active) Tactical.AmberBorder else Tactical.SteelBorder, Tactical.Sharp)
                        .clickable { onSwitchTab(tab.tabId) }
                        .padding(horizontal = 8.dp, vertical = 5.dp),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = tab.name.ifBlank { "tab-${tab.tabId}" }.take(18),
                        style = Tactical.MonoSmall.copy(
                            color = if (active) Tactical.Amber else Tactical.TextPrimary,
                            fontWeight = if (active) FontWeight.Bold else FontWeight.Normal,
                        ),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = "x",
                        style = Tactical.MonoSmall.copy(color = Tactical.TextMuted),
                        modifier = Modifier.clickable { onCloseTab(tab.tabId) },
                    )
                }
            }
            Box(
                modifier = Modifier
                    .background(Tactical.CardBg)
                    .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                    .clickable(enabled = !state.isBusy) { onNewTab() }
                    .padding(horizontal = 10.dp, vertical = 5.dp),
            ) {
                Text("+", style = Tactical.MonoSmall.copy(color = Tactical.Amber, fontWeight = FontWeight.Bold))
            }
        }

        // 3. Address + Action Bar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .padding(horizontal = 8.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            TacticalTextBox(
                value = addrDraft,
                onValueChange = { addrDraft = it },
                placeholder = "<address>.b32.i2p",
                modifier = Modifier.weight(1f),
            )
            ActionBtn("GO", Tactical.AmberDark, Tactical.AmberBorder, Tactical.Amber) {
                onOpenDrive(addrDraft)
            }
            ActionBtn("CLONE", Tactical.GreenDark, Tactical.GreenBorder, Tactical.Green) {
                onFork()
            }
            ActionBtn(
                if (state.isAiDrawerOpen) "HIDE AI" else "AI",
                if (state.isAiDrawerOpen) Tactical.AmberDark else Tactical.CardBg,
                Tactical.AmberBorder,
                Tactical.Amber,
            ) {
                onToggleAiDrawer()
            }
        }

        // Banner (Clearnet shield / errors / busy)
        if (state.errorBanner.isNotBlank()) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(Tactical.RedDark)
                    .border(1.dp, Tactical.Red, Tactical.Sharp)
                    .padding(8.dp),
            ) {
                Text(state.errorBanner, style = Tactical.MonoSmall.copy(color = Tactical.Red))
            }
        }

        // 4. Native Compose AML Viewport (Zero WebView / Zero WASM on phone)
        Box(
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth()
                .verticalScroll(rememberScrollState()),
        ) {
            val doc = state.parsedAml
            if (doc != null) {
                AmlComposeRenderer(doc = doc, onEvent = onDispatchEvent)
            } else {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(20.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Text(
                        if (state.isBusy) "SYNCING ENCRYPTED STATE OVER NOSTR..." else "NO APP LOADED YET",
                        style = Tactical.MonoHeader,
                    )
                    ActionBtn("RELOAD FROM HOST", Tactical.GreenDark, Tactical.GreenBorder, Tactical.Green) {
                        onRefresh()
                    }
                }
            }
        }

        // 5. Optional Expandable AI Builder Bottom Drawer
        if (state.isAiDrawerOpen) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(Tactical.PanelBg)
                    .border(1.dp, Tactical.AmberBorder, Tactical.Sharp)
                    .padding(10.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text("HOST AI BUILDER :: ${state.aiStatus}", style = Tactical.MonoHeader)
                    Text("NIP-44 E2E", style = Tactical.MonoSmall.copy(color = Tactical.Green))
                }

                // Quick starters
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    ActionBtn("ENCRYPTED CHAT", Tactical.CardBg, Tactical.SteelBorder, Tactical.TextPrimary) {
                        onQuickStarter("Build a dark theme encrypted i2p chat")
                    }
                    ActionBtn("PRIVATE NOTES", Tactical.GreenDark, Tactical.GreenBorder, Tactical.Green) {
                        onQuickStarter("Build a private p2p notes vault")
                    }
                    ActionBtn("ANON BOARD", Tactical.CardBg, Tactical.SteelBorder, Tactical.TextPrimary) {
                        onQuickStarter("Build an anonymous dark forum board")
                    }
                    ActionBtn("EXPLAIN APP", Tactical.CardBg, Tactical.SteelBorder, Tactical.Amber) {
                        onSendAiChat("Explain this app")
                    }
                }

                // Recent host chat transcript
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(max = 170.dp)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    for (msg in state.chatMessages.takeLast(8)) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .background(if (msg.isUser) Tactical.AmberDark else Tactical.CardBg)
                                .border(1.dp, if (msg.isError) Tactical.Red else Tactical.SteelBorder, Tactical.Sharp)
                                .padding(8.dp),
                        ) {
                            Text(
                                msg.role.ifBlank { if (msg.isUser) "YOU" else "ALIEN AI" },
                                style = Tactical.MonoSmall.copy(
                                    color = if (msg.isUser) Tactical.Amber else Tactical.Green,
                                    fontWeight = FontWeight.Bold,
                                ),
                            )
                            Text(msg.body, style = Tactical.MonoSmall.copy(color = Tactical.TextPrimary))
                        }
                    }
                }

                // Chat input
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    TacticalTextBox(
                        value = aiPrompt,
                        onValueChange = { aiPrompt = it },
                        placeholder = "Ask host AI or build any app...",
                        modifier = Modifier.weight(1f),
                    )
                    ActionBtn(
                        if (state.isBusy) "..." else "SEND",
                        Tactical.AmberDark,
                        Tactical.AmberBorder,
                        Tactical.Amber,
                    ) {
                        if (aiPrompt.isNotBlank() && !state.isBusy) {
                            onSendAiChat(aiPrompt)
                            aiPrompt = ""
                        }
                    }
                }
            }
        }

        // 6. Footer HUD
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(Tactical.PanelBg)
                .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                .padding(horizontal = 10.dp, vertical = 5.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Text(
                if (state.isBusy) "SYNCING OVER NOSTR..." else state.statusLine,
                style = Tactical.MonoSmall.copy(color = if (state.isBusy) Tactical.Amber else Tactical.TextMuted),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(state.i2pStatus, style = Tactical.MonoSmall.copy(color = Tactical.Green))
        }
    }
}

@Composable
private fun ActionBtn(
    label: String,
    bg: androidx.compose.ui.graphics.Color,
    border: androidx.compose.ui.graphics.Color,
    fg: androidx.compose.ui.graphics.Color,
    onClick: () -> Unit,
) {
    Box(
        modifier = Modifier
            .background(bg)
            .border(1.dp, border, Tactical.Sharp)
            .clickable { onClick() }
            .padding(horizontal = 8.dp, vertical = 9.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(label, style = Tactical.MonoSmall.copy(color = fg, fontWeight = FontWeight.Bold))
    }
}
