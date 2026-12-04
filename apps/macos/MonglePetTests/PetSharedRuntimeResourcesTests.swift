import AppKit
import XCTest
@testable import MonglePet

@MainActor
final class PetSharedRuntimeResourcesTests: XCTestCase {
    func testDesktopEnvironmentMonitorOwnsOnePointerAndDisplaySnapshot() {
        let notificationCenter = NotificationCenter()
        var pointer = PetMovementPoint(x: 120, y: 240)
        var displays = [Self.display(id: "first", x: 0)]
        var pointerReadCount = 0
        var displayReadCount = 0
        var displayChangeCount = 0
        let monitor = PetDesktopEnvironmentMonitor(
            notificationCenter: notificationCenter,
            pointerProvider: {
                pointerReadCount += 1
                return pointer
            },
            displaysProvider: {
                displayReadCount += 1
                return displays
            }
        )

        monitor.start {
            displayChangeCount += 1
        }
        XCTAssertTrue(monitor.isRunning)
        XCTAssertEqual(
            monitor.currentSnapshot.pointerLocation,
            PetMovementPoint(x: 120, y: 240)
        )
        XCTAssertEqual(monitor.currentSnapshot.displays.map(\.id), ["first"])

        pointer = PetMovementPoint(x: 1_200, y: 480)
        monitor.refreshPointer()
        XCTAssertEqual(monitor.currentSnapshot.pointerLocation, pointer)
        XCTAssertEqual(displayChangeCount, 0)

        displays = [
            Self.display(id: "first", x: 0),
            Self.display(id: "second", x: 1_000)
        ]
        notificationCenter.post(
            name: NSApplication.didChangeScreenParametersNotification,
            object: nil
        )
        XCTAssertEqual(
            monitor.currentSnapshot.displays.map(\.id),
            ["first", "second"]
        )
        XCTAssertEqual(displayChangeCount, 1)
        XCTAssertEqual(pointerReadCount, 4)
        XCTAssertEqual(displayReadCount, 3)

        monitor.stop()
        XCTAssertFalse(monitor.isRunning)
    }

    func testDesktopEnvironmentMonitorCanPausePointerPollingOnly() {
        let notificationCenter = NotificationCenter()
        var pointer = PetMovementPoint(x: 120, y: 240)
        var displays = [Self.display(id: "first", x: 0)]
        var displayChangeCount = 0
        let monitor = PetDesktopEnvironmentMonitor(
            notificationCenter: notificationCenter,
            pointerProvider: { pointer },
            displaysProvider: { displays }
        )

        monitor.start {
            displayChangeCount += 1
        }
        monitor.setPointerMonitoringEnabled(false)
        XCTAssertFalse(monitor.isRunning)
        XCTAssertFalse(monitor.isPointerMonitoringEnabled)

        displays.append(Self.display(id: "second", x: 1_000))
        notificationCenter.post(
            name: NSApplication.didChangeScreenParametersNotification,
            object: nil
        )
        XCTAssertEqual(
            monitor.currentSnapshot.displays.map(\.id),
            ["first", "second"]
        )
        XCTAssertEqual(displayChangeCount, 1)
        XCTAssertFalse(monitor.isRunning)

        pointer = PetMovementPoint(x: 1_200, y: 480)
        monitor.setPointerMonitoringEnabled(true)
        XCTAssertTrue(monitor.isRunning)
        XCTAssertTrue(monitor.isPointerMonitoringEnabled)
        XCTAssertEqual(monitor.currentSnapshot.pointerLocation, pointer)

        monitor.stop()
    }

    func testPresentationCacheSharesResourcesAndReleasesWeakEntries() throws {
        let cache = PetPresentationResourceCache()
        weak var weakResources: PetPresentationResources?

        do {
            let first = try cache.builtInResources()
            let second = try cache.builtInResources()
            XCTAssertTrue(first === second)
            XCTAssertEqual(cache.resourceLoadCount, 1)
            XCTAssertEqual(cache.liveResourceCount, 1)
            weakResources = first
        }

        XCTAssertNil(weakResources)
        cache.removeReleasedEntries()
        XCTAssertEqual(cache.liveResourceCount, 0)
    }

    func testTwoOverlayViewsShareOneAlphaMask() throws {
        let image = try Self.makeImage(width: 2, height: 2)
        let atlas = PetAtlasImage(
            id: "shared",
            image: image,
            pixelSize: PixelSize(width: 2, height: 2)
        )
        var alphaMaskBuildCount = 0
        let resources = PetPresentationResources(
            atlases: [atlas],
            alphaMaskBuilder: { _, _ in
                alphaMaskBuildCount += 1
                return PetFrameAlphaMask(
                    width: 2,
                    height: 2,
                    alphaValues: [255, 255, 255, 255]
                )
            }
        )
        let firstView = try XCTUnwrap(
            PetOverlayView(resources: resources, atlasID: "shared")
        )
        let secondView = try XCTUnwrap(
            PetOverlayView(resources: resources, atlasID: "shared")
        )
        let frame = MotionFrame(
            atlasID: "shared",
            sourceRect: PixelRect(x: 0, y: 0, width: 2, height: 2),
            duration: .milliseconds(100)
        )
        for view in [firstView, secondView] {
            view.frame = NSRect(x: 0, y: 0, width: 100, height: 100)
            XCTAssertTrue(view.display(frame))
            XCTAssertTrue(
                view.containsVisibleContent(at: NSPoint(x: 50, y: 50))
            )
        }

        XCTAssertEqual(alphaMaskBuildCount, 1)
        XCTAssertEqual(resources.cachedAlphaMaskCount, 1)
    }

    func testWindowControllersReuseBuiltInPresentationResources() {
        let cache = PetPresentationResourceCache()
        let environment = StaticPetDesktopEnvironmentProvider(
            snapshot: PetDesktopEnvironmentSnapshot(
                pointerLocation: nil,
                displays: [Self.display(id: "test", x: 0)]
            )
        )

        let first = PetWindowController(
            environmentProvider: environment,
            resourceCache: cache
        )
        let second = PetWindowController(
            environmentProvider: environment,
            resourceCache: cache
        )

        XCTAssertNotNil(first.panel)
        XCTAssertNotNil(second.panel)
        XCTAssertEqual(cache.resourceLoadCount, 1)
        XCTAssertEqual(cache.liveResourceCount, 1)
    }

    private static func display(
        id: String,
        x: Double
    ) -> PetDesktopDisplaySnapshot {
        PetDesktopDisplaySnapshot(
            id: id,
            name: id,
            frame: PetMovementRect(x: x, y: 0, width: 1_000, height: 800),
            visibleFrame: PetMovementRect(
                x: x,
                y: 0,
                width: 1_000,
                height: 760
            )
        )
    }

    func testPreviewReusesRuntimeResourcesWithoutReloading() async throws {
        let item = try Self.sampleItem()
        let cache = PetPresentationResourceCache()
        let runtime = try cache.resources(for: item)
        let preview = try await cache.previewResources(for: item)
        XCTAssertTrue(runtime === preview)
        XCTAssertEqual(cache.resourceLoadCount, 1)
    }

    func testConcurrentPreviewLoadsShareResources() async throws {
        let item = try Self.sampleItem()
        let cache = PetPresentationResourceCache()
        async let first = cache.previewResources(for: item)
        async let second = cache.previewResources(for: item)
        let (a, b) = try await (first, second)
        XCTAssertTrue(a === b)
        XCTAssertEqual(cache.resourceLoadCount, 1)
        XCTAssertEqual(a.atlases.count, item.installedPackage?.package.atlases.count)
    }

    func testPreviewInvalidationReloadsEditedResources() async throws {
        let item = try Self.sampleItem()
        let cache = PetPresentationResourceCache()
        let first = try await cache.previewResources(for: item)
        cache.invalidate(item.selection)
        let next = try await cache.previewResources(for: item)
        XCTAssertFalse(first === next)
        XCTAssertEqual(cache.resourceLoadCount, 2)
    }

    func testPreviewShellDoesNotLoadBuiltInImage() {
        let view = PetOverlayView(previewPlaceholder: ())
        XCTAssertNil(view.layer?.contents)
        XCTAssertNil(view.displayedAtlasID)
    }

    func testHiddenPreviewLoadsFirstFrameWithoutKeepingTimerAlive() async throws {
        let item = try Self.sampleItem()
        let scheduler = PreviewTestScheduler()
        let coordinator = PetAnimationPreviewView.Coordinator(scheduler: scheduler)
        let view = PetOverlayView(previewPlaceholder: ())
        let displayed = expectation(description: "Preview first frame")
        view.onDisplayedFrameChange = { displayed.fulfill() }
        coordinator.attach(to: view)
        defer { coordinator.stop() }
        coordinator.update(item: item, motionID: item.definition.defaultMotionID,
                           playsAnimation: true, cache: PetPresentationResourceCache(), view: view)
        await fulfillment(of: [displayed], timeout: 3)
        XCTAssertNotNil(view.displayedAtlasID)
        XCTAssertNil(scheduler.action, "A preview without a visible window must not keep a frame timer")
    }

    func testPreviewCoordinatorReloadsInvalidatedImageWithUnchangedDefinition() async throws {
        let item = try Self.sampleItem()
        let cache = PetPresentationResourceCache()
        let coordinator = PetAnimationPreviewView.Coordinator()
        let view = PetOverlayView(previewPlaceholder: ())
        coordinator.attach(to: view)
        defer { coordinator.stop() }
        let first = expectation(description: "First preview")
        view.onDisplayedFrameChange = { first.fulfill() }
        coordinator.update(item: item, motionID: item.definition.defaultMotionID,
                           playsAnimation: false, cache: cache, view: view)
        await fulfillment(of: [first], timeout: 3)
        cache.invalidate(item.selection)
        let refreshed = expectation(description: "Refreshed preview")
        view.onDisplayedFrameChange = { refreshed.fulfill() }
        coordinator.update(item: item, motionID: item.definition.defaultMotionID,
                           playsAnimation: false, cache: cache, view: view)
        await fulfillment(of: [refreshed], timeout: 3)
        XCTAssertEqual(cache.resourceLoadCount, 2)
    }

    private static func sampleItem() throws -> PetLibraryItem {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("shared/Samples/ReadOnlySample.monglepet")
        let package = try PetPackageLoader().loadPackage(at: root)
        let installed = InstalledPetPackage(installationID: UUID(), rootURL: root, package: package)
        return PetLibraryItem(selection: .installed(installed.installationID), metadata: package.metadata,
                              previewURL: package.previewURL, definition: package.definition,
                              installedPackage: installed)
    }


    private static func makeImage(width: Int, height: Int) throws -> CGImage {
        let colorSpace = CGColorSpaceCreateDeviceRGB()
        let context = try XCTUnwrap(
            CGContext(
                data: nil,
                width: width,
                height: height,
                bitsPerComponent: 8,
                bytesPerRow: width * 4,
                space: colorSpace,
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
            )
        )
        context.setFillColor(NSColor.white.cgColor)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        return try XCTUnwrap(context.makeImage())
    }
}

@MainActor
private final class PreviewTestScheduler: FrameScheduling {
    var action: (() -> Void)?
    func schedule(after delay: Duration, action: @escaping () -> Void) { self.action = action }
    func cancel() { action = nil }
}
