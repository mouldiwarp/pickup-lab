import AppKit
import SwiftUI
import WebKit

/// Help links that live outside the bundled help pages.
enum HelpLinks {
    static let project = URL(string: "https://github.com/mouldiwarp/pickup-lab")!
    static let onlineDocs = URL(string: "https://github.com/mouldiwarp/pickup-lab/tree/main/docs")!
    static let reportProblem = URL(string: "https://github.com/mouldiwarp/pickup-lab/issues/new")!

    /// The online copy of a help topic ("user-guide.html#tone-map" → docs/user-guide.md#tone-map on GitHub),
    /// used when the bundled help folder can't be found.
    static func online(_ topic: String) -> URL {
        let parts = topic.split(separator: "#", maxSplits: 1).map(String.init)
        let page = parts.first ?? "index.html"
        let source = switch page {
        case "index.html", "": "docs/README.md"
        case "changelog.html": "CHANGELOG.md"
        default: "docs/" + page.replacingOccurrences(of: ".html", with: ".md")
        }
        let anchor = parts.count > 1 ? "#" + parts[1] : ""
        return URL(string: "https://github.com/mouldiwarp/pickup-lab/blob/main/" + source + anchor) ?? onlineDocs
    }
}

/// The ? button: opens a help topic in the Help window.
struct HelpButton: View {
    var topic: String?
    var tip: String = Tips.helpPageButton

    var body: some View {
        Button {
            if let topic { HelpWindow.shared.open(topic) }
        } label: {
            Label("Help", systemImage: "questionmark.circle")
        }
        .labelStyle(.iconOnly)
        .disabled(topic == nil)
        .help(tip)
    }
}

/// One reusable window showing the bundled help pages (shared/help, built from docs/ by tools/HelpGen).
/// Help-internal links open in place; web and mail links open in the default browser or mail app.
final class HelpWindow: NSObject, WKNavigationDelegate, WKUIDelegate, NSToolbarDelegate {
    static let shared = HelpWindow()

    /// The help pages: Contents/Resources/Help in the app bundle, or the repo's shared/help when running
    /// the bare `.build/*/PickupLab` binary during development.
    static let folder: URL? = {
        let fm = FileManager.default
        if let u = Bundle.main.url(forResource: "Help", withExtension: nil),
           fm.fileExists(atPath: u.appendingPathComponent("index.html").path) {
            return URL(fileURLWithPath: u.path, isDirectory: true)
        }
        var repo = URL(fileURLWithPath: #filePath)
        for _ in 0..<4 { repo.deleteLastPathComponent() } // Sources/PickupLab/Views/HelpWindow.swift
        let dev = repo.appendingPathComponent("shared/help", isDirectory: true)
        return fm.fileExists(atPath: dev.appendingPathComponent("index.html").path) ? dev : nil
    }()

    private static let focusSearchScript =
        "(function(){var s=document.getElementById('help-search');if(s){s.focus();s.select();}})();"

    private var window: NSWindow?
    private var webView: WKWebView?
    private var pendingScript: String?
    private var observations: [NSKeyValueObservation] = []
    private var backItem: NSToolbarItem?
    private var forwardItem: NSToolbarItem?

    /// Opens a topic ("user-guide.html#tone-map") and brings the window to the front.
    func open(_ topic: String = HelpTopics.contents) {
        guard let folder = Self.folder else { NSWorkspace.shared.open(HelpLinks.online(topic)); return }
        let web = show()
        if let url = URL(string: topic, relativeTo: folder)?.absoluteURL {
            web.loadFileURL(url, allowingReadAccessTo: folder)
        }
    }

    /// Opens the window (on the contents page if nothing is showing yet) and puts the cursor in the search box.
    func openSearch() {
        guard let folder = Self.folder else { NSWorkspace.shared.open(HelpLinks.onlineDocs); return }
        let web = show()
        if web.url == nil || web.isLoading {
            pendingScript = Self.focusSearchScript
            if web.url == nil { web.loadFileURL(folder.appendingPathComponent(HelpTopics.contents), allowingReadAccessTo: folder) }
        } else {
            web.evaluateJavaScript(Self.focusSearchScript)
        }
    }

    // MARK: Window

    @discardableResult
    private func show() -> WKWebView {
        if let window, let webView {
            window.makeKeyAndOrderFront(nil)
            NSApp.activate()
            return webView
        }
        let config = WKWebViewConfiguration()
        let web = WKWebView(frame: .zero, configuration: config)
        web.navigationDelegate = self
        web.uiDelegate = self
        web.allowsBackForwardNavigationGestures = true
        web.setValue(false, forKey: "drawsBackground") // no white flash before a dark page paints

        let w = HelpNSWindow(contentRect: NSRect(x: 0, y: 0, width: 920, height: 720),
                             styleMask: [.titled, .closable, .miniaturizable, .resizable],
                             backing: .buffered, defer: false)
        w.title = "Pickup Lab Help"
        w.isReleasedWhenClosed = false
        w.minSize = NSSize(width: 480, height: 360)
        w.contentView = web
        w.tabbingMode = .disallowed
        w.onBack = { [weak web] in web?.goBack() }
        w.onForward = { [weak web] in web?.goForward() }

        let toolbar = NSToolbar(identifier: "HelpToolbar")
        toolbar.delegate = self
        toolbar.displayMode = .iconOnly
        toolbar.allowsUserCustomization = false
        w.toolbar = toolbar
        w.toolbarStyle = .unified

        if !w.setFrameUsingName("HelpWindow") { w.center() }
        w.setFrameAutosaveName("HelpWindow")

        observations = [
            web.observe(\.canGoBack, options: [.initial, .new]) { [weak self] _, _ in
                MainActor.assumeIsolated { self?.updateNavigation() }
            },
            web.observe(\.canGoForward, options: [.initial, .new]) { [weak self] _, _ in
                MainActor.assumeIsolated { self?.updateNavigation() }
            },
            web.observe(\.title, options: [.new]) { [weak self] web, _ in
                MainActor.assumeIsolated {
                    let t = web.title ?? ""
                    self?.window?.title = t.isEmpty ? "Pickup Lab Help" : t
                }
            },
        ]
        window = w
        webView = web
        w.makeKeyAndOrderFront(nil)
        w.makeFirstResponder(web)
        NSApp.activate()
        return web
    }

    private func updateNavigation() {
        backItem?.isEnabled = webView?.canGoBack ?? false
        forwardItem?.isEnabled = webView?.canGoForward ?? false
    }

    @objc private func goBack() { webView?.goBack() }
    @objc private func goForward() { webView?.goForward() }
    @objc private func goHome() { open(HelpTopics.contents) }

    /// The page showing now, in the default web browser.
    @objc private func openInBrowser() {
        guard let url = webView?.url ?? Self.folder?.appendingPathComponent(HelpTopics.contents) else { return }
        if let browser = NSWorkspace.shared.urlForApplication(toOpen: URL(string: "https://example.com")!) {
            NSWorkspace.shared.open([url], withApplicationAt: browser, configuration: NSWorkspace.OpenConfiguration())
        } else {
            NSWorkspace.shared.open(url)
        }
    }

    // MARK: Toolbar

    private static let backId = NSToolbarItem.Identifier("help.back")
    private static let forwardId = NSToolbarItem.Identifier("help.forward")
    private static let homeId = NSToolbarItem.Identifier("help.home")
    private static let browserId = NSToolbarItem.Identifier("help.openInBrowser")

    func toolbarDefaultItemIdentifiers(_ toolbar: NSToolbar) -> [NSToolbarItem.Identifier] {
        [Self.backId, Self.forwardId, Self.homeId, .flexibleSpace, Self.browserId]
    }

    func toolbarAllowedItemIdentifiers(_ toolbar: NSToolbar) -> [NSToolbarItem.Identifier] {
        toolbarDefaultItemIdentifiers(toolbar)
    }

    func toolbar(_ toolbar: NSToolbar, itemForItemIdentifier id: NSToolbarItem.Identifier,
                 willBeInsertedIntoToolbar flag: Bool) -> NSToolbarItem? {
        let item = NSToolbarItem(itemIdentifier: id)
        item.target = self
        item.isBordered = true
        item.autovalidates = false
        func set(_ label: String, _ symbol: String, _ tip: String, _ action: Selector) {
            item.label = label
            item.paletteLabel = label
            item.toolTip = tip
            item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: label)
            item.action = action
        }
        switch id {
        case Self.backId:
            set("Back", "chevron.left", Tips.helpBack + " (⌘[)", #selector(goBack))
            backItem = item
        case Self.forwardId:
            set("Forward", "chevron.right", Tips.helpForward + " (⌘])", #selector(goForward))
            forwardItem = item
        case Self.homeId:
            set("Contents", "house", Tips.helpHome, #selector(goHome))
        case Self.browserId:
            set("Open in Browser", "safari", Tips.helpOpenInBrowser, #selector(openInBrowser))
        default:
            return nil
        }
        updateNavigation()
        return item
    }

    // MARK: Links

    private func isHelpPage(_ url: URL) -> Bool {
        guard url.isFileURL, let folder = Self.folder else { return false }
        return (url.standardizedFileURL.path + "/").hasPrefix(folder.standardizedFileURL.path + "/")
    }

    func webView(_ webView: WKWebView, decidePolicyFor navigationAction: WKNavigationAction,
                 decisionHandler: @escaping @MainActor @Sendable (WKNavigationActionPolicy) -> Void) {
        guard let url = navigationAction.request.url else { return decisionHandler(.cancel) }
        if isHelpPage(url) || url.scheme == "about" { return decisionHandler(.allow) }
        // Web, mail and anything else: the default app, never inside the help window.
        if navigationAction.targetFrame?.isMainFrame ?? true { NSWorkspace.shared.open(url) }
        decisionHandler(.cancel)
    }

    /// target="_blank" links.
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration,
                 for navigationAction: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        if let url = navigationAction.request.url {
            if isHelpPage(url), let folder = Self.folder { webView.loadFileURL(url, allowingReadAccessTo: folder) }
            else { NSWorkspace.shared.open(url) }
        }
        return nil
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        if let s = pendingScript {
            pendingScript = nil
            webView.evaluateJavaScript(s)
        }
    }
}

/// ⌘[ and ⌘] go back and forward, as in Safari.
private final class HelpNSWindow: NSWindow {
    var onBack: (() -> Void)?
    var onForward: (() -> Void)?

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if event.modifierFlags.intersection(.deviceIndependentFlagsMask) == .command {
            switch event.charactersIgnoringModifiers {
            case "[": onBack?(); return true
            case "]": onForward?(); return true
            default: break
            }
        }
        return super.performKeyEquivalent(with: event)
    }
}
