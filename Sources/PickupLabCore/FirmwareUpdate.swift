import CryptoKit
import Foundation
import Network

// Installing Tonefinder software from Pickup Lab, only when the user presses Update device.
//
// It does what the Tonefinder's own update page does: one form upload to /update. How the device handles that was read
// from the code of versions 42, 3.0.1 and 3.0.2, which are the same here: it refuses while busy; writes to the slot it
// isn't running from; keeps back the first bytes until everything has arrived; checks the length and the image's own
// checksum; and only then selects the new slot, answers, and restarts by itself. An upload that is cut off or damaged
// leaves the software it is running as it was. notes/tonefinder-update.md has the details.

/// Tonefinder software that is exactly the file this version of Pickup Lab was made for. There is no other way to make
/// one, and `FirmwareUpdater` sends nothing else.
public struct FirmwareImage: Sendable {
    public let data: Data

    public init(checking data: Data) throws { try self.init(checking: data, size: Firmware.size, sha256: Firmware.sha256) }

    init(checking data: Data, size: Int, sha256: String) throws {
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard data.count == size, hash == sha256 else { throw FirmwareUpdateError.wrongFile }
        self.data = data
    }

    /// The file, downloaded and checked. A copy that was downloaded before is checked again before it's used.
    public static func fetch(folder: URL) async throws -> FirmwareImage {
        let file = folder.appending(path: Firmware.fileName)
        if let kept = try? Data(contentsOf: file), let image = try? FirmwareImage(checking: kept) { return image }
        let session = URLSession(configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        let data: Data, response: URLResponse
        do { (data, response) = try await session.data(for: URLRequest(url: Firmware.download, timeoutInterval: 60)) }
        catch is CancellationError { throw CancellationError() }
        catch { throw FirmwareUpdateError.download(error.localizedDescription) }
        let code = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard code == 200 else { throw FirmwareUpdateError.download("The server answered \(code).") }
        let image = try FirmwareImage(checking: data)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
        return image
    }
}

public enum FirmwareUpdateError: Error, LocalizedError, Equatable {
    case download(String)
    case wrongFile
    case notSupported(String)
    case busy
    case interrupted

    public var errorDescription: String? {
        switch self {
        case .download(let why): "The new software couldn't be downloaded. Nothing was sent to the Tonefinder. \(why)"
        case .wrongFile: "The downloaded file isn't the one Pickup Lab expects, so it wasn't used. Nothing was sent to the Tonefinder."
        case .notSupported(let v): "Pickup Lab can't update this Tonefinder by itself (\(v.isEmpty ? "it doesn't say which software it has" : v)). Follow the steps below instead. Nothing was sent to it."
        case .busy: "The Tonefinder is busy or holds a measurement. Finish that first. Nothing was sent to it."
        case .interrupted: "The upload was cut off, so nothing was installed. The Tonefinder keeps the software it has. Check that it's on and close to the Wi-Fi, then try again."
        }
    }
}

/// What the Tonefinder says about its software at /firmware_status.
public struct DeviceSoftware: Decodable, Sendable, Equatable {
    public var version, running, boot: String

    public init(version: String, running: String, boot: String) { (self.version, self.running, self.boot) = (version, running, boot) }

    /// Whether it has the Direct Control pages. Without them it can't say whether it's free, but it refuses an upload
    /// itself while it's busy.
    var hasDirectControl: Bool { version.contains("_DIRECT_CONTROL_") }

    /// What Pickup Lab shows for software that is too old, "TF_42", or nil if it's new enough.
    var tooOld: FirmwareState? {
        guard let m = version.firstMatch(of: /^(TF_[0-9]{1,4})(?:_DIRECT_CONTROL_([0-9_]+))?$/) else { return .outdated("") }
        let state = FirmwareState(version: (m.2.map(String.init) ?? "").replacingOccurrences(of: "_", with: "."), main: String(m.1))
        return state.isCurrent ? nil : state
    }

    /// Only over software whose update code has been read, and with nothing else waiting for a restart.
    public var canBeUpdated: Bool {
        Firmware.updatesFrom.contains(version) && ["app0", "app1"].contains(running) && running == boot
    }
}

public enum FirmwareReply: Sendable, Equatable {
    /// Checked and selected by the Tonefinder, which is now restarting.
    case accepted
    /// Not installed, in the Tonefinder's own words.
    case refused(String)
    /// Everything was sent, but no answer came. Its version after a restart tells.
    case noAnswer
}

public protocol FirmwareDevice: Sendable {
    func software() async throws -> DeviceSoftware
    /// Whether it's free. Only for software with Direct Control.
    func isFree() async throws -> Bool
    func firmware() async throws -> FirmwareState
    func send(_ image: FirmwareImage, progress: @escaping @Sendable (Double) -> Void) async throws -> FirmwareReply
}

/// Talks to the update page. Nothing else in the app can.
public struct FirmwareUpdater: FirmwareDevice {
    static let statusPath = "/firmware_status", updatePath = "/update"
    var host: String
    var port: Int
    /// Seconds without any progress before it gives up. Four times as long once the last piece is handed to the system,
    /// which can hold much of the file while a slow Tonefinder is still receiving and checking it.
    var patience = 60.0

    public init(config c: AppConfig) { (host, port) = (DeviceClient.cleanHost(c.deviceHost), c.devicePort) }
    init(host: String, port: Int) { (self.host, self.port) = (host, port) }

    private var control: DirectControl { DirectControl(host: host, port: port) }
    public func firmware() async throws -> FirmwareState { try await control.firmware() }

    public func isFree() async throws -> Bool {
        let s = try await control.status()
        return s.state == .idle && !s.busy
    }

    public func software() async throws -> DeviceSoftware { try await software(timeout: 10) }

    func software(timeout: Double) async throws -> DeviceSoftware {
        guard !host.isEmpty, let p = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else { throw DeviceError.noHost }
        let request = "GET \(Self.statusPath) HTTP/1.0\r\nHost: \(host)\r\nUser-Agent: PickupLab\r\nAccept: */*\r\nConnection: close\r\n\r\n"
        let raw = try await RawHTTP.exchange(host: host, port: p, request: Data(request.utf8), timeout: timeout, label: Self.statusPath)
        do { return try JSONDecoder().decode(DeviceSoftware.self, from: RawHTTP.parseResponse(raw, label: Self.statusPath)) }
        catch DeviceError.http(let code, _) where code < 500 { throw FirmwareUpdateError.notSupported("") }
        catch is DecodingError { throw FirmwareUpdateError.notSupported("") }
    }

    /// The same form a browser sends from the Tonefinder's update page.
    static func request(host: String, image: Data, boundary: String) -> Data {
        let start = "--\(boundary)\r\nContent-Disposition: form-data; name=\"file\"; filename=\"\(Firmware.fileName)\"\r\nContent-Type: application/octet-stream\r\n\r\n"
        let end = "\r\n--\(boundary)--\r\n"
        let head = "POST \(updatePath) HTTP/1.1\r\nHost: \(host)\r\nUser-Agent: PickupLab\r\nAccept: */*\r\n"
            + "Content-Type: multipart/form-data; boundary=\(boundary)\r\nContent-Length: \(start.utf8.count + image.count + end.utf8.count)\r\nConnection: close\r\n\r\n"
        return Data((head + start).utf8) + image + Data(end.utf8)
    }

    /// Sends the software, once.
    public func send(_ image: FirmwareImage, progress: @escaping @Sendable (Double) -> Void) async throws -> FirmwareReply {
        guard !host.isEmpty, let p = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else { throw DeviceError.noHost }
        var boundary: String
        repeat { boundary = "----PickupLab" + UUID().uuidString.replacingOccurrences(of: "-", with: "") }
        while image.data.range(of: Data(boundary.utf8)) != nil
        let upload = Upload(conn: NWConnection(host: NWEndpoint.Host(host), port: p, using: .tcp),
                            bytes: Self.request(host: host, image: image.data, boundary: boundary), patience: patience, progress: progress)
        do {
            let raw = try await upload.run()
            if raw.isEmpty { throw FirmwareUpdateError.interrupted }
            return Self.reply(raw)
        } catch {
            // Not one byte left: an ordinary connection problem. Everything left: the answer was lost.
            let (sent, total) = upload.count
            if sent == 0 { throw error }
            if sent == total { return .noAnswer }
            throw FirmwareUpdateError.interrupted
        }
    }

    static func reply(_ raw: Data) -> FirmwareReply {
        let text = String(decoding: raw, as: UTF8.self)
        guard let r = text.range(of: "\r\n\r\n"), let code = text.split(separator: " ").dropFirst().first.flatMap({ Int($0) }) else { return .noAnswer }
        let body = text[r.upperBound...].trimmingCharacters(in: .whitespacesAndNewlines)
        if code == 200, body.hasPrefix("OK: image verified and selected") { return .accepted }
        return .refused(body.isEmpty || body.count > 200 || body.contains("<") ? "HTTP \(code)" : body)
    }

    /// One connection that sends `bytes` piece by piece while listening for the answer. Its state stays on `queue`.
    private final class Upload: @unchecked Sendable {
        let conn: NWConnection, bytes: Data, patience: Double, progress: @Sendable (Double) -> Void
        let box = ResultBox(), queue = DispatchQueue(label: "pickuplab.update")
        let reader: RawHTTP.Reader
        private var sent = 0, moved = Date(), done = false

        init(conn: NWConnection, bytes: Data, patience: Double, progress: @escaping @Sendable (Double) -> Void) {
            (self.conn, self.bytes, self.patience, self.progress) = (conn, bytes, patience, progress)
            reader = RawHTTP.Reader(conn: conn, box: box)
        }

        var count: (Int, Int) { queue.sync { (sent, bytes.count) } }

        func run() async throws -> Data {
            defer { queue.async { self.done = true; self.conn.cancel() } }
            return try await withCheckedThrowingContinuation { cont in
                box.set(cont)
                conn.stateUpdateHandler = { [self] state in
                    switch state {
                    case .ready: moved = Date(); next(); reader.receive()
                    case .waiting(let e), .failed(let e): box.finish(.failure(DeviceError.connection(RawHTTP.explain(e))))
                    default: break
                    }
                }
                conn.start(queue: queue)
                watch()
            }
        }

        private func next() {
            guard !done, sent < bytes.count else { return }
            let end = min(sent + 16384, bytes.count)
            conn.send(content: bytes[sent..<end], completion: .contentProcessed { [self] error in
                if let error { box.finish(.failure(DeviceError.connection(error.localizedDescription))); return }
                sent = end
                moved = Date()
                progress(Double(end) / Double(bytes.count))
                next()
            })
        }

        private func watch() {
            queue.asyncAfter(deadline: .now() + min(1, patience)) { [self] in
                if done { return }
                if Date().timeIntervalSince(moved) > (sent == bytes.count ? 4 : 1) * patience { box.finish(.failure(DeviceError.timeout("update"))) } else { watch() }
            }
        }
    }
}

/// The whole update, in order. Each step has to succeed before the next, and nothing is repeated.
public struct FirmwareInstall: Sendable {
    public enum Step: Sendable, Equatable { case checking, downloading, sending(Double), restarting }
    public enum Outcome: Sendable, Equatable {
        case updated
        /// It answered that it didn't install it.
        case refused(String)
        /// It's back with its old software.
        case unchanged
        /// It hasn't been seen since.
        case silent
    }

    let device: any FirmwareDevice
    let settle, poll, limit: Duration

    /// `settle`: how long to leave it alone after sending. It restarts a moment after it answers.
    public init(device: any FirmwareDevice, settle: Duration = .seconds(10), poll: Duration = .seconds(3), limit: Duration = .seconds(300)) {
        (self.device, self.settle, self.poll, self.limit) = (device, settle, poll, limit)
    }

    public func run(image: @Sendable () async throws -> FirmwareImage, step: @escaping @Sendable (Step) -> Void) async throws -> Outcome {
        step(.checking)
        let now = try await device.software()
        guard now.canBeUpdated else { throw FirmwareUpdateError.notSupported(now.version) }
        if now.hasDirectControl, try await !device.isFree() { throw FirmwareUpdateError.busy }
        step(.downloading)
        let file = try await image()
        step(.sending(0))
        if case .refused(let why) = try await device.send(file, progress: { step(.sending($0)) }) { return .refused(why) }
        step(.restarting)
        let end = ContinuousClock.now + limit
        try await Task.sleep(for: settle)
        while ContinuousClock.now < end {
            if let state = try? await device.firmware() {
                if state.isCurrent { return .updated }
                if state.isOutdated { return .unchanged }
            }
            try await Task.sleep(for: poll)
        }
        return .silent
    }
}
