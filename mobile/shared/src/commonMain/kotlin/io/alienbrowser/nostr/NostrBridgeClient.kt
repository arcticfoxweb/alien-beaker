package io.alienbrowser.nostr

import io.ktor.client.plugins.websocket.webSocket
import io.ktor.websocket.Frame
import io.ktor.websocket.readText
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.decodeFromJsonElement
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray

data class PairResult(
    val host: PairedHostProfile,
    val initialState: RemoteHostStatePayload,
)

class NostrRpcException(message: String) : Exception(message)

/**
 * NIP-44 v2 E2E-encrypted Nostr WebSocket RPC client for Alien Browser Mobile.
 * Talks exclusively to user-chosen Nostr relay(s); zero direct clearnet to guest apps,
 * zero WASM execution on device.
 */
class NostrBridgeClient(
    private val clientPrivKey32: ByteArray,
    private val deviceName: String = "Alien Mobile",
) {
    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    val clientPubKeyHex: String = Nip44Crypto.getXOnlyPublicKeyHex(clientPrivKey32)

    private var reqSeq = 0L

    private fun nextReqId(): String = "mob-${PlatformCrypto.currentEpochSeconds()}-${++reqSeq}"

    suspend fun pairByUri(rawUri: String, timeoutMs: Long = 15_000L): PairResult {
        val parsed = PairingUriParser.parse(rawUri)
        val host = PairedHostProfile(parsed.hostPubKeyHex, parsed.relayUrl, parsed.hostName)
        return executePairHello(host, parsed.secret, timeoutMs)
    }

    suspend fun pairByShortCode(
        code: String,
        relays: List<String> = PairingUriParser.DEFAULT_RELAYS,
        timeoutMs: Long = 15_000L,
    ): PairResult {
        if (!PairingUriParser.isValidShortCode(code)) {
            throw NostrRpcException("Pairing code must be 8 characters (e.g. K7M9-P2QX).")
        }
        val allowedRelays = relays.map { it.trim() }.filter { PairingUriParser.isAllowedRelayUrl(it) }
        if (allowedRelays.isEmpty()) {
            throw NostrRpcException("Provide at least one valid wss:// Nostr relay.")
        }

        val topicTag = Nip44Crypto.computePairingCodeTopicTag(code)
        var lastError: Throwable? = null

        for (relay in allowedRelays) {
            try {
                val env = fetchRendezvousEnvelope(relay, topicTag, code, timeoutMs)
                if (env != null) {
                    val targetRelay = if (PairingUriParser.isAllowedRelayUrl(env.relay)) env.relay else relay
                    val host = PairedHostProfile(env.pk.lowercase(), targetRelay, env.name.ifBlank { "Alien Host" })
                    return executePairHello(host, env.secret, timeoutMs)
                }
            } catch (t: Throwable) {
                lastError = t
            }
        }
        throw NostrRpcException(
            lastError?.message
                ?: "Pairing code not found on relay(s) — check the code or click NEW CODE on Desktop."
        )
    }

    suspend fun callStateRpc(
        host: PairedHostProfile,
        method: String,
        params: JsonObject = buildJsonObject {},
        timeoutMs: Long = 35_000L,
    ): RemoteHostStatePayload {
        val resp = callRawRpc(host, method, params, timeoutMs)
        if (!resp.ok) {
            throw NostrRpcException(resp.error ?: "Host rejected $method")
        }
        val resultEl = resp.result
            ?: throw NostrRpcException("Empty state response for $method")
        return json.decodeFromJsonElement<RemoteHostStatePayload>(resultEl)
    }

    suspend fun ping(host: PairedHostProfile, timeoutMs: Long = 10_000L): JsonObject {
        val resp = callRawRpc(host, "remote/ping", buildJsonObject {}, timeoutMs)
        if (!resp.ok) throw NostrRpcException(resp.error ?: "Ping failed")
        return resp.result?.jsonObject ?: buildJsonObject {}
    }

    suspend fun callRawRpc(
        host: PairedHostProfile,
        method: String,
        params: JsonObject,
        timeoutMs: Long = 20_000L,
    ): RemoteRpcResponseEnvelope {
        if (!PairingUriParser.isAllowedRelayUrl(host.relayUrl)) {
            throw NostrRpcException("Disallowed relay URL: ${host.relayUrl}")
        }
        val reqId = nextReqId()
        val convKey = Nip44Crypto.computeConversationKey(clientPrivKey32, host.hostPubKeyHex.hexToBytes())
        val rpcJson = buildJsonObject {
            put("id", reqId)
            put("method", method)
            put("params", params)
        }.toString()

        val encrypted = Nip44Crypto.encrypt(rpcJson, convKey)
        val ev = Nip44Crypto.createSignedEvent(
            privKey32 = clientPrivKey32,
            kind = 24133,
            tags = listOf(listOf("p", host.hostPubKeyHex.lowercase())),
            content = encrypted,
        )

        val http = PlatformCrypto.createWebSocketClient()
        try {
            return withTimeout(timeoutMs) {
                var reply: RemoteRpcResponseEnvelope? = null
                http.webSocket(urlString = host.relayUrl) {
                    val subId = "s-$reqId"
                    val reqFrame = buildJsonArray {
                        add(JsonPrimitive("REQ"))
                        add(JsonPrimitive(subId))
                        add(
                            buildJsonObject {
                                putJsonArray("kinds") { add(JsonPrimitive(24133)) }
                                putJsonArray("#p") { add(JsonPrimitive(clientPubKeyHex)) }
                            }
                        )
                    }.toString()
                    send(Frame.Text(reqFrame))

                    val evFrame = buildJsonArray {
                        add(JsonPrimitive("EVENT"))
                        add(json.parseToJsonElement(json.encodeToString(ev)))
                    }.toString()
                    send(Frame.Text(evFrame))

                    for (frame in incoming) {
                        if (frame !is Frame.Text) continue
                        val arr = try {
                            json.parseToJsonElement(frame.readText()).jsonArray
                        } catch (_: Throwable) {
                            continue
                        }
                        if (arr.size < 3 || arr[0].jsonPrimitive.content != "EVENT") continue
                        val respEv = try {
                            json.decodeFromJsonElement<NostrEvent>(arr[2])
                        } catch (_: Throwable) {
                            continue
                        }
                        if (!respEv.pubkey.equals(host.hostPubKeyHex, ignoreCase = true)) continue
                        if (!Nip44Crypto.verifyEvent(respEv)) continue

                        val plain = try {
                            Nip44Crypto.decrypt(respEv.content, convKey)
                        } catch (_: Throwable) {
                            continue
                        }
                        val env = try {
                            json.decodeFromString<RemoteRpcResponseEnvelope>(plain)
                        } catch (_: Throwable) {
                            continue
                        }
                        if (env.id == reqId || env.error == "ERR_DEVICE_REVOKED") {
                            reply = env
                            break
                        }
                    }
                }
                reply ?: throw NostrRpcException("Relay closed before host replied to $method.")
            }
        } finally {
            http.close()
        }
    }

    private suspend fun executePairHello(
        host: PairedHostProfile,
        secret: String,
        timeoutMs: Long,
    ): PairResult {
        val resp = callRawRpc(
            host = host,
            method = "pair_hello",
            params = buildJsonObject {
                put("secret", secret)
                put("device_name", deviceName)
            },
            timeoutMs = timeoutMs,
        )
        if (!resp.ok) {
            throw NostrRpcException(resp.error ?: "Pairing rejected by host.")
        }
        val resObj = resp.result?.jsonObject
            ?: throw NostrRpcException("Malformed pair_hello response.")
        val confirmedName = resObj["host_name"]?.jsonPrimitive?.content ?: host.hostName
        val initialEl = resObj["initial"]
            ?: throw NostrRpcException("Missing initial browser state from host.")
        val state = json.decodeFromJsonElement<RemoteHostStatePayload>(initialEl)
        return PairResult(
            host = host.copy(hostName = confirmedName),
            initialState = state,
        )
    }

    private suspend fun fetchRendezvousEnvelope(
        relayUrl: String,
        topicTag: String,
        code: String,
        timeoutMs: Long,
    ): ShortCodeRendezvousEnvelope? {
        val http = PlatformCrypto.createWebSocketClient()
        try {
            return withTimeout(timeoutMs) {
                var found: ShortCodeRendezvousEnvelope? = null
                http.webSocket(urlString = relayUrl) {
                    val subId = "rdv-${PlatformCrypto.currentEpochSeconds()}"
                    val reqFrame = buildJsonArray {
                        add(JsonPrimitive("REQ"))
                        add(JsonPrimitive(subId))
                        add(
                            buildJsonObject {
                                putJsonArray("kinds") { add(JsonPrimitive(30078)) }
                                putJsonArray("#d") { add(JsonPrimitive(topicTag)) }
                                put("limit", 4)
                            }
                        )
                    }.toString()
                    send(Frame.Text(reqFrame))

                    for (frame in incoming) {
                        if (frame !is Frame.Text) continue
                        val arr = try {
                            json.parseToJsonElement(frame.readText()).jsonArray
                        } catch (_: Throwable) {
                            continue
                        }
                        val verb = arr.firstOrNull()?.jsonPrimitive?.content ?: continue
                        if (verb == "EOSE") break
                        if (verb != "EVENT" || arr.size < 3) continue
                        val ev = try {
                            json.decodeFromJsonElement<NostrEvent>(arr[2])
                        } catch (_: Throwable) {
                            continue
                        }
                        if (ev.content.isBlank() || !Nip44Crypto.verifyEvent(ev)) continue
                        val plain = try {
                            Nip44Crypto.decryptWithPairingCode(ev.content, code)
                        } catch (_: Throwable) {
                            continue
                        }
                        val env = try {
                            json.decodeFromString<ShortCodeRendezvousEnvelope>(plain)
                        } catch (_: Throwable) {
                            continue
                        }
                        // Bind envelope host pubkey to signed Nostr event author pubkey!
                        if (!env.pk.equals(ev.pubkey, ignoreCase = true)) continue
                        found = env
                        break
                    }
                }
                found
            }
        } finally {
            http.close()
        }
    }
}
