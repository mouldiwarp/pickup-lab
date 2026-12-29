import PickupLabCore
import SwiftUI

/// A titled panel, as on Tonefinder's own Direct Control and Batch Measurement pages.
struct Panel<Content: View>: View {
    var title: String
    @ViewBuilder var content: Content
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if !title.isEmpty { Text(title).font(.headline) }
            content
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 10))
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(.secondary.opacity(0.2)))
    }
}

/// Minutes and seconds since a measurement started.
struct ElapsedTime: View {
    var since: Date
    var body: some View {
        TimelineView(.periodic(from: since, by: 1)) { c in
            let s = max(0, Int(c.date.timeIntervalSince(since)))
            Text("\(s / 60):\(String(format: "%02d", s % 60))").monospacedDigit()
        }
    }
}

struct DirectControlView: View {
    @Environment(AppModel.self) private var model
    @State private var confirming = false
    @State private var editingAddress = false
    @State private var tips = false

    var body: some View {
        @Bindable var d = model.direct
        let locked = !model.firmware.isCurrent
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Direct Control").font(.largeTitle.weight(.semibold))
                    Text("Measure on the Tonefinder and bring the result straight into your library.").foregroundStyle(.secondary)
                }
                FirmwareNotice()
                Panel(title: "Your Tonefinder") {
                    HStack(spacing: 12) {
                        Text(model.deviceConfigured ? model.config.deviceBaseDescription : "No address set").monospacedDigit()
                        if model.firmware.isCurrent, let name = model.firmware.name { Text(name).font(.callout).foregroundStyle(.secondary) }
                        Button("Change…") { editingAddress = true }.controlSize(.small).disabled(d.active).help(Tips.sidebarEditAddress)
                            .popover(isPresented: $editingAddress) { DeviceAddressEditor() }
                        Spacer()
                        Button("Check Tonefinder") { d.check() }.disabled(d.working || !model.deviceConfigured).help(Tips.directCheck)
                    }
                }
                Panel(title: "What are you measuring?") {
                    HStack(spacing: 12) {
                        tile(.pickup, "Pickup", "Full test, on the bench", "waveform.path.ecg", Tips.directPickup)
                        tile(.guitar, "Guitar", "Guitar test, pickup installed", "guitars", Tips.directGuitar)
                    }
                    .disabled(d.active)
                }
                .firmwareLocked(locked)
                Panel(title: "Name your capture") {
                    TextField("Name", text: $d.name).textFieldStyle(.roundedBorder).labelsHidden().frame(maxWidth: 320).disabled(d.active).help(Tips.directName)
                    Text(DirectControl.nameRule + " It's the same on the Tonefinder and in your library.")
                        .font(.caption).foregroundStyle(d.nameOk ? Color.secondary : .orange)
                }
                .firmwareLocked(locked)
                Button { confirming = true } label: { Text("Start measurement").frame(maxWidth: .infinity) }
                    .buttonStyle(.borderedProminent).controlSize(.large).disabled(!d.canStart).help(Tips.directStart)
                status
                DisclosureGroup("Setting up, and what to expect", isExpanded: $tips) {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("1. Connect the pickup or guitar and place the exciter as for any measurement. Keep both still until the result appears.")
                        Text("2. The Tonefinder turns its Wi-Fi off while it measures, so progress can't be shown here. It comes back by itself.")
                        Text("3. To stop a measurement, use the Tonefinder's touchscreen.")
                        Text("4. The capture stays on the Tonefinder as well. You can delete it on Device Files.")
                        Text("Needs Tonefinder software \(Firmware.name) or later.")
                    }
                    .font(.callout).foregroundStyle(.secondary).padding(.top, 8).frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .padding(20).frame(maxWidth: 760).frame(maxWidth: .infinity)
        }
        .navigationTitle("Direct Control")
        .confirmationDialog("Start measuring \(d.name)?", isPresented: $confirming, titleVisibility: .visible) {
            Button("Start measurement") { d.start() }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("The \(d.mode == .pickup ? "pickup" : "guitar") should be connected and the exciter in place. Only the Tonefinder's touchscreen can stop it.")
        }
    }

    func tile(_ m: DirectMode, _ title: String, _ note: String, _ icon: String, _ help: String) -> some View {
        let on = model.direct.mode == m
        return Button { model.direct.mode = m } label: {
            HStack(spacing: 12) {
                Image(systemName: icon).font(.title2).foregroundStyle(on ? Theme.gold : .secondary)
                VStack(alignment: .leading, spacing: 2) { Text(title).font(.headline); Text(note).font(.caption).foregroundStyle(.secondary) }
                Spacer()
                if on { Image(systemName: "checkmark.circle.fill").foregroundStyle(Theme.gold) }
            }
            .padding(14)
            .background(on ? Theme.gold.opacity(0.12) : Color.clear, in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(on ? Theme.gold : .secondary.opacity(0.3)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain).help(help).accessibilityAddTraits(on ? .isSelected : [])
    }

    var status: some View {
        let d = model.direct
        return Panel(title: "Measurement status") {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                if d.working { ProgressView().controlSize(.small) }
                else if d.isError { Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange) }
                else if d.ready { Image(systemName: "checkmark.circle.fill").foregroundStyle(Theme.ok) }
                Text(d.message).fixedSize(horizontal: false, vertical: true)
                Spacer()
                if let t = d.startedAt { ElapsedTime(since: t).font(.title3) }
            }
            if d.waiting { Button("Stop waiting") { d.stopWaiting() }.controlSize(.small).help(Tips.directStopWaiting) }
            if let id = d.result, let v = model.library.view(id) {
                Button("Open \(v.name)") { model.open(id) }.help(Tips.directOpenResult)
            }
        }
    }
}
