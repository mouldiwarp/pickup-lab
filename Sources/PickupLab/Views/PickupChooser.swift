import PickupLabCore
import SwiftUI

// MARK: - Choosing pickups
//
// Every page that asks for a pickup opens the same panel: a search box over groups that fold (the user's own pickups,
// each batch, the samples). One long menu stopped working once a library held batches.

/// Chooses one pickup. The panel closes on a choice.
struct PickupPicker: View {
    @Environment(AppModel.self) private var model
    var title: String
    @Binding var selection: String?
    @State private var open = false

    var body: some View {
        LabeledContent(title) {
            ChooserButton(label: selection.flatMap { model.library.view($0)?.name } ?? "Choose…", open: $open) {
                PickupChooser(selected: selection.map { [$0] } ?? [], limit: nil,
                              clear: selection == nil ? nil : { selection = nil; open = false }) { id in
                    selection = id
                    open = false
                }
            }
        }
    }
}

/// Adds and removes several pickups. The panel stays open, with a tick beside each one chosen.
struct PickupMultiPicker: View {
    var title: String
    var selected: [String]
    var limit: Int
    /// Adds "One report for each pickup" to every batch. Gets the batch's id.
    var reportBatch: ((String) -> Void)?
    var toggle: (String) -> Void
    @State private var open = false

    var body: some View {
        LabeledContent(title) {
            ChooserButton(label: "Choose pickups…", open: $open) {
                PickupChooser(selected: selected, limit: limit, clear: nil,
                              reportBatch: reportBatch.map { act in { open = false; act($0) } }, choose: toggle)
            }
        }
    }
}

private struct ChooserButton<Panel: View>: View {
    var label: String
    @Binding var open: Bool
    @ViewBuilder var panel: () -> Panel

    var body: some View {
        Button { open.toggle() } label: {
            HStack(spacing: 5) {
                Text(label).lineLimit(1).truncationMode(.middle)
                Image(systemName: "chevron.up.chevron.down").font(.caption2).foregroundStyle(.secondary)
            }
        }
        .popover(isPresented: $open, arrowEdge: .bottom) { panel() }
    }
}

/// The panel itself. With a `limit` it ticks several pickups; without one it picks a single pickup.
struct PickupChooser: View {
    @Environment(AppModel.self) private var model
    var selected: [String]
    var limit: Int?
    var clear: (() -> Void)?
    var reportBatch: ((String) -> Void)?
    var choose: (String) -> Void

    @State private var query = ""
    /// Groups the user has opened or closed. The others follow `startsOpen`.
    @State private var opened: [String: Bool] = [:]
    @FocusState private var searching: Bool

    private var full: Bool { limit.map { selected.count >= $0 } ?? false }

    var body: some View {
        let groups = PickupGroup.list(model.library, query: query)
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search", text: $query, prompt: Text("Search pickups and batches"))
                    // The panel can open from a form, which would right-align the text and show the label.
                    .labelsHidden().multilineTextAlignment(.leading)
                    .textFieldStyle(.plain)
                    .focused($searching)
                    .onSubmit { if !query.isEmpty, let r = firstMatch(groups) { choose(r) } }
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill") }
                        .buttonStyle(.plain).foregroundStyle(.secondary).help(Tips.chooserClearSearch)
                }
            }
            .padding(10)
            .help(Tips.chooserSearch)
            Divider()
            if groups.isEmpty {
                Text(query.isEmpty ? "No pickups in the library yet" : "No matches")
                    .foregroundStyle(.secondary).frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 1) {
                        ForEach(groups) { g in
                            let isOpen = isOpen(g, of: groups)
                            header(g, isOpen: isOpen)
                            if isOpen {
                                if g.kind == .batch, let reportBatch {
                                    ChooserRow(disabled: false) { reportBatch(g.id) } content: {
                                        Image(systemName: "doc.on.doc").foregroundStyle(Theme.gold).frame(width: 16)
                                        Text("One report for each pickup…").foregroundStyle(Theme.gold)
                                        Spacer(minLength: 0)
                                    }
                                    .padding(.leading, 16).help(Tips.reportsBatchEach)
                                }
                                // A master is in two groups, so the row's id needs the group's too.
                                ForEach(g.rows.map { (key: g.id + "/" + $0.id, row: $0) }, id: \.key) { row($0.row) }
                            }
                        }
                    }
                    .padding(6)
                }
            }
            if limit != nil || clear != nil {
                Divider()
                HStack {
                    if let limit {
                        Text(full ? "\(selected.count) of \(limit) chosen. Untick one to add another." : "\(selected.count) of \(limit) chosen")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if let clear { Button("Clear choice", action: clear).controlSize(.small).help(Tips.chooserClear) }
                }
                .padding(.horizontal, 10).padding(.vertical, 7)
            }
        }
        .frame(width: 340, height: 420)
        .controlSize(.regular)
        .onAppear { searching = true }
    }

    /// Return takes the first match, skipping pickups already ticked.
    private func firstMatch(_ groups: [PickupGroup]) -> String? {
        guard !full else { return nil }
        return groups.lazy.flatMap(\.rows).first { !selected.contains($0.id) }?.id
    }

    private func isOpen(_ g: PickupGroup, of groups: [PickupGroup]) -> Bool {
        if !query.isEmpty { return true }
        return opened[g.id] ?? startsOpen(g, of: groups)
    }

    /// The user's own pickups start open unless they'd push the other groups out of sight. So does a lone group, and
    /// the one holding the current choice.
    private func startsOpen(_ g: PickupGroup, of groups: [PickupGroup]) -> Bool {
        if groups.count == 1 { return true }
        if limit == nil, let s = selected.first { return groups.first { $0.rows.contains { $0.id == s } }?.id == g.id }
        return g.kind == .pickups && g.rows.count <= 8
    }

    private func header(_ g: PickupGroup, isOpen: Bool) -> some View {
        let chosen = limit == nil ? 0 : g.rows.count { selected.contains($0.id) }
        return Button { opened[g.id] = !isOpen } label: {
            HStack(spacing: 6) {
                Image(systemName: "chevron.right").font(.caption.weight(.semibold))
                    .rotationEffect(.degrees(isOpen ? 90 : 0)).foregroundStyle(.secondary).frame(width: 12)
                Text(g.title).font(.callout.weight(.semibold)).foregroundStyle(Color.primary).lineLimit(1)
                if g.kind == .batch {
                    Text("BATCH").font(.system(size: 8, weight: .bold)).foregroundStyle(Theme.gold)
                        .padding(.horizontal, 4).padding(.vertical, 1)
                        .background(Theme.gold.opacity(0.2), in: RoundedRectangle(cornerRadius: 3))
                }
                if let d = g.startedAt { Text(Fmt.day(d)).font(.caption).foregroundStyle(.secondary).lineLimit(1) }
                Spacer(minLength: 4)
                if chosen > 0 { Text("\(chosen) chosen").font(.caption).foregroundStyle(Theme.gold).lineLimit(1) }
                Text("\(query.isEmpty ? g.pickupCount : g.rows.count)").font(.caption.monospacedDigit()).foregroundStyle(.secondary)
            }
            .padding(.horizontal, 6).padding(.vertical, 6)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(!query.isEmpty)
        .help(Tips.chooserGroup)
        .accessibilityValue(isOpen ? "Open" : "Closed")
    }

    private func row(_ r: PickupGroup.Row) -> some View {
        let on = selected.contains(r.id)
        return ChooserRow(disabled: full && !on) { choose(r.id) } content: {
            Image(systemName: limit == nil ? "checkmark" : on ? "checkmark.square.fill" : "square")
                .foregroundStyle(on ? Theme.gold : .secondary)
                .opacity(limit == nil && !on ? 0 : 1)
                .frame(width: 16)
            Text(r.view.name).lineLimit(1).truncationMode(.middle)
                .foregroundStyle(r.role == .earlier ? .secondary : .primary)
            if r.view.hasInGuitar && !r.view.hasBench { InGuitarBadge(compact: true) }
            Spacer(minLength: 4)
            switch r.role {
            case .master: Text("Master").font(.caption).foregroundStyle(.secondary)
            case .earlier: Text("Earlier measurement").font(.caption).foregroundStyle(.secondary)
            case .latest, nil: EmptyView()
            }
            if let v = r.verdict {
                Image(systemName: v.icon).foregroundStyle(v.colour).opacity(r.role == .earlier ? 0.6 : 1)
                    .accessibilityLabel(v.label)
            }
        }
        .padding(.leading, r.role == .earlier ? 32 : 16)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// A row that lights up under the pointer, like a menu item.
private struct ChooserRow<Content: View>: View {
    var disabled: Bool
    var action: () -> Void
    @ViewBuilder var content: () -> Content
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) { content() }
                .padding(.horizontal, 6).padding(.vertical, 4)
                .background(hovering && !disabled ? Color.primary.opacity(0.1) : .clear, in: RoundedRectangle(cornerRadius: 5))
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(disabled)
        .opacity(disabled ? 0.45 : 1)
        .onHover { hovering = $0 }
    }
}
