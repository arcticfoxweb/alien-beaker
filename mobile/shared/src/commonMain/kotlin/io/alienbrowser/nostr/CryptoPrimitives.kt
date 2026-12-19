package io.alienbrowser.nostr

import io.ktor.client.HttpClient

/**
 * Platform-backed cryptographic primitives (secp256k1 BIP-340 + ECDH, ChaCha20-IETF, SHA-256, HMAC-SHA256).
 * Android/JVM uses audited BouncyCastle `bcprov-jdk18on` (mirroring Desktop C# BouncyCastle).
 * iOS bridges to native secp256k1 / CryptoKit.
 */
expect object PlatformCrypto {
    fun randomBytes(count: Int): ByteArray
    fun sha256(data: ByteArray): ByteArray
    fun hmacSha256(key: ByteArray, data: ByteArray): ByteArray
    fun chaCha20Ietf(key32: ByteArray, nonce12: ByteArray, input: ByteArray): ByteArray
    fun getXOnlyPublicKey(privKey32: ByteArray): ByteArray
    fun ecdhSharedX(privKey32: ByteArray, peerXOnlyPub32: ByteArray): ByteArray
    fun schnorrSign(msg32: ByteArray, privKey32: ByteArray, auxRand32: ByteArray): ByteArray
    fun schnorrVerify(msg32: ByteArray, xOnlyPub32: ByteArray, sig64: ByteArray): Boolean
    fun currentEpochSeconds(): Long
    fun createWebSocketClient(): HttpClient
}
