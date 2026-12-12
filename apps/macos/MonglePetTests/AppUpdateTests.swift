import XCTest
@testable import MonglePet

final class AppUpdateTests: XCTestCase {
    private func accepts(_ path: String, version: String = "1.12.0", build: String = "23") -> Bool {
        PreviewUpdatePolicy.accepts(
            URL(string: path), version: version, build: build,
            installed: MonglePetAppVersionInfo(
                semanticVersion: SemanticVersion(major: 1, minor: 11, patch: 0),
                buildNumber: "22"
            )
        )
    }

    func testPreviewUpdatesRequireNewBuildAndNondecreasingMarketingVersion() {
        let base = "https://github.com/saehajoo/MonglePet/releases/download/"
        func candidate(_ version: String, _ build: String) -> Bool {
            accepts(
                base + "macos-v\(version)-preview.2/MonglePet-\(version)-build.\(build)-preview.zip",
                version: version, build: build
            )
        }
        XCTAssertTrue(candidate("1.11.0", "23"))
        XCTAssertTrue(candidate("1.12.0", "23"))
        XCTAssertFalse(candidate("1.9.0", "24"))
        XCTAssertFalse(candidate("1.11.0", "22"))
        XCTAssertFalse(candidate("1.12.0", "21"))
        XCTAssertFalse(candidate("1.12.0", "023"))
        XCTAssertFalse(candidate("1.12", "23"))
    }

    func testForeignChannelsAndMismatchedAssetsAreRejected() {
        let url = "https://github.com/saehajoo/MonglePet/releases/download/macos-v1.12.0-preview.1/MonglePet-1.12.0-build.23-preview.zip"
        XCTAssertTrue(accepts(url))
        for (from, to) in [
            ("github.com", "github.com.example.org"), ("https:", "http:"),
            ("saehajoo", "someone"), ("macos-", "windows-"), ("build.23", "build.24"),
            ("preview.1/", "preview.0/"), ("preview.1/", "preview.1/../"),
            ("zip", "zip?other=true"), ("zip", "pkg")
        ] {
            XCTAssertFalse(accepts(url.replacingOccurrences(of: from, with: to)), to)
        }
    }

    @MainActor
    func testSparkleInvokesSecurityAndRestartDelegates() {
        let updates = AppUpdates()
        for method in [
            "updater:shouldProceedWithUpdate:updateCheck:error:",
            "updaterShouldRelaunchApplication:",
            "standardUserDriverShouldHandleShowingScheduledUpdate:andInImmediateFocus:",
            "standardUserDriverWillHandleShowingUpdate:forUpdate:state:"
        ] {
            XCTAssertTrue(updates.responds(to: NSSelectorFromString(method)), method)
        }
    }
}
