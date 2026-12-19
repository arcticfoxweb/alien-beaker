# Alien Browser iOS Companion (Kotlin Multiplatform + SwiftUI)

## Architecture (Apple App Store Rule 2.5.2 Compliant)
- **Zero `.wasm` downloaded or executed on iOS** — all Alien `.b32.i2p` apps, I2P networking, and local AI builds run on your paired Desktop or `--server` host.
- **Zero `WKWebView` / Zero JavaScript** — `AmlSwiftUIRenderer.swift` renders the strictly whitelisted 12-tag Alien Markup Language (`AmlParser.kt`) into native SwiftUI controls.
- **NIP-44 v2 + BIP-340 Nostr Pairing** — scans the desktop QR code (`alien://pair?v=1&...`) via native `AVCaptureSession` or pairs via the 8-char short code.

## Building in Xcode (macOS)
1. Build the KMP static framework from `mobile/`:
   ```bash
   ./gradlew :shared:assembleXCFramework
   ```
2. Add `shared/build/XCFrameworks/release/AlienBrowserShared.xcframework` to an Xcode iOS App target (iOS 16+) together with the Swift files in `AlienBrowserIOS/`.
3. Add Swift Package `https://github.com/GigaBitcoin/secp256k1.swift` for `IosNativeCryptoDelegate` (BIP-340 + ECDH) alongside Apple `CryptoKit` (SHA-256, HMAC-SHA256, ChaCha20).
4. Add `NSCameraUsageDescription` ("Scan Alien Browser Desktop pairing QR codes") and `CFBundleURLTypes` scheme `alien` in `Info.plist`.
