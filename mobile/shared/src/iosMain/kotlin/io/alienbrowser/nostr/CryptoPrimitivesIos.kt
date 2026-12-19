package io.alienbrowser.nostr

import io.ktor.client.HttpClient
import io.ktor.client.engine.darwin.Darwin
import io.ktor.client.plugins.websocket.WebSockets
import platform.Foundation.NSDate
import platform.Foundation.timeIntervalSince1970

/**
 * Swift-injectable crypto backend for iOS (wired in `iosApp/AlienBrowserIOS/AlienBrowserApp.swift`
 * to Apple CryptoKit + `secp256k1.swift` so zero custom crypto is hand-rolled on iOS).
 */
interface IosNativeCryptoDelegate {
    fun randomBytes(count: Int): ByteArray
    fun sha256(data: ByteArray): ByteArray
    fun hmacSha256(key: ByteArray, data: ByteArray): ByteArray
    fun chaCha20Ietf(key32: ByteArray, nonce12: ByteArray, input: ByteArray): ByteArray
    fun getXOnlyPublicKey(privKey32: ByteArray): ByteArray
    fun ecdhSharedX(privKey32: ByteArray, peerXOnlyPub32: ByteArray): ByteArray
    fun schnorrSign(msg32: ByteArray, privKey32: ByteArray, auxRand32: ByteArray): ByteArray
    fun schnorrVerify(msg32: ByteArray, xOnlyPub32: ByteArray, sig64: ByteArray): Boolean
}

actual object PlatformCrypto {
    var nativeDelegate: IosNativeCryptoDelegate? = null

    private fun req(): IosNativeCryptoDelegate =
        nativeDelegate ?: throw CryptoException("iOS native CryptoKit/secp256k1 delegate not registered at app launch.")

    actual fun randomBytes(count: Int): ByteArray = req().randomBytes(count)
    actual fun sha256(data: ByteArray): ByteArray = req().sha256(data)
    actual fun hmacSha256(key: ByteArray, data: ByteArray): ByteArray = req().hmacSha256(key, data)
    actual fun chaCha20Ietf(key32: ByteArray, nonce12: ByteArray, input: ByteArray): ByteArray =
        req().chaCha20Ietf(key32, nonce12, input)
    actual fun getXOnlyPublicKey(privKey32: ByteArray): ByteArray = req().getXOnlyPublicKey(privKey32)
    actual fun ecdhSharedX(privKey32: ByteArray, peerXOnlyPub32: ByteArray): ByteArray =
        req().ecdhSharedX(privKey32, peerXOnlyPub32)
    actual fun schnorrSign(msg32: ByteArray, privKey32: ByteArray, auxRand32: ByteArray): ByteArray =
        req().schnorrSign(msg32, privKey32, auxRand32)
    actual fun schnorrVerify(msg32: ByteArray, xOnlyPub32: ByteArray, sig64: ByteArray): Boolean =
        req().schnorrVerify(msg32, xOnlyPub32, sig64)
    actual fun currentEpochSeconds(): Long = NSDate().timeIntervalSince1970.toLong()
    actual fun createWebSocketClient(): HttpClient = HttpClient(Darwin) {
        install(WebSockets)
    }
}
