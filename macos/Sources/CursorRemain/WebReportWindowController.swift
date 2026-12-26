import AppKit
import Combine
import CursorTokenCore
import UniformTypeIdentifiers
import WebKit

/// 桌面端内嵌的「用量明细」窗口：复用 `web/public` 页面，
/// 本机数据由 `WebReportSnapshot` 生成后注入页面，CSV 导出走原生保存面板。
@MainActor
final class WebReportWindowController: NSObject, NSWindowDelegate {
    static let shared = WebReportWindowController()

    private let handlerName = "crDesktop"
    private var window: NSWindow?
    private var webView: WKWebView?
    private var store: ReportStore?
    private var app: AppStore?
    private var cancellables = Set<AnyCancellable>()
    private var pageReady = false
    private var pendingUserSync = false
    private var snapshotTask: Task<Void, Never>?

    func show(app: AppStore) {
        FlyoutWindowController.shared.close()
        MenubarActivation.promoteForWindow()
        AppDelegate.ensureStatusItemVisible()
        self.app = app

        if window == nil {
            let win = NSWindow(
                contentRect: NSRect(x: 0, y: 0, width: 1180, height: 760),
                styleMask: [.titled, .closable, .miniaturizable, .resizable],
                backing: .buffered,
                defer: false
            )
            win.title = "用量明细"
            win.minSize = NSSize(width: 960, height: 620)
            win.isReleasedWhenClosed = false
            win.delegate = self
            if let screen = NSScreen.main {
                let visible = screen.visibleFrame
                let width = min(1180, max(960, visible.width - 48))
                let height = min(780, max(620, visible.height - 48))
                win.setFrame(
                    NSRect(
                        x: visible.midX - width / 2,
                        y: visible.midY - height / 2,
                        width: width,
                        height: height
                    ),
                    display: false
                )
            } else {
                win.center()
            }
            window = win
            installWebView(in: win)
        } else if let app = self.app {
            ColorModeAppearance.apply(to: window, mode: app.config.colorMode)
        }

        if store == nil {
            let reportStore = ReportStore(app: app)
            store = reportStore
            bindStore(reportStore)
        } else {
            store?.reloadForCurrentAccount()
        }

        window?.makeKeyAndOrderFront(nil)
        if pageReady { pushSnapshot() }
        if let store {
            Task { @MainActor in
                await store.sync()
                self.pushSyncState(store.syncing)
                self.pushSnapshot()
            }
        }
    }

    func applyAppearance(_ mode: String) {
        ColorModeAppearance.apply(to: window, mode: mode)
    }

    /// 配置变化（账号、成本设置、筛选范围等）时刷新数据，不主动发网络请求。
    func reloadIfVisible() {
        guard window?.isVisible == true else { return }
        if let app {
            ColorModeAppearance.apply(to: window, mode: app.config.colorMode)
        }
        store?.reloadForCurrentAccount()
        pushSnapshot()
    }

    func close() {
        dismiss()
    }

    // MARK: - 页面装载

    private func installWebView(in window: NSWindow) {
        guard let root = webRootURL() else {
            window.contentView = makeErrorView("找不到用量明细页面资源（web/public/index.html），请重新安装应用。")
            AppLog.log("webreport: missing web/public resources")
            return
        }
        let config = WKWebViewConfiguration()
        config.userContentController.add(self, name: handlerName)
        let bridge = "window.CRDesktop = { isDesktop: true, send: function (message) { try { window.webkit.messageHandlers.\(handlerName).postMessage(message || {}); } catch (e) {} } };"
        config.userContentController.addUserScript(
            WKUserScript(source: bridge, injectionTime: .atDocumentStart, forMainFrameOnly: true)
        )
        let web = WKWebView(frame: window.contentView?.bounds ?? NSRect(x: 0, y: 0, width: 1180, height: 760), configuration: config)
        web.autoresizingMask = [.width, .height]
        web.navigationDelegate = self
        window.contentView = web
        webView = web
        let index = root.appendingPathComponent("index.html")
        web.loadFileURL(index, allowingReadAccessTo: root)
    }

    private func webRootURL() -> URL? {
        if let resources = Bundle.main.resourceURL {
            let bundled = resources.appendingPathComponent("web", isDirectory: true)
            if FileManager.default.fileExists(atPath: bundled.appendingPathComponent("index.html").path) {
                return bundled
            }
        }
        // 开发模式（swift run / Xcode）：从源码路径回到仓库根目录
        let repo = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
        for rel in ["web/public", "macos/web/public"] {
            let dir = repo.appendingPathComponent(rel, isDirectory: true)
            if FileManager.default.fileExists(atPath: dir.appendingPathComponent("index.html").path) {
                return dir
            }
        }
        return nil
    }

    private func makeErrorView(_ message: String) -> NSView {
        let label = NSTextField(wrappingLabelWithString: message)
        label.alignment = .center
        label.textColor = .secondaryLabelColor
        label.font = .systemFont(ofSize: 13)
        label.translatesAutoresizingMaskIntoConstraints = false
        let container = NSView()
        container.addSubview(label)
        NSLayoutConstraint.activate([
            label.centerXAnchor.constraint(equalTo: container.centerXAnchor),
            label.centerYAnchor.constraint(equalTo: container.centerYAnchor),
            label.leadingAnchor.constraint(greaterThanOrEqualTo: container.leadingAnchor, constant: 24),
            label.trailingAnchor.constraint(lessThanOrEqualTo: container.trailingAnchor, constant: -24),
        ])
        return container
    }

    private func showLoadFailure(_ error: Error) {
        let message = error.localizedDescription
            .replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;")
        AppLog.log("webreport: load failed: \(error.localizedDescription)")
        webView?.loadHTMLString("""
        <!doctype html><meta charset="utf-8">
        <body style="margin:0;display:flex;align-items:center;justify-content:center;height:100vh;font-family:-apple-system;background:#fff;color:#555">
        <div style="text-align:center"><h3 style="margin:0 0 8px">无法载入用量明细</h3><p style="margin:0;font-size:13px">\(message)</p></div>
        </body>
        """, baseURL: nil)
    }

    // MARK: - 数据推送

    private func bindStore(_ store: ReportStore) {
        cancellables.removeAll()
        store.$events
            .sink { [weak self] _ in self?.scheduleSnapshot() }
            .store(in: &cancellables)
        store.$syncing
            .removeDuplicates()
            .sink { [weak self] syncing in
                guard let self else { return }
                self.pushSyncState(syncing)
                if !syncing { self.flushSyncToast() }
            }
            .store(in: &cancellables)
    }

    private func scheduleSnapshot() {
        snapshotTask?.cancel()
        snapshotTask = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 120_000_000)
            guard !Task.isCancelled else { return }
            self?.pushSnapshot()
        }
    }

    private func pushSnapshot() {
        guard pageReady, let webView, let app else { return }
        let snapshot = WebReportSnapshot.build(config: app.config, directory: app.settingsDirectory)
        webView.callAsyncJavaScript(
            "if (window.CRWeb && typeof window.CRWeb.setSnapshot === 'function') { window.CRWeb.setSnapshot(snapshot); return true; } return false;",
            arguments: ["snapshot": snapshot],
            in: nil,
            in: .page
        ) { result in
            if case .failure(let error) = result {
                AppLog.log("webreport: setSnapshot failed: \(error.localizedDescription)")
            }
        }
    }

    private func pushSyncState(_ syncing: Bool) {
        guard pageReady, let webView else { return }
        webView.callAsyncJavaScript(
            "if (window.CRWeb && typeof window.CRWeb.setSyncState === 'function') { window.CRWeb.setSyncState(syncing); }",
            arguments: ["syncing": syncing],
            in: nil,
            in: .page
        )
    }

    private func notifyPage(_ message: String) {
        guard pageReady, let webView else { return }
        webView.callAsyncJavaScript(
            "if (window.CRWeb && typeof window.CRWeb.notify === 'function') { window.CRWeb.notify(message); }",
            arguments: ["message": message],
            in: nil,
            in: .page
        )
    }

    private func finishExport(ok: Bool, message: String) {
        guard pageReady, let webView else { return }
        webView.callAsyncJavaScript(
            "if (window.CRWeb && typeof window.CRWeb.exportResult === 'function') { window.CRWeb.exportResult(ok, message); }",
            arguments: ["ok": ok, "message": message],
            in: nil,
            in: .page
        )
    }

    // MARK: - 桥接消息

    private func handleBridgeMessage(_ body: Any) {
        guard let dict = body as? [String: Any], let type = dict["type"] as? String else { return }
        switch type {
        case "ready":
            pageReady = true
            pushSyncState(store?.syncing ?? false)
            pushSnapshot()
        case "sync":
            requestUserSync()
        case "export_csv":
            let filename = dict["filename"] as? String ?? "cursor-usage.csv"
            let content = dict["content"] as? String ?? ""
            saveCsv(filename: filename, content: content)
        default:
            break
        }
    }

    private func requestUserSync() {
        guard let store else { return }
        pendingUserSync = true
        if store.syncing {
            pushSyncState(true)
            return
        }
        pushSyncState(true)
        Task { @MainActor in
            await store.sync(forceDoubao: true)
            self.pushSyncState(store.syncing)
            self.pushSnapshot()
            self.flushSyncToast()
        }
    }

    private func flushSyncToast() {
        guard pendingUserSync, store?.syncing != true else { return }
        pendingUserSync = false
        let text = (store?.status ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        notifyPage(text.isEmpty ? "同步完成" : text)
    }

    private func saveCsv(filename: String, content: String) {
        let panel = NSSavePanel()
        panel.title = "导出用量明细"
        panel.nameFieldStringValue = filename
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.canCreateDirectories = true
        let complete: (NSApplication.ModalResponse) -> Void = { [weak self] response in
            guard let self else { return }
            guard response == .OK, let url = panel.url else {
                self.finishExport(ok: false, message: "")
                return
            }
            do {
                try content.write(to: url, atomically: true, encoding: .utf8)
                self.finishExport(ok: true, message: "")
            } catch {
                self.finishExport(ok: false, message: "导出失败：\(error.localizedDescription)")
            }
        }
        if let window {
            panel.beginSheetModal(for: window, completionHandler: complete)
        } else {
            complete(panel.runModal())
        }
    }

    // MARK: - NSWindowDelegate

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        dismiss()
        return false
    }

    func windowWillClose(_ notification: Notification) {
        MenubarActivation.restoreAfterClosing(notification.object as? NSWindow)
    }

    private func dismiss() {
        window?.orderOut(nil)
        // 页面不销毁，保留 pageReady；再次打开时 show() 会直接推送最新快照。
        pendingUserSync = false
        MenubarActivation.restoreNow(excluding: window)
    }
}

extension WebReportWindowController: WKScriptMessageHandler {
    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        let body = message.body
        Task { @MainActor [weak self] in
            self?.handleBridgeMessage(body)
        }
    }
}

extension WebReportWindowController: WKNavigationDelegate {
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        // 页面脚本会通过 ready 消息通知；这里不重复推送，避免覆盖 ready 之前的加载态。
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        let err = error as NSError
        if err.domain == NSURLErrorDomain && err.code == NSURLErrorCancelled { return }
        Task { @MainActor [weak self] in self?.showLoadFailure(error) }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        let err = error as NSError
        if err.domain == NSURLErrorDomain && err.code == NSURLErrorCancelled { return }
        Task { @MainActor [weak self] in self?.showLoadFailure(error) }
    }
}
