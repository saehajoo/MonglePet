import AppKit
import SwiftUI

struct PetAnimationPreviewView: NSViewRepresentable {
    @Environment(\.petPresentationResourceCache) private var resourceCache
    let item: PetLibraryItem
    let motionID: String
    let playsAnimation: Bool

    init(item: PetLibraryItem, motionID: String, playsAnimation: Bool = true) {
        self.item = item
        self.motionID = motionID
        self.playsAnimation = playsAnimation
    }

    func makeCoordinator() -> Coordinator { Coordinator() }

    func makeNSView(context: Context) -> PetOverlayView {
        let view = PetOverlayView(previewPlaceholder: ())
        view.allowsWindowDragging = false
        view.setAccessibilityIdentifier("monglepet.settings.petPreview")
        context.coordinator.attach(to: view)
        return view
    }

    func updateNSView(_ view: PetOverlayView, context: Context) {
        context.coordinator.update(
            item: item, motionID: motionID,
            playsAnimation: playsAnimation, cache: resourceCache, view: view)
    }

    static func dismantleNSView(_ view: PetOverlayView, coordinator: Coordinator) {
        view.onPreviewVisibilityChange = nil
        coordinator.stop()
    }

    @MainActor
    final class Coordinator: NSObject {
        private let scheduler: any FrameScheduling
        private var framePlayer: FramePlayer?
        private weak var view: PetOverlayView?
        private let fallbackCache = PetPresentationResourceCache()
        private var loadTask: Task<Void, Never>?
        private var currentSelection: PetLibrarySelection?
        private var currentDefinition: PetDefinition?
        private var currentResourceGeneration: Int?
        private var requestedMotionID = ""
        private var wantsAnimation = false
        private var resourcesReady = false
        private var renderedMotionID: String?
        private var renderedAnimation: Bool?

        init(scheduler: any FrameScheduling = RunLoopFrameScheduler()) {
            self.scheduler = scheduler
            super.init()
        }

        func attach(to view: PetOverlayView) {
            self.view = view
            framePlayer = FramePlayer(scheduler: scheduler) { [weak view] frame in
                view?.display(frame)
            }
            view.onPreviewVisibilityChange = { [weak self] in self?.refreshVisibility() }
            for name in [
                NSWindow.didChangeOcclusionStateNotification,
                NSWindow.didBecomeKeyNotification, NSWindow.didDeminiaturizeNotification,
                NSView.boundsDidChangeNotification,
            ] {
                NotificationCenter.default.addObserver(
                    self, selector: #selector(visibilityChanged(_:)),
                    name: name, object: nil)
            }
            NotificationCenter.default.addObserver(
                self, selector: #selector(windowClosing(_:)),
                name: NSWindow.willCloseNotification, object: nil)
        }

        func update(
            item: PetLibraryItem, motionID: String, playsAnimation: Bool,
            cache: PetPresentationResourceCache?, view: PetOverlayView
        ) {
            requestedMotionID = motionID
            wantsAnimation = playsAnimation
            let cache = cache ?? fallbackCache
            let generation = cache.generation(for: item.selection)
            guard currentSelection != item.selection || currentDefinition != item.definition
                || currentResourceGeneration != generation else {
                renderRequestedMotion()
                return
            }
            loadTask?.cancel()
            framePlayer?.stop()
            resourcesReady = false
            currentSelection = item.selection
            currentDefinition = item.definition
            currentResourceGeneration = generation
            renderedMotionID = nil
            renderedAnimation = nil
            view.replaceAtlases([], accessibilityLabel: "\(item.metadata.displayName) 미리보기 준비 중")
            loadTask = Task { [weak self, weak view] in
                do {
                    let resources = try await cache.previewResources(for: item)
                    try Task.checkCancellation()
                    guard let self, let view else { return }
                    view.replaceResources(
                        resources, accessibilityLabel: "\(item.metadata.displayName) 애니메이션 미리보기")
                    self.resourcesReady = true
                    self.renderRequestedMotion()
                } catch {
                    guard !Task.isCancelled, let view else { return }
                    view.replaceAtlases(
                        [], accessibilityLabel: "\(item.metadata.displayName) 미리보기를 불러올 수 없음")
                }
            }
        }

        private func renderRequestedMotion() {
            guard resourcesReady, let view,
                let motion = currentDefinition?.motion(id: requestedMotionID)
                    ?? currentDefinition?.defaultMotion
            else { return }
            if renderedMotionID != motion.id || renderedAnimation != wantsAnimation {
                renderedMotionID = motion.id
                renderedAnimation = wantsAnimation
                if wantsAnimation {
                    framePlayer?.play(motion)
                } else {
                    framePlayer?.stop()
                    if let first = motion.frames.first { view.display(first) }
                }
            }
            refreshVisibility()
        }

        @objc private func visibilityChanged(_ notification: Notification) {
            if let window = notification.object as? NSWindow, window !== view?.window { return }
            if notification.name == NSView.boundsDidChangeNotification {
                guard let clip = notification.object as? NSClipView,
                    clip === view?.enclosingScrollView?.contentView else { return }
            }
            refreshVisibility()
        }

        @objc private func windowClosing(_ notification: Notification) {
            if notification.object as? NSWindow === view?.window { framePlayer?.pause() }
        }

        private func refreshVisibility() {
            guard wantsAnimation, resourcesReady else { return }
            if let view, let window = view.window, window.isVisible,
                window.occlusionState.contains(.visible), !view.isHiddenOrHasHiddenAncestor,
                !view.visibleRect.isEmpty
            {
                framePlayer?.resume()
            } else {
                framePlayer?.pause()
            }
        }

        func stop() {
            loadTask?.cancel()
            loadTask = nil
            framePlayer?.stop()
            NotificationCenter.default.removeObserver(self)
        }
    }
}
