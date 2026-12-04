import Foundation

nonisolated enum MovementMargin: CaseIterable, Hashable, Sendable {
    case left, right, top, bottom
}

/// Editing is local until Apply. Opening old narrow rectangles does not rewrite them.
nonisolated struct MovementBoundaryDraft: Equatable {
    var mode: MovementBoundaryMode
    var screenIdentifier: String?
    var rect: NormalizedMovementRect?

    init(_ saved: MovementBoundarySettings) {
        mode = saved.mode
        screenIdentifier = saved.screenIdentifier
        rect = saved.normalizedRect
    }

    var boundary: MovementBoundarySettings {
        MovementBoundarySettings(
            mode: mode, screenIdentifier: screenIdentifier, normalizedRect: rect)
    }

    var displayedRect: NormalizedMovementRect { rect ?? .recommended }

    func percent(_ edge: MovementMargin) -> Double {
        let r = displayedRect
        let fraction: Double =
            switch edge {
            case .left: r.x
            case .right: 1 - r.x - r.width
            case .top: 1 - r.y - r.height
            case .bottom: r.y
            }
        return min(100, max(0, fraction * 100))
    }

    func maximumPercent(_ edge: MovementMargin) -> Double {
        let opposite: MovementMargin =
            switch edge {
            case .left: .right
            case .right: .left
            case .top: .bottom
            case .bottom: .top
            }
        return max(0, 95 - percent(opposite))
    }

    mutating func setPercent(_ value: Double, for edge: MovementMargin) {
        guard value.isFinite else { return }
        var left = percent(.left) / 100
        var right = percent(.right) / 100
        var bottom = percent(.bottom) / 100
        var top = percent(.top) / 100
        let adjusted = min(max(value.rounded(), 0), maximumPercent(edge)) / 100
        switch edge {
        case .left: left = adjusted
        case .right: right = adjusted
        case .top: top = adjusted
        case .bottom: bottom = adjusted
        }
        // Bound against the remaining span to avoid floating-point overshoot.
        rect = NormalizedMovementRect(
            x: left, y: bottom,
            width: min(1 - left, max(0.000001, 1 - left - right)),
            height: min(1 - bottom, max(0.000001, 1 - bottom - top))
        )
    }

    mutating func resetMargins() {
        rect = NormalizedMovementRect(x: 0, y: 0, width: 1, height: 1)
    }
}
