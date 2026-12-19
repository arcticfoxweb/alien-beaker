package io.alienbrowser.nostr

data class ParsedPairingUri(
    val hostPubKeyHex: String,
    val relayUrl: String,
    val secret: String,
    val hostName: String,
)

object PairingUriParser {
    private val hex64Regex = Regex("^[0-9a-fA-F]{64}$")
    private val shortCodeRegex = Regex("^[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{8}$")

    val DEFAULT_RELAYS = listOf(
        "wss://relay.damus.io",
        "wss://nos.lol",
    )

    fun isAllowedRelayUrl(url: String): Boolean {
        val trimmed = url.trim()
        if (trimmed.startsWith("wss://", ignoreCase = true) && trimmed.length > 6) return true
        if (trimmed.startsWith("ws://", ignoreCase = true)) {
            val rest = trimmed.substring(5)
            val hostPort = rest.substringBefore('/')
            val host = hostPort.substringBefore(':').lowercase()
            return host == "127.0.0.1" || host == "localhost"
        }
        return false
    }

    fun isValidShortCode(raw: String): Boolean =
        shortCodeRegex.matches(Nip44Crypto.normalizePairingCode(raw))

    fun parse(rawUri: String): ParsedPairingUri {
        val trimmed = rawUri.trim()
        if (!trimmed.startsWith("alien://pair?", ignoreCase = true)) {
            throw IllegalArgumentException("Expected alien://pair?... QR URI.")
        }
        val query = trimmed.substringAfter("?", "")
        val params = LinkedHashMap<String, String>()
        for (part in query.split('&')) {
            if (part.isEmpty()) continue
            val eq = part.indexOf('=')
            if (eq <= 0) continue
            val k = urlDecode(part.substring(0, eq))
            val v = urlDecode(part.substring(eq + 1))
            params[k] = v
        }

        val pk = params["pk"]?.lowercase()
            ?: throw IllegalArgumentException("Pairing URI missing host pubkey (pk).")
        if (!hex64Regex.matches(pk)) {
            throw IllegalArgumentException("Invalid host pubkey in pairing URI.")
        }

        val relay = params["relay"]?.trim()
            ?: throw IllegalArgumentException("Pairing URI missing relay URL.")
        if (!isAllowedRelayUrl(relay)) {
            throw IllegalArgumentException("Disallowed relay URL '$relay' (must be wss:// or loopback ws://).")
        }

        val secret = params["secret"]?.trim()
            ?: throw IllegalArgumentException("Pairing URI missing one-time pairing secret.")
        if (secret.length < 16) {
            throw IllegalArgumentException("Pairing secret too short.")
        }

        val name = params["name"]?.takeIf { it.isNotBlank() }?.take(48) ?: "Alien Host"
        return ParsedPairingUri(pk, relay, secret, name)
    }

    private fun urlDecode(s: String): String {
        val bytes = ArrayList<Byte>(s.length)
        var i = 0
        while (i < s.length) {
            val c = s[i]
            when {
                c == '+' -> { bytes.add(' '.code.toByte()); i++ }
                c == '%' && i + 2 < s.length -> {
                    val hi = s[i + 1].digitToIntOrNull(16)
                    val lo = s[i + 2].digitToIntOrNull(16)
                    if (hi != null && lo != null) {
                        bytes.add(((hi shl 4) or lo).toByte())
                        i += 3
                    } else {
                        bytes.add(c.code.toByte())
                        i++
                    }
                }
                else -> {
                    for (b in c.toString().encodeToByteArray()) bytes.add(b)
                    i++
                }
            }
        }
        return bytes.toByteArray().decodeToString()
    }
}
