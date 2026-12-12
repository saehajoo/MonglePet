import AppKit
import Combine
import Sparkle
import SwiftUI

/// The Preview feed contains whole app ZIPs only. Build numbers increase across releases.
nonisolated enum PreviewUpdatePolicy {
    static func accepts(
        _ url: URL?, version: String, build: String, installed: MonglePetAppVersionInfo
    ) -> Bool {
        guard let url, let release = SemanticVersion(version),
              release >= installed.semanticVersion,
              let current = Int(installed.buildNumber),
              let next = Int(build), String(next) == build, next > current else {
            return false
        }
        let prefix = "https://github.com/saehajoo/MonglePet/releases/download/macos-v\(release)-preview."
        let suffix = "/MonglePet-\(release)-build.\(next)-preview.zip"
        let address = url.absoluteString
        guard address.hasPrefix(prefix), address.hasSuffix(suffix) else { return false }
        let preview = address.dropFirst(prefix.count).dropLast(suffix.count)
        guard let number = Int(preview) else { return false }
        return number > 0 && String(number) == preview
    }
}

@MainActor
final class AppUpdates: NSObject, ObservableObject, SPUUpdaterDelegate, SPUStandardUserDriverDelegate {
    @Published private var controller: SPUStandardUpdaterController?
    private var prepareForRestart: () -> Bool = { false }
    var onReminder: ((String?) -> Void)?

    @Published private(set) var automatic = false
    @Published private(set) var canCheck = false
    @Published private(set) var lastCheck: Date?
    @Published private(set) var available: String?
    @Published private(set) var failure: String?

    var isReady: Bool { controller != nil }

    func start(prepareForRestart: @escaping () -> Bool) {
        guard controller == nil else { return }
        self.prepareForRestart = prepareForRestart
        let driver = SPUStandardUpdaterController(
            startingUpdater: false, updaterDelegate: self, userDriverDelegate: self
        )
        let updater = driver.updater
        do {
            try updater.start()
        } catch {
            failure = "업데이트를 시작할 수 없습니다. \(error.localizedDescription)"
            return
        }
        controller = driver
        updater.publisher(for: \.canCheckForUpdates)
            .assign(to: &$canCheck)
        updater.publisher(for: \.lastUpdateCheckDate)
            .assign(to: &$lastCheck)
        updater.publisher(for: \.automaticallyChecksForUpdates)
            .assign(to: &$automatic)
    }

    func setAutomatic(_ enabled: Bool) {
        controller?.updater.automaticallyChecksForUpdates = enabled
    }

    func check() {
        guard let updater = controller?.updater, updater.canCheckForUpdates else { return }
        failure = nil
        updater.checkForUpdates()
    }

    func updater(
        _ updater: SPUUpdater, shouldProceedWithUpdate item: SUAppcastItem,
        updateCheck: SPUUpdateCheck
    ) throws {
        guard item.installationType == "application", !item.isDeltaUpdate, !item.isInformationOnlyUpdate,
              PreviewUpdatePolicy.accepts(
                item.fileURL, version: item.displayVersionString,
                build: item.versionString, installed: MonglePetAppVersion.current
              ) else {
            throw NSError(domain: "MonglePet.AppUpdates", code: 1, userInfo: [
                NSLocalizedDescriptionKey: "몽글펫 macOS Preview 배포 파일을 확인할 수 없습니다."
            ])
        }
    }

    func updaterShouldRelaunchApplication(_ updater: SPUUpdater) -> Bool {
        guard prepareForRestart() else {
            let alert = NSAlert()
            alert.messageText = "업데이트를 잠시 중단했습니다."
            alert.informativeText = "편집 창을 닫고, 내보내기와 설정 저장을 마친 뒤 다시 시도해 주세요."
            alert.runModal()
            return false
        }
        return true
    }

    func updater(_ updater: SPUUpdater, didFinishLoading appcast: SUAppcast) {
        failure = nil
    }

    func userDidCancelDownload(_ updater: SPUUpdater) {
        failure = nil
    }

    func updater(_ updater: SPUUpdater, didAbortWithError error: Error) {
        let reason = error as NSError
        if reason.domain == SUSparkleErrorDomain,
           reason.code == SUError.noUpdateError.rawValue || reason.code == SUError.installationCanceledError.rawValue {
            return
        }
        if reason.code == NSUserCancelledError || reason.code == NSURLErrorCancelled { return }
        failure = "업데이트를 완료하지 못했습니다. \(error.localizedDescription)"
    }

    // Menu-bar apps may have no active window. Show a quiet reminder until the
    // user opens the update, then let Sparkle handle download, cancel and install.
    var supportsGentleScheduledUpdateReminders: Bool { true }

    func standardUserDriverShouldHandleShowingScheduledUpdate(
        _ update: SUAppcastItem, andInImmediateFocus immediateFocus: Bool
    ) -> Bool {
        immediateFocus
    }

    func standardUserDriverWillHandleShowingUpdate(
        _ handleShowingUpdate: Bool, forUpdate update: SUAppcastItem, state: SPUUserUpdateState
    ) {
        failure = nil
        available = update.displayVersionString
        if !handleShowingUpdate { onReminder?(available) }
    }

    func standardUserDriverWillFinishUpdateSession() {
        available = nil
        onReminder?(nil)
    }
}

struct AppUpdateSection: View {
    @ObservedObject var updates: AppUpdates

    var body: some View {
        Section("앱 업데이트") {
            Toggle("자동으로 업데이트 확인", isOn: Binding(
                get: { updates.automatic }, set: { updates.setAutomatic($0) }
            ))
            .disabled(!updates.isReady)
            .accessibilityIdentifier("monglepet.settings.automaticUpdates")
            HStack {
                if let version = updates.available {
                    Text("새 버전 \(version) 사용 가능")
                } else if let date = updates.lastCheck {
                    Text("마지막 확인 \(date.formatted(date: .abbreviated, time: .shortened))")
                } else {
                    Text("아직 확인하지 않았습니다.")
                }
                Spacer()
                Button(updates.available == nil ? "지금 확인…" : "업데이트 보기…") {
                    updates.check()
                }
                .disabled(!updates.canCheck)
                .accessibilityIdentifier("monglepet.settings.checkForUpdates")
            }
            if let failure = updates.failure {
                Text(failure).foregroundStyle(.orange)
                Link("GitHub에서 배포 목록 보기", destination: URL(string: "https://github.com/saehajoo/MonglePet/releases")!)
            }
            Text("앱 시작 시와 실행 중에 하루 한 번 GitHub에서 새 macOS Preview를 확인합니다. 다운로드와 설치는 직접 선택합니다.")
                .font(.caption)
                .foregroundStyle(.secondary)
        }
    }
}
