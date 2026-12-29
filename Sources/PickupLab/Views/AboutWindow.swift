import AppKit
import SwiftUI

/// Tonewinder, who make the Tonefinder: their logo and website, and the wording agreed with them.
/// Windows: Services/Partner.cs. Keep the two the same.
enum Partner {
    static let website = URL(string: "https://tonewinder.es/")!
    static let credit = "Pickup Lab is made by GM Guitars in collaboration with Tonewinder, the makers of the Tonefinder. "
        + "It is free and open source."

    /// The logo in the app bundle (build-app.sh copies it), or the repo's when running the bare binary.
    static let logo: NSImage? = {
        if let u = Bundle.main.url(forResource: "Tonewinder", withExtension: "png") { return NSImage(contentsOf: u) }
        var repo = URL(fileURLWithPath: #filePath)
        for _ in 0..<4 { repo.deleteLastPathComponent() } // Sources/PickupLab/Views/AboutWindow.swift
        return NSImage(contentsOf: repo.appendingPathComponent("Resources/Tonewinder.png"))
    }()
}

/// Tonewinder's logo; pressing it opens their website.
struct PartnerLogo: View {
    var width: CGFloat

    var body: some View {
        if let logo = Partner.logo {
            Button { NSWorkspace.shared.open(Partner.website) } label: {
                Image(nsImage: logo).resizable().interpolation(.high)
                    // Both sides set: with only a width, a window sized to fit squashes the logo to nothing.
                    .frame(width: width, height: width * logo.size.height / logo.size.width)
            }
            .buttonStyle(.plain)
            .help(Tips.sidebarTonewinder)
            .accessibilityLabel("Tonewinder website")
        }
    }
}

/// Pickup Lab → About Pickup Lab.
final class AboutWindow {
    static let shared = AboutWindow()
    private var window: NSWindow?

    func show() {
        if window == nil {
            let w = NSWindow(contentViewController: NSHostingController(rootView: AboutView()))
            w.title = "About Pickup Lab"
            w.styleMask = [.titled, .closable]
            w.isReleasedWhenClosed = false
            w.center()
            window = w
        }
        window?.makeKeyAndOrderFront(nil)
        NSApp.activate()
    }
}

struct AboutView: View {
    var body: some View {
        VStack(spacing: 14) {
            Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 96, height: 96).accessibilityHidden(true)
            VStack(spacing: 3) {
                Text("Pickup Lab").font(.system(size: 24, weight: .semibold)).foregroundStyle(Theme.gold)
                Text(AppNameHeader.versionDetail).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
            }
            Text("In collaboration with").font(.caption).foregroundStyle(.secondary).padding(.top, 4)
            PartnerLogo(width: 240)
            Text(Partner.credit)
                .multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 16) {
                Link("tonewinder.es", destination: Partner.website)
                Link("Pickup Lab on GitHub", destination: HelpLinks.project)
            }
            .foregroundStyle(Theme.gold)
            Text("MIT licence. The Tonewinder name and logo belong to Tonewinder.")
                .font(.caption).foregroundStyle(.secondary)
        }
        .padding(28)
        .frame(width: 420)
        .background(Theme.obsidian)
        .preferredColorScheme(.dark)
        .tint(Theme.gold)
    }
}
