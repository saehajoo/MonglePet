import Foundation

nonisolated enum AppSettingsV17Mapper {
    static func domainSettings(
        from stored: StoredAppSettingsV17,
        idGenerator: () -> UUID = UUID.init
    ) -> (settings: AppSettings, issues: [SettingsRecoveryIssue]) {
        let mapped = AppSettingsV16Mapper.domainSettings(
            from: stored.legacy, idGenerator: idGenerator)
        guard let global = stored.globalMovementBoundary,
            let boundary = domainBoundary(global.boundary), boundary.isValid
        else {
            return (mapped.settings, mapped.issues + [.invalidField("globalMovementBoundary")])
        }
        return (
            mapped.settings.replacingGlobalMovementBoundary(
                GlobalMovementBoundarySettings(isEnabled: global.isEnabled, boundary: boundary)
            ),
            mapped.issues
        )
    }

    static func storedSettings(from settings: AppSettings) throws -> StoredAppSettingsV17 {
        let global = settings.globalMovementBoundary
        guard global.boundary.isValid else {
            throw AppSettingsMappingError.invalidSettings("globalMovementBoundary")
        }
        let mode: String =
            switch global.boundary.mode {
            case .allDisplays: "allDisplays"
            case .selectedDisplay: "selectedDisplay"
            case .customArea: "customArea"
            }
        return StoredAppSettingsV17(
            legacy: try AppSettingsV16Mapper.storedSettings(from: settings),
            globalMovementBoundary: StoredGlobalMovementBoundaryV17(
                isEnabled: global.isEnabled,
                boundary: StoredMovementBoundarySettingsV4(
                    mode: mode,
                    screenIdentifier: global.boundary.screenIdentifier,
                    normalizedRect: global.boundary.normalizedRect.map {
                        StoredNormalizedMovementRectV4(
                            x: $0.x, y: $0.y, width: $0.width, height: $0.height)
                    }
                )
            )
        )
    }

    private static func domainBoundary(_ stored: StoredMovementBoundarySettingsV4)
        -> MovementBoundarySettings?
    {
        let mode: MovementBoundaryMode
        switch stored.mode {
        case "allDisplays": mode = .allDisplays
        case "selectedDisplay": mode = .selectedDisplay
        case "customArea": mode = .customArea
        default: return nil
        }
        return MovementBoundarySettings(
            mode: mode,
            screenIdentifier: stored.screenIdentifier,
            normalizedRect: stored.normalizedRect.map {
                NormalizedMovementRect(x: $0.x, y: $0.y, width: $0.width, height: $0.height)
            }
        )
    }
}
