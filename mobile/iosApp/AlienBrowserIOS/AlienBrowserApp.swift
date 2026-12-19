import SwiftUI
import AlienBrowserShared

@main
struct AlienBrowserApp: App {
    @State private var pairUriInput = ""

    var body: some Scene {
        WindowGroup {
            ZStack {
                Color(hex: 0x07090B).ignoresSafeArea()
                VStack(alignment: .leading, spacing: 14) {
                    Text("ALIEN//BROWSER iOS")
                        .font(.system(size: 18, weight: .bold, design: .monospaced))
                        .foregroundColor(Color(hex: 0xF0B849))
                    Text("Pair with your Desktop or `AlienBrowser --server` host over NIP-44 Nostr. Zero WASM on device.")
                        .font(.system(size: 13, design: .monospaced))
                        .foregroundColor(Color(hex: 0xDCE4EC))
                    QrScannerView { uri in
                        pairUriInput = uri
                    }
                    .frame(height: 260)
                    .overlay(Rectangle().stroke(Color(hex: 0xD99B26), lineWidth: 1))
                    if !pairUriInput.isEmpty {
                        Text("SCANNED: \(pairUriInput)")
                            .font(.system(size: 11, design: .monospaced))
                            .foregroundColor(Color(hex: 0x56C77E))
                    }
                }
                .padding(16)
            }
            .onOpenURL { url in
                if url.absoluteString.lowercased().hasPrefix("alien://pair?") {
                    pairUriInput = url.absoluteString
                }
            }
        }
    }
}
