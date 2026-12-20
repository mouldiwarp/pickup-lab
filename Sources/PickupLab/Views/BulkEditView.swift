import PickupLabCore
import SwiftUI

/// Spreadsheet-style editing of pickup details, with "set on selected" for bulk changes.
/// Measured values and anything the analyser supplied are shown with a lock and can't be edited.
struct BulkEditView: View {
    @Environment(AppModel.self) private var model
    @State private var selection = Set<String>()
    @State private var includeHidden = false
    @State private var search = ""
    @State private var applyField = "maker"
    @State private var applyValue = ""
    @State private var lastApply: String?
    /// Which columns are shown, their order and widths. Kept between launches.
    @State private var columns = TableColumnCustomization<Row>()
    @AppStorage("bulkEditColumns") private var savedColumns = Data()

    struct Row: Identifiable {
        var view: PickupView
        var id: String { view.id }

        /// Sort value for a column. Measured columns use the bench capture, as the cells do.
        nonisolated subscript(key key: String) -> SortValue {
            if key.hasPrefix("m."), let k = MetricKey(rawValue: String(key.dropFirst(2))) {
                let m = (view.bench ?? view.primary).metrics
                return SortValue(m[k] ?? (k == .resistance20C ? m.resistance : nil))
            }
            return view[sortKey: key]
        }
    }

    static let statusItems = PickupStatus.allCases.map { FastPopUp.Item(title: $0.label, tag: $0.rawValue) }

    struct BulkField: Identifiable, Hashable {
        var id: String
        var label: String
        var isList: Bool
    }

    var rows: [Row] {
        // Built-in samples are read-only, so they're never offered for editing.
        let base = (includeHidden ? model.library.allViews : model.library.views).filter { !$0.isSample }
        let q = search.trimmingCharacters(in: .whitespaces).lowercased()
        return base
            .filter { v in
                q.isEmpty || [v.name, v.pickup.maker, v.pickup.model, v.pickup.serial, v.pickup.guitar]
                    .contains { $0.lowercased().contains(q) }
            }
            .map(Row.init)
            .sorted(using: model.bulkSort) { $0.view.name.localizedStandardCompare($1.view.name) == .orderedAscending }
    }

    var constructionFields: [BulkField] {
        model.library.options.lists.filter { !Options.hiddenFieldIds.contains($0.id) }.map { BulkField(id: $0.id, label: $0.label, isList: true) }
            + Options.freeFields.map { BulkField(id: $0.id, label: $0.label, isList: false) }
    }

    var applyFields: [BulkField] {
        [BulkField(id: "maker", label: "Maker", isList: false),
         BulkField(id: "model", label: "Model", isList: false),
         BulkField(id: "guitar", label: "Installed in", isList: false),
         BulkField(id: "status", label: "Status", isList: true)]
            + constructionFields
    }

    var changedIds: [String] {
        let all = Dictionary(model.library.allViews.map { ($0.id, $0.pickup) }, uniquingKeysWith: { a, _ in a })
        return Set(model.bulkDrafts.keys).filter { id in
            guard let orig = all[id] else { return false }
            return pending(id, orig) != orig
        }.sorted()
    }

    var body: some View {
        VStack(spacing: 0) {
            applyBar
            Divider()
            table
            Divider()
            footer
        }
        .navigationTitle("Bulk Edit")
        .toolbar {
            ToolbarItem { columnsMenu }
            ToolbarItem {
                Toggle("Include hidden & archived", isOn: $includeHidden)
                    .help(Tips.bulkEditIncludeHidden)
            }
        }
        .searchable(text: $search, placement: .toolbar, prompt: "Filter pickups")
        .onAppear {
            if let c = try? JSONDecoder().decode(TableColumnCustomization<Row>.self, from: savedColumns) { columns = c }
        }
        .onChange(of: columns) {
            if let d = try? JSONEncoder().encode(columns) { savedColumns = d }
        }
    }

    // MARK: Columns

    /// Every column the user can hide, as (customization id, label). Name always stays.
    var hideableColumns: [BulkField] {
        [("status", "Status"), ("m.resistance20C", "DC R 20 °C"), ("m.inductanceH", "Inductance"),
         ("m.loadedResonantHz", "Loaded peak"), ("captured", "Captured"),
         ("maker", "Maker"), ("model", "Model"), ("serial", "Serial"), ("guitar", "Installed in")]
            .map { BulkField(id: $0.0, label: $0.1, isList: false) }
            + constructionFields.map { BulkField(id: "f." + $0.id, label: $0.label, isList: $0.isList) }
    }

    func shown(_ id: String) -> Binding<Bool> {
        Binding(get: { columns[visibility: id] != .hidden },
                set: { columns[visibility: id] = $0 ? .visible : .hidden })
    }

    var columnsMenu: some View {
        let all = hideableColumns
        let hidden = all.filter { columns[visibility: $0.id] == .hidden }.count
        let details: [BulkField] = Array(all.prefix(9))
        let construction: [BulkField] = Array(all.dropFirst(9))
        return Menu {
            SwiftUI.Section("Details") {
                ForEach(details) { (c: BulkField) in Toggle(c.label, isOn: shown(c.id)) }
            }
            SwiftUI.Section("Construction") {
                ForEach(construction) { (c: BulkField) in Toggle(c.label, isOn: shown(c.id)) }
            }
            Divider()
            Button("Show All Columns") { for c in all { columns[visibility: c.id] = .visible } }
                .disabled(hidden == 0)
        } label: {
            Label(hidden == 0 ? "Columns" : "Columns (\(hidden) hidden)", systemImage: "tablecells")
        }
        .labelStyle(.titleAndIcon)
        .help(Tips.bulkEditColumns)
    }

    // MARK: Set on selected

    var applyBar: some View {
        HStack(spacing: 10) {
            Text("Set on \(selection.count) selected:").foregroundStyle(.secondary)
            Picker("Field", selection: $applyField) {
                ForEach(applyFields) { Text($0.label).tag($0.id) }
            }
            .labelsHidden()
            .frame(width: 170)
            .onChange(of: applyField) { applyValue = "" }
            .help(Tips.bulkEditApplyField)
            applyValueEditor.frame(width: 200)
                .help(Tips.bulkEditApplyValue)
            // On a wrapper so the tooltip still shows while nothing is selected.
            HStack { Button("Apply") { applyToSelected() }.disabled(selection.isEmpty) }
                .contentShape(Rectangle())
                .help(Tips.bulkEditApply)
            if let lastApply {
                Text(lastApply).font(.caption).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer()
            HStack {
                Menu {
                    statusButtons(Array(selection))
                } label: { Label("Move…", systemImage: "archivebox") }
                .fixedSize()
                .disabled(selection.isEmpty)
            }
            .contentShape(Rectangle())
            .help(Tips.bulkEditMove)
            Label("Measured values are locked", systemImage: "lock.fill")
                .font(.caption).foregroundStyle(.secondary)
                .help(Tips.bulkEditMeasuredLocked)
        }
        .padding(10)
    }

    @ViewBuilder var applyValueEditor: some View {
        if applyField == "status" {
            Picker("Value", selection: $applyValue) {
                ForEach(PickupStatus.allCases) { Text($0.label).tag($0.rawValue) }
            }
            .labelsHidden()
            .onAppear { if applyValue.isEmpty { applyValue = PickupStatus.active.rawValue } }
        } else if let list = model.library.options.lists.first(where: { $0.id == applyField }) {
            Picker("Value", selection: $applyValue) {
                Text("Clear (use analyser value)").tag("")
                ForEach(list.items.filter { !$0.isArchived }) { Text($0.label).tag($0.value) }
            }
            .labelsHidden()
        } else {
            TextField("Value (empty clears)", text: $applyValue)
        }
    }

    func applyToSelected() {
        var set = 0
        for id in selection {
            guard let v = model.library.allViews.first(where: { $0.id == id }) else { continue }
            if constructionFields.contains(where: { $0.id == applyField }) {
                edit(v) { $0.construction[applyField] = applyValue.isEmpty ? nil : applyValue }
            } else {
                switch applyField {
                case "maker": edit(v) { $0.maker = applyValue }
                case "model": edit(v) { $0.model = applyValue }
                case "guitar": edit(v) { $0.guitar = applyValue }
                case "status": edit(v) { $0.status = PickupStatus(rawValue: applyValue) == .active ? nil : PickupStatus(rawValue: applyValue) }
                default: continue
                }
            }
            set += 1
        }
        let label = applyFields.first { $0.id == applyField }?.label ?? applyField
        lastApply = "\(label): changed \(set). Not saved yet."
    }

    // MARK: Hide / archive

    /// Hide, archive or restore pickups straight away (not a draft: nothing to save).
    @ViewBuilder func statusButtons(_ ids: [String]) -> some View {
        let n = ids.count == 1 ? "" : " \(ids.count) Pickups"
        Button("Hide\(n) from Library") { move(ids, to: .hidden) }
        Button("Archive\(n)") { move(ids, to: .archived) }
        if includeHidden {
            Button("Back to Library") { move(ids, to: .active) }
        }
    }

    func move(_ ids: [String], to status: PickupStatus) {
        guard !ids.isEmpty else { return }
        // A pending edit would otherwise put the old status back when it's saved.
        for id in ids where model.bulkDrafts[id] != nil {
            model.bulkDrafts[id]?.status = status == .active ? nil : status
        }
        if !includeHidden && status != .active { selection.subtract(ids) }
        Task { await model.setStatus(status, ids) }
    }

    // MARK: Table

    var table: some View {
        @Bindable var model = model
        // Worked out once here, not once per row.
        let changed = Set(changedIds)
        return Table(rows, selection: $selection, sortOrder: $model.bulkSort, columnCustomization: $columns) {
            Group {
                TableColumn("Name", value: \Row[key: "name"]) { (r: Row) in
                    HStack(spacing: 4) {
                        if changed.contains(r.id) { Circle().fill(Theme.gold).frame(width: 6, height: 6).help(Tips.bulkEditUnsaved) }
                        TextField("Name", text: text(r.view, \.name))
                    }
                }
                .width(min: 150, ideal: 190)
                .customizationID("name")
                .disabledCustomizationBehavior(.visibility)
                TableColumn("Status", value: \Row[key: "status"]) { (r: Row) in
                    FastPopUp(items: Self.statusItems, selection: Binding(
                        get: { pending(r.view).effectiveStatus.rawValue },
                        set: { raw in
                            guard let s = PickupStatus(rawValue: raw) else { return }
                            edit(r.view) { $0.status = s == .active ? nil : s }
                        }))
                }
                .width(90)
                .customizationID("status")
                TableColumn("DC R 20 °C", value: \Row[key: "m.resistance20C"]) { (r: Row) in measured(r.view, .resistance20C, fallback: .resistance) }.width(80).customizationID("m.resistance20C")
                TableColumn("Inductance", value: \Row[key: "m.inductanceH"]) { (r: Row) in measured(r.view, .inductanceH) }.width(75).customizationID("m.inductanceH")
                TableColumn("Loaded peak", value: \Row[key: "m.loadedResonantHz"]) { (r: Row) in measured(r.view, .loadedResonantHz) }.width(80).customizationID("m.loadedResonantHz")
                TableColumn("Captured", value: \Row[key: "captured"]) { (r: Row) in
                    Text(Fmt.day(r.view.primary.sortDate)).monospacedDigit().foregroundStyle(.secondary)
                }
                .width(80)
                .customizationID("captured")
            }
            Group {
                TableColumn("Maker", value: \Row[key: "maker"]) { (r: Row) in TextField("", text: text(r.view, \.maker)) }.width(min: 80, ideal: 110).customizationID("maker")
                TableColumn("Model", value: \Row[key: "model"]) { (r: Row) in TextField("", text: text(r.view, \.model)) }.width(min: 80, ideal: 110).customizationID("model")
                TableColumn("Serial", value: \Row[key: "serial"]) { (r: Row) in TextField("", text: text(r.view, \.serial)) }.width(min: 60, ideal: 80).customizationID("serial")
                TableColumn("Installed in", value: \Row[key: "guitar"]) { (r: Row) in TextField("", text: text(r.view, \.guitar)) }.width(min: 80, ideal: 110).customizationID("guitar")
            }
            TableColumnForEach(constructionFields) { (f: BulkField) in
                TableColumn(f.label, value: \Row[key: "f." + f.id]) { (r: Row) in constructionCell(r.view, f) }.width(min: 90, ideal: 120)
                    .customizationID("f." + f.id)
            }
        }
        .contextMenu(forSelectionType: String.self) { ids in
            statusButtons(Array(ids))
        }
    }

    @ViewBuilder func measured(_ v: PickupView, _ k: MetricKey, fallback: MetricKey? = nil) -> some View {
        let m = (v.bench ?? v.primary).metrics
        let value = m[k] ?? fallback.flatMap { m[$0] }
        HStack(spacing: 3) {
            Image(systemName: "lock.fill").font(.system(size: 8)).foregroundStyle(.tertiary)
            Text(value == nil ? "—" : Metric.def(k).format(value)).monospacedDigit().foregroundStyle(.secondary)
        }
        .help(Tips.bulkEditMeasuredCell)
    }

    @ViewBuilder func constructionCell(_ v: PickupView, _ f: BulkField) -> some View {
        let resolved = v.fields.first { $0.id == f.id }
        let b = Binding<String>(
            get: { pending(v).construction[f.id] ?? "" },
            set: { new in edit(v) { $0.construction[f.id] = new.isEmpty ? nil : new } })
        // Empty means "use the analyser's value", shown as the placeholder.
        let hint: String = switch resolved?.source {
        case .inferred: "Inferred: \(resolved?.value ?? "")"
        case .device: label(f.id, resolved?.value ?? "")
        case .user: (resolved?.deviceRaw ?? "").isEmpty ? "" : "Analyser: \(resolved?.deviceRaw ?? "")"
        default: ""
        }
        if f.isList, let list = model.library.options.lists.first(where: { $0.id == f.id }) {
            let current = b.wrappedValue
            FastPopUp(
                items: [FastPopUp.Item(title: hint.isEmpty ? "—" : hint, tag: "")]
                    + list.items.filter { !$0.isArchived || $0.value == current }.map { FastPopUp.Item(title: $0.label, tag: $0.value) },
                selection: b)
            .help((resolved?.deviceRaw ?? "").isEmpty ? "" : "The analyser recorded \"\(resolved?.deviceRaw ?? "")\". Pick a value to override it, or the first item to use it.")
        } else {
            TextField(hint, text: b)
                .help((resolved?.deviceRaw ?? "").isEmpty ? "" : "The analyser recorded \"\(resolved?.deviceRaw ?? "")\". Type to override it; clear to use it again.")
        }
    }

    // MARK: Footer

    var footer: some View {
        let n = changedIds.count
        return HStack {
            Text("\(rows.count) pickups").foregroundStyle(.secondary)
            Text("· Click a column title to sort; click again to reverse. Blanks go last. Rows re-sort when you save.")
                .font(.caption).foregroundStyle(.tertiary).lineLimit(1)
            Spacer()
            if n > 0 { Text("\(n) pickup\(n == 1 ? "" : "s") changed").foregroundStyle(Theme.gold) }
            Button("Discard") { model.bulkDrafts = [:]; lastApply = nil }
                .disabled(model.bulkDrafts.isEmpty)
                .help(Tips.bulkEditDiscard)
            Button("Save changes") { save() }
                .buttonStyle(.borderedProminent)
                .keyboardShortcut("s", modifiers: .command)
                .disabled(n == 0)
                .help(Tips.bulkEditSave)
        }
        .padding(10)
    }

    func save() {
        let all = Dictionary(model.library.allViews.map { ($0.id, $0.pickup) }, uniquingKeysWith: { a, _ in a })
        let edits = changedIds.compactMap { id in all[id].map { pending(id, $0) } }
        Task {
            if await model.saveMany(edits) {
                model.bulkDrafts = [:]
                lastApply = nil
            }
        }
    }

    // MARK: Drafts

    func pending(_ v: PickupView) -> Pickup { pending(v.id, v.pickup) }

    func pending(_ id: String, _ orig: Pickup) -> Pickup {
        model.bulkDrafts[id] ?? orig
    }

    func edit(_ v: PickupView, _ change: (inout Pickup) -> Void) {
        var p = model.bulkDrafts[v.id] ?? v.pickup
        change(&p)
        model.bulkDrafts[v.id] = p
    }

    func text(_ v: PickupView, _ kp: WritableKeyPath<Pickup, String>) -> Binding<String> {
        Binding(get: { pending(v)[keyPath: kp] }, set: { new in edit(v) { $0[keyPath: kp] = new } })
    }

    func label(_ listId: String, _ value: String) -> String {
        model.library.options.lists.first { $0.id == listId }?.items.first { $0.value == value }?.label ?? value
    }
}
