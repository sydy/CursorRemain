import AppKit
import CursorTokenCore
import WebKit

enum AgentLoginOutcome {
    case token(String)
    case cancelled
    case failed(String)
}

@MainActor
final class PasswordLoginController: NSObject, WKNavigationDelegate, NSWindowDelegate {
    static let shared = PasswordLoginController()
    private static var memoryStores: [String: WKWebsiteDataStore] = [:]

    private var window: NSWindow?
    private var web: WKWebView?
    private var status: NSTextField?
    private var email = ""
    private var password = ""
    private var profileId = ""
    private var pollUUID = ""
    private var pollVerifier = ""
    private var polling = false
    private var nextPoll = Date.distantPast
    private var continuation: CheckedContinuation<String?, Never>?
    private var timer: Timer?
    private var deadline = Date()
    private var done = false
    private var cliSession: CursorAgentLoginSession?
    private var cliLoadedURL = ""
    private var lastMessage = ""
    /// 最近一次 auth/poll 返回的完整 IDE 会话（含 refreshToken），登录完成后用于写入登录态快照。
    private(set) var lastPollSession: CursorIdeSession?

    func run(
        email: String,
        password: String,
        profileId: String,
        startURL: String = CursorPasswordLogin.loginURL,
        pollUUID: String = "",
        pollVerifier: String = ""
    ) async -> String? {
        if continuation != nil { return nil }
        cliSession?.stop()
        cliSession = nil
        let ident = CursorPasswordLogin.validProfileId(profileId)
        let resolved = ident.isEmpty ? UUID().uuidString.lowercased() : ident
        if self.profileId != resolved {
            window?.orderOut(nil)
            window = nil
            web = nil
        }
        self.profileId = resolved
        self.email = email
        self.password = password
        self.pollUUID = pollUUID
        self.pollVerifier = pollVerifier
        polling = false
        nextPoll = .distantPast
        lastPollSession = nil
        done = false
        MenubarActivation.promoteForWindow()
        showWindow()
        window?.title = "登录 Gork Build 账号"
        deadline = Date().addingTimeInterval(TimeInterval(CursorPasswordLogin.timeoutSeconds))
        timer = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.tick() }
        }
        let target = Self.allowedLoginURL(startURL) ?? URL(string: CursorPasswordLogin.loginURL)!
        web?.load(URLRequest(url: target))
        setStatus(password.isEmpty ? "请在此账号的独立环境中完成登录…" : "正在自动填写，验证码请在窗口里完成…")
        return await withCheckedContinuation { continuation = $0 }
    }

    /// 方法一：让官方 CLI 生成授权链接，本工具的内置 WebView 完成登录。
    /// Cursor 桌面端与 CLI 共用同一套 PKCE + 轮询，链接由官方铸造，
    /// 完成后 CLI 把会话写进钥匙串，这里读出来交给上层写回客户端。
    func runAgentCLI(profileId: String) async -> AgentLoginOutcome {
        if continuation != nil { return .cancelled }
        guard let binary = CursorAgentCLI.binaryPath() else {
            return .failed("没有找到 cursor-agent CLI，请先安装 Gork Build 命令行工具")
        }
        cliSession?.stop()
        cliSession = nil
        let ident = CursorPasswordLogin.validProfileId(profileId)
        let resolved = ident.isEmpty ? UUID().uuidString.lowercased() : ident
        if self.profileId != resolved {
            window?.orderOut(nil)
            window = nil
            web = nil
        }
        self.profileId = resolved
        email = ""
        password = ""
        pollUUID = ""
        pollVerifier = ""
        polling = false
        cliLoadedURL = ""
        lastMessage = ""
        lastPollSession = nil
        done = false
        MenubarActivation.promoteForWindow()
        showWindow()
        window?.title = "登录 Gork Build 账号（官方授权）"
        deadline = Date().addingTimeInterval(CursorAgentCLI.defaultTimeout)
        let session = CursorAgentLoginSession(binary: binary)
        cliSession = session
        session.onChange = { [weak self] in
            Task { @MainActor in await self?.cliTick() }
        }
        setStatus("正在向 Gork Build 申请授权链接…")
        // 先挂上 continuation 再起进程，避免 CLI 秒退时 finish 找不到等待方而卡死窗口。
        let token = await withCheckedContinuation { cont in
            continuation = cont
            session.start()
            timer?.invalidate()
            timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
                Task { @MainActor in await self?.cliTick() }
            }
        }
        if let token, !token.isEmpty { return .token(token) }
        if lastMessage.contains("取消") { return .cancelled }
        return .failed(lastMessage.isEmpty ? "官方授权未完成" : lastMessage)
    }

    private func showWindow() {
        if window == nil {
            let win = NSWindow(
                contentRect: NSRect(x: 0, y: 0, width: 1000, height: 750),
                styleMask: [.titled, .closable, .miniaturizable, .resizable],
                backing: .buffered,
                defer: false
            )
            win.minSize = NSSize(width: 800, height: 600)
            win.title = "登录 Gork Build 账号"
            win.isReleasedWhenClosed = false
            win.delegate = self
            let content = NSView(frame: win.contentView?.bounds ?? .zero)
            content.autoresizingMask = [.width, .height]
            let config = WKWebViewConfiguration()
            config.websiteDataStore = dataStore(for: profileId)
            let webView = WKWebView(frame: .zero, configuration: config)
            webView.navigationDelegate = self
            webView.translatesAutoresizingMaskIntoConstraints = false
            let statusField = NSTextField(labelWithString: "正在打开官方登录页…")
            statusField.translatesAutoresizingMaskIntoConstraints = false
            statusField.lineBreakMode = .byTruncatingTail
            let cancel = NSButton(title: "取消", target: self, action: #selector(cancelLogin))
            cancel.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(webView)
            content.addSubview(statusField)
            content.addSubview(cancel)
            NSLayoutConstraint.activate([
                webView.topAnchor.constraint(equalTo: content.topAnchor),
                webView.leadingAnchor.constraint(equalTo: content.leadingAnchor),
                webView.trailingAnchor.constraint(equalTo: content.trailingAnchor),
                webView.bottomAnchor.constraint(equalTo: statusField.topAnchor, constant: -8),
                statusField.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
                statusField.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -10),
                statusField.trailingAnchor.constraint(equalTo: cancel.leadingAnchor, constant: -12),
                cancel.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
                cancel.centerYAnchor.constraint(equalTo: statusField.centerYAnchor),
            ])
            win.contentView = content
            window = win
            web = webView
            status = statusField
        }
        window?.center()
        window?.makeKeyAndOrderFront(nil)
    }

    private func dataStore(for profileId: String) -> WKWebsiteDataStore {
        if #available(macOS 14.0, *), let uuid = UUID(uuidString: profileId) {
            return WKWebsiteDataStore(forIdentifier: uuid)
        }
        if let store = Self.memoryStores[profileId] { return store }
        let store = WKWebsiteDataStore.nonPersistent()
        Self.memoryStores[profileId] = store
        return store
    }

    private static func allowedLoginURL(_ raw: String) -> URL? {
        guard let url = URL(string: raw),
              url.scheme?.lowercased() == "https",
              let host = url.host?.lowercased(),
              host == "cursor.com" || host == "www.cursor.com"
        else { return nil }
        return url
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        Task { await inject(); await capture() }
    }

    private func tick() async {
        if done { return }
        if Date() >= deadline {
            finish(nil, "等待登录超时，请完成验证码后重试，或改用手动粘贴。")
            return
        }
        await inject()
        await capture()
        await pollLogin()
    }

    private func cliTick() async {
        if done { return }
        if Date() >= deadline {
            finish(nil, "等待授权超时，请重试。")
            return
        }
        guard let session = cliSession else { return }
        if let link = session.link, link.url != cliLoadedURL {
            cliLoadedURL = link.url
            guard let target = Self.allowedLoginURL(link.url) else {
                finish(nil, "官方返回的授权链接异常")
                return
            }
            web?.load(URLRequest(url: target))
            let code = link.matchingCode
            setStatus(code.isEmpty ? "请在窗口里完成登录，完成后会自动保存" : "请在窗口里完成登录，核对码 \(code)")
        }
        if let code = session.exitCode {
            handleCLIExit(code: code, session: session)
        }
    }

    private func handleCLIExit(code: Int32, session: CursorAgentLoginSession) {
        guard !done else { return }
        if code != 0 || session.link == nil {
            let text = CursorAgentCLI.stripANSI(session.output)
                .trimmingCharacters(in: .whitespacesAndNewlines)
            let tail = text.isEmpty ? "" : String(text.suffix(140)).replacingOccurrences(of: "\n", with: " ")
            finish(nil, tail.isEmpty ? "官方授权未完成" : "官方授权未完成：\(tail)")
            return
        }
        let token = CursorAgentCLI.keychainToken()
        if token.isEmpty {
            finish(nil, "授权成功但没读到会话，请重试")
            return
        }
        guard CursorAuth.canWrite(token) else {
            finish(nil, "读到的是网页会话，不能写进客户端")
            return
        }
        finish(token, "已授权")
    }

    private func pollLogin() async {
        if done || polling || pollUUID.isEmpty || pollVerifier.isEmpty || Date() < nextPoll { return }
        polling = true
        nextPoll = Date().addingTimeInterval(3)
        let result = await CursorPasswordLogin.pollSession(uuid: pollUUID, verifier: pollVerifier)
        polling = false
        if done || result.token.isEmpty { return }
        if let ide = result.ideSession { lastPollSession = ide }
        finish(result.token, "已登录")
    }

    private func inject() async {
        guard !done, cliSession == nil, let web, !password.isEmpty else { return }
        let script = CursorPasswordLogin.autofillScript(email: email, password: password)
        if let state = try? await web.evaluateJavaScript(script) as? String, state == "need-user" {
            setStatus("请在窗口里完成验证码或邮箱验证码…")
        }
    }

    /// 官方 CLI 授权成功后，把窗口里 cursor.com 的网页会话单独取出来（给「拉明细」用）。
    func captureWebCookie() async -> String {
        guard let store = web?.configuration.websiteDataStore.httpCookieStore else { return "" }
        let cookies: [HTTPCookie] = await withCheckedContinuation { cont in
            store.getAllCookies { cont.resume(returning: $0) }
        }
        let pairs = cookies.map { ($0.name, $0.value) }
        return CursorPasswordLogin.tokenFromCookies(pairs) ?? ""
    }

    private func capture() async {
        // 官方授权模式下只认 CLI 换回来的会话，网页 Cookie 是 type=web，写进客户端会掉登录。
        guard !done, cliSession == nil, let store = web?.configuration.websiteDataStore.httpCookieStore else { return }
        let cookies: [HTTPCookie] = await withCheckedContinuation { cont in
            store.getAllCookies { cont.resume(returning: $0) }
        }
        let pairs = cookies.map { ($0.name, $0.value) }
        guard let token = CursorPasswordLogin.tokenFromCookies(pairs), !token.isEmpty else { return }
        finish(token, "已获取 Token")
    }

    @objc private func cancelLogin() {
        finish(nil, "已取消")
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if !done { finish(nil, "已取消") }
        return true
    }

    private func finish(_ token: String?, _ message: String) {
        if done { return }
        done = true
        lastMessage = message
        timer?.invalidate()
        timer = nil
        cliSession?.stop()
        cliSession = nil
        setStatus(message)
        window?.orderOut(nil)
        MenubarActivation.restoreNow(excluding: window)
        continuation?.resume(returning: token)
        continuation = nil
    }

    private func setStatus(_ text: String) {
        status?.stringValue = text
    }
}
