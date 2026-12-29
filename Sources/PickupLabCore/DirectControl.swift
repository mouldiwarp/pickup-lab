import Foundation
import Network

// MARK: - Direct Control
//
// Starts a measurement on the Tonefinder and brings the result in, using Tonefinder's Direct Control firmware
// (protocol 2). Three paths only: status, start and acknowledge. The device turns its Wi-Fi off while it measures, so
// after a start there is no answer until it has finished. Only its touchscreen can stop a measurement.
//
// The rule that matters: a start is sent once and never again. If its answer is lost, the job's id says what happened.

/// What the Tonefinder says about its current or last Direct Control job.
public struct DirectStatus: Decodable, Sendable, Equatable {
    public enum State: String, Decodable, Sendable { case idle, queued, running, completed, failed }
    /// New each time the device starts, so a restart can be told from a finished job.
    public var boot: String
    public var state: State
    public var id: String
    public var mode: DirectMode?
    public var file: String
    public var busy: Bool
    /// The Tonefinder's software, "3.0.2". Empty when it doesn't say, as before 3.0.2.
    public var version: String

    public init(boot: String, state: State, id: String = "", mode: DirectMode? = nil, file: String = "", busy: Bool = false, version: String = "") {
        self.boot = boot; self.state = state; self.id = id; self.mode = mode; self.file = file; self.busy = busy; self.version = version
    }

    enum CodingKeys: String, CodingKey { case `protocol`, boot, state, id, mode, file, busy, version }

    /// Refuses anything that isn't exactly protocol 2, so another firmware is never sent a start.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        guard try c.decode(Int.self, forKey: .protocol) == 2 else { throw DirectControlError.unsupported }
        boot = try c.decode(String.self, forKey: .boot)
        state = try c.decode(State.self, forKey: .state)
        id = try c.decodeIfPresent(String.self, forKey: .id) ?? ""
        mode = (try? c.decodeIfPresent(String.self, forKey: .mode)).flatMap { DirectMode(rawValue: $0) }
        file = try c.decodeIfPresent(String.self, forKey: .file) ?? ""
        busy = try c.decode(Bool.self, forKey: .busy)
        version = (try? c.decodeIfPresent(String.self, forKey: .version)) ?? ""
        guard DirectControl.isHex(boot, 16), state == .idle || (DirectControl.isHex(id, 32) && mode != nil),
              state != .completed || DirectControl.isCaptureFile(file) else { throw DirectControlError.unsupported }
    }

    public static func read(_ data: Data) throws -> DirectStatus {
        do { return try JSONDecoder().decode(DirectStatus.self, from: data) } catch { throw DirectControlError.unsupported }
    }
}

public enum DirectMode: String, Codable, Sendable, CaseIterable {
    /// Full test of a pickup on the bench.
    case pickup
    /// Guitar test, through the installed pickup's own controls.
    case guitar
}

public enum DirectControlError: Error, LocalizedError, Equatable {
    case unsupported, badName
    /// The Tonefinder said no (400 or 409), in its own words if it gave any.
    case refused(String?)
    public var errorDescription: String? {
        switch self {
        case .unsupported: "Pickup Lab can't use Direct Control with this Tonefinder's software. Check that both are up to date."
        case .badName: DirectControl.nameRule
        case .refused(let why?): "The Tonefinder didn't start. It says: \(why)"
        case .refused(nil): "The Tonefinder refused to start. Check that the exciter is connected and the device is free."
        }
    }
}

/// One measurement asked for by this app. Saved before the start is sent, so it survives a crash.
public struct DirectJob: Codable, Sendable, Equatable {
    public var boot: String
    public var id: String
    public var mode: DirectMode
    /// Without ".txt". Empty when the job was found on the device and it hasn't said.
    public var name: String
    public init(boot: String, id: String = DirectJob.newId(), mode: DirectMode, name: String) {
        self.boot = boot; self.id = id; self.mode = mode; self.name = name
    }
    public static func newId() -> String { UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased() }
}

public protocol DirectControlling: Sendable {
    func status() async throws -> DirectStatus
    func start(_ job: DirectJob) async throws -> DirectStatus
    func acknowledge(boot: String, id: String) async throws -> DirectStatus
}

/// The three Direct Control requests. Separate from `DeviceClient`, whose own list of allowed paths stays as it was.
public struct DirectControl: DirectControlling {
    public static let statusPath = "/pickupLab/control"
    public static let startPath = "/pickupLab/start"
    public static let acknowledgePath = "/pickupLab/ack"
    public static let timeout = 6.0
    /// Files the Tonefinder has room for.
    public static let deviceCapacity = 100
    public static let nameRule = "Use 1 to 20 letters, numbers, underscores or hyphens, without .txt."

    public var host: String
    public var port: Int
    public init(host: String, port: Int = 80) { self.host = DeviceClient.cleanHost(host); self.port = port }
    public init(config c: AppConfig) { self.init(host: c.deviceHost, port: c.devicePort) }

    /// Also refuses names Windows can't use for a file, since libraries move between the two apps.
    public static func isCaptureName(_ s: String) -> Bool {
        s.range(of: #"\A[A-Za-z0-9_-]{1,20}\z"#, options: .regularExpression) != nil
            && s.range(of: #"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z"#, options: [.regularExpression, .caseInsensitive]) == nil
    }
    static func isCaptureFile(_ s: String) -> Bool { s.hasSuffix(".txt") && isCaptureName(String(s.dropLast(4))) }
    static func isHex(_ s: String, _ n: Int) -> Bool { s.utf8.count == n && s.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) } }

    public func status() async throws -> DirectStatus { try await exchange(Self.statusPath, nil) }

    public func start(_ job: DirectJob) async throws -> DirectStatus {
        guard Self.isHex(job.boot, 16), Self.isHex(job.id, 32), Self.isCaptureName(job.name) else { throw DirectControlError.badName }
        return try await exchange(Self.startPath, "boot=\(job.boot)&id=\(job.id)&mode=\(job.mode.rawValue)&name=\(job.name)")
    }

    public func acknowledge(boot: String, id: String) async throws -> DirectStatus {
        guard Self.isHex(boot, 16), Self.isHex(id, 32) else { throw DirectControlError.unsupported }
        return try await exchange(Self.acknowledgePath, "boot=\(boot)&id=\(id)")
    }

    /// Which software the Tonefinder has: the first thing asked on connecting. Software without the page, or without a
    /// version on it, is too old. A Tonefinder closes the connection without a word when it doesn't have a page, so silence
    /// here doesn't mean it's off: `/firmware_status`, which TF_42 has too, then says which software it is. That page only
    /// ever shows that software is too old, never that it's new enough. Throws when the Tonefinder can't be reached.
    public func firmware(timeout: Double = Self.timeout) async throws -> FirmwareState {
        var silence: DeviceError?
        do {
            let raw = try await send(Self.statusPath, nil, timeout: timeout)
            let state = FirmwareState.read(try RawHTTP.parseResponse(raw, label: Self.statusPath))
            if state != .outdated("") { return state }
        }
        catch DeviceError.http(let status, _) where status < 500 {}
        catch let e as DeviceError {
            switch e { case .empty, .badResponse, .connection: silence = e; default: throw e }
        }
        if let installed = try? await FirmwareUpdater(host: host, port: port).software(timeout: timeout) {
            if let older = installed.tooOld { return older }
            if let silence { throw silence } // new enough, so the page is only missing for the moment
        } else if let silence {
            // Even older software may have neither page. If it lists its files, it's there.
            guard case .empty = silence, (try? await DeviceClient(host: host, port: port, listTimeout: timeout).list()) != nil else { throw silence }
        }
        return .outdated("")
    }

    private func exchange(_ path: String, _ body: String?) async throws -> DirectStatus {
        let raw = try await send(path, body, timeout: Self.timeout)
        do { return try DirectStatus.read(RawHTTP.parseResponse(raw, label: path)) }
        // Older firmware has no such page.
        catch DeviceError.http(404, _) { throw DirectControlError.unsupported }
        catch DeviceError.http(let status, _) where status == 400 || status == 409 { throw DirectControlError.refused(Self.reason(raw)) }
    }

    private func send(_ path: String, _ body: String?, timeout: Double) async throws -> Data {
        guard !host.isEmpty, (1...65535).contains(port), let p = NWEndpoint.Port(rawValue: UInt16(port)) else { throw DeviceError.noHost }
        let head = "\(body == nil ? "GET" : "POST") \(path) HTTP/1.0\r\nHost: \(host)\r\nUser-Agent: PickupLab\r\nConnection: close\r\n"
        let request = body.map { head + "Content-Type: application/x-www-form-urlencoded\r\nContent-Length: \($0.utf8.count)\r\n\r\n" + $0 } ?? head + "\r\n"
        return try await RawHTTP.exchange(host: host, port: p, request: Data(request.utf8), timeout: timeout, label: path)
    }
}

extension DirectControl {
    /// The sentence a refusal came with, e.g. "Connect the exciter before measuring." Nil unless it's one short line of text.
    static func reason(_ raw: Data) -> String? {
        guard let end = raw.range(of: Data("\r\n\r\n".utf8)) else { return nil }
        let s = String(decoding: raw[end.upperBound...], as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        guard (1...120).contains(s.utf8.count), s.utf8.allSatisfy({ (32...126).contains($0) }), s.first?.isLetter == true else { return nil }
        return s
    }
}

/// How a measurement ended.
public enum DirectOutcome: Sendable, Equatable {
    /// Saved in the library.
    case completed
    /// Stopped on the touchscreen, or failed. Nothing was recorded.
    case stopped
    /// The Tonefinder has no trace of it.
    case notRecorded
    /// A file without complete curves.
    case unusable
    /// Still no answer. It may be measuring; look again later.
    case waiting
}

/// Runs one measurement: checks first, starts once, then waits for the result.
public struct DirectMeasurement: Sendable {
    public enum Ready: Sendable, Equatable {
        case ready(boot: String)
        case nameTaken
        case problem(String)
    }

    var control: any DirectControlling
    var files: any DeviceSource
    var poll: Duration
    var limit: Duration

    public init(control: any DirectControlling, files: any DeviceSource, poll: Duration = .seconds(5), limit: Duration = .seconds(15 * 60)) {
        self.control = control; self.files = files; self.poll = poll; self.limit = limit
    }

    /// Whether the device can start a measurement under this name. `finishedJob` is the last job whose result is already
    /// in the library: if the device still holds it, because the answer that it arrived was lost, it's cleared first.
    public func prepare(name: String, finishedJob: String? = nil) async throws -> Ready {
        var s = try await control.status()
        guard Firmware.isEnough(s.version) else { return .problem(Firmware.short) }
        if let finishedJob, s.id == finishedJob, s.state == .completed || s.state == .failed {
            s = try await control.acknowledge(boot: s.boot, id: s.id)
        }
        guard s.state == .idle else {
            return .problem("The Tonefinder holds another measurement. Open Direct Control and press Check Tonefinder first.")
        }
        guard !s.busy else { return .problem("The Tonefinder is busy. Finish what it's doing, then try again.") }
        let there = try await files.list()
        if there.contains(where: { $0.name.lowercased() == name.lowercased() + ".txt" }) { return .nameTaken }
        if there.count >= DirectControl.deviceCapacity { return .problem("The Tonefinder is full. Free some space on Device Files.") }
        return .ready(boot: s.boot)
    }

    /// Sends the start, once. Returns why the device refused, or nil when it accepted or its answer was lost.
    public func start(_ job: DirectJob) async -> String? {
        do { _ = try await control.start(job) }
        catch let e as DirectControlError {
            if case .refused = e { return e.localizedDescription }
        } catch {}
        return nil
    }

    /// Waits for the result and hands it to `save` (file name, contents). The device is told it arrived only once it's
    /// saved, so an error thrown by `save` leaves the result there to fetch again. A zero `limit` looks once.
    public func wait(_ job: DirectJob, justStarted: Bool, save: @Sendable (String, Data) async throws -> Void) async throws -> DirectOutcome {
        let clock = ContinuousClock()
        let until = clock.now + limit
        if justStarted { try await Task.sleep(for: poll) }
        while true {
            if let (result, done) = try await look(job) {
                var outcome = result
                if case .completed = result, let (file, data) = done.file {
                    if Self.isComplete(data, job.mode) { try await save(file, data) } else { outcome = .unusable }
                }
                if let s = done.acknowledge { _ = try? await control.acknowledge(boot: s.boot, id: s.id) }
                return outcome
            }
            if clock.now >= until { return .waiting }
            try await Task.sleep(for: poll)
        }
    }

    private struct Found { var file: (String, Data)?; var acknowledge: DirectStatus? }

    /// One look. Nil when there's nothing to say yet, which includes the device not answering.
    private func look(_ job: DirectJob) async throws -> (DirectOutcome, Found)? {
        do {
            let s = try await control.status()
            if s.state == .queued || s.state == .running { return nil }
            if s.boot == job.boot, s.id == job.id {
                if s.state == .failed { return (.stopped, Found(acknowledge: s)) }
                if s.state == .completed { return (.completed, Found(file: (s.file, try await files.download(s.file)), acknowledge: s)) }
            }
            if s.busy { return nil }
            // It restarted, or no longer holds the job. The name was free before the start, so a file by it is this one.
            guard !job.name.isEmpty, let f = try await files.list().first(where: { $0.name.lowercased() == job.name.lowercased() + ".txt" })
            else { return (.notRecorded, Found()) }
            return (.completed, Found(file: (f.name, try await files.download(f.name))))
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            try Task.checkCancellation()
            return nil
        }
    }

    /// A pickup test needs both curves; a guitar test only has the loaded one.
    static func isComplete(_ data: Data, _ mode: DirectMode) -> Bool {
        guard let p = try? TonefinderParser.parse(String(decoding: data, as: UTF8.self)) else { return false }
        return p.hasLoaded && (mode == .guitar || p.hasUnloaded)
    }
}
