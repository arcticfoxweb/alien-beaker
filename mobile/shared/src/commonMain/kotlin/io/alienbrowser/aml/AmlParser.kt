package io.alienbrowser.aml

class AmlParseException(message: String) : Exception(message)

data class AmlStyle(
    val name: String,
    val bgHex: String?,
    val fgHex: String?,
    val paddingPx: Int,
)

data class AmlNode(
    val tag: String,
    val text: String,
    val styleName: String?,
    val id: String?,
    val children: List<AmlNode>,
)

data class AmlDocument(
    val title: String,
    val caps: String,
    val styles: Map<String, AmlStyle>,
    val root: AmlNode,
)

/**
 * Strictly bounded, fail-closed S-expression parser for Alien Markup Language (`(aml 1 ...)`).
 * Mirrors Desktop C# `AmlParser.cs` 1:1 — enforces hard size/depth/node caps, hex colors,
 * and a fixed view-tag whitelist. Never evaluates code or touches WebView/JS.
 */
object AmlParser {
    const val MAX_INPUT_CHARS = 32_768
    const val MAX_NODES = 256
    const val MAX_DEPTH = 16
    const val MAX_STRING_CHARS = 4_096

    val ALLOWED_VIEW_TAGS = setOf(
        "page", "h1", "h2", "h3", "p", "btn", "input", "vbox", "hbox", "vstack", "hstack", "box",
    )

    private val hexColorRegex = Regex("^#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$")
    private val padPxRegex = Regex("^(\\d{1,3})(px)?$")

    fun isValidHexColor(value: String?): Boolean =
        !value.isNullOrEmpty() && hexColorRegex.matches(value)

    fun parse(raw: String): AmlDocument {
        if (raw.isBlank()) throw AmlParseException("Empty AML payload.")
        if (raw.length > MAX_INPUT_CHARS) {
            throw AmlParseException("AML payload exceeds $MAX_INPUT_CHARS char safety cap.")
        }

        val tokens = tokenize(raw)
        val state = ParseState(tokens)
        val rootExpr = parseSexp(state, 0)

        if (state.pos != tokens.size) {
            throw AmlParseException("Unexpected trailing tokens after AML root.")
        }
        val rootList = rootExpr as? SExpr.SList
            ?: throw AmlParseException("AML root must be (aml 1 (head ...) (view ...)).")
        if (rootList.items.size < 3) {
            throw AmlParseException("AML root must be (aml 1 (head ...) (view ...)).")
        }
        val headerTag = (rootList.items[0] as? SExpr.SAtom)?.value
        val headerVer = (rootList.items[1] as? SExpr.SAtom)?.value
        if (headerTag != "aml" || headerVer != "1") {
            throw AmlParseException("Unsupported AML header; expected (aml 1 ...).")
        }

        var title = "Alien Browser App"
        var caps = "none"
        val styles = LinkedHashMap<String, AmlStyle>()
        var viewRoot: AmlNode? = null

        for (i in 2 until rootList.items.size) {
            val sec = rootList.items[i] as? SExpr.SList
                ?: throw AmlParseException("Malformed AML top-level section.")
            val secTag = (sec.items.firstOrNull() as? SExpr.SAtom)?.value
                ?: throw AmlParseException("Malformed AML top-level section.")

            when (secTag) {
                "head" -> {
                    val parsed = parseHead(sec, styles)
                    if (parsed.first != null) title = parsed.first!!
                    if (parsed.second != null) caps = parsed.second!!
                }
                "view" -> {
                    if (sec.items.size < 2) {
                        throw AmlParseException("AML (view ...) must contain a root element.")
                    }
                    val counter = intArrayOf(0)
                    viewRoot = buildViewNode(sec.items[1], 0, counter)
                }
                else -> throw AmlParseException("Disallowed AML top-level section '$secTag'.")
            }
        }

        return AmlDocument(
            title = title,
            caps = caps,
            styles = styles,
            root = viewRoot ?: throw AmlParseException("AML document missing (view ...) section."),
        )
    }

    private fun parseHead(head: SExpr.SList, styles: MutableMap<String, AmlStyle>): Pair<String?, String?> {
        var title: String? = null
        var caps: String? = null
        for (i in 1 until head.items.size) {
            val item = head.items[i] as? SExpr.SList ?: continue
            val tag = (item.items.firstOrNull() as? SExpr.SAtom)?.value ?: continue
            when (tag) {
                "title" -> (item.items.getOrNull(1) as? SExpr.SString)?.let { title = it.value }
                "caps" -> (item.items.getOrNull(1) as? SExpr.SAtom)?.let { caps = it.value }
                "theme" -> parseTheme(item, styles)
            }
        }
        return Pair(title, caps)
    }

    private fun parseTheme(theme: SExpr.SList, styles: MutableMap<String, AmlStyle>) {
        for (i in 1 until theme.items.size) {
            val st = theme.items[i] as? SExpr.SList ?: continue
            if (st.items.size < 2) continue
            if ((st.items[0] as? SExpr.SAtom)?.value != "style") continue
            val name = (st.items[1] as? SExpr.SAtom)?.value ?: continue

            var bg: String? = null
            var fg: String? = null
            var pad = 12

            for (j in 2 until st.items.size) {
                val prop = st.items[j] as? SExpr.SList ?: continue
                if (prop.items.size < 2) continue
                val pk = (prop.items[0] as? SExpr.SAtom)?.value ?: continue
                val pv = when (val v = prop.items[1]) {
                    is SExpr.SAtom -> v.value
                    is SExpr.SString -> v.value
                    else -> null
                }
                when (pk) {
                    "bg" -> if (isValidHexColor(pv)) bg = pv
                    "fg" -> if (isValidHexColor(pv)) fg = pv
                    "pad" -> if (pv != null) {
                        val m = padPxRegex.matchEntire(pv)
                        val px = m?.groupValues?.getOrNull(1)?.toIntOrNull()
                        if (px != null) pad = px.coerceIn(0, 64)
                    }
                }
            }
            styles[name] = AmlStyle(name, bg, fg, pad)
        }
    }

    private fun buildViewNode(expr: SExpr, depth: Int, viewNodes: IntArray): AmlNode {
        if (depth > MAX_DEPTH) {
            throw AmlParseException("AML view tree exceeded max depth $MAX_DEPTH.")
        }
        if (++viewNodes[0] > MAX_NODES) {
            throw AmlParseException("AML view tree exceeded max node count $MAX_NODES.")
        }
        val list = expr as? SExpr.SList
            ?: throw AmlParseException("AML view node must be a non-empty tagged S-expression.")
        val tag = (list.items.firstOrNull() as? SExpr.SAtom)?.value
            ?: throw AmlParseException("AML view node must be a non-empty tagged S-expression.")

        if (tag !in ALLOWED_VIEW_TAGS) {
            throw AmlParseException("Disallowed or unknown AML view tag '$tag'.")
        }

        var styleName: String? = null
        var id: String? = null
        val textParts = ArrayList<String>()
        val children = ArrayList<AmlNode>()

        var i = 1
        while (i < list.items.size) {
            val cur = list.items[i]
            if (cur is SExpr.SAtom && cur.value.startsWith(':')) {
                if (i + 1 >= list.items.size) {
                    throw AmlParseException("AML keyword attribute '${cur.value}' missing value.")
                }
                val valStr = when (val v = list.items[i + 1]) {
                    is SExpr.SAtom -> v.value
                    is SExpr.SString -> v.value
                    else -> throw AmlParseException("AML attribute '${cur.value}' value must be scalar.")
                }
                when (cur.value) {
                    ":style" -> styleName = valStr
                    ":id" -> id = valStr
                    ":placeholder", ":value" -> textParts.add(valStr)
                    else -> throw AmlParseException("Disallowed AML attribute '${cur.value}'.")
                }
                i += 2
            } else if (cur is SExpr.SString) {
                textParts.add(cur.value)
                i++
            } else if (cur is SExpr.SList) {
                children.add(buildViewNode(cur, depth + 1, viewNodes))
                i++
            } else {
                throw AmlParseException("Unexpected atom inside AML view node.")
            }
        }

        return AmlNode(
            tag = tag,
            text = textParts.joinToString(" "),
            styleName = styleName,
            id = id,
            children = children,
        )
    }

    private enum class TokenKind { LPAREN, RPAREN, STRING, ATOM }
    private data class Token(val kind: TokenKind, val value: String)

    private sealed interface SExpr {
        data class SAtom(val value: String) : SExpr
        data class SString(val value: String) : SExpr
        data class SList(val items: List<SExpr>) : SExpr
    }

    private class ParseState(val tokens: List<Token>) {
        var pos: Int = 0
        var nodeBudget: Int = MAX_NODES
    }

    private fun tokenize(src: String): List<Token> {
        val tokens = ArrayList<Token>(128)
        var i = 0
        val n = src.length
        while (i < n) {
            val c = src[i]
            if (c.isWhitespace()) { i++; continue }
            if (c == ';') {
                while (i < n && src[i] != '\n') i++
                continue
            }
            if (c == '(') { tokens.add(Token(TokenKind.LPAREN, "(")); i++; continue }
            if (c == ')') { tokens.add(Token(TokenKind.RPAREN, ")")); i++; continue }
            if (c == '"') {
                i++
                val sb = StringBuilder()
                var closed = false
                while (i < n) {
                    val ch = src[i++]
                    if (ch == '"') { closed = true; break }
                    if (ch == '\\') {
                        if (i >= n) throw AmlParseException("Unterminated escape in AML string.")
                        val esc = src[i++]
                        sb.append(
                            when (esc) {
                                'n' -> '\n'
                                'r' -> '\r'
                                't' -> '\t'
                                '"' -> '"'
                                '\\' -> '\\'
                                else -> esc
                            }
                        )
                    } else {
                        sb.append(ch)
                    }
                    if (sb.length > MAX_STRING_CHARS) {
                        throw AmlParseException("AML string exceeded $MAX_STRING_CHARS char cap.")
                    }
                }
                if (!closed) throw AmlParseException("Unterminated AML string literal.")
                tokens.add(Token(TokenKind.STRING, sb.toString()))
                continue
            }
            val start = i
            while (i < n && !src[i].isWhitespace() && src[i] != '(' && src[i] != ')' && src[i] != '"') {
                i++
            }
            tokens.add(Token(TokenKind.ATOM, src.substring(start, i)))
        }
        return tokens
    }

    private fun parseSexp(state: ParseState, depth: Int): SExpr {
        if (depth > MAX_DEPTH + 3) {
            throw AmlParseException("AML S-expression exceeded max depth $MAX_DEPTH.")
        }
        if (state.pos >= state.tokens.size) {
            throw AmlParseException("Unexpected end of AML input.")
        }
        if (--state.nodeBudget < 0) {
            throw AmlParseException("AML S-expression exceeded max node budget $MAX_NODES.")
        }

        val tok = state.tokens[state.pos++]
        return when (tok.kind) {
            TokenKind.ATOM -> SExpr.SAtom(tok.value)
            TokenKind.STRING -> SExpr.SString(tok.value)
            TokenKind.RPAREN -> throw AmlParseException("Unexpected ')' in AML.")
            TokenKind.LPAREN -> {
                val items = ArrayList<SExpr>()
                while (state.pos < state.tokens.size && state.tokens[state.pos].kind != TokenKind.RPAREN) {
                    items.add(parseSexp(state, depth + 1))
                }
                if (state.pos >= state.tokens.size || state.tokens[state.pos].kind != TokenKind.RPAREN) {
                    throw AmlParseException("Unclosed '(' in AML.")
                }
                state.pos++
                SExpr.SList(items)
            }
        }
    }
}
