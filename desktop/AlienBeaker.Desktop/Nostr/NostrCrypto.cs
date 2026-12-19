using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Math.EC;

namespace AlienBeaker.Desktop.Nostr;

public sealed class NostrEvent
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("pubkey")] public string PubKey { get; set; } = string.Empty;
    [JsonPropertyName("created_at")] public long CreatedAt { get; set; }
    [JsonPropertyName("kind")] public int Kind { get; set; }
    [JsonPropertyName("tags")] public List<List<string>> Tags { get; set; } = new();
    [JsonPropertyName("content")] public string Content { get; set; } = string.Empty;
    [JsonPropertyName("sig")] public string Sig { get; set; } = string.Empty;
}

/// <summary>
/// Audited standard Nostr cryptography (pure managed BouncyCastle + .NET SHA-256):
///   - BIP-340 Schnorr signing & verification over secp256k1 (32-byte x-only pubkeys)
///   - NIP-44 v2 authenticated encryption (secp256k1 ECDH -> HKDF-SHA256 -> ChaCha20-IETF + HMAC-SHA256 + padding)
///   - Code-derived envelope encryption for 8-character short pairing codes
/// </summary>
public static class NostrCrypto
{
    private static readonly X9ECParameters Secp = ECNamedCurveTable.GetByName("secp256k1");
    private static readonly BigInteger CurveN = Secp.N;
    private static readonly BigInteger CurveP = Secp.Curve.Field.Characteristic;
    private static readonly BigInteger SqrtExp = CurveP.Add(BigInteger.One).ShiftRight(2); // (p + 1) / 4 for p == 3 mod 4
    private static readonly byte[] Nip44Salt = Encoding.UTF8.GetBytes("nip44-v2");
    private static readonly byte[] CodeSalt = Encoding.UTF8.GetBytes("alien-pair-code-v1");

    public static byte[] GeneratePrivateKey()
    {
        while (true)
        {
            var sk = RandomNumberGenerator.GetBytes(32);
            var d = new BigInteger(1, sk);
            if (d.CompareTo(BigInteger.One) >= 0 && d.CompareTo(CurveN) < 0)
                return sk;
        }
    }

    public static byte[] GetXOnlyPublicKey(byte[] privKey32)
    {
        var d = ValidateScalar(privKey32);
        var pt = Secp.G.Multiply(d).Normalize();
        return BigIntTo32Bytes(pt.AffineXCoord.ToBigInteger());
    }

    public static string GetXOnlyPublicKeyHex(byte[] privKey32) =>
        Convert.ToHexString(GetXOnlyPublicKey(privKey32)).ToLowerInvariant();

    // --- BIP-340 Schnorr ---

    public static byte[] SignBip340(byte[] msg32, byte[] privKey32, byte[]? auxRand32 = null)
    {
        if (msg32.Length != 32) throw new ArgumentException("BIP-340 message must be 32 bytes.", nameof(msg32));
        var d0 = ValidateScalar(privKey32);
        var p = Secp.G.Multiply(d0).Normalize();
        var d = p.AffineYCoord.ToBigInteger().TestBit(0) ? CurveN.Subtract(d0) : d0;
        var px = BigIntTo32Bytes(p.AffineXCoord.ToBigInteger());

        var aux = auxRand32 ?? RandomNumberGenerator.GetBytes(32);
        if (aux.Length != 32) throw new ArgumentException("BIP-340 aux randomness must be 32 bytes.", nameof(auxRand32));

        var auxHash = TaggedHash("BIP0340/aux", aux);
        var dBytes = BigIntTo32Bytes(d);
        var t = new byte[32];
        for (int i = 0; i < 32; i++) t[i] = (byte)(dBytes[i] ^ auxHash[i]);

        var rand = TaggedHash("BIP0340/nonce", Concat(t, px, msg32));
        var k0 = new BigInteger(1, rand).Mod(CurveN);
        if (k0.SignValue == 0) throw new CryptographicException("Degenerate BIP-340 nonce.");

        var rPt = Secp.G.Multiply(k0).Normalize();
        var k = rPt.AffineYCoord.ToBigInteger().TestBit(0) ? CurveN.Subtract(k0) : k0;
        var rx = BigIntTo32Bytes(rPt.AffineXCoord.ToBigInteger());

        var e = new BigInteger(1, TaggedHash("BIP0340/challenge", Concat(rx, px, msg32))).Mod(CurveN);
        var s = k.Add(e.Multiply(d)).Mod(CurveN);

        var sig = new byte[64];
        Buffer.BlockCopy(rx, 0, sig, 0, 32);
        Buffer.BlockCopy(BigIntTo32Bytes(s), 0, sig, 32, 32);
        return sig;
    }

    public static bool VerifyBip340(byte[] msg32, byte[] pubKeyX32, byte[] sig64)
    {
        if (msg32.Length != 32 || pubKeyX32.Length != 32 || sig64.Length != 64) return false;
        try
        {
            var p = LiftX(pubKeyX32);
            if (p is null) return false;

            var rxBytes = sig64[..32];
            var r = new BigInteger(1, rxBytes);
            var s = new BigInteger(1, sig64[32..64]);
            if (r.CompareTo(CurveP) >= 0 || s.CompareTo(CurveN) >= 0) return false;

            var e = new BigInteger(1, TaggedHash("BIP0340/challenge", Concat(rxBytes, pubKeyX32, msg32))).Mod(CurveN);
            var rPt = Secp.G.Multiply(s).Add(p.Multiply(CurveN.Subtract(e))).Normalize();
            if (rPt.IsInfinity) return false;
            if (rPt.AffineYCoord.ToBigInteger().TestBit(0)) return false;
            return rPt.AffineXCoord.ToBigInteger().Equals(r);
        }
        catch
        {
            return false;
        }
    }

    // --- Nostr Event Signing & Verification (NIP-01) ---

    public static string ComputeEventIdHex(string pubKeyHex, long createdAt, int kind, List<List<string>> tags, string content)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartArray();
            w.WriteNumberValue(0);
            w.WriteStringValue(pubKeyHex.ToLowerInvariant());
            w.WriteNumberValue(createdAt);
            w.WriteNumberValue(kind);
            w.WriteStartArray();
            foreach (var tag in tags)
            {
                w.WriteStartArray();
                foreach (var item in tag) w.WriteStringValue(item);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteStringValue(content);
            w.WriteEndArray();
        }
        var hash = SHA256.HashData(ms.ToArray());
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static NostrEvent CreateSignedEvent(byte[] privKey32, int kind, List<List<string>> tags, string content, long? createdAt = null)
    {
        var pubHex = GetXOnlyPublicKeyHex(privKey32);
        var ts = createdAt ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var idHex = ComputeEventIdHex(pubHex, ts, kind, tags, content);
        var sig = SignBip340(Convert.FromHexString(idHex), privKey32);
        return new NostrEvent
        {
            Id = idHex,
            PubKey = pubHex,
            CreatedAt = ts,
            Kind = kind,
            Tags = tags,
            Content = content,
            Sig = Convert.ToHexString(sig).ToLowerInvariant(),
        };
    }

    public static bool VerifyEvent(NostrEvent ev)
    {
        if (string.IsNullOrWhiteSpace(ev.Id) || ev.Id.Length != 64
            || string.IsNullOrWhiteSpace(ev.PubKey) || ev.PubKey.Length != 64
            || string.IsNullOrWhiteSpace(ev.Sig) || ev.Sig.Length != 128)
            return false;

        var expectedId = ComputeEventIdHex(ev.PubKey, ev.CreatedAt, ev.Kind, ev.Tags ?? new(), ev.Content ?? string.Empty);
        if (!string.Equals(expectedId, ev.Id, StringComparison.OrdinalIgnoreCase))
            return false;

        return VerifyBip340(Convert.FromHexString(expectedId), Convert.FromHexString(ev.PubKey), Convert.FromHexString(ev.Sig));
    }

    // --- NIP-44 v2 Authenticated Encryption ---

    public static byte[] ComputeNip44ConversationKey(byte[] privKey32, byte[] peerPubKeyX32)
    {
        var d = ValidateScalar(privKey32);
        var peerPt = LiftX(peerPubKeyX32)
            ?? throw new CryptographicException("Invalid secp256k1 x-only public key.");
        var sharedPt = peerPt.Multiply(d).Normalize();
        if (sharedPt.IsInfinity) throw new CryptographicException("Degenerate ECDH shared point.");
        var sharedX = BigIntTo32Bytes(sharedPt.AffineXCoord.ToBigInteger());
        return HkdfExtract(Nip44Salt, sharedX);
    }

    public static string Nip44Encrypt(string plaintext, byte[] conversationKey32, byte[]? nonce32 = null)
    {
        var ptBytes = Encoding.UTF8.GetBytes(plaintext);
        if (ptBytes.Length < 1 || ptBytes.Length > 65535)
            throw new ArgumentOutOfRangeException(nameof(plaintext), "NIP-44 plaintext must be 1..65535 UTF-8 bytes.");

        var nonce = nonce32 ?? RandomNumberGenerator.GetBytes(32);
        if (nonce.Length != 32) throw new ArgumentException("NIP-44 nonce must be 32 bytes.", nameof(nonce32));

        var padded = Nip44Pad(ptBytes);
        var keys = HkdfExpand(conversationKey32, nonce, 76);
        var chachaKey = keys[..32];
        var chachaNonce = keys[32..44];
        var hmacKey = keys[44..76];

        var ciphertext = ChaCha20Ietf(chachaKey, chachaNonce, padded);
        var mac = HmacSha256(hmacKey, Concat(nonce, ciphertext));

        var payload = new byte[1 + 32 + ciphertext.Length + 32];
        payload[0] = 0x02;
        Buffer.BlockCopy(nonce, 0, payload, 1, 32);
        Buffer.BlockCopy(ciphertext, 0, payload, 33, ciphertext.Length);
        Buffer.BlockCopy(mac, 0, payload, 33 + ciphertext.Length, 32);
        return Convert.ToBase64String(payload);
    }

    public static string Nip44Decrypt(string base64Payload, byte[] conversationKey32)
    {
        if (string.IsNullOrWhiteSpace(base64Payload) || base64Payload.Length < 132 || base64Payload.Length > 87472 || base64Payload[0] == '#')
            throw new CryptographicException("Invalid NIP-44 payload length or prefix.");

        var data = Convert.FromBase64String(base64Payload);
        if (data.Length < 99 || data.Length > 65603)
            throw new CryptographicException("Invalid decoded NIP-44 byte length.");
        if (data[0] != 0x02)
            throw new CryptographicException($"Unsupported NIP-44 version: {data[0]}.");

        var nonce = data[1..33];
        var ciphertext = data[33..(data.Length - 32)];
        var mac = data[(data.Length - 32)..];

        var keys = HkdfExpand(conversationKey32, nonce, 76);
        var chachaKey = keys[..32];
        var chachaNonce = keys[32..44];
        var hmacKey = keys[44..76];

        var expectedMac = HmacSha256(hmacKey, Concat(nonce, ciphertext));
        if (!CryptographicOperations.FixedTimeEquals(mac, expectedMac))
            throw new CryptographicException("NIP-44 HMAC verification failed.");

        var padded = ChaCha20Ietf(chachaKey, chachaNonce, ciphertext);
        var ptBytes = Nip44Unpad(padded);
        return Encoding.UTF8.GetString(ptBytes);
    }

    public static int CalcNip44PaddedLen(int unpaddedLen)
    {
        if (unpaddedLen < 1 || unpaddedLen > 65535)
            throw new ArgumentOutOfRangeException(nameof(unpaddedLen));
        if (unpaddedLen <= 32) return 32;
        int nextPower = 1 << ((int)Math.Floor(Math.Log2(unpaddedLen - 1)) + 1);
        int chunk = nextPower <= 256 ? 32 : nextPower / 8;
        return chunk * (((unpaddedLen - 1) / chunk) + 1);
    }

    // --- Short Pairing Code Envelope (HKDF(code) + NIP-44 symmetric layer) ---

    public static string NormalizePairingCode(string raw)
    {
        var sb = new StringBuilder(8);
        foreach (var ch in (raw ?? string.Empty).ToUpperInvariant())
        {
            if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
                sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string ComputePairingCodeTopicTag(string rawCode)
    {
        var norm = NormalizePairingCode(rawCode);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("alien-pair-v1:" + norm));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static byte[] DerivePairingCodeKey(string rawCode)
    {
        var norm = NormalizePairingCode(rawCode);
        return HkdfExtract(CodeSalt, Encoding.UTF8.GetBytes(norm));
    }

    public static string EncryptWithPairingCode(string jsonEnvelope, string rawCode) =>
        Nip44Encrypt(jsonEnvelope, DerivePairingCodeKey(rawCode));

    public static string DecryptWithPairingCode(string payload, string rawCode) =>
        Nip44Decrypt(payload, DerivePairingCodeKey(rawCode));

    // --- Internal Helpers ---

    private static byte[] Nip44Pad(byte[] unpadded)
    {
        int len = unpadded.Length;
        int paddedLen = CalcNip44PaddedLen(len);
        var outBuf = new byte[2 + paddedLen];
        outBuf[0] = (byte)((len >> 8) & 0xFF);
        outBuf[1] = (byte)(len & 0xFF);
        Buffer.BlockCopy(unpadded, 0, outBuf, 2, len);
        return outBuf;
    }

    private static byte[] Nip44Unpad(byte[] padded)
    {
        if (padded.Length < 34) throw new CryptographicException("Invalid NIP-44 padded block.");
        int len = (padded[0] << 8) | padded[1];
        if (len < 1 || len > 65535 || padded.Length != 2 + CalcNip44PaddedLen(len))
            throw new CryptographicException("Invalid NIP-44 unpadded length.");
        var result = new byte[len];
        Buffer.BlockCopy(padded, 2, result, 0, len);
        return result;
    }

    private static byte[] ChaCha20Ietf(byte[] key32, byte[] nonce12, byte[] input)
    {
        var engine = new ChaCha7539Engine();
        engine.Init(true, new ParametersWithIV(new KeyParameter(key32), nonce12));
        var output = new byte[input.Length];
        engine.ProcessBytes(input, 0, input.Length, output, 0);
        return output;
    }

    private static byte[] HkdfExtract(byte[] salt, byte[] ikm) => HmacSha256(salt, ikm);

    private static byte[] HkdfExpand(byte[] prk, byte[] info, int outLen)
    {
        var gen = new HkdfBytesGenerator(new Sha256Digest());
        gen.Init(HkdfParameters.SkipExtractParameters(prk, info));
        var okm = new byte[outLen];
        gen.GenerateBytes(okm, 0, outLen);
        return okm;
    }

    private static byte[] HmacSha256(byte[] key, byte[] data)
    {
        var hmac = new HMac(new Sha256Digest());
        hmac.Init(new KeyParameter(key));
        hmac.BlockUpdate(data, 0, data.Length);
        var outMac = new byte[32];
        hmac.DoFinal(outMac, 0);
        return outMac;
    }

    private static byte[] TaggedHash(string tag, byte[] data)
    {
        var tagHash = SHA256.HashData(Encoding.UTF8.GetBytes(tag));
        var buf = new byte[64 + data.Length];
        Buffer.BlockCopy(tagHash, 0, buf, 0, 32);
        Buffer.BlockCopy(tagHash, 0, buf, 32, 32);
        Buffer.BlockCopy(data, 0, buf, 64, data.Length);
        return SHA256.HashData(buf);
    }

    private static BigInteger ValidateScalar(byte[] privKey32)
    {
        if (privKey32.Length != 32) throw new ArgumentException("Private key must be 32 bytes.");
        var d = new BigInteger(1, privKey32);
        if (d.CompareTo(BigInteger.One) < 0 || d.CompareTo(CurveN) >= 0)
            throw new CryptographicException("Scalar out of secp256k1 range.");
        return d;
    }

    private static Org.BouncyCastle.Math.EC.ECPoint? LiftX(byte[] x32)
    {
        var x = new BigInteger(1, x32);
        if (x.CompareTo(CurveP) >= 0) return null;
        var rhs = x.ModPow(BigInteger.Three, CurveP).Add(BigInteger.ValueOf(7)).Mod(CurveP);
        var y = rhs.ModPow(SqrtExp, CurveP);
        if (!y.ModPow(BigInteger.Two, CurveP).Equals(rhs)) return null;
        if (y.TestBit(0)) y = CurveP.Subtract(y);
        return Secp.Curve.CreatePoint(x, y).Normalize();
    }

    private static byte[] BigIntTo32Bytes(BigInteger bi)
    {
        var raw = bi.ToByteArrayUnsigned();
        if (raw.Length == 32) return raw;
        var out32 = new byte[32];
        if (raw.Length > 32)
            Buffer.BlockCopy(raw, raw.Length - 32, out32, 0, 32);
        else
            Buffer.BlockCopy(raw, 0, out32, 32 - raw.Length, raw.Length);
        return out32;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        int total = parts.Sum(p => p.Length);
        var res = new byte[total];
        int off = 0;
        foreach (var p in parts)
        {
            Buffer.BlockCopy(p, 0, res, off, p.Length);
            off += p.Length;
        }
        return res;
    }
}
