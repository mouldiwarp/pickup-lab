import PickupLabCore
import SwiftUI

/// Changed copies of captures the library already has. Nothing changes until you accept.
struct UpdatesView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let pending = model.pendingUpdates
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Updates from the Tonefinder").font(.callout.weight(.medium))
                    Text(checkSummary).font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Button {
                    Task { await model.sync(full: true) }
                } label: {
                    if model.fullChecking {
                        HStack(spacing: 4) { ProgressView().controlSize(.small); Text("Checking every file…") }
                    } else {
                        Label("Full check now", systemImage: "checkmark.shield")
                    }
                }
                .disabled(model.syncing || !model.deviceConfigured)
                .help(Tips.updatesFullCheck)
                if pending.count > 1 {
                    Button("Ignore all") { Task { await model.dismissUpdates(pending.map(\.id)) } }
                        .help(Tips.updatesIgnoreAll)
                    Button("Accept all") { Task { await model.acceptUpdates(pending.map(\.id)) } }
                        .buttonStyle(.borderedProminent)
                        .help(Tips.updatesAcceptAll)
                }
            }
            .padding(12)
            Divider()
            if pending.isEmpty {
                EmptyHint(title: "No updates waiting",
                          message: "When a file already in your library changes on the Tonefinder, it's held here for you to accept or ignore. Your library doesn't change until you choose.",
                          icon: "checkmark.circle")
            } else {
                ScrollView {
                    LazyVStack(spacing: 12) {
                        ForEach(pending) { UpdateCard(update: $0) }
                    }
                    .padding(16)
                }
            }
        }
        .navigationTitle("Updates")
    }

    var checkSummary: String {
        var parts: [String] = []
        parts.append(model.lastFullCheck.map { "Last full check \($0.formatted(date: .abbreviated, time: .shortened))" } ?? "No full check yet")
        if model.config.fullCheckHours == 0 {
            parts.append("scheduled checks off")
        } else if let n = model.nextFullCheck {
            parts.append("next \(n.formatted(date: .abbreviated, time: .shortened))")
        }
        return parts.joined(separator: " · ")
    }
}

struct UpdateCard: View {
    @Environment(AppModel.self) private var model
    var update: PendingUpdate

    var body: some View {
        let view = update.pickupId.flatMap { model.library.view($0) }
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Image(systemName: "arrow.down.doc").foregroundStyle(Theme.gold)
                Text("Data change detected on \(update.fileName)").font(.headline)
                Spacer()
                Button("Ignore") { Task { await model.dismissUpdates([update.id]) } }
                    .help(Tips.updatesIgnore)
                Button("Accept update") { Task { await model.acceptUpdates([update.id]) } }
                    .buttonStyle(.borderedProminent)
                    .help(Tips.updatesAccept)
            }
            Text(detailLine(view)).font(.caption).foregroundStyle(.secondary)
            if update.changes.isEmpty && !update.curveChanged {
                Text("Only formatting changed; the values are the same.").font(.callout).foregroundStyle(.secondary)
            } else {
                Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 4) {
                    GridRow {
                        Text("Field").foregroundStyle(.secondary)
                        Text("In your library").foregroundStyle(.secondary)
                        Text("On the device").foregroundStyle(.secondary)
                    }
                    .font(.caption.weight(.semibold))
                    ForEach(update.changes.prefix(30), id: \.key) { c in
                        GridRow {
                            Text(c.key).fontWeight(.medium)
                            Text(c.old.isEmpty ? "(blank)" : c.old).foregroundStyle(c.old.isEmpty ? .secondary : .primary)
                            Text(c.new.isEmpty ? "(blank)" : c.new).foregroundStyle(c.new.isEmpty ? .secondary : Theme.gold)
                        }
                        .font(.callout.monospacedDigit())
                    }
                    if update.changes.count > 30 {
                        GridRow { Text("…and \(update.changes.count - 30) more").foregroundStyle(.secondary) }
                    }
                    if update.curveChanged {
                        GridRow {
                            Text("Response curve").fontWeight(.medium)
                            Text("Measured data points differ").foregroundStyle(Theme.gold).gridCellColumns(2)
                        }
                        .font(.callout)
                    }
                }
            }
        }
        .padding(14)
        .background(.quaternary.opacity(0.5), in: RoundedRectangle(cornerRadius: 10))
    }

    func detailLine(_ v: PickupView?) -> String {
        var s = v.map { "Pickup: \($0.pickup.name)" } ?? "Pickup: not in the library"
        s += " · found by \(update.via) · \(Fmt.date(update.detectedAt))"
        return s
    }
}
