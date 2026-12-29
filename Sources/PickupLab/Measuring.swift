import AppKit
import Observation
import PickupLabCore

// MARK: - Measuring from the app
//
// Direct Control and Batch Measurement both start measurements on the Tonefinder. While one is running, or its result
// hasn't arrived, `AppModel.measuring` is true and nothing else talks to the device.

/// Keeps the Mac awake while it waits: a sleeping Mac would miss the result until it woke.
func awake<T>(_ reason: String = "Waiting for a Tonefinder measurement", _ work: () async throws -> T) async rethrows -> T {
    let token = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled], reason: reason)
    defer { ProcessInfo.processInfo.endActivity(token) }
    return try await work()
}

extension AppModel {
    /// Anything that isn't a measurement and uses the device now. It serves one connection at a time.
    var deviceWork: String? {
        syncing || resyncingPickup != nil || deviceBusy || updater.running ? "Wait for the current device operation to finish." : nil
    }

    func measurement(poll: Duration = .seconds(5), limit: Duration = .seconds(15 * 60)) -> DirectMeasurement {
        // For testing against tools/demo/fakedevice.py: PICKUPLAB_POLL=<seconds> shortens the wait between looks.
        let poll = ProcessInfo.processInfo.environment["PICKUPLAB_POLL"].flatMap(Double.init).map { Duration.seconds($0) } ?? poll
        return DirectMeasurement(control: DirectControl(config: config), files: DeviceClient(config: config), poll: poll, limit: limit)
    }

    /// Tells someone away from the screen that a measurement has ended.
    func play(_ s: MeasuringSound) {
        guard config.measuringSounds else { return }
        sound = NSSound(data: s.wav)
        sound?.play()
    }
}

/// The Direct Control page: one measurement at a time, straight into the library.
@Observable final class DirectRunner {
    @ObservationIgnored unowned var model: AppModel!

    var name = "New_capture"
    var mode = DirectMode.pickup
    private(set) var message = "Check the Tonefinder before starting your first measurement."
    private(set) var isError = false
    private(set) var ready = false
    private(set) var working = false
    /// The measurement whose result hasn't arrived.
    private(set) var job: DirectJob?
    private(set) var startedAt: Date?
    /// The pickup the last result went to.
    private(set) var result: String?
    private var task: Task<Void, Never>?

    var active: Bool { working || job != nil }
    var waiting: Bool { working && startedAt != nil }
    var nameOk: Bool { DirectControl.isCaptureName(name) }
    var canStart: Bool { ready && model.firmware.isCurrent && !active && nameOk && model.deviceWork == nil && !model.batchRunner.active }

    private func say(_ m: String, error: Bool = false) { message = m; isError = error }

    func check() {
        guard !working else { return }
        guard model.deviceConfigured else { say("Set the Tonefinder's address first.", error: true); return }
        guard !model.batchRunner.active else { say("Batch Measurement is using the Tonefinder.", error: true); return }
        if let busy = model.deviceWork { say(busy, error: true); return }
        working = true
        ready = false
        say("Looking for the Tonefinder…")
        task = Task {
            defer { working = false; startedAt = nil }
            do {
                try await model.checkFirmware(ask: job == nil)
                // A result that's still on the Tonefinder can be fetched whatever its software.
                if model.firmware.isOutdated, job == nil { say(Firmware.short, error: true); return }
                let s = try await DirectControl(config: model.config).status()
                if job == nil, s.state != .idle {
                    // Started before the app was opened, or by another computer.
                    job = DirectJob(boot: s.boot, id: s.id, mode: s.mode ?? .pickup, name: String(s.file.dropLast(s.file.isEmpty ? 0 : 4)))
                }
                if let job {
                    await wait(job, justStarted: false)
                    chime()
                    return
                }
                ready = !s.busy
                say(ready ? "Ready. Connect the pickup or guitar and place the exciter, then start."
                          : "The Tonefinder is busy. Finish what it's doing, then check again.", error: !ready)
            } catch is CancellationError {
                say("Stopped looking.")
            } catch {
                say(error.localizedDescription + (job == nil ? "" : " The last measurement may still be running, so check again later."), error: true)
            }
        }
    }

    func start() {
        guard canStart else { return }
        working = true
        ready = false
        result = nil
        say("Asking the Tonefinder…")
        let name = name, mode = mode
        task = Task {
            defer { working = false; startedAt = nil; chime() }
            do {
                let direct = model.measurement()
                let boot: String
                switch try await direct.prepare(name: name) {
                case .ready(let b): boot = b
                case .nameTaken:
                    ready = true
                    say("\(name) is already on the Tonefinder. Use a new name.", error: true); return
                case .problem(let p): say(p, error: true); return
                }
                let j = DirectJob(boot: boot, mode: mode, name: name)
                job = j
                if let refused = await direct.start(j) { job = nil; say(refused, error: true); return }
                await wait(j, justStarted: true)
            } catch {
                say(error.localizedDescription, error: true)
            }
        }
    }

    /// Not after Stop waiting: the user is at the screen, and nothing has ended.
    private func chime() {
        if !Task.isCancelled { model.play(isError ? .problem : .done) }
    }

    /// Stops looking. The Tonefinder carries on: only its touchscreen can stop it.
    func stopWaiting() { task?.cancel() }

    private func wait(_ j: DirectJob, justStarted: Bool) async {
        startedAt = Date()
        say("The Tonefinder is measuring. Its Wi-Fi is off until it has finished.")
        let store = model.store, rule = model.config.inGuitar
        do {
            let found = PickupBox()
            let outcome = try await awake {
                try await model.measurement().wait(j, justStarted: justStarted) { file, data in
                    found.set(try await store.importMeasured(data, fileName: file, rule: rule, backupReason: "before measuring \(file)").pickupId)
                }
            }
            if outcome != .waiting { job = nil }
            switch outcome {
            case .completed:
                await model.reload()
                result = found.value
                ready = true
                say("Done. It's in your library, and still on the Tonefinder.")
            case .stopped: say("The measurement was stopped or failed, and nothing was saved. Look at the Tonefinder, then check again.", error: true)
            case .notRecorded: say("The Tonefinder has no record of this measurement. Look at its screen, then check again.", error: true)
            case .unusable: say("The Tonefinder saved a file without complete curves, so it isn't in your library. Measure again under a new name.", error: true)
            case .waiting: say("Still no result. When the Tonefinder is back on Wi-Fi, check again. Nothing will be measured twice.", error: true)
            }
        } catch is CancellationError {
            say("Stopped waiting. The Tonefinder may still be measuring: check again to fetch the result.")
        } catch {
            say("The result couldn't be saved: \(error.localizedDescription) It's still on the Tonefinder, so check again.", error: true)
        }
    }
}

/// Carries the saved pickup's id out of the import.
private nonisolated final class PickupBox: @unchecked Sendable {
    private let lock = NSLock()
    private var id: String?
    nonisolated init() {}
    nonisolated func set(_ s: String) { lock.withLock { id = s } }
    nonisolated var value: String? { lock.withLock { id } }
}

/// Batch Measurement: the batch in progress, one pickup at a time. Each measurement is started by the user.
@Observable final class BatchRunner {
    enum Phase { case ready, checking, measuring, problem, result }

    @ObservationIgnored unowned var model: AppModel!

    private(set) var job: BatchJob?
    private(set) var phase = Phase.ready
    private(set) var notice = ""
    private(set) var startedAt: Date?
    /// An earlier pickup's result shown in the table, by position.
    var shown: Int?
    private var task: Task<Void, Never>?

    // The device as the setup page last saw it.
    private(set) var deviceFiles: [String]?
    private(set) var deviceText = ""
    private(set) var deviceReady = false
    private(set) var checkingDevice = false

    /// The next step is a new measurement, and the Tonefinder's software is too old for it.
    var needsUpdate: Bool { phase == .ready && model.firmware.isOutdated }
    var working: Bool { phase == .checking || phase == .measuring }
    var active: Bool { checkingDevice || (job != nil && (working || job?.pending != nil)) }

    var view: BatchView? {
        guard let job else { return nil }
        let owner = Dictionary(model.library.captures.map { ($0.id, $0.pickupId) }, uniquingKeysWith: { a, _ in a })
        return BatchView(id: job.id, batch: job.batch, owner: owner, pickupIds: [])
    }

    /// Picks up the batch left in progress when the app was last closed.
    func resume() {
        guard !working else { return }
        job = BatchJob.load(dataRoot: model.paths.root.path)
        shown = nil
        notice = ""
        phase = job.map { $0.pending != nil ? .problem : $0.unit.runs.isEmpty ? .ready : .result } ?? .ready
    }

    func checkDevice() async {
        guard !checkingDevice, job == nil else { return }
        deviceReady = false
        guard model.deviceConfigured else { deviceText = "Set the Tonefinder's address in the sidebar."; return }
        if model.direct.active { deviceText = "Direct Control is using the Tonefinder."; return }
        if let busy = model.deviceWork { deviceText = busy; return }
        checkingDevice = true
        deviceText = "Looking for the Tonefinder…"
        defer { checkingDevice = false }
        do {
            try await model.checkFirmware()
            if model.firmware.isOutdated { deviceText = Firmware.short; return }
            let s = try await DirectControl(config: model.config).status()
            deviceFiles = try await DeviceClient(config: model.config).list().map(\.name)
            if s.state != .idle { deviceText = "The Tonefinder holds another measurement. Open Direct Control and check it there." }
            else if s.busy { deviceText = "The Tonefinder is busy. Finish what it's doing, then check again." }
            else { deviceText = "Tonefinder ready"; deviceReady = true }
        } catch { deviceText = error.localizedDescription }
    }

    func start(_ plan: BatchPlan, reference: PickupView) async {
        await checkDevice()
        guard job == nil, deviceReady,
              plan.spaceProblem(deviceFiles: deviceFiles, libraryFiles: model.library.captures.map(\.fileName)) == nil else { return }
        let batch = Batch.start(plan, reference: reference)
        job = BatchJob(dataRoot: model.paths.root.path, id: await model.store.newBatchId(batch), batch: batch)
        (phase, notice, shown) = (.ready, "", nil)
        save()
    }

    /// Carries on with a batch that has pickups left to measure.
    func carryOn(_ b: BatchView) {
        guard job == nil, b.count(nil) > 0 else { return }
        var batch = b.batch
        batch.finished = false
        job = BatchJob(dataRoot: model.paths.root.path, id: b.id, batch: batch)
        (phase, notice, shown) = (.ready, "", nil)
        save()
        model.selectedBatch = nil
        model.selectedPickup = nil
        model.section = .batchMeasurement
    }

    /// The big button, and the space bar.
    func primary() {
        guard !needsUpdate else { return }
        shown = nil
        switch phase {
        case .ready: task = Task { await measure(); chime(); await model.reload() }
        case .problem: task = Task { await checkAgain(); chime(); await model.reload() }
        case .result:
            guard let next = job?.nextUnmeasured else { finish(); return }
            job?.current = next
            (phase, notice) = (.ready, "")
            save()
        case .checking, .measuring: break
        }
    }

    func measureAgain() {
        guard phase == .result else { return }
        (phase, notice, shown) = (.ready, "", nil)
    }

    /// The current pickup's result, or that there isn't one. Not after Stop waiting: the user is at the screen.
    private func chime() {
        guard !Task.isCancelled, let job else { return }
        model.play(MeasuringSound(verdict: phase == .result && notice.isEmpty ? view?.units[job.current].verdict : nil))
    }

    /// Stops looking, not the Tonefinder.
    func stopWaiting() { task?.cancel() }

    private func measure() async {
        guard let j = job, j.pending == nil else { return }
        guard let name = j.nextName else { notice = "This pickup has been measured too often for another name. End the batch, or go on to the next pickup."; return }
        guard model.deviceConfigured else { notice = "Set the Tonefinder's address in the sidebar."; return }
        if let busy = model.direct.active ? "Direct Control is using the Tonefinder." : model.deviceWork { notice = busy; return }
        (phase, notice) = (.checking, "")
        let direct = model.measurement()
        do {
            let boot: String
            switch try await direct.prepare(name: name, finishedJob: j.finishedJob) {
            case .ready(let b): boot = b
            case .nameTaken:
                job?.skipped.append(name)
                save()
                (phase, notice) = (.ready, "\(name) is already on the Tonefinder." + (job?.nextName.map { " This pickup will be saved as \($0) instead." } ?? ""))
                return
            case .problem(let p): (phase, notice) = (.ready, p); return
            }
            let pending = DirectJob(boot: boot, mode: .pickup, name: name)
            job?.pending = pending
            // Saved before the start is sent: after a crash the app asks for this result instead of measuring twice.
            do { try job?.save() } catch { job?.pending = nil; throw error }
            startedAt = Date()
            phase = .measuring
            if let refused = await direct.start(pending) {
                job?.pending = nil
                save()
                (phase, notice) = (.ready, refused)
                return
            }
            await wait(pending, direct, justStarted: true)
        } catch {
            (phase, notice) = (.ready, "Couldn't start: \(error.localizedDescription)")
        }
    }

    private func checkAgain() async {
        guard let pending = job?.pending else { return }
        if let busy = model.deviceWork { notice = busy; return }
        (phase, notice) = (.checking, "")
        await wait(pending, model.measurement(limit: .zero), justStarted: false)
    }

    private func wait(_ pending: DirectJob, _ direct: DirectMeasurement, justStarted: Bool) async {
        guard let j = job else { return }
        let store = model.store, rule = model.config.inGuitar
        let reason = j.backedUp ? nil : "before batch \(j.batch.title)"
        do {
            let outcome = try await awake {
                try await direct.wait(pending, justStarted: justStarted) { [weak self] _, data in
                    let c = try await store.importMeasured(data, fileName: pending.name + ".txt", rule: rule, details: j.batch.plan.details, backupReason: reason)
                    try await self?.record(c, pending)
                }
            }
            switch outcome {
            case .completed: phase = .result
            case .waiting: phase = .problem
            case .stopped, .notRecorded, .unusable:
                job?.pending = nil
                if outcome == .unusable { job?.skipped.append(pending.name) }
                save()
                phase = .ready
                notice = outcome == .stopped ? "The measurement was stopped or failed, and nothing was saved. Look at the Tonefinder, then measure again."
                    : outcome == .notRecorded ? "The Tonefinder has no record of this measurement. Look at its screen, then measure again."
                    : "\(pending.name) was saved on the Tonefinder without complete curves, so it isn't used. Measure this pickup again."
            }
        } catch is CancellationError {
            phase = .problem
        } catch {
            // Recorded in the job but not in the data folder: the job is kept, and written again after the next result.
            phase = job?.pending == nil ? .result : .problem
            notice = "The result couldn't be saved: \(error.localizedDescription)"
        }
        startedAt = nil
    }

    /// Runs before the Tonefinder is told the result arrived.
    private func record(_ c: Capture, _ pending: DirectJob) async throws {
        job?.record(c, name: pending.name)
        try job?.save()
        if let job { try await model.store.saveBatch(job.batch, id: job.id) }
    }

    /// Ends the batch and opens its summary. Pickups not measured stay on it, so it can be continued.
    func finish() {
        guard !working, var j = job else { return }
        j.batch.finished = true
        let measured = j.batch.measurements > 0
        Task {
            if measured {
                do { try await model.store.saveBatch(j.batch, id: j.id) }
                catch { model.toast = "Couldn't save the batch: \(error.localizedDescription)"; return }
            }
            try? FileManager.default.removeItem(at: BatchJob.url)
            job = nil
            (phase, notice, shown) = (.ready, "", nil)
            await model.reload()
            if measured, model.section == .batchMeasurement { model.selectedBatch = j.id }
        }
    }

    private func save() {
        do { try job?.save() } catch { model.toast = "Couldn't save the batch in progress: \(error.localizedDescription)" }
    }
}

/// Asks before closing while a result is on its way. It isn't lost: it stays on the Tonefinder.
final class AppDelegate: NSObject, NSApplicationDelegate {
    weak var model: AppModel?
    func applicationShouldTerminate(_ app: NSApplication) -> NSApplication.TerminateReply {
        if let model, model.updater.running {
            let a = NSAlert()
            a.messageText = "Pickup Lab is updating your Tonefinder"
            a.informativeText = "Wait until it has finished. If you quit during the upload, the update isn't installed and the Tonefinder keeps the software it has."
            a.addButton(withTitle: "Keep Waiting")
            a.addButton(withTitle: "Quit")
            return a.runModal() == .alertFirstButtonReturn ? .terminateCancel : .terminateNow
        }
        guard let model, model.direct.waiting || model.batchRunner.phase == .measuring else { return .terminateNow }
        let a = NSAlert()
        a.messageText = "The Tonefinder is still measuring"
        a.informativeText = "If you quit now, the measurement carries on. "
            + (model.direct.waiting ? "Next time, open Direct Control and press Check Tonefinder to fetch the result."
                                    : "Next time, the batch opens where you left it and you can fetch the result.")
        a.addButton(withTitle: "Keep Waiting")
        a.addButton(withTitle: "Quit")
        return a.runModal() == .alertFirstButtonReturn ? .terminateCancel : .terminateNow
    }
}
