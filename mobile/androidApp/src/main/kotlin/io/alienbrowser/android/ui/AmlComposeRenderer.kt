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
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.alienbrowser.aml.AmlDocument
import io.alienbrowser.aml.AmlNode
import io.alienbrowser.aml.AmlStyle

/**
 * Pure native Jetpack Compose renderer for strictly whitelisted Alien Markup Language (AML).
 * ZERO WebView, ZERO JavaScript, ZERO dynamic code evaluation — Apple Rule 2.5.2 & Android sandbox safe.
 */
@Composable
fun AmlComposeRenderer(
    doc: AmlDocument,
    onEvent: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxWidth()
            .background(Tactical.Obsidian)
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        RenderAmlNode(doc.root, doc.styles, onEvent)
    }
}

@Composable
private fun RenderAmlNode(
    node: AmlNode,
    styles: Map<String, AmlStyle>,
    onEvent: (String) -> Unit,
) {
    val style = node.styleName?.let { styles[it] }
    val fgColor = parseHexOr(style?.fgHex, Tactical.TextPrimary)
    val bgColor = parseHexOr(style?.bgHex, null)

    when (node.tag) {
        "page", "vbox", "vstack" -> {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .then(if (bgColor != null) Modifier.background(bgColor) else Modifier),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (node.text.isNotBlank()) {
                    Text(node.text, style = Tactical.MonoBody.copy(color = fgColor))
                }
                for (child in node.children) {
                    RenderAmlNode(child, styles, onEvent)
                }
            }
        }

        "box" -> {
            val isSuccessCard = node.styleName?.contains("status", ignoreCase = true) == true ||
                node.styleName?.contains("green", ignoreCase = true) == true ||
                node.styleName?.contains("ok", ignoreCase = true) == true ||
                (style?.fgHex?.equals("#56c77e", ignoreCase = true) == true)
            val railColor = if (isSuccessCard) Tactical.Green else Tactical.Amber
            val borderColor = if (isSuccessCard) Tactical.GreenBorder else Tactical.SteelBorder
            val cardBg = bgColor ?: if (isSuccessCard) Tactical.GreenDark else Tactical.CardBg

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(cardBg)
                    .border(1.dp, borderColor, Tactical.Sharp)
                    .drawBehind {
                        drawRect(
                            color = railColor,
                            topLeft = Offset.Zero,
                            size = Size(4.dp.toPx(), size.height),
                        )
                    }
                    .padding(start = 14.dp, top = 10.dp, end = 12.dp, bottom = 10.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (node.text.isNotBlank()) {
                    Text(node.text, style = Tactical.MonoBody.copy(color = fgColor))
                }
                for (child in node.children) {
                    RenderAmlNode(child, styles, onEvent)
                }
            }
        }

        "hbox", "hstack" -> {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                for (child in node.children) {
                    RenderAmlNode(child, styles, onEvent)
                }
            }
        }

        "h1" -> {
            Text(
                text = node.text,
                style = Tactical.MonoTitle.copy(
                    fontSize = 20.sp,
                    color = parseHexOr(style?.fgHex, Tactical.Amber),
                ),
            )
        }

        "h2" -> {
            Text(
                text = node.text,
                style = Tactical.MonoHeader.copy(
                    fontSize = 13.sp,
                    color = parseHexOr(style?.fgHex, Tactical.Amber),
                ),
            )
        }

        "h3" -> {
            Text(
                text = node.text,
                style = Tactical.MonoHeader.copy(
                    fontSize = 12.sp,
                    color = parseHexOr(style?.fgHex, Tactical.Green),
                ),
            )
        }

        "p" -> {
            Text(
                text = node.text,
                style = Tactical.MonoBody.copy(color = fgColor),
            )
        }

        "btn" -> {
            val label = node.text.ifBlank { node.id ?: "ACTION" }
            val payload = if (!node.id.isNullOrBlank()) "btn:${node.id}" else "btn:$label"
            Box(
                modifier = Modifier
                    .background(Tactical.AmberDark)
                    .border(1.dp, Tactical.AmberBorder, Tactical.Sharp)
                    .clickable { onEvent(payload) }
                    .padding(horizontal = 14.dp, vertical = 10.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    text = label,
                    style = Tactical.MonoBody.copy(
                        color = Tactical.Amber,
                        fontWeight = FontWeight.Bold,
                    ),
                )
            }
        }

        "input" -> {
            var draft by remember(node.id, node.text) { mutableStateOf("") }
            val placeholder = node.text.ifBlank { "Type input..." }
            val submit = {
                if (draft.isNotBlank()) {
                    val safe = draft.replace("\"", "'").replace("\\", "/")
                    val prefix = if (!node.id.isNullOrBlank()) "input:${node.id}:" else "input:"
                    onEvent("$prefix$safe")
                    draft = ""
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .background(Tactical.InputBg)
                        .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                        .padding(horizontal = 10.dp, vertical = 10.dp),
                ) {
                    if (draft.isEmpty()) {
                        Text(placeholder, style = Tactical.MonoBody.copy(color = Tactical.TextMuted))
                    }
                    BasicTextField(
                        value = draft,
                        onValueChange = { draft = it },
                        singleLine = true,
                        textStyle = Tactical.MonoBody.copy(fontFamily = FontFamily.Monospace),
                        cursorBrush = SolidColor(Tactical.Amber),
                        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                        keyboardActions = KeyboardActions(onSend = { submit() }),
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                Box(
                    modifier = Modifier
                        .background(Tactical.GreenDark)
                        .border(1.dp, Tactical.GreenBorder, Tactical.Sharp)
                        .clickable { submit() }
                        .padding(horizontal = 12.dp, vertical = 10.dp),
                ) {
                    Text(
                        "SEND",
                        style = Tactical.MonoHeader.copy(color = Tactical.Green),
                    )
                }
            }
            Spacer(modifier = Modifier.height(2.dp))
        }
    }
}

private fun parseHexOr(hex: String?, fallback: Color?): Color? {
    if (hex.isNullOrBlank()) return fallback
    val clean = hex.removePrefix("#")
    return try {
        val full = if (clean.length == 3) {
            "${clean[0]}${clean[0]}${clean[1]}${clean[1]}${clean[2]}${clean[2]}"
        } else {
            clean
        }
        Color(0xFF000000L or full.toLong(16))
    } catch (_: Throwable) {
        fallback
    }
}

private fun parseHexOr(hex: String?, fallback: Color): Color =
    parseHexOr(hex, fallback as Color?) ?: fallback
