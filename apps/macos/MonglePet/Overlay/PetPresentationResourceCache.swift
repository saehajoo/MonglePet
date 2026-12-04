import AppKit
import SwiftUI

private struct PresentationCacheKey: EnvironmentKey {
    nonisolated static let defaultValue: PetPresentationResourceCache? = nil
}

extension EnvironmentValues {
    var petPresentationResourceCache: PetPresentationResourceCache? {
        get { self[PresentationCacheKey.self] }
        set { self[PresentationCacheKey.self] = newValue }
    }
}

private actor PreviewAtlasDecoder {
    func load(_ atlases: [PetAtlasResource]) throws -> [PetAtlasImage] {
        try PetPresentationResourceLoader.loadAtlases(from: atlases)
    }
}

@MainActor
final class PetPresentationResources {
    let atlases: [PetAtlasImage]

    private var alphaMasks: [PetAlphaMaskCacheKey: PetFrameAlphaMask] = [:]
    private var alphaMaskOrder: [PetAlphaMaskCacheKey] = []
    private let maximumAlphaMaskCount: Int
    private let alphaMaskBuilder: (CGImage, PixelRect) -> PetFrameAlphaMask?

    init(
        atlases: [PetAtlasImage],
        maximumAlphaMaskCount: Int = 256,
        alphaMaskBuilder: @escaping (CGImage, PixelRect)
            -> PetFrameAlphaMask? = { image, sourceRect in
                PetFrameAlphaMaskBuilder.make(
                    atlasImage: image,
                    sourceRect: sourceRect
                )
            }
    ) {
        self.atlases = atlases
        self.maximumAlphaMaskCount = max(maximumAlphaMaskCount, 1)
        self.alphaMaskBuilder = alphaMaskBuilder
    }

    func alphaMask(
        for frame: MotionFrame,
        atlas: PetAtlasImage
    ) -> PetFrameAlphaMask? {
        let key = PetAlphaMaskCacheKey(
            atlasID: frame.atlasID,
            sourceRect: frame.sourceRect
        )
        if let cached = alphaMasks[key] {
            return cached
        }
        guard let mask = alphaMaskBuilder(atlas.image, frame.sourceRect) else {
            return nil
        }
        if alphaMasks.count >= maximumAlphaMaskCount,
           let oldestKey = alphaMaskOrder.first {
            alphaMasks.removeValue(forKey: oldestKey)
            alphaMaskOrder.removeFirst()
        }
        alphaMasks[key] = mask
        alphaMaskOrder.append(key)
        return mask
    }

    var cachedAlphaMaskCount: Int {
        alphaMasks.count
    }
}

private nonisolated struct PetAlphaMaskCacheKey: Hashable, Sendable {
    let atlasID: String
    let x: Int
    let y: Int
    let width: Int
    let height: Int

    init(atlasID: String, sourceRect: PixelRect) {
        self.atlasID = atlasID
        x = sourceRect.x
        y = sourceRect.y
        width = sourceRect.width
        height = sourceRect.height
    }
}

@MainActor
final class PetPresentationResourceCache {
    private let previewDecoder = PreviewAtlasDecoder()
    private var generations: [PetLibrarySelection: Int] = [:]
    private var previewLoads: [PetLibrarySelection: Task<[PetAtlasImage], Error>] = [:]
    private final class WeakResources {
        weak var value: PetPresentationResources?

        init(_ value: PetPresentationResources) {
            self.value = value
        }
    }

    private var resourcesBySelection:
        [PetLibrarySelection: WeakResources] = [:]
    private(set) var resourceLoadCount = 0

    func builtInResources() throws -> PetPresentationResources {
        if let cached = resourcesBySelection[.builtIn]?.value {
            return cached
        }
        let resources = PetPresentationResources(
            atlases: try PetPresentationResourceLoader.loadBuiltInAtlases()
        )
        resourcesBySelection[.builtIn] = WeakResources(resources)
        resourceLoadCount += 1
        return resources
    }

    func resources(for item: PetLibraryItem) throws
        -> PetPresentationResources {
        if item.isBuiltIn {
            return try builtInResources()
        }
        if let cached = resourcesBySelection[item.selection]?.value {
            return cached
        }
        let resources = PetPresentationResources(
            atlases: try PetPresentationResourceLoader.loadAtlases(for: item)
        )
        resourcesBySelection[item.selection] = WeakResources(resources)
        resourceLoadCount += 1
        return resources
    }

    func invalidate(_ selection: PetLibrarySelection) {
        generations[selection, default: 0] += 1
        previewLoads.removeValue(forKey: selection)?.cancel()
        resourcesBySelection.removeValue(forKey: selection)
    }

    func generation(for selection: PetLibrarySelection) -> Int {
        generations[selection, default: 0]
    }

    func previewResources(for item: PetLibraryItem) async throws -> PetPresentationResources {
        if let cached = resourcesBySelection[item.selection]?.value { return cached }
        if item.isBuiltIn { return try builtInResources() }
        guard let package = item.installedPackage else {
            throw PetPresentationLoadingError.missingAtlas(item.definition.id)
        }
        let generation = generations[item.selection, default: 0]
        let task: Task<[PetAtlasImage], Error>
        if let pending = previewLoads[item.selection] {
            task = pending
        } else {
            task = Task { [previewDecoder] in
                try await previewDecoder.load(package.package.atlases)
            }
            previewLoads[item.selection] = task
        }
        do {
            let atlases = try await task.value
            guard generations[item.selection, default: 0] == generation else {
                throw CancellationError()
            }
            previewLoads[item.selection] = nil
            if let cached = resourcesBySelection[item.selection]?.value { return cached }
            let resources = PetPresentationResources(atlases: atlases)
            resourcesBySelection[item.selection] = WeakResources(resources)
            resourceLoadCount += 1
            return resources
        } catch {
            if generations[item.selection, default: 0] == generation {
                previewLoads[item.selection] = nil
            }
            throw error
        }
    }

    func removeReleasedEntries() {
        resourcesBySelection = resourcesBySelection.filter {
            $0.value.value != nil
        }
    }

    var liveResourceCount: Int {
        resourcesBySelection.values.reduce(into: 0) { count, box in
            if box.value != nil {
                count += 1
            }
        }
    }
}
