import Foundation

/// Device-local override; never part of a portable pet profile.
nonisolated struct StoredAppSettingsV17: Codable, Equatable, Sendable {
    let schemaVersion: Int
    let selectedPetInstanceID: String
    let activePetInstances: [StoredPetInstanceV11]
    let behaviorProfiles: [StoredPetProfileV16]
    let globalMovementBoundary: StoredGlobalMovementBoundaryV17?

    init(legacy: StoredAppSettingsV16, globalMovementBoundary: StoredGlobalMovementBoundaryV17?) {
        schemaVersion = 17
        selectedPetInstanceID = legacy.selectedPetInstanceID
        activePetInstances = legacy.activePetInstances
        behaviorProfiles = legacy.behaviorProfiles
        self.globalMovementBoundary = globalMovementBoundary
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        schemaVersion = try container.decode(Int.self, forKey: .schemaVersion)
        selectedPetInstanceID = try container.decode(String.self, forKey: .selectedPetInstanceID)
        activePetInstances = try container.decode(
            [StoredPetInstanceV11].self, forKey: .activePetInstances)
        behaviorProfiles = try container.decode(
            [StoredPetProfileV16].self, forKey: .behaviorProfiles)
        // A damaged global option must not discard independent pet settings.
        globalMovementBoundary = try? container.decode(
            StoredGlobalMovementBoundaryV17.self, forKey: .globalMovementBoundary)
    }

    var legacy: StoredAppSettingsV16 {
        StoredAppSettingsV16(
            schemaVersion: 16,
            selectedPetInstanceID: selectedPetInstanceID,
            activePetInstances: activePetInstances,
            behaviorProfiles: behaviorProfiles
        )
    }
}

nonisolated struct StoredGlobalMovementBoundaryV17: Codable, Equatable, Sendable {
    let isEnabled: Bool
    let boundary: StoredMovementBoundarySettingsV4
}

nonisolated enum AppSettingsV16ToV17MigrationError: Error, Equatable, Sendable {
    case unsupportedSourceSchema(Int)
}

nonisolated enum AppSettingsV16ToV17Migrator {
    static func migrate(_ stored: StoredAppSettingsV16) throws -> StoredAppSettingsV17 {
        guard stored.schemaVersion == 16 else {
            throw AppSettingsV16ToV17MigrationError.unsupportedSourceSchema(stored.schemaVersion)
        }
        return StoredAppSettingsV17(
            legacy: stored,
            globalMovementBoundary: StoredGlobalMovementBoundaryV17(
                isEnabled: false,
                boundary: StoredMovementBoundarySettingsV4(
                    mode: "allDisplays", screenIdentifier: nil, normalizedRect: nil)
            )
        )
    }
}
