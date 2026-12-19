package io.alienbrowser

import io.alienbrowser.aml.AmlParseException
import io.alienbrowser.aml.AmlParser
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith

class AmlParserTest {
    @Test
    fun parsesAllWhitelistedTacticalTagsAndTheme() {
        val aml = """
            (aml 1
              (head
                (title "Encrypted I2P Chat")
                (caps i2p-msg)
                (theme
                  (style root (bg #0b0d10) (fg #dce4ec) (pad 16px))
                  (style card (bg #131820) (fg #f0b849) (pad 12px))))
              (view
                (page :style root
                  (h1 "Encrypted I2P Chat")
                  (box :style card
                    (h2 "DIRECT PEER-TO-PEER")
                    (p "Zero servers, zero trackers.")
                    (hstack
                      (input :id "msg" :placeholder "Type encrypted message...")
                      (btn :id "send" "Send Encrypted DM"))))))
        """.trimIndent()

        val doc = AmlParser.parse(aml)
        assertEquals("Encrypted I2P Chat", doc.title)
        assertEquals("i2p-msg", doc.caps)
        assertEquals("#0b0d10", doc.styles["root"]?.bgHex)
        assertEquals("page", doc.root.tag)
        assertEquals(2, doc.root.children.size)
        val box = doc.root.children[1]
        assertEquals("box", box.tag)
        assertEquals("hstack", box.children[2].tag)
        assertEquals("btn", box.children[2].children[1].tag)
        assertEquals("Send Encrypted DM", box.children[2].children[1].text)
    }

    @Test
    fun rejectsAdversarialTagsAttributesAndBombsFailClosed() {
        val hostile = listOf(
            """(aml 2 (head (title "BadVer")) (view (page (p "hi"))))""",
            """(aml 1 (head (title "Evil")) (view (page (script "alert(1)"))))""",
            """(aml 1 (head (title "Evil")) (view (page (iframe "https://evil.com"))))""",
            """(aml 1 (head (title "Evil")) (view (page (extern-c "system"))))""",
            """(aml 1 (head (title "Evil")) (view (page :onclick "pwn()" (p "hi"))))""",
            """(aml 1 (head (title "Evil")) (view (page (p "unterminated)))""",
        )
        for (bad in hostile) {
            assertFailsWith<AmlParseException>("Should reject: $bad") { AmlParser.parse(bad) }
        }

        // Depth bomb
        val deep = "(aml 1 (head (title \"Deep\")) (view " + "(box ".repeat(25) + "(p \"x\")" + ")".repeat(25) + "))"
        assertFailsWith<AmlParseException> { AmlParser.parse(deep) }

        // Oversized payload
        val huge = "(aml 1 (head (title \"Big\")) (view (page (p \"" + "A".repeat(40_000) + "\"))))"
        assertFailsWith<AmlParseException> { AmlParser.parse(huge) }
    }
}
