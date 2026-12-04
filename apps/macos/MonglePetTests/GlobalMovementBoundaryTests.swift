import AppKit
import XCTest

@testable import MonglePet

final class GlobalMovementBoundaryTests: XCTestCase {
    private let individual = MovementBoundarySettings(
        mode: .selectedDisplay, screenIdentifier: "display-left", normalizedRect: nil)
    private let common = MovementBoundarySettings(
        mode: .customArea, screenIdentifier: "display-right", normalizedRect: .recommended)

    func testOverrideDoesNotIntersectIndividualBoundaryAndFallsBackOnDisconnect() {
        let global = GlobalMovementBoundarySettings(isEnabled: true, boundary: common)
        let screens = [
            PetMovementScreen(
                id: "display-left",
                visibleFrame: PetMovementRect(x: -1000, y: 0, width: 1000, height: 800)),
            PetMovementScreen(
                id: "display-right",
                visibleFrame: PetMovementRect(x: 0, y: 0, width: 2000, height: 1000)),
        ]
        let effective = global.effectiveBoundary(for: individual)
        let resolved = PetMovementGeometry.movementScreens(
            constrainedBy: effective, screens: screens)
        XCTAssertEqual(
            resolved,
            [
                PetMovementScreen(
                    id: "display-right",
                    visibleFrame: PetMovementRect(x: 200, y: 100, width: 1600, height: 800))
            ])
        XCTAssertEqual(
            PetMovementGeometry.movementScreens(constrainedBy: effective, screens: [screens[0]]),
            [screens[0]])
        XCTAssertEqual(
            PetMovementGeometry.movementScreens(constrainedBy: effective, screens: screens),
            resolved)
        XCTAssertEqual(
            GlobalMovementBoundarySettings(isEnabled: false, boundary: common).effectiveBoundary(
                for: individual), individual)
    }

    func testIndependentSettingsAndGlobalOptionSurviveMutationsAndRoundTrip() throws {
        let original = configuredSettings()
        let firstID = original.selectedPetInstanceID
        let global = GlobalMovementBoundarySettings(isEnabled: true, boundary: common)
        var settings = original.replacingGlobalMovementBoundary(global)
        settings = settings.addingPetInstance(for: .builtIn, usesSelectedOverlayFallback: false)
        let addedID = settings.selectedPetInstanceID
        XCTAssertEqual(settings.overlay.movementBoundary, .default)
        XCTAssertEqual(settings.globalMovementBoundary, global)
        settings = settings.replacingPetInstanceNickname("다른 펫", for: addedID)
        settings = settings.movingPetInstance(addedID, to: 0)
        settings = settings.selectingPetInstance(firstID)
        settings = settings.replacingSelectedPresentation(.tuckedAway)
        settings = settings.replacingActiveBehaviorProfile(
            try XCTUnwrap(settings.activeBehaviorProfile))
        settings = settings.removingUnreferencedBehaviorProfiles(for: .installed(UUID()))
        XCTAssertEqual(settings.overlay.movementBoundary, individual)
        XCTAssertEqual(settings.globalMovementBoundary, global)
        XCTAssertEqual(settings.runtimeSettings(for: addedID)?.globalMovementBoundary, global)
        let stored = try AppSettingsV17Mapper.storedSettings(from: settings)
        let roundTrip = AppSettingsV17Mapper.domainSettings(from: stored)
        XCTAssertTrue(roundTrip.issues.isEmpty)
        XCTAssertEqual(roundTrip.settings, settings)
        settings = settings.removingPetInstance(addedID)
        XCTAssertEqual(settings.globalMovementBoundary, global)
        settings = settings.replacingGlobalMovementBoundary(
            GlobalMovementBoundarySettings(isEnabled: false, boundary: common))
        XCTAssertEqual(settings.overlay.movementBoundary, individual)
        XCTAssertEqual(settings.globalMovementBoundary.boundary, common)
    }

    func testV16MigrationPreservesPetsAndStartsWithGlobalOptionOff() throws {
        let settings = configuredSettings()
        let legacy = try AppSettingsV16Mapper.storedSettings(from: settings)
        let migrated = try AppSettingsV16ToV17Migrator.migrate(legacy)
        XCTAssertEqual(migrated.schemaVersion, 17)
        XCTAssertEqual(migrated.activePetInstances, legacy.activePetInstances)
        XCTAssertEqual(migrated.behaviorProfiles, legacy.behaviorProfiles)
        let mapped = AppSettingsV17Mapper.domainSettings(from: migrated)
        XCTAssertTrue(mapped.issues.isEmpty)
        XCTAssertEqual(mapped.settings, settings)
        XCTAssertEqual(mapped.settings.globalMovementBoundary, .default)
    }

    func testMalformedGlobalOptionRecoversOnlyThatOption() throws {
        let expected = configuredSettings()
        let stored = try AppSettingsV17Mapper.storedSettings(from: expected)
        var json = try XCTUnwrap(
            JSONSerialization.jsonObject(with: JSONEncoder().encode(stored)) as? [String: Any])
        for invalid in ["invalid", ["isEnabled": true, "boundary": ["mode": "unknown"]]] as [Any] {
            json["globalMovementBoundary"] = invalid
            let decoded = try JSONDecoder().decode(
                StoredAppSettingsV17.self, from: JSONSerialization.data(withJSONObject: json))
            let mapped = AppSettingsV17Mapper.domainSettings(from: decoded)
            XCTAssertEqual(mapped.settings, expected)
            XCTAssertEqual(mapped.issues, [.invalidField("globalMovementBoundary")])
        }
    }

    @MainActor
    func testStoreMigrationAndSessionGlobalEditsPreservePerPetBoundaries() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
            UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let url = directory.appendingPathComponent("settings.json")
        let expected = configuredSettings()
        try JSONEncoder().encode(AppSettingsV16Mapper.storedSettings(from: expected)).write(to: url)
        let session = AppSettingsSession(store: AppSettingsStore(settingsURL: url))
        XCTAssertEqual(session.load().settings, expected)
        let global = GlobalMovementBoundarySettings(isEnabled: true, boundary: common)
        session.setGlobalMovementBoundary(global)
        session.setOverlayOpacity(0.5)
        let reloaded = AppSettingsStore(settingsURL: url).load()
        XCTAssertEqual(reloaded.settings.globalMovementBoundary, global)
        XCTAssertEqual(reloaded.settings.overlay.movementBoundary, individual)
        XCTAssertEqual(reloaded.settings.overlay.opacity, 0.5)
        XCTAssertEqual(
            try JSONDecoder().decode(StoredSchemaEnvelope.self, from: Data(contentsOf: url))
                .schemaVersion, 17)
    }

    @MainActor
    func testRuntimeUsesOverrideButGeometryPersistenceKeepsIndividualBoundary() throws {
        let base = configuredSettings()
        let window = PetWindowController()
        let runtime = PetRuntimeContext(
            instanceID: base.selectedPetInstanceID, petWindowController: window)
        defer { runtime.stop() }
        runtime.apply(settings: base, reason: .settingsChange)
        XCTAssertEqual(window.movementBoundary, individual)
        let origin = window.movementOrigin
        runtime.apply(
            settings: base.replacingGlobalMovementBoundary(
                GlobalMovementBoundarySettings(isEnabled: true, boundary: common)
            ), reason: .settingsChange)
        XCTAssertEqual(window.movementBoundary, common)
        XCTAssertEqual(window.currentOverlaySettings()?.movementBoundary, individual)
        XCTAssertEqual(window.movementOrigin, origin)  // fixed mode does not teleport
        runtime.apply(settings: base, reason: .settingsChange)
        XCTAssertEqual(window.movementBoundary, individual)
        XCTAssertEqual(window.movementOrigin, origin)
    }

    func testSharedV16ToV17Fixture() throws {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("shared/Fixtures/Settings")
        let legacy = try JSONDecoder().decode(
            StoredAppSettingsV16.self,
            from: Data(contentsOf: root.appendingPathComponent("schema-v16-global-boundary.json")))
        let expected = try JSONDecoder().decode(
            StoredAppSettingsV17.self,
            from: Data(
                contentsOf: root.appendingPathComponent("schema-v17-global-boundary.expected.json"))
        )
        XCTAssertEqual(try AppSettingsV16ToV17Migrator.migrate(legacy), expected)
        XCTAssertTrue(AppSettingsV17Mapper.domainSettings(from: expected).issues.isEmpty)
    }

    private func configuredSettings() -> AppSettings {
        AppSettings.default.replacingSelectedOverlay(
            OverlaySettings(
                screenIdentifier: nil, originX: 100, originY: 100, width: 192, clickThrough: false,
                movementBoundary: individual
            ))
    }
}
