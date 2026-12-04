import XCTest

@testable import MonglePet

final class MovementBoundaryDraftTests: XCTestCase {
    private let original = MovementBoundarySettings(
        mode: .customArea, screenIdentifier: "test", normalizedRect: .recommended)

    func testOpeningAndEditingDraftDoesNotChangeSavedBoundary() {
        var draft = MovementBoundaryDraft(original)
        XCTAssertEqual(draft.boundary, original)
        draft.setPercent(30, for: .left)
        XCTAssertNotEqual(draft.boundary, original)
        XCTAssertEqual(original.normalizedRect, .recommended)
        draft = MovementBoundaryDraft(original)
        XCTAssertEqual(draft.boundary, original)
    }

    func testAllZeroMarginsAreFullAreaAndRemainValid() {
        var draft = MovementBoundaryDraft(original)
        for edge in MovementMargin.allCases { draft.setPercent(0, for: edge) }
        XCTAssertEqual(draft.rect, NormalizedMovementRect(x: 0, y: 0, width: 1, height: 1))
        XCTAssertTrue(draft.boundary.isValid)
        draft.resetMargins()
        XCTAssertEqual(draft.rect, NormalizedMovementRect(x: 0, y: 0, width: 1, height: 1))
    }

    func testRepeatedExtremeEditsKeepAtLeastFivePercentAndStayValid() throws {
        var draft = MovementBoundaryDraft(original)
        for _ in 0..<20 {
            for edge in MovementMargin.allCases {
                for value in [0.0, 100, -100, 999, 0, 25, 75] {
                    draft.setPercent(value, for: edge)
                    let rect = try XCTUnwrap(draft.rect)
                    XCTAssertGreaterThanOrEqual(rect.width + 0.000001, 0.05)
                    XCTAssertGreaterThanOrEqual(rect.height + 0.000001, 0.05)
                    XCTAssertTrue(draft.boundary.isValid)
                    XCTAssertGreaterThanOrEqual(draft.maximumPercent(edge), 0)
                }
            }
        }
    }

    func testOppositeMarginAtMaximumLeavesSafeZeroCapacity() {
        var draft = MovementBoundaryDraft(original)
        draft.resetMargins()
        draft.setPercent(100, for: .right)
        XCTAssertEqual(draft.percent(.right), 95, accuracy: 0.000001)
        XCTAssertEqual(draft.maximumPercent(.left), 0, accuracy: 0.000001)
        draft.setPercent(100, for: .left)
        XCTAssertEqual(draft.percent(.left), 0)
        XCTAssertTrue(draft.boundary.isValid)
    }

    func testLegacyNarrowRectangleIsNotRewrittenOnOpen() {
        let legacy = MovementBoundarySettings(
            mode: .customArea, screenIdentifier: "test",
            normalizedRect: NormalizedMovementRect(x: 0.5, y: 0.5, width: 0.01, height: 0.01))
        var draft = MovementBoundaryDraft(legacy)
        XCTAssertEqual(draft.boundary, legacy)
        draft.setPercent(.nan, for: .top)
        draft.setPercent(.infinity, for: .left)
        XCTAssertEqual(draft.boundary, legacy)
        draft.resetMargins()
        XCTAssertEqual(draft.rect?.width, 1)
        XCTAssertEqual(draft.rect?.height, 1)
    }
}
