import Foundation
import Network

public enum DeviceError: Error, LocalizedError, Equatable {
    case notAllowed(String)
    case noHost
    case timeout(String)
    case http(Int, String)
    case badResponse(String)
    case connection(String)
    case empty(String)

    public var errorDescription: String? {
        switch self {
        case .notAllowed(let p): "Refusing non-allow-listed device path: \(p)"
        case .noHost: "No device address set. Add the Tonefinder's IP in Settings > Device."
        case .timeout(let p): "Timed out (\(p))"
        case .http(let s, let p): "HTTP \(s) for \(p)"
        case .badResponse(let p): "Malformed HTTP response (\(p))"
        case .connection(let m): m
        case .empty(let p): "Empty response (\(p))"
        }
    }
}

/// Tonefinder client.
///
/// The device's web UI also exposes firmware upgrade, delete, reset and clock-sync endpoints.
/// This client issues GET requests only for the file listing and for individual `.txt` captures.
/// The single write it can make is deleting one named `.txt` capture (`deleteFile`), which the app
/// only calls after the user confirms and a verified local backup exists. Upgrade, reset, OTA and
/// clock sync can't be called from here; any other path is refused before any network traffic happens.
/// Installing Tonefinder software is separate: see FirmwareUpdate.swift.
///
/// It speaks HTTP/1.0 over a raw TCP connection (Network.framework) rather than URLSession,
/// because capture names may contain '#'. URL APIs treat '#' as a fragment or encode it as
/// '%23', which the device rejects; it only serves a literal '#'.
/// The login page on the device is client-side JavaScript only, so no credentials are sent.
public struct DeviceClient: Sendable {
    public static let listingPath = "/serverFiles"

    public var host: String
    public var port: Int
    public var listTimeout: Double
    public var downloadTimeout: Double
    public var retries: Int

    public init(host: String, port: Int = 80, listTimeout: Double = 5, downloadTimeout: Double = 15, retries: Int = 1) {
        self.host = host.trimmingCharacters(in: .whitespaces)
        self.port = port
        self.listTimeout = listTimeout
        self.downloadTimeout = downloadTimeout
        self.retries = retries
    }

    public init(config c: AppConfig) {
        self.init(host: Self.cleanHost(c.deviceHost), port: c.devicePort, listTimeout: c.listTimeoutSeconds,
                  downloadTimeout: c.downloadTimeoutSeconds, retries: c.retries)
    }

    /// Accepts "192.168.1.20", "http://192.168.1.20/" etc. and returns the bare host.
    public static func cleanHost(_ s: String) -> String {
        var h = s.trimmingCharacters(in: .whitespacesAndNewlines)
        if let r = h.range(of: "://") { h = String(h[r.upperBound...]) }
        if let i = h.firstIndex(of: "/") { h = String(h[..<i]) }
        if let i = h.lastIndex(of: ":"), !h.contains("]"), h.filter({ $0 == ":" }).count == 1 { h = String(h[..<i]) }
        return h
    }

    /// The device's delete form: `<form method='POST' action='/delete'><input name='delete'>`.
    public static let deletePath = "/delete"

    /// Deletes one capture file on the device. `name` must be a bare `.txt` file name.
    /// Returns once the device has answered; callers should re-list to confirm it is gone.
    public func deleteFile(_ name: String) async throws {
        try Self.assertAllowed("/" + name) // same shape rules as a capture download
        guard !host.isEmpty, let nwPort = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else { throw DeviceError.noHost }
        let body = "delete=" + Self.formEncode(name)
        let request = "POST \(Self.deletePath) HTTP/1.0\r\nHost: \(host)\r\nUser-Agent: PickupLab\r\n"
            + "Content-Type: application/x-www-form-urlencoded\r\nContent-Length: \(body.utf8.count)\r\nConnection: close\r\n\r\n" + body
        let raw = try await RawHTTP.exchange(host: host, port: nwPort, request: Data(request.utf8), timeout: downloadTimeout,
                                             label: "delete \(name)")
        try RawHTTP.checkStatus(raw, label: "delete \(name)")
    }

    /// application/x-www-form-urlencoded value encoding.
    public static func formEncode(_ s: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._*")
        return s.addingPercentEncoding(withAllowedCharacters: allowed)!.replacingOccurrences(of: "%20", with: "+")
    }

    public static func assertAllowed(_ path: String) throws {
        if path == listingPath { return }
        let ok = path.range(of: #"^/[^/?\s\\]+\.txt$"#, options: [.regularExpression, .caseInsensitive]) != nil
        if ok && !path.contains("..") && !path.contains("\r") && !path.contains("\n") { return }
        throw DeviceError.notAllowed(path)
    }

    public func list() async throws -> [DeviceFile] {
        let data = try await get(Self.listingPath, timeout: listTimeout)
        return ListingParser.parse(String(decoding: data, as: UTF8.self))
    }

    public func download(_ name: String) async throws -> Data {
        var attempt = 0
        while true {
            do {
                let d = try await get("/" + name, timeout: downloadTimeout)
                if d.isEmpty { throw DeviceError.empty(name) }
                return d
            } catch let e as DeviceError where e == .notAllowed("/" + name) {
                throw e
            } catch {
                attempt += 1
                if attempt > max(0, retries) { throw error }
                // The ESP32 serves one connection at a time; pause before retrying.
                try await Task.sleep(for: .milliseconds(750))
            }
        }
    }

    /// GET `path` verbatim. Only allow-listed paths are permitted.
    func get(_ path: String, timeout: Double) async throws -> Data {
        try Self.assertAllowed(path)
        guard !host.isEmpty, let nwPort = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else { throw DeviceError.noHost }
        let request = "GET \(path) HTTP/1.0\r\nHost: \(host)\r\nUser-Agent: PickupLab\r\nAccept: */*\r\nConnection: close\r\n\r\n"
        let raw = try await RawHTTP.exchange(host: host, port: nwPort, request: Data(request.utf8), timeout: timeout, label: path)
        return try RawHTTP.parseResponse(raw, label: path)
    }
}

enum RawHTTP {
    /// Human-readable connection error, with a hint for macOS Local Network privacy denials.
    static func explain(_ err: NWError) -> String {
        switch err {
        case .posix(let code) where code == .ENETDOWN || code == .EHOSTUNREACH:
            return "macOS may be blocking local network access. Allow Pickup Lab in System Settings > Privacy & Security > Local Network, then sync again."
        case .dns(let code) where code == -65570: // kDNSServiceErr_PolicyDenied
            return "macOS is blocking local network access. Allow Pickup Lab in System Settings > Privacy & Security > Local Network, then sync again."
        case .posix(.ECONNREFUSED):
            return "The device refused the connection. Check the address and port."
        case .posix(.ETIMEDOUT):
            return "The device did not answer. Is it switched on and on the same network?"
        default:
            return err.localizedDescription
        }
    }

    /// Sends `request`, reads until the server closes the connection, and returns the raw bytes.
    static func exchange(host: String, port: NWEndpoint.Port, request: Data, timeout: Double, label: String) async throws -> Data {
        let conn = NWConnection(host: NWEndpoint.Host(host), port: port, using: .tcp)
        let box = ResultBox()
        let reader = Reader(conn: conn, box: box)
        let queue = DispatchQueue(label: "pickuplab.device")

        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Data, Error>) in
                box.set(cont)
                conn.stateUpdateHandler = { state in
                    switch state {
                    case .ready:
                        conn.send(content: request, completion: .contentProcessed { err in
                            if let err { box.finish(.failure(DeviceError.connection(err.localizedDescription))); conn.cancel() }
                        })
                        reader.receive()
                    case .waiting(let err), .failed(let err):
                        box.finish(.failure(DeviceError.connection(RawHTTP.explain(err))))
                        conn.cancel()
                    default:
                        break
                    }
                }
                conn.start(queue: queue)
                queue.asyncAfter(deadline: .now() + timeout) {
                    box.finish(.failure(DeviceError.timeout("\(label), \(Int(timeout)) s")))
                    conn.cancel()
                }
            }
        } onCancel: {
            box.finish(.failure(CancellationError()))
            conn.cancel()
        }
    }

    /// Accumulates the response until the server closes the connection. Only touched on the connection's queue.
    final class Reader: @unchecked Sendable {
        let conn: NWConnection
        let box: ResultBox
        var buffer = Data()
        init(conn: NWConnection, box: ResultBox) {
            self.conn = conn
            self.box = box
        }

        func receive() {
            conn.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [self] data, _, isComplete, error in
                if let data { buffer.append(data) }
                // Done as soon as the body reaches its Content-Length: no need to wait for the device to close.
                if let n = RawHTTP.completeLength(buffer), buffer.count >= n {
                    box.finish(.success(buffer.prefix(n))); conn.cancel(); return
                }
                if let error {
                    if case .posix(let code) = error, code == .ECONNRESET, !buffer.isEmpty {
                        box.finish(.success(buffer)); conn.cancel(); return
                    }
                    box.finish(.failure(DeviceError.connection(error.localizedDescription))); conn.cancel(); return
                }
                if isComplete { box.finish(.success(buffer)); conn.cancel(); return }
                receive()
            }
        }
    }

    /// Total bytes of a response once its headers have arrived and give a Content-Length (and it isn't chunked);
    /// nil while the headers are incomplete or the length can only be known when the connection closes.
    static func completeLength(_ raw: Data) -> Int? {
        guard let r = raw.range(of: Data("\r\n\r\n".utf8)) else { return nil }
        var len: Int?
        for l in String(decoding: raw[..<r.lowerBound], as: UTF8.self).components(separatedBy: "\r\n").dropFirst() {
            guard let i = l.firstIndex(of: ":") else { continue }
            let name = l[..<i].lowercased(), value = l[l.index(after: i)...].trimmingCharacters(in: .whitespaces)
            if name == "transfer-encoding" { return nil }
            if name == "content-length" { len = Int(value) }
        }
        guard let len, len >= 0 else { return nil }
        return r.upperBound - raw.startIndex + len
    }

    /// Accepts any 2xx or 3xx answer (the device may redirect back to its menu after a delete).
    static func checkStatus(_ raw: Data, label: String) throws {
        guard !raw.isEmpty else { return } // some firmwares just close the connection
        let line = String(decoding: raw.prefix(64), as: UTF8.self).components(separatedBy: "\r\n").first ?? ""
        let parts = line.split(separator: " ")
        guard parts.count >= 2, let code = Int(parts[1]) else { throw DeviceError.badResponse(label) }
        guard (200..<400).contains(code) else { throw DeviceError.http(code, label) }
    }

    static func parseResponse(_ raw: Data, label: String) throws -> Data {
        let sep = Data("\r\n\r\n".utf8)
        guard let r = raw.range(of: sep) else {
            if raw.isEmpty { throw DeviceError.empty(label) }
            throw DeviceError.badResponse(label)
        }
        let head = String(decoding: raw[..<r.lowerBound], as: UTF8.self)
        var body = Data(raw[r.upperBound...])
        let lines = head.components(separatedBy: "\r\n")
        let status = lines.first?.split(separator: " ")
        guard let status, status.count >= 2, let code = Int(status[1]) else { throw DeviceError.badResponse(label) }
        guard code == 200 else { throw DeviceError.http(code, label) }
        var headers: [String: String] = [:]
        for l in lines.dropFirst() {
            if let i = l.firstIndex(of: ":") {
                headers[l[..<i].lowercased()] = l[l.index(after: i)...].trimmingCharacters(in: .whitespaces)
            }
        }
        if headers["transfer-encoding"]?.lowercased().contains("chunked") == true {
            body = try dechunk(body, label: label)
        } else if let len = headers["content-length"].flatMap(Int.init), body.count > len {
            body = body.prefix(len)
        }
        return body
    }

    static func dechunk(_ d: Data, label: String) throws -> Data {
        var out = Data()
        var i = d.startIndex
        let crlf = Data("\r\n".utf8)
        while i < d.endIndex {
            guard let r = d.range(of: crlf, in: i..<d.endIndex) else { throw DeviceError.badResponse(label) }
            let sizeStr = String(decoding: d[i..<r.lowerBound], as: UTF8.self).split(separator: ";").first ?? ""
            guard let size = Int(sizeStr.trimmingCharacters(in: .whitespaces), radix: 16) else { throw DeviceError.badResponse(label) }
            if size == 0 { break }
            let start = r.upperBound
            let end = d.index(start, offsetBy: size, limitedBy: d.endIndex) ?? d.endIndex
            out.append(d[start..<end])
            i = min(d.endIndex, d.index(end, offsetBy: 2, limitedBy: d.endIndex) ?? d.endIndex)
        }
        return out
    }
}

/// Resumes a continuation exactly once, from any thread.
final class ResultBox: @unchecked Sendable {
    private let lock = NSLock()
    private var cont: CheckedContinuation<Data, Error>?
    private var pending: Result<Data, Error>?

    func set(_ c: CheckedContinuation<Data, Error>) {
        lock.lock()
        if let p = pending { lock.unlock(); c.resume(with: p); return }
        cont = c
        lock.unlock()
    }

    func finish(_ r: Result<Data, Error>) {
        lock.lock()
        guard let c = cont else {
            if pending == nil { pending = r }
            lock.unlock(); return
        }
        cont = nil
        pending = r
        lock.unlock()
        c.resume(with: r)
    }
}
