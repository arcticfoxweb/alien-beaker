import SwiftUI
import AlienBrowserShared

/// Sharp 0px tactical matte obsidian/amber/green SwiftUI renderer for strictly whitelisted AML.
/// Zero WKWebView, zero JavaScript, zero downloaded executable code (App Store Rule 2.5.2 compliant).
struct AmlSwiftUIRenderer: View {
    let document: AmlDocument
    let onEvent: (String) -> Void

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                renderNode(document.root)
            }
            .padding(14)
        }
        .background(Color(hex: 0x07090B))
    }

    @ViewBuilder
    private func renderNode(_ node: AmlNode) -> some View {
        switch node.tag {
        case "page", "vbox", "vstack":
            VStack(alignment: .leading, spacing: 10) {
                if !node.text.isEmpty {
                    Text(node.text)
                        .font(.system(size: 13, design: .monospaced))
                        .foregroundColor(Color(hex: 0xDCE4EC))
                }
                ForEach(Array(node.children.enumerated()), id: \.offset) { _, child in
                    AnyView(renderNode(child))
                }
            }

        case "box":
            let isGreen = (node.styleName?.lowercased().contains("status") == true)
            VStack(alignment: .leading, spacing: 6) {
                ForEach(Array(node.children.enumerated()), id: \.offset) { _, child in
                    AnyView(renderNode(child))
                }
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(isGreen ? Color(hex: 0x0C1D14) : Color(hex: 0x121820))
            .overlay(Rectangle().stroke(isGreen ? Color(hex: 0x2A7A49) : Color(hex: 0x24303C), lineWidth: 1))

        case "hbox", "hstack":
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(Array(node.children.enumerated()), id: \.offset) { _, child in
                        AnyView(renderNode(child))
                    }
                }
            }

        case "h1":
            Text(node.text)
                .font(.system(size: 20, weight: .bold, design: .monospaced))
                .foregroundColor(Color(hex: 0xF0B849))

        case "h2", "h3":
            Text(node.text)
                .font(.system(size: 13, weight: .bold, design: .monospaced))
                .foregroundColor(node.tag == "h3" ? Color(hex: 0x56C77E) : Color(hex: 0xF0B849))

        case "p":
            Text(node.text)
                .font(.system(size: 13, design: .monospaced))
                .foregroundColor(Color(hex: 0xDCE4EC))

        case "btn":
            let label = node.text.isEmpty ? (node.id ?? "ACTION") : node.text
            let payload = (node.id?.isEmpty == false) ? "btn:\(node.id!)" : "btn:\(label)"
            Button(action: { onEvent(payload) }) {
                Text(label)
                    .font(.system(size: 13, weight: .bold, design: .monospaced))
                    .foregroundColor(Color(hex: 0xF0B849))
                    .padding(.horizontal, 14)
                    .padding(.vertical, 10)
                    .background(Color(hex: 0x1F190B))
                    .overlay(Rectangle().stroke(Color(hex: 0xD99B26), lineWidth: 1))
            }

        case "input":
            AmlSwiftInputRow(placeholder: node.text.isEmpty ? "Type input..." : node.text, id: node.id, onEvent: onEvent)

        default:
            EmptyView()
        }
    }
}

private struct AmlSwiftInputRow: View {
    let placeholder: String
    let id: String?
    let onEvent: (String) -> Void
    @State private var draft = ""

    var body: some View {
        HStack(spacing: 6) {
            TextField(placeholder, text: $draft)
                .font(.system(size: 13, design: .monospaced))
                .foregroundColor(Color(hex: 0xDCE4EC))
                .padding(10)
                .background(Color(hex: 0x0A0E13))
                .overlay(Rectangle().stroke(Color(hex: 0x24303C), lineWidth: 1))
            Button("SEND") {
                guard !draft.isEmpty else { return }
                let safe = draft.replacingOccurrences(of: "\"", with: "'")
                let prefix = (id?.isEmpty == false) ? "input:\(id!):" : "input:"
                onEvent("\(prefix)\(safe)")
                draft = ""
            }
            .font(.system(size: 12, weight: .bold, design: .monospaced))
            .foregroundColor(Color(hex: 0x56C77E))
            .padding(.horizontal, 12)
            .padding(.vertical, 10)
            .background(Color(hex: 0x0C1D14))
            .overlay(Rectangle().stroke(Color(hex: 0x2A7A49), lineWidth: 1))
        }
    }
}

extension Color {
    init(hex: UInt32) {
        let r = Double((hex >> 16) & 0xFF) / 255.0
        let g = Double((hex >> 8) & 0xFF) / 255.0
        let b = Double(hex & 0xFF) / 255.0
        self.init(red: r, green: g, blue: b)
    }
}
