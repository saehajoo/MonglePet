import AppKit

/// Short-lived, non-activating visualization. Uses the movement engine's resolver
/// so unplugged displays and normalized custom areas have identical semantics.
@MainActor
final class MovementBoundaryPreviewController {
    private var panels: [NSPanel] = []
    private var dismissTask: Task<Void, Never>?

    func show(boundary: MovementBoundarySettings) {
        hide()
        let displays = AppKitDisplayLayoutReader.currentDisplaySnapshots()
        let screens = PetMovementGeometry.movementScreens(
            constrainedBy: boundary,
            screens: displays.map(\.movementScreen)
        )
        for screen in screens {
            let area = screen.visibleFrame
            let frame = NSRect(
                x: area.minX, y: area.minY, width: area.size.width, height: area.size.height)
            let panel = NSPanel(
                contentRect: frame, styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered, defer: false)
            panel.isReleasedWhenClosed = false
            panel.isOpaque = false
            panel.backgroundColor = .clear
            panel.hasShadow = false
            panel.ignoresMouseEvents = true
            panel.hidesOnDeactivate = false
            panel.level = .statusBar
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            panel.animationBehavior = .none
            let view = NSView(frame: NSRect(origin: .zero, size: frame.size))
            view.wantsLayer = true
            view.layer?.backgroundColor = NSColor.systemTeal.withAlphaComponent(0.10).cgColor
            view.layer?.borderColor = NSColor.systemTeal.cgColor
            view.layer?.borderWidth = 3
            view.layer?.masksToBounds = true
            if frame.width >= 180, frame.height >= 60 {
                let label = NSTextField(labelWithString: "이동 범위 · 4초 후 닫힘")
                label.font = .systemFont(ofSize: 14, weight: .semibold)
                label.textColor = .white
                label.backgroundColor = .black.withAlphaComponent(0.75)
                label.drawsBackground = true
                label.alignment = .center
                label.frame = NSRect(
                    x: 8, y: frame.height - 36, width: min(frame.width - 16, 250), height: 24)
                view.addSubview(label)
            }
            panel.contentView = view
            panel.orderFrontRegardless()
            panels.append(panel)
        }
        dismissTask = Task { [weak self] in
            do { try await Task.sleep(for: .seconds(4)) } catch { return }
            self?.hide()
        }
    }

    func hide() {
        dismissTask?.cancel()
        dismissTask = nil
        for panel in panels { panel.close() }
        panels.removeAll()
    }
}
