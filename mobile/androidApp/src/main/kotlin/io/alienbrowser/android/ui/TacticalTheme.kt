package io.alienbrowser.android.ui

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.RectangleShape
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

/**
 * Sharp 0dp tactical matte obsidian/gunmetal/amber/green HUD palette matching Alien Browser Desktop.
 */
object Tactical {
    val Obsidian = Color(0xFF07090B)
    val PanelBg = Color(0xFF0D1117)
    val CardBg = Color(0xFF121820)
    val InputBg = Color(0xFF0A0E13)
    val SteelBorder = Color(0xFF24303C)
    val Amber = Color(0xFFF0B849)
    val AmberDark = Color(0xFF1F190B)
    val AmberBorder = Color(0xFFD99B26)
    val Green = Color(0xFF56C77E)
    val GreenDark = Color(0xFF0C1D14)
    val GreenBorder = Color(0xFF2A7A49)
    val Red = Color(0xFFF06A6A)
    val RedDark = Color(0xFF241010)
    val TextPrimary = Color(0xFFDCE4EC)
    val TextMuted = Color(0xFF8395A7)

    val Sharp = RectangleShape

    val MonoTitle = TextStyle(
        fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.Bold,
        fontSize = 18.sp,
        color = Amber,
    )

    val MonoHeader = TextStyle(
        fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.Bold,
        fontSize = 13.sp,
        color = Amber,
        letterSpacing = 0.8.sp,
    )

    val MonoBody = TextStyle(
        fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.Normal,
        fontSize = 13.sp,
        lineHeight = 19.sp,
        color = TextPrimary,
    )

    val MonoSmall = TextStyle(
        fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.Normal,
        fontSize = 11.sp,
        lineHeight = 16.sp,
        color = TextMuted,
    )
}
