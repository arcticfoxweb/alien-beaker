package io.alienbrowser.nostr

import io.ktor.client.HttpClient
import io.ktor.client.engine.okhttp.OkHttp
import io.ktor.client.plugins.websocket.WebSockets
import org.bouncycastle.asn1.sec.SECNamedCurves
import org.bouncycastle.crypto.engines.ChaCha7539Engine
import org.bouncycastle.crypto.params.KeyParameter
import org.bouncycastle.crypto.params.ParametersWithIV
import org.bouncycastle.math.ec.ECPoint
import java.math.BigInteger
import java.security.MessageDigest
import java.security.SecureRandom
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

actual object PlatformCrypto {
    private val secp = SECNamedCurves.getByName("secp256k1")
    private val curveN: BigInteger = secp.n
    private val curveP: BigInteger = secp.curve.field.characteristic
    private val sqrtExp: BigInteger = curveP.add(BigInteger.ONE).shiftRight(2)
    private val rng = SecureRandom()

    actual fun randomBytes(count: Int): ByteArray = ByteArray(count).also { rng.nextBytes(it) }

    actual fun sha256(data: ByteArray): ByteArray =
        MessageDigest.getInstance("SHA-256").digest(data)

    actual fun hmacSha256(key: ByteArray, data: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(key, "HmacSHA256"))
        return mac.doFinal(data)
    }

    actual fun chaCha20Ietf(key32: ByteArray, nonce12: ByteArray, input: ByteArray): ByteArray {
        val engine = ChaCha7539Engine()
        engine.init(true, ParametersWithIV(KeyParameter(key32), nonce12))
        val out = ByteArray(input.size)
        engine.processBytes(input, 0, input.size, out, 0)
        return out
    }

    actual fun getXOnlyPublicKey(privKey32: ByteArray): ByteArray {
        val d = validateScalar(privKey32)
        val p = secp.g.multiply(d).normalize()
        return bigIntTo32Bytes(p.affineXCoord.toBigInteger())
    }

    actual fun ecdhSharedX(privKey32: ByteArray, peerXOnlyPub32: ByteArray): ByteArray {
        if (peerXOnlyPub32.size != 32) throw CryptoException("Peer x-only pubkey must be 32 bytes.")
        val d = validateScalar(privKey32)
        val peerPoint = liftX(peerXOnlyPub32) ?: throw CryptoException("Invalid secp256k1 peer public key.")
        val shared = peerPoint.multiply(d).normalize()
        if (shared.isInfinity) throw CryptoException("Invalid ECDH shared point.")
        return bigIntTo32Bytes(shared.affineXCoord.toBigInteger())
    }

    actual fun schnorrSign(msg32: ByteArray, privKey32: ByteArray, auxRand32: ByteArray): ByteArray {
        if (msg32.size != 32 || privKey32.size != 32 || auxRand32.size != 32) {
            throw CryptoException("BIP-340 inputs must be 32 bytes.")
        }
        val d0 = validateScalar(privKey32)
        val p = secp.g.multiply(d0).normalize()
        val d = if (p.affineYCoord.toBigInteger().testBit(0)) curveN.subtract(d0) else d0
        val px = bigIntTo32Bytes(p.affineXCoord.toBigInteger())

        val dBytes = bigIntTo32Bytes(d)
        val auxHash = taggedHash("BIP0340/aux", auxRand32)
        val t = ByteArray(32) { i -> (dBytes[i].toInt() xor auxHash[i].toInt()).toByte() }

        val nonceInput = ByteArray(96)
        t.copyInto(nonceInput, 0)
        px.copyInto(nonceInput, 32)
        msg32.copyInto(nonceInput, 64)
        val k0 = BigInteger(1, taggedHash("BIP0340/nonce", nonceInput)).mod(curveN)
        if (k0 == BigInteger.ZERO) throw CryptoException("Degenerate Schnorr nonce.")

        val r = secp.g.multiply(k0).normalize()
        val k = if (r.affineYCoord.toBigInteger().testBit(0)) curveN.subtract(k0) else k0
        val rx = bigIntTo32Bytes(r.affineXCoord.toBigInteger())

        val chalInput = ByteArray(96)
        rx.copyInto(chalInput, 0)
        px.copyInto(chalInput, 32)
        msg32.copyInto(chalInput, 64)
        val e = BigInteger(1, taggedHash("BIP0340/challenge", chalInput)).mod(curveN)

        val s = k.add(e.multiply(d)).mod(curveN)
        val sig = ByteArray(64)
        rx.copyInto(sig, 0)
        bigIntTo32Bytes(s).copyInto(sig, 32)
        return sig
    }

    actual fun schnorrVerify(msg32: ByteArray, xOnlyPub32: ByteArray, sig64: ByteArray): Boolean {
        if (msg32.size != 32 || xOnlyPub32.size != 32 || sig64.size != 64) return false
        return try {
            val p = liftX(xOnlyPub32) ?: return false
            val rBytes = sig64.copyOfRange(0, 32)
            val sBytes = sig64.copyOfRange(32, 64)
            val r = BigInteger(1, rBytes)
            val s = BigInteger(1, sBytes)
            if (r >= curveP || s >= curveN) return false

            val chalInput = ByteArray(96)
            rBytes.copyInto(chalInput, 0)
            xOnlyPub32.copyInto(chalInput, 32)
            msg32.copyInto(chalInput, 64)
            val e = BigInteger(1, taggedHash("BIP0340/challenge", chalInput)).mod(curveN)

            val negE = curveN.subtract(e).mod(curveN)
            val rPoint = secp.g.multiply(s).add(p.multiply(negE)).normalize()
            if (rPoint.isInfinity) return false
            if (rPoint.affineYCoord.toBigInteger().testBit(0)) return false
            rPoint.affineXCoord.toBigInteger() == r
        } catch (_: Throwable) {
            false
        }
    }

    actual fun currentEpochSeconds(): Long = System.currentTimeMillis() / 1000L

    actual fun createWebSocketClient(): HttpClient = HttpClient(OkHttp) {
        install(WebSockets)
    }

    private fun taggedHash(tag: String, data: ByteArray): ByteArray {
        val tagHash = sha256(tag.encodeToByteArray())
        val buf = ByteArray(64 + data.size)
        tagHash.copyInto(buf, 0)
        tagHash.copyInto(buf, 32)
        data.copyInto(buf, 64)
        return sha256(buf)
    }

    private fun validateScalar(privKey32: ByteArray): BigInteger {
        if (privKey32.size != 32) throw CryptoException("Private key must be 32 bytes.")
        val d = BigInteger(1, privKey32)
        if (d < BigInteger.ONE || d >= curveN) {
            throw CryptoException("Scalar out of secp256k1 range.")
        }
        return d
    }

    private fun liftX(x32: ByteArray): ECPoint? {
        val x = BigInteger(1, x32)
        if (x >= curveP) return null
        val rhs = x.modPow(BigInteger.valueOf(3), curveP).add(BigInteger.valueOf(7)).mod(curveP)
        val y = rhs.modPow(sqrtExp, curveP)
        if (y.modPow(BigInteger.TWO, curveP) != rhs) return null
        val evenY = if (y.testBit(0)) curveP.subtract(y) else y
        return secp.curve.createPoint(x, evenY).normalize()
    }

    private fun bigIntTo32Bytes(bi: BigInteger): ByteArray {
        val raw = bi.toByteArray()
        val out = ByteArray(32)
        if (raw.size == 32) {
            raw.copyInto(out)
        } else if (raw.size > 32) {
            // Strip leading 0x00 sign byte
            raw.copyInto(out, destinationOffset = 0, startIndex = raw.size - 32, endIndex = raw.size)
        } else {
            raw.copyInto(out, destinationOffset = 32 - raw.size)
        }
        return out
    }
}
