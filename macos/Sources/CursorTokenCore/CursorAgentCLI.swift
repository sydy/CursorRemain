import Foundation

/// Gork Build 官方 CLI（`cursor-agent login`）的授权桥。
///
/// 桌面客户端的登录是 PKCE + 轮询：客户端生成 uuid/verifier，把
/// `loginDeepControl?challenge=&uuid=` 交给浏览器，自己每 2 秒轮询
/// `auth/poll`。CLI 走的是同一套流程，只是把「打开浏览器」换成打印链接。
/// 所以把 CLI 跑起来、把链接塞进本工具的内置 WebView，官方就会把会话
/// 铸造给这次 uuid —— 既不用默认浏览器，也不必自己猜 challenge 规则。
public struct CursorAgentLoginLink: Equatable, Sendable {
    public var url: String
    public var matchingCode: String

    public init(url: String, matchingCode: String = "") {
        self.url = url
        self.matchingCode = matchingCode
    }
}

public enum CursorAgentCLI {
    public static let linkPrefix = "https://cursor.com/loginDeepControl"
    public static let accessTokenService = "cursor-access-token"
    public static let refreshTokenService = "cursor-refresh-token"
    public static let keychainAccount = "cursor-user"
    public static let defaultTimeout: TimeInterval = 300

    /// 与桌面端一致：非 TTY 下 CLI 只打印链接，不启动浏览器。
    static let noBrowserEnv = "NO_OPEN_BROWSER"

    public static func binaryPath() -> String? {
        let home = NSHomeDirectory()
        var candidates = [
            home + "/.local/bin/cursor-agent",
            "/opt/homebrew/bin/cursor-agent",
            "/usr/local/bin/cursor-agent",
            home + "/.cursor/bin/cursor-agent",
        ]
        let versions = home + "/.local/share/cursor-agent/versions"
        if let entries = try? FileManager.default.contentsOfDirectory(atPath: versions) {
            for entry in entries.sorted(by: >) {
                candidates.append(versions + "/" + entry + "/cursor-agent")
            }
        }
        for path in candidates where FileManager.default.isExecutableFile(atPath: path) {
            return path
        }
        return nil
    }

    public static func stripANSI(_ text: String) -> String {
        var out = ""
        var skipping = false
        for ch in text {
            if skipping {
                if ch == "m" || ch == "K" { skipping = false }
                continue
            }
            if ch == "\u{1B}" {
                skipping = true
                continue
            }
            out.append(ch)
        }
        return out
    }

    public static func loginLink(in text: String) -> String? {
        let clean = stripANSI(text)
        guard let start = clean.range(of: linkPrefix) else { return nil }
        var url = ""
        for ch in clean[start.lowerBound...] {
            if ch.isWhitespace || ch == "\u{1B}" { break }
            url.append(ch)
        }
        guard url.count > linkPrefix.count else { return nil }
        return url
    }

    public static func matchingCode(in text: String) -> String {
        let clean = stripANSI(text)
        guard let range = clean.range(of: "Matching code:") else { return "" }
        let rest = clean[range.upperBound...]
        let code = rest.prefix { $0.isNumber || $0 == " " }.trimmingCharacters(in: .whitespaces)
        return code
    }

    public static func email(in text: String) -> String {
        let clean = stripANSI(text)
        guard let range = clean.range(of: "Logged in as") else { return "" }
        let rest = clean[range.upperBound...].trimmingCharacters(in: .whitespaces)
        guard let end = rest.firstIndex(where: { $0.isWhitespace }) else {
            return onlyEmail(rest)
        }
        return onlyEmail(String(rest[..<end]))
    }

    static func onlyEmail(_ value: String) -> String {
        let text = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard text.contains("@"), CursorAuth.looksLikeEmail(text) else { return "" }
        return text.lowercased()
    }

    /// CLI 把 `authInfo.email` 写在 cli-config.json；登录成功后最可靠的账号名来源。
    public static func configEmail(path: String? = nil) -> String {
        let file = path ?? (NSHomeDirectory() + "/.cursor/cli-config.json")
        guard let data = FileManager.default.contents(atPath: file),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let info = obj["authInfo"] as? [String: Any],
              let email = info["email"] as? String
        else { return "" }
        return onlyEmail(email)
    }

    public static func keychainToken(service: String = accessTokenService) -> String {
        if let value = keychainValue(arguments: ["find-generic-password", "-s", service, "-w"]), !value.isEmpty {
            return normalizeToken(value)
        }
        if let value = keychainValue(arguments: ["find-generic-password", "-s", service, "-a", keychainAccount, "-w"]),
           !value.isEmpty
        {
            return normalizeToken(value)
        }
        return ""
    }

    static func keychainValue(arguments: [String]) -> String? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/security")
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = Pipe()
        do {
            try process.run()
        } catch {
            return nil
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { return nil }
        return String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// 有些版本把整条凭证写成 JSON，取值时兜底。
    static func normalizeToken(_ raw: String) -> String {
        let text = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.hasPrefix("{"), let data = text.data(using: .utf8),
           let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        {
            for key in ["accessToken", "access_token", "token"] {
                if let value = obj[key] as? String, !value.isEmpty {
                    return value.trimmingCharacters(in: .whitespacesAndNewlines)
                }
            }
        }
        return text
    }
}

/// 一次 `cursor-agent login` 子进程：负责读链接、等退出、留输出。
public final class CursorAgentLoginSession {
    public private(set) var link: CursorAgentLoginLink?
    public private(set) var email = ""
    public private(set) var exitCode: Int32?
    public private(set) var output = ""
    public var onChange: (() -> Void)?

    private let binary: String
    private let queue = DispatchQueue(label: "com.harker.cursorremain.agent-login")
    private var process: Process?
    private var stdout: Pipe?
    private var stderr: Pipe?
    private var pending = ""

    public init(binary: String) {
        self.binary = binary
    }

    public var isRunning: Bool { process?.isRunning == true }

    public func start() {
        let task = Process()
        task.executableURL = URL(fileURLWithPath: binary)
        task.arguments = ["login"]
        var env = ProcessInfo.processInfo.environment
        env[CursorAgentCLI.noBrowserEnv] = "1"
        env["TERM"] = "dumb"
        env["NO_COLOR"] = "1"
        task.environment = env
        let out = Pipe()
        let err = Pipe()
        task.standardOutput = out
        task.standardError = err
        task.standardInput = FileHandle.nullDevice

        out.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard !data.isEmpty else { return }
            self?.consume(data)
        }
        err.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard !data.isEmpty else { return }
            self?.consume(data)
        }
        task.terminationHandler = { [weak self] finished in
            guard let self else { return }
            self.queue.async {
                self.exitCode = finished.terminationStatus
                self.notify()
            }
        }
        process = task
        stdout = out
        stderr = err
        do {
            try task.run()
        } catch {
            exitCode = -1
            notify()
        }
    }

    public func stop() {
        stdout?.fileHandleForReading.readabilityHandler = nil
        stderr?.fileHandleForReading.readabilityHandler = nil
        guard let task = process, task.isRunning else { return }
        task.terminate()
    }

    private func consume(_ data: Data) {
        guard let chunk = String(data: data, encoding: .utf8), !chunk.isEmpty else { return }
        queue.async {
            self.output += chunk
            self.pending += chunk
            var changed = false
            while let newline = self.pending.firstIndex(of: "\n") {
                let line = String(self.pending[..<newline])
                self.pending.removeSubrange(...newline)
                if self.parse(line) { changed = true }
            }
            if self.parse(self.pending) { changed = true }
            if changed { self.notify() }
        }
    }

    @discardableResult
    private func parse(_ line: String) -> Bool {
        var changed = false
        if link == nil, let url = CursorAgentCLI.loginLink(in: line) {
            link = CursorAgentLoginLink(url: url, matchingCode: CursorAgentCLI.matchingCode(in: output))
            changed = true
        }
        if email.isEmpty {
            let found = CursorAgentCLI.email(in: line)
            if !found.isEmpty {
                email = found
                changed = true
            }
        }
        return changed
    }

    private func notify() {
        let callback = onChange
        DispatchQueue.main.async { callback?() }
    }
}
