package io.alienbrowser

import io.alienbrowser.aml.AmlParser
import io.alienbrowser.nostr.Nip44Crypto
import io.alienbrowser.nostr.NostrBridgeClient
import io.alienbrowser.nostr.NostrEvent
import io.alienbrowser.nostr.NostrRpcException
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import java.io.BufferedReader
import java.io.File
import java.io.InputStream
import java.io.InputStreamReader
import java.io.OutputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.MessageDigest
import java.util.Base64
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

/**
 * LIVE CROSS-STACK E2E TEST:
 * Spawns the REAL compiled C# `AlienBeaker.Desktop --server` talking to an in-process RFC-6455 loopback Nostr relay
 * and drives it end-to-end from the Kotlin `NostrBridgeClient` (BIP-340 + NIP-44 v2 + AML parser).
 */
class CrossStackDesktopE2ETest {
    @Test
    fun liveCrossStack_CSharpHeadlessServer_To_KotlinNostrClient_ShortCodePair_WasmClick_Fork_AndClearnetShield() = runBlocking {
        val repoRoot = findRepoRoot()
        val desktopDll = File(repoRoot, "desktop/AlienBeaker.Desktop/bin/Debug/net8.0/AlienBeaker.Desktop.dll")
        assertTrue(desktopDll.exists(), "Build desktop first: missing ${desktopDll.absolutePath}")

        val relay = LoopbackNostrRelay()
        relay.start()
        val tmpCfg = File.createTempFile("alien_cross_stack_", ".json")
        tmpCfg.delete() // let server generate fresh keypair

        var proc: Process? = null
        try {
            val pb = ProcessBuilder(
                "dotnet", desktopDll.absolutePath,
                "--server",
                "--relay", relay.wsUrl,
                "--no-fallback",
                "--name", "CrossStack-Linux-Host",
                "--config", tmpCfg.absolutePath,
            )
            pb.directory(repoRoot)
            pb.redirectErrorStream(true)
            proc = pb.start()

            val reader = BufferedReader(InputStreamReader(proc.inputStream))
            var shortCode: String? = null
            var pairUri: String? = null
            val logs = StringBuilder()
            val deadline = System.currentTimeMillis() + 20_000L

            while (System.currentTimeMillis() < deadline && (shortCode == null || pairUri == null)) {
                val line = reader.readLine() ?: break
                logs.appendLine(line)
                if (line.contains("Pairing Code (15m)")) {
                    shortCode = line.substringAfter(":").trim()
                } else if (line.contains("Pairing URI")) {
                    pairUri = line.substringAfter(":").trim()
                }
            }
            assertTrue(shortCode != null && pairUri != null, "Server did not emit pairing info:\n$logs")

            // Drain remaining server stdout asynchronously so pipe never blocks
            val drainThread = Thread {
                try { while (reader.readLine() != null) {} } catch (_: Throwable) {}
            }.apply { isDaemon = true; start() }

            // 1. Rogue unpaired Kotlin phone MUST be rejected fail-closed by C# host!
            val rogueClient = NostrBridgeClient(Nip44Crypto.generatePrivateKey(), "Rogue-Kotlin")
            val parsedHost = io.alienbrowser.nostr.PairingUriParser.parse(pairUri!!)
            val rogueHostProfile = io.alienbrowser.nostr.PairedHostProfile(
                parsedHost.hostPubKeyHex, relay.wsUrl, parsedHost.hostName
            )
            val rogueResp = rogueClient.callRawRpc(rogueHostProfile, "remote/list_tabs", buildJsonObject {})
            assertEquals(false, rogueResp.ok)
            assertEquals("ERR_UNPAIRED_DEVICE", rogueResp.error)

            // 2. Real Kotlin phone pairs via 8-char short code (decrypting C#'s kind:30078 + NIP-44 pair_hello!)
            val mobileClient = NostrBridgeClient(Nip44Crypto.generatePrivateKey(), "Pixel-9-CrossStack")
            val paired = mobileClient.pairByShortCode(shortCode!!, listOf(relay.wsUrl))
            assertEquals("CrossStack-Linux-Host", paired.host.hostName)
            val welcomeTab = paired.initialState.activeTab!!
            assertTrue(welcomeTab.driveAddr.endsWith(".b32.i2p"))
            val welcomeDoc = AmlParser.parse(welcomeTab.aml)
            assertTrue(welcomeTab.aml.contains("Welcome to Alien Browser"))
            assertEquals("page", welcomeDoc.root.tag)

            // 3. Replaying the burned secret via QR URI from rogue phone MUST fail closed!
            assertFailsWith<NostrRpcException> {
                rogueClient.pairByUri(pairUri)
            }

            // 4. Kotlin clicks interactive WASM button on Welcome app -> C# executes real Alien .wasm sandbox!
            val clicked = mobileClient.callStateRpc(
                paired.host,
                "remote/dispatch_event",
                buildJsonObject { put("event", "btn:How Privacy Works") },
            )
            assertTrue(clicked.activeTab!!.aml.contains("PRIVACY & SECURITY"))
            AmlParser.parse(clicked.activeTab.aml)

            // 5. Clearnet URL blocked fail-closed by C# host!
            val clearnetErr = assertFailsWith<NostrRpcException> {
                mobileClient.callStateRpc(
                    paired.host,
                    "remote/open_drive",
                    buildJsonObject { put("drive_addr", "https://google.com") },
                )
            }
            assertTrue(clearnetErr.message.orEmpty().contains("ERR_CLEARNET_DENIED"))

            // 6. Kotlin forks Welcome & runs Quick Starter -> C# compiles real wasm32 & returns Dark I2P Chat!
            val forked = mobileClient.callStateRpc(
                paired.host,
                "remote/fork_drive",
                buildJsonObject { put("name", "mobile_chat") },
            )
            assertTrue(forked.activeTab!!.writable)

            val built = mobileClient.callStateRpc(
                paired.host,
                "remote/quick_starter",
                buildJsonObject { put("prompt", "Build a dark theme encrypted i2p chat") },
                timeoutMs = 30_000L,
            )
            assertTrue(built.activeTab!!.aml.contains("CAP-I2P-MSG"))
            val builtDoc = AmlParser.parse(built.activeTab.aml)
            assertEquals("page", builtDoc.root.tag)

            // 7. Kotlin opens a new tab on host -> verify 3 tabs active!
            val withNewTab = mobileClient.callStateRpc(paired.host, "remote/new_tab")
            assertTrue(withNewTab.tabs.size >= 3)
            println("[PASS] Cross-stack C# --server <-> Kotlin NIP-44 + BIP-340 + WASM + AML E2E verified!")
            drainThread.interrupt()
        } finally {
            proc?.destroyForcibly()
            relay.close()
            tmpCfg.delete()
        }
    }

    private fun findRepoRoot(): File {
        var dir: File? = File(System.getProperty("user.dir")).canonicalFile
        while (dir != null) {
            if (File(dir, "desktop/AlienBeaker.sln").exists()) return dir
            dir = dir.parentFile
        }
        error("Could not locate repo root from ${System.getProperty("user.dir")}")
    }
}

/**
 * Minimal pure-JVM RFC-6455 loopback Nostr relay (supports NIP-01 REQ/EVENT + kind:30078 replaceable events).
 */
private class LoopbackNostrRelay : AutoCloseable {
    private val json = Json { ignoreUnknownKeys = true }
    private val pool = Executors.newCachedThreadPool()
    private val clients = CopyOnWriteArrayList<ClientConn>()
    private val replaceable = ConcurrentHashMap<String, NostrEvent>()
    private lateinit var server: ServerSocket
    @Volatile private var running = false

    val wsUrl: String get() = "ws://127.0.0.1:${server.localPort}/"

    private class ClientConn(
        val socket: Socket,
        val out: OutputStream,
        val subs: ConcurrentHashMap<String, JsonObject> = ConcurrentHashMap(),
    ) {
        @Synchronized
        fun sendText(text: String) {
            val bytes = text.toByteArray(Charsets.UTF_8)
            out.write(0x81)
            when {
                bytes.size < 126 -> out.write(bytes.size)
                bytes.size <= 65535 -> {
                    out.write(126)
                    out.write((bytes.size ushr 8) and 0xFF)
                    out.write(bytes.size and 0xFF)
                }
                else -> {
                    out.write(127)
                    val len = bytes.size.toLong()
                    for (shift in 56 downTo 0 step 8) out.write(((len ushr shift) and 0xFF).toInt())
                }
            }
            out.write(bytes)
            out.flush()
        }
    }

    fun start() {
        server = ServerSocket(0, 32, InetAddress.getByName("127.0.0.1"))
        running = true
        pool.execute {
            while (running) {
                try {
                    val sock = server.accept()
                    pool.execute { handleClient(sock) }
                } catch (_: Throwable) {
                    break
                }
            }
        }
    }

    private fun handleClient(sock: Socket) {
        var conn: ClientConn? = null
        try {
            val inp = sock.getInputStream()
            val out = sock.getOutputStream()
            val headers = readHttpHeaders(inp)
            val wsKey = headers["sec-websocket-key"] ?: return
            val accept = Base64.getEncoder().encodeToString(
                MessageDigest.getInstance("SHA-1").digest((wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").toByteArray())
            )
            val resp = "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: $accept\r\n\r\n"
            out.write(resp.toByteArray(Charsets.US_ASCII))
            out.flush()

            conn = ClientConn(sock, out)
            clients.add(conn)

            while (running && !sock.isClosed) {
                val frame = readWsTextFrame(inp) ?: break
                val arr = json.parseToJsonElement(frame).jsonArray
                val verb = arr[0].jsonPrimitive.content
                if (verb == "REQ") {
                    val subId = arr[1].jsonPrimitive.content
                    val filter = arr[2].jsonObject
                    conn.subs[subId] = filter
                    for (ev in replaceable.values) {
                        if (matches(ev, filter)) {
                            conn.sendText("""["EVENT",${json.encodeToString(subId)},${json.encodeToString(ev)}]""")
                        }
                    }
                    conn.sendText("""["EOSE",${json.encodeToString(subId)}]""")
                } else if (verb == "EVENT") {
                    val ev = json.decodeFromString<NostrEvent>(arr[1].toString())
                    if (ev.kind == 30078) {
                        val d = ev.tags.firstOrNull { it.size >= 2 && it[0] == "d" }?.get(1) ?: ""
                        replaceable["${ev.pubkey}:$d"] = ev
                    }
                    conn.sendText("""["OK",${json.encodeToString(ev.id)},true,""]""")
                    for (c in clients) {
                        for ((sid, f) in c.subs) {
                            if (matches(ev, f)) {
                                try {
                                    c.sendText("""["EVENT",${json.encodeToString(sid)},${json.encodeToString(ev)}]""")
                                } catch (_: Throwable) {}
                            }
                        }
                    }
                }
            }
        } catch (_: Throwable) {
        } finally {
            conn?.let { clients.remove(it) }
            try { sock.close() } catch (_: Throwable) {}
        }
    }

    private fun matches(ev: NostrEvent, filter: JsonObject): Boolean {
        filter["kinds"]?.jsonArray?.let { ks ->
            if (ks.none { it.jsonPrimitive.content.toInt() == ev.kind }) return false
        }
        filter["#p"]?.jsonArray?.let { ps ->
            val set = ps.map { it.jsonPrimitive.content.lowercase() }.toSet()
            if (ev.tags.none { it.size >= 2 && it[0] == "p" && it[1].lowercase() in set }) return false
        }
        filter["#d"]?.jsonArray?.let { ds ->
            val set = ds.map { it.jsonPrimitive.content.lowercase() }.toSet()
            if (ev.tags.none { it.size >= 2 && it[0] == "d" && it[1].lowercase() in set }) return false
        }
        return true
    }

    private fun readHttpHeaders(inp: InputStream): Map<String, String> {
        val map = LinkedHashMap<String, String>()
        val sb = StringBuilder()
        while (true) {
            val b = inp.read()
            if (b < 0) break
            sb.append(b.toChar())
            if (sb.endsWith("\r\n\r\n")) break
        }
        for (line in sb.toString().split("\r\n").drop(1)) {
            val idx = line.indexOf(':')
            if (idx > 0) map[line.substring(0, idx).trim().lowercase()] = line.substring(idx + 1).trim()
        }
        return map
    }

    private fun readWsTextFrame(inp: InputStream): String? {
        val b0 = inp.read()
        if (b0 < 0) return null
        val opcode = b0 and 0x0F
        val b1 = inp.read()
        if (b1 < 0) return null
        val masked = (b1 and 0x80) != 0
        var len = (b1 and 0x7F).toLong()
        if (len == 126L) {
            len = ((inp.read().toLong() shl 8) or inp.read().toLong())
        } else if (len == 127L) {
            len = 0L
            repeat(8) { len = (len shl 8) or (inp.read().toLong() and 0xFF) }
        }
        val mask = if (masked) ByteArray(4) { inp.read().toByte() } else null
        val payload = ByteArray(len.toInt())
        var off = 0
        while (off < payload.size) {
            val n = inp.read(payload, off, payload.size - off)
            if (n < 0) return null
            off += n
        }
        if (mask != null) {
            for (i in payload.indices) payload[i] = (payload[i].toInt() xor mask[i % 4].toInt()).toByte()
        }
        if (opcode == 0x8) return null
        return payload.toString(Charsets.UTF_8)
    }

    override fun close() {
        running = false
        try { server.close() } catch (_: Throwable) {}
        for (c in clients) try { c.socket.close() } catch (_: Throwable) {}
        pool.shutdownNow()
    }
}
