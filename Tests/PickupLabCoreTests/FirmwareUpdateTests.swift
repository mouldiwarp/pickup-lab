import CryptoKit
import Foundation
import Network
import Testing
@testable import PickupLabCore

@Suite struct FirmwareUpdateTests {
    static let bytes = Data((0..<60_000).map { UInt8(truncatingIfNeeded: $0 &* 31 &+ $0 / 251) })
    static func image() throws -> FirmwareImage {
        try FirmwareImage(checking: bytes, size: bytes.count, sha256: SHA256.hash(data: bytes).map { String(format: "%02x", $0) }.joined())
    }

    @Test func onlyTheExpectedFileIsAnImage() {
        for bad in [Data(), Self.bytes, Data(count: Firmware.size)] {
            #expect(throws: FirmwareUpdateError.wrongFile) { try FirmwareImage(checking: bad) }
        }
        var changed = Self.bytes
        changed[30_000] ^= 1
        #expect(throws: FirmwareUpdateError.wrongFile) {
            try FirmwareImage(checking: changed, size: changed.count, sha256: SHA256.hash(data: Self.bytes).map { String(format: "%02x", $0) }.joined())
        }
    }

    @Test func onlyKnownSoftwareIsUpdated() {
        func ok(_ v: String, _ r: String = "app1", _ b: String = "app1") -> Bool { DeviceSoftware(version: v, running: r, boot: b).canBeUpdated }
        #expect(ok("TF_42") && ok("TF_43_DIRECT_CONTROL_3_0_1", "app0", "app0"))
        #expect(!ok("TF_41") && !ok("") && !ok("TF_43_DIRECT_CONTROL_3_0_2") && !ok("TF_42", "app0", "app1") && !ok("TF_42", "factory", "factory"))
    }

    @Test func formIsWhatABrowserSends() {
        let text = String(decoding: FirmwareUpdater.request(host: "h", image: Data("IMAGE".utf8), boundary: "B"), as: UTF8.self)
        let parts = text.components(separatedBy: "\r\n\r\n")
        #expect(parts[0].hasPrefix("POST /update HTTP/1.1\r\nHost: h\r\n") && parts[0].contains("Content-Type: multipart/form-data; boundary=B\r\n"))
        #expect(parts[1] == "--B\r\nContent-Disposition: form-data; name=\"file\"; filename=\"\(Firmware.fileName)\"\r\nContent-Type: application/octet-stream")
        #expect(parts[2] == "IMAGE\r\n--B--\r\n")
        #expect(parts[0].contains("Content-Length: \(text.utf8.count - parts[0].utf8.count - 4)\r\n"))
    }

    @Test func replies() {
        func r(_ s: String) -> FirmwareReply { FirmwareUpdater.reply(Data(s.utf8)) }
        #expect(r("HTTP/1.1 200 OK\r\nA: b\r\n\r\nOK: image verified and selected. Rebooting.") == .accepted)
        #expect(r("HTTP/1.1 500 Internal Server Error\r\n\r\nDevice busy") == .refused("Device busy"))
        // Only the Tonefinder's own words count as done.
        #expect(r("HTTP/1.1 200 OK\r\n\r\nUPLOAD OK") == .refused("UPLOAD OK"))
        #expect(r("HTTP/1.1 404 Not Found\r\n\r\n<html>x</html>") == .refused("HTTP 404"))
        #expect(r("HTTP/1.1 200 OK") == .noAnswer)
    }

    // MARK: over a real connection

    /// Takes one connection, reads `take` bytes (all when nil), answers and closes. Returns what it got.
    final class Server: @unchecked Sendable {
        let listener: NWListener, take: Int?, answer: String, queue = DispatchQueue(label: "test")
        private(set) var got = Data(), connections = 0
        init(take: Int? = nil, answer: String) throws { (listener, self.take, self.answer) = (try NWListener(using: .tcp, on: .any), take, answer) }
        func start() async -> Int {
            await withCheckedContinuation { c in
                listener.newConnectionHandler = { [self] conn in connections += 1; conn.start(queue: queue); read(conn) }
                listener.stateUpdateHandler = { if case .ready = $0 { c.resume() } }
                listener.start(queue: queue)
            }
            return Int(listener.port!.rawValue)
        }
        private func read(_ c: NWConnection) {
            c.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [self] d, _, end, e in
                got.append(d ?? Data())
                if let take, got.count >= take { c.forceCancel(); return }
                if let n = RawHTTP.completeLength(got), got.count >= n {
                    if answer.isEmpty { c.cancel() } else { c.send(content: Data(answer.utf8), completion: .contentProcessed { _ in c.cancel() }) }
                    return
                }
                if !end, e == nil { read(c) }
            }
        }
        var received: (Data, Int) { queue.sync { (got, connections) } }
    }

    @Test func sendsTheFileOnce() async throws {
        let s = try Server(answer: "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nOK: image verified and selected. Rebooting.")
        let u = FirmwareUpdater(host: "127.0.0.1", port: await s.start())
        #expect(try await u.send(Self.image(), progress: { _ in }) == .accepted)
        let (got, n) = s.received
        #expect(n == 1 && got.range(of: Self.bytes) != nil)
    }

    @Test func aLostAnswerIsNotAFailure() async throws {
        let s = try Server(answer: "")
        let u = FirmwareUpdater(host: "127.0.0.1", port: await s.start())
        #expect(try await u.send(Self.image(), progress: { _ in }) == .noAnswer)
        #expect(s.received.1 == 1)
    }

    @Test func noConnectionSendsNothing() async throws {
        let u = FirmwareUpdater(host: "127.0.0.1", port: 9)
        await #expect(throws: DeviceError.self) { try await u.send(Self.image(), progress: { _ in }) }
    }

    // MARK: which software it has

    /// Answers each page it has, and closes the connection without a word for any other, as a Tonefinder does.
    static func check(_ pages: [String: String]) async throws -> FirmwareState {
        let listener = try NWListener(using: .tcp, on: .any), queue = DispatchQueue(label: "pages")
        listener.newConnectionHandler = { c in
            c.start(queue: queue)
            c.receive(minimumIncompleteLength: 1, maximumLength: 4096) { d, _, _, _ in
                let path = String(decoding: d ?? Data(), as: UTF8.self).split(separator: " ").dropFirst().first.map(String.init) ?? ""
                let answer = pages[path].map { "HTTP/1.1 200 OK\r\nContent-Length: \($0.utf8.count)\r\n\r\n\($0)" }
                c.send(content: answer.map { Data($0.utf8) }, contentContext: .finalMessage, isComplete: true, completion: .contentProcessed { _ in })
            }
        }
        await withCheckedContinuation { r in
            listener.stateUpdateHandler = { if case .ready = $0 { r.resume() } }
            listener.start(queue: queue)
        }
        defer { listener.cancel() }
        return try await DirectControl(host: "127.0.0.1", port: Int(listener.port!.rawValue)).firmware(timeout: 3)
    }
    static func installed(_ v: String) -> String { #"{"version":"\#(v)","running":"app1","boot":"app1"}"# }

    @Test func olderSoftwareIsRecognised() async throws {
        let old = #"{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false}"#
        // TF_42 has no Direct Control page at all.
        let v42 = try await Self.check(["/firmware_status": Self.installed("TF_42")])
        #expect(v42.isOutdated && v42.name == "TF_42" && v42.label == "TF_42" && v42.text == "Your Tonefinder has software TF_42.")
        let v301 = try await Self.check(["/pickupLab/control": old, "/firmware_status": Self.installed("TF_43_DIRECT_CONTROL_3_0_1")])
        #expect(v301.isOutdated && v301.name == "TF_43 (Direct Control 3.0.1)")
        #expect(try await Self.check(["/pickupLab/control": old]) == .outdated(""))
        #expect(try await Self.check(["/serverFiles": "<html></html>"]) == .outdated(""))
        #expect(try await Self.check(["/pickupLab/control": #"{"version":"3.0.2","firmware":"TF_43"}"#]).isCurrent)
    }

    @Test func silenceIsNotOlderSoftware() async throws {
        await #expect(throws: DeviceError.self) { try await Self.check([:]) }
        // New enough, but the page didn't answer this time: neither too old nor unlocked.
        await #expect(throws: DeviceError.self) { try await Self.check(["/firmware_status": Self.installed("TF_43_DIRECT_CONTROL_3_0_2")]) }
    }

    // MARK: the order of things

    final class Fake: FirmwareDevice, @unchecked Sendable {
        var now = DeviceSoftware(version: "TF_42", running: "app1", boot: "app1"), free = true, reply = FirmwareReply.accepted
        var states: [FirmwareState?] = [], sends = 0
        func software() async throws -> DeviceSoftware { now }
        func isFree() async throws -> Bool { free }
        func firmware() async throws -> FirmwareState {
            guard let s = states.isEmpty ? nil : states.removeFirst() else { throw DeviceError.timeout("x") }
            return s
        }
        func send(_ image: FirmwareImage, progress: @escaping @Sendable (Double) -> Void) async throws -> FirmwareReply { sends += 1; return reply }
    }
    func run(_ d: Fake, image: @escaping @Sendable () throws -> FirmwareImage = { try FirmwareUpdateTests.image() }, limit: Duration = .seconds(30)) async throws -> FirmwareInstall.Outcome {
        try await FirmwareInstall(device: d, settle: .milliseconds(1), poll: .milliseconds(1), limit: limit).run(image: { try image() }, step: { _ in })
    }

    @Test func outcomes() async throws {
        let d = Fake()
        d.states = [nil, nil, .current("3.0.2")]
        #expect(try await run(d) == .updated)
        d.reply = .noAnswer; d.states = [nil, .current("3.0.2")]
        #expect(try await run(d) == .updated)
        d.states = [nil, .outdated("")]
        #expect(try await run(d) == .unchanged)
        d.states = []
        #expect(try await run(d, limit: .milliseconds(100)) == .silent)
        d.reply = .refused("Device busy")
        #expect(try await run(d) == .refused("Device busy"))
        #expect(d.sends == 5)
    }

    @Test func nothingIsSentUnlessAllIsWell() async throws {
        let d = Fake()
        await #expect(throws: FirmwareUpdateError.wrongFile) { try await run(d, image: { throw FirmwareUpdateError.wrongFile }) }
        (d.free, d.now.version) = (false, "TF_43_DIRECT_CONTROL_3_0_1")
        await #expect(throws: FirmwareUpdateError.busy) { try await run(d) }
        d.free = true; d.now.version = "TF_99"
        await #expect(throws: FirmwareUpdateError.notSupported("TF_99")) { try await run(d) }
        #expect(d.sends == 0)
    }
}
