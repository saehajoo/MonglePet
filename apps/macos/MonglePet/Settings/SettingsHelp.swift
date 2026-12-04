import SwiftUI

/// Short hover help plus a keyboard-accessible, persistent explanation.
struct SettingsHelp: View {
    let title: String
    let message: String
    @State private var isPresented = false

    init(_ title: String, message: String) {
        self.title = title
        self.message = message
    }

    var body: some View {
        Button {
            isPresented.toggle()
        } label: {
            Label(title, systemImage: "info.circle")
                .font(.caption)
        }
        .buttonStyle(.borderless)
        .help(message)
        .accessibilityLabel("\(title) 도움말")
        .popover(isPresented: $isPresented, arrowEdge: .bottom) {
            VStack(alignment: .leading, spacing: 12) {
                Text(title).font(.headline)
                Text(message).fixedSize(horizontal: false, vertical: true)
                Button("닫기") { isPresented = false }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(16)
            .frame(width: 320, alignment: .leading)
        }
    }
}
