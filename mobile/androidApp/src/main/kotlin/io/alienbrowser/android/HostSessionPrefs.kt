package io.alienbrowser.android

import android.content.Context
import io.alienbrowser.nostr.Nip44Crypto
import io.alienbrowser.nostr.PairedHostProfile
import io.alienbrowser.nostr.hexToBytes
import io.alienbrowser.nostr.toHexLower

class HostSessionPrefs(context: Context) {
    private val prefs = context.getSharedPreferences("alien_browser_nostr_v1", Context.MODE_PRIVATE)

    fun loadOrCreatePrivateKey(): ByteArray {
        val hex = prefs.getString("client_privkey_hex", null)
        if (hex != null && hex.length == 64) {
            return try {
                hex.hexToBytes()
            } catch (_: Throwable) {
                createAndStoreKey()
            }
        }
        return createAndStoreKey()
    }

    private fun createAndStoreKey(): ByteArray {
        val sk = Nip44Crypto.generatePrivateKey()
        prefs.edit().putString("client_privkey_hex", sk.toHexLower()).apply()
        return sk
    }

    fun loadPairedHost(): PairedHostProfile? {
        val pk = prefs.getString("host_pk", null) ?: return null
        val relay = prefs.getString("host_relay", null) ?: return null
        val name = prefs.getString("host_name", "Alien Host") ?: "Alien Host"
        if (pk.length != 64 || relay.isBlank()) return null
        return PairedHostProfile(pk, relay, name)
    }

    fun savePairedHost(host: PairedHostProfile?) {
        prefs.edit().apply {
            if (host == null) {
                remove("host_pk")
                remove("host_relay")
                remove("host_name")
            } else {
                putString("host_pk", host.hostPubKeyHex)
                putString("host_relay", host.relayUrl)
                putString("host_name", host.hostName)
            }
        }.apply()
    }
}
