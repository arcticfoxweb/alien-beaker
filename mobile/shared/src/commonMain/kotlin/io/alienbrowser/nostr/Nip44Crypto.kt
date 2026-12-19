package io.alienbrowser.nostr

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlin.io.encoding.Base64
import kotlin.io.encoding.ExperimentalEncodingApi

@Serializable
data class NostrEvent(
    val id: String = "",
    val pubkey: String = "",
    @SerialName("created_at") val createdAt: Long = 0L,
    val kind: Int = 0,
    val tags: List<List<String>> = emptyList(),
    val content: String = "",
    val sig: String = "",
)

@Serializable
data class PairedHostProfile(
    val hostPubKeyHex: String,
    val relayUrl: String,
    val hostName: String,
)

@Serializable
data class RemoteTabInfo(
    @SerialName("tab_id") val tabId: Int = 0,
    @SerialName("slot_idx") val slotIdx: Int = 0,
    @SerialName("drive_addr") val driveAddr: String = "",
    val name: String = "",
    val gen: Int = 1,
    val writable: Boolean = false,
    @SerialName("is_active") val isActive: Boolean = false,
)

@Serializable
data class RemoteActiveTab(
    @SerialName("tab_id") val tabId: Int = 0,
    @SerialName("drive_addr") val driveAddr: String = "",
    val name: String = "",
    val gen: Int = 1,
    val writable: Boolean = false,
    val aml: String = "",
    @SerialName("wasm_bytes") val wasmBytes: Int = 0,
    @SerialName("compile_ms") val compileMs: Int = 0,
    @SerialName("can_go_back") val canGoBack: Boolean = false,
    @SerialName("can_go_forward") val canGoForward: Boolean = false,
)

@Serializable
data class RemoteChatMessage(
    val role: String = "",
    val body: String = "",
    val meta: String = "",
    @SerialName("is_user") val isUser: Boolean = false,
    @SerialName("is_error") val isError: Boolean = false,
)

@Serializable
data class RemoteHostStatePayload(
    val tabs: List<RemoteTabInfo> = emptyList(),
    @SerialName("active_tab") val activeTab: RemoteActiveTab? = null,
    val chat: List<RemoteChatMessage> = emptyList(),
    @SerialName("ai_status") val aiStatus: String = "",
    @SerialName("i2p_status") val i2pStatus: String = "",
    val banner: String = "",
    val telemetry: String = "",
)

@Serializable
data class RemoteRpcResponseEnvelope(
    val id: String = "",
    val ok: Boolean = false,
    val result: JsonElement? = null,
    val error: String? = null,
)

@Serializable
data class ShortCodeRendezvousEnvelope(
    val v: Int = 1,
    val pk: String = "",
    val relay: String = "",
    val secret: String = "",
    val name: String = "Alien Host",
    val exp: Long = 0L,
)

class CryptoException(message: String) : Exception(message)

/**
 * Pure Kotlin NIP-44 v2 + NIP-01 + BIP-340 Schnorr + 8-char pairing code envelope.
 * Bit-for-bit interoperable with Desktop C# `NostrCrypto.cs`.
 */
@OptIn(ExperimentalEncodingApi::class)
object Nip44Crypto {
    private val NIP44_SALT = "nip44-v2".encodeToByteArray()

    fun generatePrivateKey(): ByteArray {
        while (true) {
            val sk = PlatformCrypto.randomBytes(32)
            // Reject all-zero key (curve order check is also enforced inside PlatformCrypto)
            if (sk.any { it != 0.toByte() }) {
                try {
                    PlatformCrypto.getXOnlyPublicKey(sk)
                    return sk
                } catch (_: Throwable) {
                    // retry
                }
            }
        }
    }

    fun getXOnlyPublicKeyHex(privKey32: ByteArray): String =
        PlatformCrypto.getXOnlyPublicKey(privKey32).toHexLower()

    fun computeConversationKey(privKey32: ByteArray, peerXOnlyPub32: ByteArray): ByteArray {
        val sharedX = PlatformCrypto.ecdhSharedX(privKey32, peerXOnlyPub32)
        return hkdfExtract(NIP44_SALT, sharedX)
    }

    fun calcPaddedLen(unpaddedLen: Int): Int {
        if (unpaddedLen <= 0 || unpaddedLen > 65535) {
            throw CryptoException("NIP-44 plaintext length out of range: $unpaddedLen")
        }
        if (unpaddedLen <= 32) return 32
        var nextPower = 1
        var v = unpaddedLen - 1
        while (v > 0) {
            nextPower = nextPower shl 1
            v = v ushr 1
        }
        val chunk = if (nextPower <= 256) 32 else nextPower / 8
        return chunk * (((unpaddedLen - 1) / chunk) + 1)
    }

    fun encrypt(plaintext: String, conversationKey32: ByteArray, nonceOverride: ByteArray? = null): String {
        val pt = plaintext.encodeToByteArray()
        if (pt.isEmpty() || pt.size > 65535) {
            throw CryptoException("NIP-44 plaintext length out of range.")
        }
        val nonce = nonceOverride ?: PlatformCrypto.randomBytes(32)
        if (nonce.size != 32) throw CryptoException("NIP-44 nonce must be 32 bytes.")

        val okm = hkdfExpand(conversationKey32, nonce, 76)
        val chachaKey = okm.copyOfRange(0, 32)
        val chachaNonce = okm.copyOfRange(32, 44)
        val hmacKey = okm.copyOfRange(44, 76)

        val paddedLen = calcPaddedLen(pt.size)
        val padded = ByteArray(2 + paddedLen)
        padded[0] = ((pt.size ushr 8) and 0xFF).toByte()
        padded[1] = (pt.size and 0xFF).toByte()
        pt.copyInto(padded, destinationOffset = 2)

        val ciphertext = PlatformCrypto.chaCha20Ietf(chachaKey, chachaNonce, padded)
        val macInput = ByteArray(32 + ciphertext.size)
        nonce.copyInto(macInput, 0)
        ciphertext.copyInto(macInput, 32)
        val mac = PlatformCrypto.hmacSha256(hmacKey, macInput)

        val out = ByteArray(1 + 32 + ciphertext.size + 32)
        out[0] = 2
        nonce.copyInto(out, 1)
        ciphertext.copyInto(out, 33)
        mac.copyInto(out, 33 + ciphertext.size)
        return Base64.encode(out)
    }

    fun decrypt(payloadBase64: String, conversationKey32: ByteArray): String {
        if (payloadBase64.isEmpty() || payloadBase64.startsWith('#')) {
            throw CryptoException("Unsupported NIP-44 payload.")
        }
        val raw = try {
            Base64.decode(payloadBase64)
        } catch (e: Throwable) {
            throw CryptoException("Invalid NIP-44 base64: ${e.message}")
        }
        if (raw.size < 99 || raw.size > 65603) {
            throw CryptoException("Invalid NIP-44 payload length: ${raw.size}")
        }
        if (raw[0].toInt() != 2) {
            throw CryptoException("Unsupported NIP-44 version: ${raw[0].toInt() and 0xFF}")
        }

        val nonce = raw.copyOfRange(1, 33)
        val ctLen = raw.size - 1 - 32 - 32
        val ciphertext = raw.copyOfRange(33, 33 + ctLen)
        val mac = raw.copyOfRange(raw.size - 32, raw.size)

        val okm = hkdfExpand(conversationKey32, nonce, 76)
        val chachaKey = okm.copyOfRange(0, 32)
        val chachaNonce = okm.copyOfRange(32, 44)
        val hmacKey = okm.copyOfRange(44, 76)

        val macInput = ByteArray(32 + ctLen)
        nonce.copyInto(macInput, 0)
        ciphertext.copyInto(macInput, 32)
        val expectedMac = PlatformCrypto.hmacSha256(hmacKey, macInput)
        if (!constantTimeEquals(mac, expectedMac)) {
            throw CryptoException("NIP-44 MAC verification failed.")
        }

        val padded = PlatformCrypto.chaCha20Ietf(chachaKey, chachaNonce, ciphertext)
        if (padded.size < 2) throw CryptoException("Truncated NIP-44 plaintext.")
        val unpaddedLen = ((padded[0].toInt() and 0xFF) shl 8) or (padded[1].toInt() and 0xFF)
        if (unpaddedLen == 0 || unpaddedLen > 65535 || padded.size != 2 + calcPaddedLen(unpaddedLen)) {
            throw CryptoException("Invalid NIP-44 padding length.")
        }
        return padded.copyOfRange(2, 2 + unpaddedLen).decodeToString()
    }

    fun normalizePairingCode(rawCode: String): String =
        rawCode.trim().uppercase().replace("-", "").replace(" ", "")

    fun computePairingCodeTopicTag(code: String): String {
        val norm = normalizePairingCode(code)
        return PlatformCrypto.sha256("alien-pair-v1:$norm".encodeToByteArray()).toHexLower()
    }

    fun encryptWithPairingCode(plaintextJson: String, code: String): String {
        val norm = normalizePairingCode(code)
        val key = hkdfExtract("alien-pair-code-v1".encodeToByteArray(), norm.encodeToByteArray())
        return encrypt(plaintextJson, key)
    }

    fun decryptWithPairingCode(payloadBase64: String, code: String): String {
        val norm = normalizePairingCode(code)
        val key = hkdfExtract("alien-pair-code-v1".encodeToByteArray(), norm.encodeToByteArray())
        return decrypt(payloadBase64, key)
    }

    fun computeEventIdBytes(
        pubKeyHex: String,
        createdAt: Long,
        kind: Int,
        tags: List<List<String>>,
        content: String,
    ): ByteArray {
        val canonical = buildJsonArray {
            add(JsonPrimitive(0))
            add(JsonPrimitive(pubKeyHex.lowercase()))
            add(JsonPrimitive(createdAt))
            add(JsonPrimitive(kind))
            add(
                buildJsonArray {
                    for (t in tags) {
                        add(buildJsonArray { for (item in t) add(JsonPrimitive(item)) })
                    }
                }
            )
            add(JsonPrimitive(content))
        }.toString()
        return PlatformCrypto.sha256(canonical.encodeToByteArray())
    }

    fun createSignedEvent(
        privKey32: ByteArray,
        kind: Int,
        tags: List<List<String>>,
        content: String,
        createdAt: Long? = null,
    ): NostrEvent {
        val pubHex = getXOnlyPublicKeyHex(privKey32)
        val ts = createdAt ?: PlatformCrypto.currentEpochSeconds()
        val idBytes = computeEventIdBytes(pubHex, ts, kind, tags, content)
        val sigBytes = PlatformCrypto.schnorrSign(idBytes, privKey32, PlatformCrypto.randomBytes(32))
        return NostrEvent(
            id = idBytes.toHexLower(),
            pubkey = pubHex,
            createdAt = ts,
            kind = kind,
            tags = tags,
            content = content,
            sig = sigBytes.toHexLower(),
        )
    }

    fun verifyEvent(ev: NostrEvent): Boolean {
        if (ev.id.length != 64 || ev.pubkey.length != 64 || ev.sig.length != 128) return false
        return try {
            val expectedId = computeEventIdBytes(ev.pubkey, ev.createdAt, ev.kind, ev.tags, ev.content)
            val idBytes = ev.id.hexToBytes()
            if (!constantTimeEquals(expectedId, idBytes)) return false
            PlatformCrypto.schnorrVerify(idBytes, ev.pubkey.hexToBytes(), ev.sig.hexToBytes())
        } catch (_: Throwable) {
            false
        }
    }

    fun hkdfExtract(salt: ByteArray, ikm: ByteArray): ByteArray =
        PlatformCrypto.hmacSha256(salt, ikm)

    fun hkdfExpand(prk: ByteArray, info: ByteArray, length: Int): ByteArray {
        val out = ByteArray(length)
        var t = ByteArray(0)
        var offset = 0
        var counter = 1
        while (offset < length) {
            val input = ByteArray(t.size + info.size + 1)
            t.copyInto(input, 0)
            info.copyInto(input, t.size)
            input[t.size + info.size] = counter.toByte()
            t = PlatformCrypto.hmacSha256(prk, input)
            val toCopy = minOf(t.size, length - offset)
            t.copyInto(out, offset, 0, toCopy)
            offset += toCopy
            counter++
        }
        return out
    }

    fun constantTimeEquals(a: ByteArray, b: ByteArray): Boolean {
        if (a.size != b.size) return false
        var diff = 0
        for (i in a.indices) {
            diff = diff or ((a[i].toInt() and 0xFF) xor (b[i].toInt() and 0xFF))
        }
        return diff == 0
    }
}

fun ByteArray.toHexLower(): String {
    val hexChars = "0123456789abcdef"
    val out = CharArray(size * 2)
    for (i in indices) {
        val v = this[i].toInt() and 0xFF
        out[i * 2] = hexChars[v ushr 4]
        out[i * 2 + 1] = hexChars[v and 0x0F]
    }
    return out.concatToString()
}

fun String.hexToBytes(): ByteArray {
    if (length % 2 != 0) throw CryptoException("Odd hex string length.")
    val out = ByteArray(length / 2)
    for (i in out.indices) {
        val hi = digitHex(this[i * 2])
        val lo = digitHex(this[i * 2 + 1])
        out[i] = ((hi shl 4) or lo).toByte()
    }
    return out
}

private fun digitHex(c: Char): Int = when (c) {
    in '0'..'9' -> c - '0'
    in 'a'..'f' -> c - 'a' + 10
    in 'A'..'F' -> c - 'A' + 10
    else -> throw CryptoException("Invalid hex char: '$c'")
}
