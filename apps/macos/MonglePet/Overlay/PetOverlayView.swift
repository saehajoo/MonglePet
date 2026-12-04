import AppKit

nonisolated struct PetAtlasImage: Sendable {
    let id: String
    let image: CGImage
    let pixelSize: PixelSize
}

@MainActor
final class PetOverlayView: NSView {
    var onDragBegan: (() -> Void)?
    var onDragEnded: ((Bool) -> Void)?
    var onDisplayedFrameChange: (() -> Void)?
    var onPreviewVisibilityChange: (() -> Void)?
    var allowsWindowDragging = true

    private var resources: PetPresentationResources
    private var atlases: [String: PetAtlasImage]
    private(set) var displayedAtlasID: String?
    private var displayedFrame: MotionFrame?

    var atlasPixelSize: PixelSize {
        atlases.values.first?.pixelSize ?? PixelSize(width: 1, height: 1)
    }

    /// Empty preview shell: do not decode the built-in pet just to show another pet.
    init(previewPlaceholder: Void) {
        resources = PetPresentationResources(atlases: [])
        atlases = [:]
        super.init(frame: .zero)
        wantsLayer = true
        layer?.backgroundColor = NSColor.clear.cgColor
        layer?.contentsGravity = .resizeAspect
        layer?.magnificationFilter = .linear
        layer?.minificationFilter = .linear
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        setAccessibilityLabel("미리보기 준비 중")
    }

    init?(atlasID: String, image: NSImage) {
        var proposedRect = NSRect(origin: .zero, size: image.size)
        guard let cgImage = image.cgImage(
            forProposedRect: &proposedRect,
            context: nil,
            hints: nil
        ) else {
            return nil
        }

        let atlas = PetAtlasImage(
            id: atlasID,
            image: cgImage,
            pixelSize: PixelSize(width: cgImage.width, height: cgImage.height)
        )
        resources = PetPresentationResources(atlases: [atlas])
        atlases = [atlasID: atlas]
        super.init(frame: .zero)

        wantsLayer = true
        layer?.backgroundColor = NSColor.clear.cgColor
        layer?.contents = cgImage
        layer?.contentsGravity = .resizeAspect
        layer?.magnificationFilter = .linear
        layer?.minificationFilter = .linear

        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        setAccessibilityLabel("몽글이")
        setAccessibilityIdentifier("monglepet.overlay.pet")
    }

    init?(resources: PetPresentationResources, atlasID: String) {
        guard let atlas = resources.atlases.first(where: {
            $0.id == atlasID
        }) else {
            return nil
        }
        self.resources = resources
        atlases = Dictionary(
            uniqueKeysWithValues: resources.atlases.map { ($0.id, $0) }
        )
        super.init(frame: .zero)

        wantsLayer = true
        layer?.backgroundColor = NSColor.clear.cgColor
        layer?.contents = atlas.image
        layer?.contentsGravity = .resizeAspect
        layer?.magnificationFilter = .linear
        layer?.minificationFilter = .linear

        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        setAccessibilityLabel("몽글이")
        setAccessibilityIdentifier("monglepet.overlay.pet")
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        onPreviewVisibilityChange?()
    }

    override func viewDidHide() {
        super.viewDidHide()
        onPreviewVisibilityChange?()
    }

    override func viewDidUnhide() {
        super.viewDidUnhide()
        onPreviewVisibilityChange?()
    }

    func setPixelArtRendering(_ isEnabled: Bool) {
        layer?.magnificationFilter = isEnabled ? .nearest : .linear
        layer?.minificationFilter = isEnabled ? .nearest : .linear
    }

    @discardableResult
    func display(_ frame: MotionFrame) -> Bool {
        guard
            let atlas = atlases[frame.atlasID],
            frame.sourceRect.isContained(in: atlas.pixelSize)
        else {
            return false
        }

        guard displayedFrame != frame else {
            return true
        }

        let sourceRect = frame.sourceRect
        let atlasWidth = CGFloat(atlas.pixelSize.width)
        let atlasHeight = CGFloat(atlas.pixelSize.height)
        let normalizedRect = CGRect(
            x: CGFloat(sourceRect.x) / atlasWidth,
            y: CGFloat(atlas.pixelSize.height - sourceRect.y - sourceRect.height) / atlasHeight,
            width: CGFloat(sourceRect.width) / atlasWidth,
            height: CGFloat(sourceRect.height) / atlasHeight
        )

        CATransaction.begin()
        CATransaction.setDisableActions(true)
        if displayedAtlasID != atlas.id {
            layer?.contents = atlas.image
            displayedAtlasID = atlas.id
        }
        layer?.contentsRect = normalizedRect
        CATransaction.commit()
        displayedFrame = frame
        onDisplayedFrameChange?()
        return true
    }

    func replaceAtlases(_ atlases: [PetAtlasImage], accessibilityLabel: String) {
        replaceResources(
            PetPresentationResources(atlases: atlases),
            accessibilityLabel: accessibilityLabel
        )
    }

    func replaceResources(
        _ resources: PetPresentationResources,
        accessibilityLabel: String
    ) {
        self.resources = resources
        let atlases = resources.atlases
        self.atlases = Dictionary(uniqueKeysWithValues: atlases.map { ($0.id, $0) })
        displayedAtlasID = nil
        displayedFrame = nil
        layer?.contents = nil
        layer?.contentsRect = CGRect(x: 0, y: 0, width: 1, height: 1)
        setAccessibilityLabel(accessibilityLabel)
    }

    func containsVisibleContent(at point: NSPoint) -> Bool {
        guard let displayedFrame,
              let atlas = atlases[displayedFrame.atlasID],
              let normalizedPoint = PetFrameAlphaMask.normalizedContentPoint(
                  pointX: point.x,
                  pointY: point.y,
                  boundsWidth: bounds.width,
                  boundsHeight: bounds.height,
                  contentWidth: Double(displayedFrame.sourceRect.width),
                  contentHeight: Double(displayedFrame.sourceRect.height)
              ),
              let alphaMask = alphaMask(
                  for: displayedFrame,
                  atlas: atlas
              ) else {
            return false
        }

        return alphaMask.containsVisiblePixel(
            normalizedX: normalizedPoint.x,
            // NSView is bottom-origin; decoded image mask rows are top-origin.
            normalizedY: 1 - normalizedPoint.y
        )
    }

    func visibleContentBounds() -> NSRect? {
        guard let displayedFrame,
              let atlas = atlases[displayedFrame.atlasID],
              let maskBounds = alphaMask(
                  for: displayedFrame,
                  atlas: atlas
              )?.normalizedVisibleBounds else {
            return nil
        }
        let contentWidth = Double(displayedFrame.sourceRect.width)
        let contentHeight = Double(displayedFrame.sourceRect.height)
        guard contentWidth > 0, contentHeight > 0,
              bounds.width > 0, bounds.height > 0 else {
            return nil
        }
        let scale = min(
            Double(bounds.width) / contentWidth,
            Double(bounds.height) / contentHeight
        )
        let displayedWidth = contentWidth * scale
        let displayedHeight = contentHeight * scale
        let minimumX = (Double(bounds.width) - displayedWidth) / 2
        let minimumY = (Double(bounds.height) - displayedHeight) / 2
        return NSRect(
            x: minimumX + maskBounds.minX * displayedWidth,
            y: minimumY + (1 - maskBounds.maxY) * displayedHeight,
            width: maskBounds.width * displayedWidth,
            height: maskBounds.height * displayedHeight
        )
    }

    override func mouseDown(with event: NSEvent) {
        guard allowsWindowDragging else {
            return
        }
        let initialOrigin = window?.frame.origin
        onDragBegan?()
        window?.performDrag(with: event)
        let finalOrigin = window?.frame.origin
        let didMove = Self.didMove(
            from: initialOrigin,
            to: finalOrigin
        )
        onDragEnded?(didMove)
    }

    nonisolated static func didMove(
        from initialOrigin: NSPoint?,
        to finalOrigin: NSPoint?,
        threshold: CGFloat = 3
    ) -> Bool {
        guard
            let initialOrigin,
            let finalOrigin,
            threshold.isFinite,
            threshold >= 0
        else {
            return false
        }
        return hypot(
            finalOrigin.x - initialOrigin.x,
            finalOrigin.y - initialOrigin.y
        ) >= threshold
    }

    private func alphaMask(
        for frame: MotionFrame,
        atlas: PetAtlasImage
    ) -> PetFrameAlphaMask? {
        resources.alphaMask(for: frame, atlas: atlas)
    }
}
