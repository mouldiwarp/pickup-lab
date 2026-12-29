import AppKit
import PickupLabCore
import SwiftUI

// The Tonefinder's software version is the first thing asked when Pickup Lab connects. Direct Control and Batch
// Measurement stay greyed out until it says it's new enough. If it's too old, FirmwareUpdateSheet says how to update.
// Everything else keeps working.

extension AppModel {
    /// Asks the Tonefinder which software it has. No answer leaves what was known before.
    /// `ask` opens the update message even if it has been shown before.
    func checkFirmware(ask: Bool = false, timeout: Double? = nil) async throws {
        let host = deviceKey
        let state = try await DirectControl(config: config).firmware(timeout: timeout ?? DirectControl.timeout)
        guard host == deviceKey else { return } // the address changed meanwhile
        let before = firmware
        firmware = state
        if state.isOutdated {
            // Once each time the app is opened, and not in the middle of an edit.
            if ask || (!firmwareAsked && !busyEditing) { firmwareAsked = true; firmwarePrompt = true }
        } else {
            (firmwarePrompt, firmwareAsked) = (false, false) // asks again if older software is put back
            if before.isOutdated { toast = "\(state.text) Direct Control and Batch Measurement are ready." }
            if !before.isCurrent {
                // The batch page looks at the Tonefinder again once it's free.
                Task {
                    repeat { try? await Task.sleep(for: .milliseconds(300)) } while deviceWork != nil
                    if section == .batchMeasurement { await batchRunner.checkDevice() }
                }
            }
        }
    }

    var deviceKey: String { "\(DeviceClient.cleanHost(config.deviceHost)):\(config.devicePort)" }

    /// For launch and a changed address, when no sync does it.
    func checkFirmwareIfFree() async {
        guard deviceConfigured, !syncing, !measuring, deviceWork == nil else { return }
        deviceBusy = true
        defer { deviceBusy = false }
        try? await checkFirmware()
    }

    /// The result of a connection test, software first.
    static func testConnection(_ c: AppConfig) async -> String {
        do {
            let software = try await DirectControl(config: c).firmware()
            let files = try await DeviceClient(config: c).list()
            return "Connected: \(files.count) capture files on the device. \(software.text)" + (software.isOutdated ? " \(Firmware.short)" : "")
        } catch {
            return "Failed: \(error.localizedDescription)"
        }
    }
}

/// Says why Direct Control and Batch Measurement are greyed out.
struct FirmwareNotice: View {
    @Environment(AppModel.self) private var model
    var body: some View {
        if !model.firmware.isCurrent {
            let old = model.firmware.isOutdated
            HStack(spacing: 12) {
                Image(systemName: old ? "arrow.down.circle.fill" : "antenna.radiowaves.left.and.right").font(.title2).foregroundStyle(Theme.gold)
                VStack(alignment: .leading, spacing: 2) {
                    Text(old ? "Update your Tonefinder to use this page" : Firmware.waitingTitle).font(.headline)
                    Text(old ? "\(model.firmware.text) \(Firmware.short)" : Firmware.waiting).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Spacer()
                if old { Button("How to update…") { model.firmwarePrompt = true }.help(Tips.deviceUpdateSoftware) }
            }
            .padding(14)
            .background(Theme.gold.opacity(0.12), in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).stroke(Theme.gold.opacity(0.5)))
        }
    }
}

/// Installs the new software on the Tonefinder, when the user asks for it. One attempt per press.
@Observable final class FirmwareUpdateRunner {
    private(set) var running = false
    private(set) var step = FirmwareInstall.Step.checking
    /// How the last try ended, unless it worked.
    var problem: String?

    /// Where the downloaded file is kept.
    static var folder: URL { URL.cachesDirectory.appending(path: "PickupLab/Tonefinder software") }

    func start(_ model: AppModel) {
        guard !running, model.deviceConfigured else { return }
        if let busy = model.measuring ? AppModel.measuringNote : model.deviceWork { problem = busy; return }
        running = true
        problem = nil
        step = .checking
        let device = FirmwareUpdater(config: model.config)
        Task {
            do {
                let outcome = try await awake("Updating the Tonefinder") {
                    try await FirmwareInstall(device: device).run(image: { try await FirmwareImage.fetch(folder: Self.folder) }) { step in
                        Task { @MainActor in self.move(to: step) }
                    }
                }
                running = false
                switch outcome {
                case .updated:
                    try? await model.checkFirmware() // unlocks the pages and closes the message
                    await model.sync(background: true)
                case .refused(let why):
                    problem = "The Tonefinder didn't install the update. It keeps the software it has. It says: \(why)"
                case .unchanged:
                    problem = "The Tonefinder is back with the software it had, so the update wasn't installed. You can try again, or follow the steps below."
                case .silent:
                    problem = "The update was sent, but the Tonefinder hasn't come back yet. Look at its screen: if it's running, check its IP address there, then press Check again. If it isn't, switch it off and on. If that doesn't help, write to info@tonewinder.es about recovering it."
                }
            } catch {
                running = false
                problem = error.localizedDescription
            }
        }
    }

    /// Steps arrive through the main queue: a late one mustn't turn the display back.
    private func move(to new: FirmwareInstall.Step) {
        func order(_ s: FirmwareInstall.Step) -> Double {
            switch s { case .checking: 0; case .downloading: 1; case .sending(let p): 2 + p; case .restarting: 4 }
        }
        if running, order(new) >= order(step) { step = new }
    }
}

struct FirmwareUpdateSheet: View {
    @Environment(AppModel.self) private var model
    @State private var checking = false
    @State private var confirming = false
    @State private var result: String?

    var body: some View {
        let updater = model.updater
        VStack(alignment: .leading, spacing: 12) {
            Text(Firmware.title).font(.title2.weight(.semibold)).fixedSize(horizontal: false, vertical: true)
            if updater.running { progress(updater.step) } else { choices(updater) }
        }
        .padding(22)
        .frame(width: 580)
        .interactiveDismissDisabled(updater.running)
        .confirmationDialog("Update your Tonefinder to \(Firmware.name) now?", isPresented: $confirming, titleVisibility: .visible) {
            Button("Update device") { result = nil; updater.start(model) }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("It takes a few minutes, and the Tonefinder restarts by itself. Keep it switched on and close to the Wi-Fi until it's back. Your captures stay on it.")
        }
    }

    @ViewBuilder private func choices(_ updater: FirmwareUpdateRunner) -> some View {
        Text("\(model.firmware.text) \(Firmware.short) Until then those two pages are greyed out. Everything else works as before.")
            .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        HStack(spacing: 14) {
            Button { confirming = true } label: { Label("Update device", systemImage: "arrow.down.circle").padding(.horizontal, 6) }
                .buttonStyle(.borderedProminent).controlSize(.large).disabled(checking || model.deviceWork != nil).help(Tips.deviceUpdateNow)
            Text(model.syncing ? "Waiting for the sync to finish…" : "Pickup Lab downloads \(Firmware.name), checks it, installs it and waits for the Tonefinder to restart.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        if let p = updater.problem ?? result {
            Label(p, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
        }
        Label(Firmware.touchscreenNote, systemImage: "info.circle.fill").font(.callout).fixedSize(horizontal: false, vertical: true)
            .padding(10).frame(maxWidth: .infinity, alignment: .leading)
            .background(Theme.gold.opacity(0.12), in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Theme.gold.opacity(0.4)))
        VStack(alignment: .leading, spacing: 9) {
            Text("Or update it yourself").font(.headline)
            step(1, "Download \(Firmware.fileName).") {
                Button("Download \(Firmware.main)") { NSWorkspace.shared.open(Firmware.download) }.help(Tips.deviceDownloadSoftware)
            }
            step(2, "Open the Tonefinder's own page and sign in, as its manual describes.") {
                Button("Open Tonefinder page") { if let u = URL(string: model.config.deviceBaseDescription) { NSWorkspace.shared.open(u) } }
                    .help(Tips.deviceOpenPage)
            }
            step(3, "Under 1-Tonefinder Soft. Upgrade, press 1-Choose File. Choose the file you downloaded, then press Update.") { EmptyView() }
            step(4, "Don't switch the Tonefinder off. Wait until it has restarted, which can take a minute or two. Then press Check again.") { EmptyView() }
        }
        .padding(12).frame(maxWidth: .infinity, alignment: .leading)
        .background(.quaternary.opacity(0.4), in: RoundedRectangle(cornerRadius: 10))
        HStack {
            if checking { ProgressView().controlSize(.small); Text("Asking the Tonefinder…").foregroundStyle(.secondary) }
            Spacer()
            Button("Later", role: .cancel) { model.firmwarePrompt = false }.keyboardShortcut(.cancelAction)
            Button("Check again") { Task { await check() } }.disabled(checking).help(Tips.deviceCheckSoftware)
        }
    }

    @ViewBuilder private func progress(_ step: FirmwareInstall.Step) -> some View {
        let (text, part): (String, Double?) = switch step {
        case .checking: ("Checking the Tonefinder…", nil)
        case .downloading: ("Downloading \(Firmware.name) and checking it…", nil)
        case .sending(let p): (p < 1 ? "Sending it to the Tonefinder… \(Int(p * 100)) %" : "The Tonefinder is checking it…", p < 1 ? p : nil)
        case .restarting: ("Waiting for the Tonefinder to restart. This can take a minute or two…", nil)
        }
        VStack(alignment: .leading, spacing: 10) {
            Text(text).font(.headline).monospacedDigit()
            if let part { ProgressView(value: part) } else { ProgressView().progressViewStyle(.linear) }
            Text("Don't switch the Tonefinder off, and leave Pickup Lab open.").foregroundStyle(.orange)
        }
        .padding(.vertical, 12)
    }

    func step(_ n: Int, _ text: String, @ViewBuilder _ action: () -> some View) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text("\(n)").font(.headline.monospacedDigit()).foregroundStyle(Theme.gold)
            Text(text).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 8)
            action()
        }
    }

    private func check() async {
        if let busy = model.measuring ? AppModel.measuringNote : model.deviceWork { result = busy; return }
        checking = true
        model.deviceBusy = true
        defer { checking = false; model.deviceBusy = false }
        result = nil
        model.updater.problem = nil
        do {
            // Closes this sheet if the software is new enough.
            try await model.checkFirmware(ask: true)
            if model.firmware.isOutdated { result = "\(model.firmware.text) It isn't updated yet." }
        } catch {
            result = "The Tonefinder didn't answer. If it's still restarting, wait a minute and check again. \(error.localizedDescription)"
        }
    }
}

extension View {
    /// Greyed out until the Tonefinder has said its software is new enough.
    func firmwareLocked(_ locked: Bool) -> some View { disabled(locked).opacity(locked ? 0.45 : 1) }
}
