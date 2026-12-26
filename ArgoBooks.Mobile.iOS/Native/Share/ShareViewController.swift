import UIKit
import UniformTypeIdentifiers

/// Takes photos and PDFs from the share sheet, leaves them in the folder the app shares with it, then opens the app's import screen.
@objc(ShareViewController)
final class ShareViewController: UIViewController {
    private static let appGroup = "group.com.argorobots.argobooks"
    private static let sharedLink = URL(string: "argobooks://capture/shared")!
    // The size of Gemini's whole inline request, so anything bigger could never be read anyway.
    private static let maxBytes: Int64 = 20 * 1024 * 1024

    private struct Entry: Encodable {
        let File: String
        let Name: String?
    }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .clear
        Task { await receive() }
    }

    private func receive() async {
        guard let container = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: Self.appGroup) else {
            finish(message: "Argo Books can't take files right now. Open the app and try again.")
            return
        }
        let stamp = ISO8601DateFormatter().string(from: Date()).filter { $0.isNumber }
        let batch = container.appendingPathComponent("incoming/\(stamp)-\(UUID().uuidString.prefix(8))", isDirectory: true)
        var entries: [Entry] = []
        do {
            try FileManager.default.createDirectory(at: batch, withIntermediateDirectories: true)
            let providers = (extensionContext?.inputItems as? [NSExtensionItem] ?? []).flatMap { $0.attachments ?? [] }
            for provider in providers {
                let target = batch.appendingPathComponent("\(entries.count + 1)")
                if let name = await copy(provider, to: target) {
                    entries.append(Entry(File: target.lastPathComponent, Name: name))
                }
            }
            if entries.isEmpty {
                try? FileManager.default.removeItem(at: batch)
                finish(message: "Argo Books can take photos and PDFs.")
                return
            }
            // The list is written last, so the app never takes a batch that is still being copied.
            try JSONEncoder().encode(entries).write(to: batch.appendingPathComponent("manifest.json"), options: .atomic)
        } catch {
            try? FileManager.default.removeItem(at: batch)
            finish(message: "The files couldn't be saved. Check there's free space, then try again.")
            return
        }

        if openApp() {
            extensionContext?.completeRequest(returningItems: nil)
        } else {
            finish(message: "Open Argo Books to add \(entries.count == 1 ? "it" : "them") to your books.", title: "Saved for Argo Books")
        }
    }

    // Copies one shared item and returns the name it had in the other app, or nil when it isn't a photo or PDF.
    private func copy(_ provider: NSItemProvider, to target: URL) async -> String? {
        let type: UTType
        if provider.hasItemConformingToTypeIdentifier(UTType.pdf.identifier) {
            type = .pdf
        } else if provider.hasItemConformingToTypeIdentifier(UTType.image.identifier) {
            type = .image
        } else {
            return nil
        }
        let name = provider.suggestedName

        if await copyFile(provider, type: type, to: target) {
            return name ?? ""
        }
        // Some apps share a picture only as an image in memory, with no file behind it.
        if type == .image, let image = try? await provider.loadItem(forTypeIdentifier: UTType.image.identifier) {
            var data: Data?
            if let picture = image as? UIImage {
                data = picture.jpegData(compressionQuality: 0.9)
            } else if let bytes = image as? Data {
                data = bytes
            } else if let url = image as? URL {
                data = try? Data(contentsOf: url)
            }
            if let data, Int64(data.count) <= Self.maxBytes, (try? data.write(to: target)) != nil {
                return name ?? ""
            }
        }
        return nil
    }

    // The file handed over is deleted as soon as the callback returns, so it is copied inside the callback.
    private func copyFile(_ provider: NSItemProvider, type: UTType, to target: URL) async -> Bool {
        await withCheckedContinuation { continuation in
            _ = provider.loadFileRepresentation(forTypeIdentifier: type.identifier) { url, _ in
                guard let url,
                      let size = (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize,
                      Int64(size) <= Self.maxBytes,
                      (try? FileManager.default.copyItem(at: url, to: target)) != nil else {
                    continuation.resume(returning: false)
                    return
                }
                continuation.resume(returning: true)
            }
        }
    }

    // Share screens may not call UIApplication directly, so the open request is looked up by name on the app object that hosts this screen.
    private static let openSelector = NSSelectorFromString("openURL:options:completionHandler:")

    private func openApp() -> Bool {
        var responder: UIResponder? = self
        while let current = responder {
            if current.responds(to: Self.openSelector), let method = current.method(for: Self.openSelector) {
                typealias Open = @convention(c) (AnyObject, Selector, URL, NSDictionary, Any?) -> Void
                unsafeBitCast(method, to: Open.self)(current, Self.openSelector, Self.sharedLink, NSDictionary(), nil)
                return true
            }
            responder = current.next
        }
        return false
    }

    private func finish(message: String, title: String = "Argo Books") {
        let alert = UIAlertController(title: title, message: message, preferredStyle: .alert)
        alert.addAction(UIAlertAction(title: "OK", style: .default) { [weak self] _ in
            self?.extensionContext?.completeRequest(returningItems: nil)
        })
        present(alert, animated: true)
    }
}
