import AppKit
import SwiftUI

struct MovementBoundaryEditor: View {
    let saved: MovementBoundarySettings
    let identifier: String
    let apply: (MovementBoundarySettings) -> Void
    @State private var draft: MovementBoundaryDraft
    @State private var displays: [PetMovementDisplayOption] = []
    @State private var preview = MovementBoundaryPreviewController()

    init(
        saved: MovementBoundarySettings, identifier: String,
        apply: @escaping (MovementBoundarySettings) -> Void
    ) {
        self.saved = saved
        self.identifier = identifier
        self.apply = apply
        _draft = State(initialValue: MovementBoundaryDraft(saved))
    }

    private var hasChanges: Bool { draft.boundary != saved }
    private var missingDisplay: Bool {
        draft.mode != .allDisplays && !displays.contains { $0.id == draft.screenIdentifier }
    }

    var body: some View {
        Picker(
            "이동 범위",
            selection: Binding(
                get: { draft.mode },
                set: { mode in
                    draft.mode = mode
                    if mode != .allDisplays, draft.screenIdentifier == nil {
                        draft.screenIdentifier = displays.first?.id
                    }
                    if mode == .customArea, draft.rect == nil { draft.rect = .recommended }
                }
            )
        ) {
            Text("모든 화면").tag(MovementBoundaryMode.allDisplays)
            Text("선택 모니터").tag(MovementBoundaryMode.selectedDisplay)
            Text("사용자 지정").tag(MovementBoundaryMode.customArea)
        }
        .pickerStyle(.segmented)
        .accessibilityIdentifier("\(identifier).mode")

        if draft.mode != .allDisplays {
            Picker(
                "대상 모니터",
                selection: Binding(
                    get: { draft.screenIdentifier ?? "" },
                    set: { draft.screenIdentifier = $0.isEmpty ? nil : $0 }
                )
            ) {
                if draft.screenIdentifier == nil { Text("모니터 선택").tag("") }
                ForEach(displays) { display in Text(display.name).tag(display.id) }
                if let id = draft.screenIdentifier, !displays.contains(where: { $0.id == id }) {
                    Text("연결되지 않은 모니터").tag(id)
                }
            }
            .accessibilityIdentifier("\(identifier).display")
        }
        if missingDisplay {
            Label(
                "저장된 모니터가 연결되지 않아 모든 화면을 사용합니다. 다시 연결하면 저장된 범위로 돌아갑니다.",
                systemImage: "display.trianglebadge.exclamationmark"
            )
            .font(.caption).foregroundStyle(.orange)
        }
        if draft.mode == .customArea {
            areaDiagram
            ForEach(MovementMargin.allCases, id: \.self) { edge in marginRow(edge) }
            Button("전체 영역으로 초기화") { draft.resetMargins() }
                .accessibilityIdentifier("\(identifier).reset")
            SettingsHelp(
                "여백 조절",
                message:
                    "각 여백은 선택한 모니터의 작업 영역에 대한 비율입니다. 모두 0%이면 전체 영역입니다. 반대편 여백을 고려해 너비와 높이가 최소 5% 남도록 제한합니다. 아래 적용을 눌러야 펫 이동에 반영됩니다."
            )
        }
        HStack {
            Button("화면에서 범위 보기") { preview.show(boundary: draft.boundary) }
                .disabled(!draft.boundary.isValid)
                .accessibilityIdentifier("\(identifier).preview")
            Spacer()
            Button("되돌리기") { draft = MovementBoundaryDraft(saved) }
                .disabled(!hasChanges)
            Button("적용") { apply(draft.boundary) }
                .disabled(!hasChanges || !draft.boundary.isValid)
                .accessibilityIdentifier("\(identifier).apply")
        }
        if hasChanges {
            Text("아직 적용하지 않은 변경입니다. 범위 보기는 편집 중인 값을 표시하며, 다른 화면으로 이동하면 초안은 취소됩니다.")
                .font(.caption).foregroundStyle(.orange)
        }
        SettingsHelp(
            "이동 범위 안내",
            message:
                "메뉴 막대와 Dock을 제외한 작업 영역을 사용합니다. 화면에서 범위 보기는 4초간 표시되며 클릭을 가로채지 않습니다. 실제 이동은 펫 크기를 고려해 안쪽으로 제한합니다. 너무 작은 영역은 펫 전체를 담지 못할 수 있습니다. 고정 모드와 직접 드래그에는 제한이 적용되지 않습니다."
        )
        .onAppear { reloadDisplays() }
        .onDisappear { preview.hide() }
        .onChange(of: saved) { _, value in draft = MovementBoundaryDraft(value) }
        .onChange(of: draft) { _, _ in preview.hide() }
        .onReceive(
            NotificationCenter.default.publisher(
                for: NSApplication.didChangeScreenParametersNotification)
        ) { _ in
            preview.hide()
            reloadDisplays()
        }
    }

    private var areaDiagram: some View {
        GeometryReader { geometry in
            let r = draft.displayedRect
            ZStack(alignment: .topLeading) {
                RoundedRectangle(cornerRadius: 6).fill(.quaternary)
                Rectangle().fill(Color.accentColor.opacity(0.22))
                    .overlay(Rectangle().stroke(Color.accentColor, lineWidth: 2))
                    .frame(
                        width: geometry.size.width * r.width,
                        height: geometry.size.height * r.height
                    )
                    .offset(
                        x: geometry.size.width * r.x, y: geometry.size.height * (1 - r.y - r.height)
                    )
            }
        }
        .frame(height: 110)
        .accessibilityLabel(
            "허용 영역 너비 \(Int((draft.displayedRect.width * 100).rounded()))%, 높이 \(Int((draft.displayedRect.height * 100).rounded()))%"
        )
    }

    private func marginRow(_ edge: MovementMargin) -> some View {
        let title: String =
            switch edge {
            case .left: "왼쪽 여백"
            case .right: "오른쪽 여백"
            case .top: "위쪽 여백"
            case .bottom: "아래쪽 여백"
            }
        let binding = Binding(
            get: { draft.percent(edge) }, set: { draft.setPercent($0, for: edge) })
        return HStack {
            Text(title).frame(width: 76, alignment: .leading)
            // Constant non-empty range: never create Slider(in: 0...0).
            Slider(value: binding, in: 0...100, step: 1)
                .disabled(draft.maximumPercent(edge) < 0.001)
                .accessibilityLabel(title)
                .accessibilityIdentifier("\(identifier).\(edge)")
            Text("\(Int(draft.percent(edge).rounded()))%")
                .monospacedDigit().frame(width: 44, alignment: .trailing)
        }
        .help("조절 가능: 0~\(Int(draft.maximumPercent(edge).rounded(.down)))% · 최소 영역 5% 유지")
    }

    private func reloadDisplays() { displays = AppKitDisplayLayoutReader.currentDisplayOptions() }
}
