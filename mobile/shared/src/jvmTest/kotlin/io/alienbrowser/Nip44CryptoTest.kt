package io.alienbrowser

import io.alienbrowser.nostr.CryptoException
import io.alienbrowser.nostr.Nip44Crypto
import io.alienbrowser.nostr.PairingUriParser
import io.alienbrowser.nostr.PlatformCrypto
import io.alienbrowser.nostr.hexToBytes
import io.alienbrowser.nostr.toHexLower
import kotlin.io.encoding.Base64
import kotlin.io.encoding.ExperimentalEncodingApi
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

@OptIn(ExperimentalEncodingApi::class)
class Nip44CryptoTest {
    @Test
    fun officialNip44v2Vectors_MatchCSharpAndPythonBitForBit() {
        val sec1 = "0000000000000000000000000000000000000000000000000000000000000001".hexToBytes()
        val sec2 = "0000000000000000000000000000000000000000000000000000000000000002".hexToBytes()
        val pub1 = PlatformCrypto.getXOnlyPublicKey(sec1)
        val pub2 = PlatformCrypto.getXOnlyPublicKey(sec2)

        val conv12 = Nip44Crypto.computeConversationKey(sec1, pub2)
        val conv21 = Nip44Crypto.computeConversationKey(sec2, pub1)
        assertEquals(conv12.toHexLower(), conv21.toHexLower())
        assertEquals("c41c775356fd92eadc63ff5a0dc1da211b268cbea22316767095b2871ea1412d", conv12.toHexLower())

        val nonce1 = "0000000000000000000000000000000000000000000000000000000000000001".hexToBytes()
        val payload1 = Nip44Crypto.encrypt("a", conv12, nonce1)
        assertEquals(
            "AgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABee0G5VSK0/9YypIObAtDKfYEAjD35uVkHyB0F4DwrcNaCXlCWZKaArsGrY6M9wnuTMxWfp1RTN9Xga8no+kF5Vsb",
            payload1
        )
        assertEquals("a", Nip44Crypto.decrypt(payload1, conv21))

        val nonce2 = "0000000000000000000000000000000000000000000000000000000000000002".hexToBytes()
        val pt33 = "A".repeat(33)
        val payload2 = Nip44Crypto.encrypt(pt33, conv12, nonce2)
        assertEquals(
            "AgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACG5R7XcV08Bpjv4KXSaGudESAlmQEdUVxq7AuSTcvAnz+eQ0XdN4G60aIWmTRhAvQtGJb1C+xXadZ1qbCmSGOE7zGUPqMWit8/+7MkAaKssXE0UN0XGGgGdkAuhE66Ja8YzA=",
            payload2
        )
        assertEquals(pt33, Nip44Crypto.decrypt(payload2, conv21))

        // Tampered MAC MUST fail closed
        val raw = Base64.decode(payload1)
        raw[raw.lastIndex] = (raw[raw.lastIndex].toInt() xor 0xFF).toByte()
        assertFailsWith<CryptoException> { Nip44Crypto.decrypt(Base64.encode(raw), conv21) }
    }

    @Test
    fun bip340EventSignVerify_AndShortCodeEnvelope_WorkAndRejectTamper() {
        val sk = Nip44Crypto.generatePrivateKey()
        val ev = Nip44Crypto.createSignedEvent(sk, 24133, listOf(listOf("p", Nip44Crypto.getXOnlyPublicKeyHex(sk))), "hello-nostr")
        assertTrue(Nip44Crypto.verifyEvent(ev))
        assertFalse(Nip44Crypto.verifyEvent(ev.copy(content = "tampered")))

        val enc = Nip44Crypto.encryptWithPairingCode("{\"pk\":\"abc\",\"secret\":\"xyz\"}", "K7M9-P2QX")
        assertEquals("{\"pk\":\"abc\",\"secret\":\"xyz\"}", Nip44Crypto.decryptWithPairingCode(enc, "k7m9p2qx"))
        assertFailsWith<CryptoException> { Nip44Crypto.decryptWithPairingCode(enc, "WRONG-CODE") }
    }

    @Test
    fun pairingUriParser_AcceptsValidAndRejectsClearnetOrInvalid() {
        val uri = "alien://pair?v=1&pk=79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798" +
            "&relay=wss%3A%2F%2Frelay.damus.io&secret=deadbeef0123456789abcdef&name=Homelab%20Box"
        val parsed = PairingUriParser.parse(uri)
        assertEquals("wss://relay.damus.io", parsed.relayUrl)
        assertEquals("Homelab Box", parsed.hostName)
        assertTrue(PairingUriParser.isValidShortCode("K7M9-P2QX"))
        assertFalse(PairingUriParser.isValidShortCode("123"))

        assertFailsWith<IllegalArgumentException> {
            PairingUriParser.parse("alien://pair?v=1&pk=79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798&relay=ws%3A%2F%2Fevil.com&secret=deadbeef0123456789abcdef")
        }
    }
}
