import PickupLabCore
import SwiftUI

struct LibraryView: View {
    @Environment(AppModel.self) private var model
    @State private var query = ""
    @State private var only: Filter = .all
    @State private var facet: [String: String] = [:]
    @AppStorage("librarySort") private var sortKey = "captured"
    @AppStorage("librarySortAscending") private var sortAscending = false
    @State private var showHelp = false
    @AppStorage("libraryBatchesExpanded") private var batchesExpanded = true

    /// A search or filter looks at every pickup. Otherwise a batch's pickups are behind its card.
    private var searching: Bool { !query.trimmingCharacters(in: .whitespaces).isEmpty || filtering }
    private var filtering: Bool { only != .all || facet.values.contains { !$0.isEmpty } }

    enum Filter: String, CaseIterable, Identifiable { case all, bench, inGuitar; var id: String { rawValue }
        var label: String { self == .all ? "All" : self == .bench ? "Bench" : "In guitar" } }

    static let facetFields = ["pickupType", "position", "magnetType", "wireAWG"]

    var body: some View {
        @Bindable var model = model
        let compiled = Query.compile(query)
        let key = sortKey
        let pool = model.library.views(includingBatchPickups: searching)
        let batches = filtering ? [] : model.library.batches.filter { $0.matches(query) }
        let filtered = pool.filter { v in
            switch only {
            case .all: break
            case .bench: if !v.hasBench { return false }
            case .inGuitar: if !v.hasInGuitar { return false }
            }
            for (k, val) in facet where !val.isEmpty { if v.field(k) != val { return false } }
            return compiled.pred(v)
        }.sorted(using: [KeyPathComparator(\PickupView[sortKey: key], order: sortAscending ? .forward : .reverse)]) {
            $0.name.localizedStandardCompare($1.name) == .orderedAscending
        }
        let highlight = PickupSortKey.find(sortKey)

        if let sel = model.selectedPickup, let v = model.library.view(sel) {
            PickupDetailView(view: v)
                .toolbar {
                    ToolbarItem(placement: .navigation) {
                        Button { model.selectedPickup = nil } label: {
                            Label(model.selectedBatch.flatMap { model.library.batch($0)?.title } ?? "Library", systemImage: "chevron.left")
                        }
                    }
                }
        } else if let id = model.selectedBatch, let b = model.library.batch(id) {
            BatchDetailView(batch: b)
                .id(b.id)
                .toolbar {
                    ToolbarItem(placement: .navigation) {
                        Button { model.selectedBatch = nil } label: { Label("Library", systemImage: "chevron.left") }
                    }
                }
        } else {
            VStack(spacing: 0) {
                filterBar(errors: compiled.errors, count: filtered.count, total: pool.count)
                Divider()
                if model.library.views.isEmpty && model.library.batches.isEmpty {
                    EmptyHint(title: "No captures yet",
                              message: (model.deviceConfigured ? "Press Sync now to download captures from the Tonefinder." : "Set the Tonefinder's address in Settings > Device, or import .txt files (⇧⌘I).")
                                  + (model.samplesHidden && !model.library.hasOwnPickups ? " Untick Hide sample data to see the built-in sample pickups." : ""),
                              icon: "waveform.path.ecg")
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    ScrollView {
                        if !model.library.hasOwnPickups { samplesHint.padding([.horizontal, .top]) }
                        if !model.library.suggestions.isEmpty { suggestions.padding([.horizontal, .top]) }
                        if !batches.isEmpty {
                            batchCards(batches).padding([.horizontal, .top])
                            Text("Pickups").font(.headline).frame(maxWidth: .infinity, alignment: .leading).padding([.horizontal, .top])
                        }
                        LazyVGrid(columns: Self.columns, spacing: 14) {
                            ForEach(filtered) { v in
                                PickupCard(view: v, highlight: highlight.cardLabel == nil ? nil : (highlight.cardLabel!, highlight.cardValue(v) ?? "—"))
                                    .onTapGesture { model.selectedPickup = v.id }
                                    .contextMenu { PickupStatusMenu(view: v) }
                            }
                        }
                        .padding()
                    }
                }
            }
            .navigationTitle("Library")
            .toolbar { libraryToolbar }
        }
    }

    static let columns = [GridItem(.adaptive(minimum: 260), spacing: 14)]

    func batchCards(_ batches: [BatchView]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Button { withAnimation(.snappy(duration: 0.2)) { batchesExpanded.toggle() } } label: {
                HStack(spacing: 6) {
                    Image(systemName: "chevron.right")
                        .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                        .rotationEffect(.degrees(batchesExpanded ? 90 : 0))
                    Text("Batches").font(.headline)
                    Text("\(batches.count)").font(.callout).foregroundStyle(.secondary)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(Tips.batchCollapse)
            if batchesExpanded {
                LazyVGrid(columns: Self.columns, spacing: 14) {
                    ForEach(batches) { b in
                        BatchCard(batch: b).onTapGesture { model.openBatch(b.id) }
                    }
                }
            }
        }
    }

    @ToolbarContentBuilder var libraryToolbar: some ToolbarContent {
        ToolbarItemGroup {
            PickupSortMenu(key: $sortKey, ascending: $sortAscending)
            Button { ImportPanel.run(model) } label: { Label("Import files", systemImage: "square.and.arrow.down") }
                .help(Tips.libraryImportFiles)
        }
    }

    func filterBar(errors: [String], count: Int, total: Int) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search, e.g. humbucker L>5 R<9k fres:2k-3k bright>=50 alnico", text: $query)
                    .textFieldStyle(.plain)
                if !query.isEmpty { Button { query = "" } label: { Image(systemName: "xmark.circle.fill") }.buttonStyle(.plain).foregroundStyle(.secondary).help(Tips.libraryClearSearch) }
                Button { showHelp.toggle() } label: { Image(systemName: "questionmark.circle") }
                    .buttonStyle(.plain)
                    .help(Tips.librarySearchSyntax)
                    .popover(isPresented: $showHelp) { Text(Query.help).font(.system(.caption, design: .monospaced)).padding().frame(width: 420) }
            }
            .padding(8)
            .background(.quaternary.opacity(0.6), in: RoundedRectangle(cornerRadius: 7))
            HStack(spacing: 10) {
                Picker("", selection: $only) { ForEach(Filter.allCases) { Text($0.label).tag($0) } }
                    .pickerStyle(.segmented).frame(width: 230).labelsHidden()
                    .help(Tips.libraryCaptureFilter)
                ForEach(Self.facetFields, id: \.self) { f in
                    let label = model.library.options.lists.first { $0.id == f }?.label ?? f
                    Picker(label, selection: Binding(get: { facet[f] ?? "" }, set: { facet[f] = $0 })) {
                        Text("Any \(label.lowercased())").tag("")
                        ForEach(model.library.values(for: f), id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden().frame(maxWidth: 150)
                }
                Spacer()
                Toggle("Hide sample data", isOn: Binding(get: { model.samplesHidden },
                                                         set: { v in Task { await model.setSamplesHidden(v) } }))
                    .toggleStyle(.checkbox)
                    .fixedSize()
                    .help(Tips.libraryHideSamples)
                Text("\(count) of \(total)").font(.caption).foregroundStyle(.secondary)
            }
            .controlSize(.small)
            if !errors.isEmpty {
                Text(errors.joined(separator: " · ")).font(.caption).foregroundStyle(.orange)
            }
        }
        .padding(12)
    }

    /// Shown while the library holds only the built-in samples.
    var samplesHint: some View {
        Label {
            Text("These are ") + Text("sample").bold()
                + Text(" pickups from the Tonefinder reference library, so there's something to compare with. "
                       + (model.deviceConfigured ? "Press Sync now to add your own captures." : "Set the Tonefinder's address in Settings > Device, or import .txt files (⇧⌘I), to add your own.")
                       + " When you don't need them, tick Hide sample data, or archive them from Hidden & Archived.")
        } icon: {
            Image(systemName: "books.vertical").foregroundStyle(Color.purple)
        }
        .font(.callout)
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color.purple.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
    }

    var suggestions: some View {
        VStack(alignment: .leading, spacing: 6) {
            Label("Possibly the same pickup", systemImage: "link.badge.plus").font(.headline)
                .help(Tips.libraryPossiblySame)
            ForEach(model.library.suggestions) { s in
                HStack {
                    Text(model.library.view(s.a)?.name ?? s.a).fontWeight(.medium)
                    Image(systemName: "arrow.left.and.right").foregroundStyle(.secondary)
                    Text(model.library.view(s.b)?.name ?? s.b).fontWeight(.medium)
                    Text("· \(s.reason)").foregroundStyle(.secondary).font(.caption)
                    Spacer()
                    Button("Merge") { Task { await model.merge(into: s.a, from: s.b) } }
                        .help(Tips.libraryMerge)
                }
                .font(.callout)
            }
        }
        .padding(10)
        .background(Theme.gold.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
    }
}

struct PickupCard: View {
    @Environment(AppModel.self) private var model
    var view: PickupView
    /// The value being sorted on, when the card doesn't already show it.
    var highlight: (label: String, value: String)? = nil

    var body: some View {
        let c = view.primary
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .firstTextBaseline) {
                Text(view.name).font(.headline).lineLimit(1)
                Spacer()
                if view.isSample { SampleBadge() }
                if view.hasInGuitar { InGuitarBadge(compact: true) }
            }
            Text([view.field("pickupType"), view.field("position"), view.field("magnetType")].filter { !$0.isEmpty }.joined(separator: " · "))
                .font(.caption).foregroundStyle(.secondary).lineLimit(1)
            HStack(spacing: 10) {
                MiniBode(view: view).frame(height: 88)
                DnaRadar(entries: [.init(id: view.id, dna: view.dna, color: Theme.gold, dashed: view.dnaSource == .estimated)], labels: .short)
                    .frame(width: 102, height: 88)
                    .help(DnaAxis.allCases.map { "\($0.label) \(Int(view.dna[$0].rounded()))" }.joined(separator: " · ") + "\n"
                          + (view.dnaSource == .estimated ? Tips.libraryDnaEstimated : Tips.libraryDnaDevice))
            }
            HStack(spacing: 12) {
                stat("R", Fmt.ohm(c.metrics.resistance20C ?? c.metrics.resistance))
                stat("L", Fmt.henry(c.metrics.inductanceH))
                stat(c.inGuitar ? "f in gtr" : "f loaded", Fmt.hz(c.metrics.loadedResonantHz))
                if let highlight { stat(highlight.label, highlight.value, gold: true) }
            }
            .help(Tips.libraryCardStats)
            HStack {
                Text(Fmt.day(c.sortDate)).font(.caption2).foregroundStyle(.secondary)
                DnaSourceBadge(source: view.dnaSource)
                Spacer(minLength: 4)
                toggle("Compare", on: model.compareIds.contains(view.id)) { model.toggleCompare(view.id) }.help(Tips.libraryCompareToggle)
                toggle("Report", on: model.reportIds.contains(view.id)) { model.toggleReport(view.id) }.help(Tips.libraryReportToggle)
            }
        }
        .padding(12)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 10))
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(view.hasInGuitar && !view.hasBench ? Theme.inGuitar.opacity(0.6) : .secondary.opacity(0.2)))
        .contentShape(Rectangle())
    }

    func stat(_ k: String, _ v: String, gold: Bool = false) -> some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(k).font(.caption2).foregroundStyle(gold ? Theme.gold : .secondary)
            Text(v).font(.caption.monospacedDigit().weight(.medium)).foregroundStyle(gold ? Theme.gold : .primary)
        }
    }

    func toggle(_ label: String, on: Bool, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(label, systemImage: on ? "checkmark.circle.fill" : "plus.circle")
                .font(.caption2).labelStyle(.titleAndIcon).lineLimit(1).fixedSize()
        }
        .buttonStyle(.borderless)
        .foregroundStyle(on ? Theme.gold : .secondary)
    }
}
