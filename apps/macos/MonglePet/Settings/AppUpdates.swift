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

nonisolated struct PreviewUpdateNotice: Equatable {
    let version: String
    let build: String
    let required: Bool
    let notes: String?

    var priority: String { required ? "필수 업데이트" : "권장 업데이트" }
    var title: String { "몽글펫 \(version) (\(build)) \(priority)" }

    init(version: String, build: String, required: Bool, notes: String?) {
        self.version = version
        self.build = build
        self.required = required
        self.notes = notes
    }

    @MainActor init(_ item: SUAppcastItem) {
        self.init(version: item.displayVersionString, build: item.versionString,
                  required: item.isCriticalUpdate, notes: item.itemDescription)
    }

    func needsDialog(userInitiated: Bool) -> Bool {
        required || userInitiated
    }
}

/// Sparkle's default critical alert hides both Skip and Later. Keep Later available
/// without stopping the pet or reserving a session for a quiet recommendation.
@MainActor
final class PreviewUpdateDriver: SPUStandardUserDriver {
    private var alert: NSAlert?
    private var respond: ((SPUUserUpdateChoice) -> Void)?

    override func showUpdateFound(
        with item: SUAppcastItem, state: SPUUserUpdateState,
        reply: @escaping (SPUUserUpdateChoice) -> Void
    ) {
        let notice = PreviewUpdateNotice(item)
        guard state.stage == .notDownloaded else {
            super.showUpdateFound(with: item, state: state, reply: reply)
            return
        }
        guard notice.needsDialog(userInitiated: state.userInitiated) else {
            reply(.dismiss)
            return
        }
        guard notice.required else {
            super.showUpdateFound(with: item, state: state, reply: reply)
            return
        }

        super.dismissUpdateInstallation()
        let prompt = NSAlert()
        prompt.alertStyle = .warning
        prompt.messageText = notice.title
        let summary = String((notice.notes ?? "").prefix(360))
        prompt.informativeText = [
            "현재 버전은 \(MonglePetAppVersion.current.displayText)입니다.",
            summary, "지금 설치하지 않아도 몽글펫을 계속 사용할 수 있습니다."
        ].filter { !$0.isEmpty }.joined(separator: "\n\n")
        let download = prompt.addButton(withTitle: "업데이트 다운로드")
        let later = prompt.addButton(withTitle: "나중에")
        // This modeless window is displayed directly, outside NSAlert.runModal().
        prompt.layout()
        download.target = self
        download.action = #selector(downloadUpdate)
        later.target = self
        later.action = #selector(remindLater)
        later.keyEquivalent = "\u{1b}"
        alert = prompt
        respond = reply
        prompt.window.center()
        showUpdateInFocus()
    }

    override func showUpdateInFocus() {
        guard let alert else {
            super.showUpdateInFocus()
            return
        }
        NSApp.activate()
        alert.window.makeKeyAndOrderFront(nil)
    }

    @objc private func downloadUpdate() { finish(.install) }
    @objc private func remindLater() { finish(.dismiss) }

    private func finish(_ choice: SPUUserUpdateChoice) {
        let reply = respond
        dismissUpdateInstallation()
        reply?(choice)
    }

    override func dismissUpdateInstallation() {
        respond = nil
        alert?.window.orderOut(nil)
        alert = nil
        super.dismissUpdateInstallation()
    }
}

@MainActor
final class AppUpdates: NSObject, ObservableObject, SPUUpdaterDelegate, SPUStandardUserDriverDelegate {
    private var updater: SPUUpdater?
    private var prepareForRestart: () -> Bool = { false }
    var onReminder: ((PreviewUpdateNotice?) -> Void)?

    @Published private(set) var canCheck = false
    @Published private(set) var lastCheck: Date?
    @Published private(set) var available: PreviewUpdateNotice? {
        didSet { onReminder?(available) }
    }
    @Published private(set) var failure: String?

    func start(prepareForRestart: @escaping () -> Bool) {
        guard updater == nil else { return }
        self.prepareForRestart = prepareForRestart
        let driver = PreviewUpdateDriver(hostBundle: .main, delegate: self)
        let updater = SPUUpdater(hostBundle: .main, applicationBundle: .main, userDriver: driver, delegate: self)
        do {
            try updater.start()
        } catch {
            failure = "업데이트를 시작할 수 없습니다. \(error.localizedDescription)"
            return
        }
        self.updater = updater
        updater.publisher(for: \.canCheckForUpdates).assign(to: &$canCheck)
        updater.publisher(for: \.lastUpdateCheckDate).assign(to: &$lastCheck)

        // Migrate the old opt-out. Start one check before Sparkle schedules its first
        // cycle on the next run loop. Sparkle owns subsequent 24-hour checks.
        if !updater.automaticallyChecksForUpdates {
            updater.automaticallyChecksForUpdates = true
        }
        updater.checkForUpdatesInBackground()
    }

    func check() {
        guard let updater, updater.canCheckForUpdates else { return }
        failure = nil
        updater.checkForUpdates()
    }

    func updater(
        _ updater: SPUUpdater, shouldProceedWithUpdate item: SUAppcastItem,
        updateCheck: SPUUpdateCheck
    ) throws {
        guard item.installationType == "application", !item.isDeltaUpdate, !item.isInformationOnlyUpdate,
              !item.isMajorUpgrade,
              PreviewUpdatePolicy.accepts(
                item.fileURL, version: item.displayVersionString,
                build: item.versionString, installed: MonglePetAppVersion.current
              ) else {
            throw NSError(domain: "MonglePet.AppUpdates", code: 1, userInfo: [
                NSLocalizedDescriptionKey: "몽글펫 macOS Preview 배포 파일을 확인할 수 없습니다."
            ])
        }

        // Sparkle evaluates the signed criticalUpdate threshold against CFBundleVersion.
        available = PreviewUpdateNotice(item)
    }

    func updaterDidNotFindUpdate(_ updater: SPUUpdater) {
        available = nil
    }

    func updater(
        _ updater: SPUUpdater, userDidMake choice: SPUUserUpdateChoice,
        forUpdate item: SUAppcastItem, state: SPUUserUpdateState
    ) {
        if choice == .skip && !item.isCriticalUpdate { available = nil }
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

    var supportsGentleScheduledUpdateReminders: Bool { true }

    func standardUserDriverShouldHandleShowingScheduledUpdate(
        _ update: SUAppcastItem, andInImmediateFocus immediateFocus: Bool
    ) -> Bool {
        update.isCriticalUpdate
    }
}

struct AppUpdateSection: View {
    @ObservedObject var updates: AppUpdates

    var body: some View {
        Section("앱 업데이트") {
            if let notice = updates.available {
                LabeledContent("최신 버전", value: "\(notice.version) (\(notice.build))")
                Label(notice.priority, systemImage: notice.required ? "exclamationmark.triangle.fill" : "arrow.up.circle")
                    .foregroundStyle(notice.required ? Color.orange : Color.accentColor)
                if let notes = notice.notes, !notes.isEmpty {
                    DisclosureGroup("변경사항 보기") {
                        Text(verbatim: notes).textSelection(.enabled)
                    }
                    .id(notice.build)
                }
            }
            HStack {
                if let date = updates.lastCheck {
                    Text("마지막 확인 \(date.formatted(date: .abbreviated, time: .shortened))")
                } else {
                    Text("아직 확인하지 않았습니다.")
                }
                Spacer()
                Button(updates.available == nil ? "업데이트 확인…" : "업데이트 보기…") {
                    updates.check()
                }
                .disabled(!updates.canCheck)
                .accessibilityIdentifier("monglepet.settings.checkForUpdates")
            }
            if let failure = updates.failure {
                Text(failure).foregroundStyle(.orange)
                Link("GitHub에서 배포 목록 보기", destination: URL(string: "https://github.com/saehajoo/MonglePet/releases")!)
            }
            Text("앱을 시작할 때마다, 실행 중에는 24시간마다 GitHub에서 확인합니다. 필수 업데이트도 나중에 설치할 수 있습니다.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .accessibilityIdentifier("monglepet.settings.updateSchedule")
        }
    }
}
