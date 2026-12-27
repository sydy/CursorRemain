import Darwin
import Foundation

/// 本地无感热切服务：Cursor 主进程里的 `__CRA_MAIN_HOT_AUTH__` 补丁每 150ms 轮询 `GET /hot-auth`，
/// 拿到新账号登录态后调用 Cursor 自己的 `storage.store`，随后回调 `GET /hot-auth/ack?nonce=&source=`。
/// 与「无感换号」面板协议一致（127.0.0.1:8613），令牌一次性、短 TTL、nonce 去重。
public final class CursorHotAuthServer: @unchecked Sendable {
    public static let defaultPort: UInt16 = 8613

    public struct Payload: Codable, Equatable, Sendable {
        public var nonce: String
        public var accessToken: String
        public var refreshToken: String
        public var email: String?
        public var signUpType: String?
        public var keys: [String: String]?
        public var authId: String?

        public init(
            nonce: String,
            accessToken: String,
            refreshToken: String,
            email: String? = nil,
            signUpType: String? = nil,
            keys: [String: String]? = nil,
            authId: String? = nil
        ) {
            self.nonce = nonce
            self.accessToken = accessToken
            self.refreshToken = refreshToken
            self.email = email
            self.signUpType = signUpType
            self.keys = keys
            self.authId = authId
        }
    }

    public struct Ack: Equatable, Sendable {
        public var nonce: String
        public var source: String
        public var at: Date

        public init(nonce: String, source: String, at: Date = Date()) {
            self.nonce = nonce
            self.source = source
            self.at = at
        }
    }

    private let lock = NSLock()
    private var listenFD: Int32 = -1
    private var boundPort: UInt16 = 0
    private var pending: Payload?
    private var pendingExpiry = Date.distantPast
    private var lastAck: Ack?
    private var pollCount = 0
    private var ackCount = 0
    private var acceptRunning = false

    public init() {}

    deinit {
        stop()
    }

    public var port: UInt16 {
        lock.lock()
        defer { lock.unlock() }
        return boundPort
    }

    public var isRunning: Bool {
        lock.lock()
        defer { lock.unlock() }
        return listenFD >= 0
    }

    public var polls: Int {
        lock.lock()
        defer { lock.unlock() }
        return pollCount
    }

    public var acks: Int {
        lock.lock()
        defer { lock.unlock() }
        return ackCount
    }

    /// 启动监听（仅 127.0.0.1）。port 传 0 时由系统分配临时端口，测试用。
    @discardableResult
    public func start(port requestedPort: UInt16 = CursorHotAuthServer.defaultPort) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if listenFD >= 0 { return true }
        let fd = socket(AF_INET, SOCK_STREAM, 0)
        guard fd >= 0 else { return false }
        var yes: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
        var addr = sockaddr_in()
        addr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = requestedPort.bigEndian
        addr.sin_addr = in_addr(s_addr: inet_addr("127.0.0.1"))
        let bindResult = withUnsafePointer(to: &addr) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                bind(fd, sa, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        guard bindResult == 0 else {
            close(fd)
            return false
        }
        guard listen(fd, 16) == 0 else {
            close(fd)
            return false
        }
        var bound = sockaddr_in()
        var len = socklen_t(MemoryLayout<sockaddr_in>.size)
        _ = withUnsafeMutablePointer(to: &bound) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                getsockname(fd, sa, &len)
            }
        }
        listenFD = fd
        boundPort = UInt16(bigEndian: bound.sin_port)
        pending = nil
        pendingExpiry = .distantPast
        lastAck = nil
        acceptRunning = true
        let thread = Thread { [weak self] in
            self?.acceptLoop(fd)
        }
        thread.name = "CursorHotAuthServer"
        thread.qualityOfService = .utility
        thread.start()
        return true
    }

    public func stop() {
        lock.lock()
        let fd = listenFD
        listenFD = -1
        boundPort = 0
        pending = nil
        lastAck = nil
        acceptRunning = false
        lock.unlock()
        if fd >= 0 {
            shutdown(fd, SHUT_RDWR)
            close(fd)
        }
    }

    /// 下发一次登录态；`ttl` 秒内没被轮询就自动失效。
    public func publish(_ payload: Payload, ttl: TimeInterval = 12) {
        lock.lock()
        defer { lock.unlock() }
        pending = payload
        pendingExpiry = Date().addingTimeInterval(ttl)
        lastAck = nil
    }

    public func clearPending() {
        lock.lock()
        defer { lock.unlock() }
        pending = nil
        pendingExpiry = .distantPast
        lastAck = nil
    }

    public var currentPayload: Payload? {
        lock.lock()
        defer { lock.unlock() }
        guard let pending, Date() < pendingExpiry else { return nil }
        return pending
    }

    public var latestAck: Ack? {
        lock.lock()
        defer { lock.unlock() }
        return lastAck
    }

    /// 等 Cursor 补丁来 ack 指定 nonce；超时返回 nil。
    @discardableResult
    public func waitForAck(nonce: String, timeout: TimeInterval) -> Ack? {
        let deadline = Date().addingTimeInterval(max(0, timeout))
        while true {
            lock.lock()
            if let ack = lastAck, ack.nonce == nonce {
                lock.unlock()
                return ack
            }
            let pendingGone = pending == nil
            lock.unlock()
            if pendingGone && Date() >= deadline { return nil }
            if Date() >= deadline { return nil }
            usleep(30_000)
        }
    }

    // MARK: - Socket accept / HTTP

    private func acceptLoop(_ fd: Int32) {
        while true {
            var clientAddr = sockaddr_in()
            var clientLen = socklen_t(MemoryLayout<sockaddr_in>.size)
            let client = withUnsafeMutablePointer(to: &clientAddr) { ptr in
                ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                    accept(fd, sa, &clientLen)
                }
            }
            if client < 0 {
                if errno == EINTR { continue }
                break
            }
            handleConnection(client)
            close(client)
        }
    }

    private func handleConnection(_ fd: Int32) {
        var timeout = timeval(tv_sec: 2, tv_usec: 0)
        setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size))
        setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size))
        var buffer = Data()
        var chunk = [UInt8](repeating: 0, count: 4096)
        while buffer.count < 32 * 1024 {
            let n = recv(fd, &chunk, chunk.count, 0)
            if n <= 0 { break }
            buffer.append(contentsOf: chunk[0..<n])
            if let text = String(data: buffer, encoding: .utf8), text.contains("\r\n\r\n") { break }
            if buffer.count >= 4, buffer.suffix(4) == Data([13, 10, 13, 10]) { break }
        }
        guard let request = String(data: buffer, encoding: .utf8), !request.isEmpty,
              let firstLine = request.components(separatedBy: "\r\n").first
        else {
            sendResponse(fd, status: 400, reason: "Bad Request", body: "{\"ok\":false}")
            return
        }
        let parts = firstLine.split(separator: " ", maxSplits: 2, omittingEmptySubsequences: true)
        guard parts.count >= 2 else {
            sendResponse(fd, status: 400, reason: "Bad Request", body: "{\"ok\":false}")
            return
        }
        let method = String(parts[0]).uppercased()
        let target = String(parts[1])
        if method == "OPTIONS" {
            sendResponse(fd, status: 204, reason: "No Content", body: "")
            return
        }
        let comps = URLComponents(string: "http://127.0.0.1\(target)")
        let path = comps?.path ?? "/"
        let items = comps?.queryItems ?? []
        func query(_ name: String) -> String {
            items.first { $0.name == name }?.value ?? ""
        }

        switch path {
        case "/hot-auth":
            lock.lock()
            pollCount += 1
            let payload: Payload?
            if let p = pending, Date() < pendingExpiry {
                payload = p
            } else {
                pending = nil
                payload = nil
            }
            lock.unlock()
            if let payload, let body = encodeJSON(payload) {
                sendResponse(fd, status: 200, reason: "OK", body: body)
            } else {
                sendResponse(fd, status: 200, reason: "OK", body: "{}")
            }
        case "/hot-auth/ack":
            let nonce = query("nonce")
            let source = query("source").isEmpty ? "unknown" : query("source")
            lock.lock()
            var ok = false
            if let p = pending, !nonce.isEmpty, p.nonce == nonce {
                if lastAck == nil || lastAck?.nonce != nonce {
                    lastAck = Ack(nonce: nonce, source: source)
                    ackCount += 1
                }
                ok = true
            }
            lock.unlock()
            sendResponse(fd, status: ok ? 200 : 409, reason: ok ? "OK" : "Conflict", body: ok ? "{\"ok\":true}" : "{\"ok\":false}")
        case "/hot-auth/status":
            lock.lock()
            let running = listenFD >= 0
            let hasPending = pending != nil && Date() < pendingExpiry
            let polls = pollCount
            let acks = ackCount
            lock.unlock()
            let body = "{\"ok\":true,\"running\":\(running),\"pending\":\(hasPending),\"polls\":\(polls),\"acks\":\(acks)}"
            sendResponse(fd, status: 200, reason: "OK", body: body)
        default:
            sendResponse(fd, status: 404, reason: "Not Found", body: "{\"ok\":false}")
        }
    }

    private func encodeJSON<T: Encodable>(_ value: T) -> String? {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        guard let data = try? encoder.encode(value) else { return nil }
        return String(data: data, encoding: .utf8)
    }

    private func sendResponse(_ fd: Int32, status: Int, reason: String, body: String) {
        let bodyData = Data(body.utf8)
        var header = "HTTP/1.1 \(status) \(reason)\r\n"
        header += "Content-Type: application/json; charset=utf-8\r\n"
        header += "Content-Length: \(bodyData.count)\r\n"
        header += "Cache-Control: no-store\r\n"
        header += "Access-Control-Allow-Origin: *\r\n"
        header += "Access-Control-Allow-Methods: GET, OPTIONS\r\n"
        header += "Connection: close\r\n\r\n"
        var data = Data(header.utf8)
        data.append(bodyData)
        data.withUnsafeBytes { ptr in
            guard let base = ptr.baseAddress else { return }
            var sent = 0
            while sent < data.count {
                let n = send(fd, base.advanced(by: sent), data.count - sent, 0)
                if n <= 0 { break }
                sent += n
            }
        }
    }
}