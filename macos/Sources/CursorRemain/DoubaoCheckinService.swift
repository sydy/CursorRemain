import AppKit
import ApplicationServices
import Foundation

/// 通过 macOS 辅助功能（AX）驱动官方豆包桌面客户端自己的活动页完成每日签到。
/// 不直接请求服务端签到接口，也不读取或上传任何登录凭据。
enum DoubaoCheckinService {
    struct Result: Sendable {
        let status: String // success / already / failed
        let message: String
    }

    private static let activityURL = "https://www.doubao.com/pc/agent-explore"
    private static let browserBundleID = "com.bot.pc.doubao.browser"

    private enum PageState {
        case noWindow   // 没有找到带「每日签到」活动页的豆包浏览器窗口
        case noCard     // 窗口存在，但页面里还没出现「每日签到」卡片
        case signed     // 有签到卡片，但已经没有可点的签到按钮（今日已签到）
        case unsigned   // 有签到卡片，也有可点的签到按钮
    }

    private struct Snapshot {
        let state: PageState
        let signButton: AXUIElement?
        let reloadButton: AXUIElement?
        let buttonTexts: Set<String>
    }

    // MARK: - Entry

    static func run(promptForPermission: Bool = true) -> Result {
        guard AXIsProcessTrusted() else {
            if promptForPermission {
                let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
                _ = AXIsProcessTrustedWithOptions(options)
            }
            return Result(status: "failed",
                          message: "需要辅助功能权限：请在 系统设置 → 隐私与安全性 → 辅助功能 中允许「余量计」")
        }

        var openedByUs = false
        var page = inspectPage()

        if page.window == nil {
            guard openActivityPage() else {
                return Result(status: "failed", message: "未能打开豆包签到页，请确认已安装并登录豆包桌面客户端")
            }
            openedByUs = true
            let deadline = Date().addingTimeInterval(45)
            while Date() < deadline {
                usleep(500_000)
                page = inspectPage()
                if let snapshot = page.snapshot,
                   snapshot.state == .unsigned || snapshot.state == .signed { break }
            }
        } else if let snapshot = page.snapshot, snapshot.state == .noCard {
            // 已有活动页窗口但可能还在加载，短暂等待卡片出现。
            let deadline = Date().addingTimeInterval(10)
            while Date() < deadline {
                usleep(500_000)
                page = inspectPage()
                if let current = page.snapshot, current.state != .noCard { break }
            }
        }

        defer {
            if openedByUs, let window = page.window { closeWindow(window) }
        }

        guard let window = page.window, let snapshot = page.snapshot else {
            return Result(status: "failed", message: "未找到豆包活动页窗口，请确认豆包客户端已登录")
        }

        switch snapshot.state {
        case .signed:
            return Result(status: "already", message: "今日已签到")
        case .noCard:
            return Result(status: "failed", message: "未找到「每日签到」卡片，活动可能已下线或页面未加载完成")
        case .noWindow:
            return Result(status: "failed", message: "未找到豆包活动页窗口，请确认豆包客户端已登录")
        case .unsigned:
            break
        }

        guard let signButton = snapshot.signButton else {
            return Result(status: "failed", message: "未找到「每日签到」的签到按钮")
        }
        let before = snapshot.buttonTexts
        guard press(signButton) else {
            return Result(status: "failed", message: "无法点击「每日签到」按钮")
        }

        // 点击后可能弹出确认层（如「立即领取」）；只点点击后新出现的确认按钮，避免误点横幅常驻按钮。
        var confirmed = false
        let confirmDeadline = Date().addingTimeInterval(2.5)
        while Date() < confirmDeadline {
            usleep(300_000)
            if let confirm = findConfirmButton(in: window, excluding: before) {
                _ = press(confirm)
                confirmed = true
                break
            }
        }

        // 等页面状态落定后刷新复核。
        usleep(1_800_000)
        let afterClick = inspect(window)
        if let reload = afterClick.reloadButton ?? snapshot.reloadButton {
            _ = press(reload)
        }

        let verifyDeadline = Date().addingTimeInterval(15)
        var sawCard = false
        while Date() < verifyDeadline {
            usleep(450_000)
            let current = inspect(window)
            if current.state == .noCard { continue }
            sawCard = true
            if current.state == .signed {
                return Result(status: "success", message: confirmed ? "签到成功（已确认领取）" : "签到成功")
            }
        }

        if !sawCard {
            return Result(status: "failed", message: "签到结果未确认：刷新后未找到签到卡片")
        }
        return Result(status: "failed", message: confirmed
                      ? "签到未确认：确认领取后页面仍显示可签到"
                      : "签到未确认：点击后页面仍显示可签到")
    }

    // MARK: - Window / page inspection

    private static func browserWindows() -> [AXUIElement] {
        var seenPids = Set<pid_t>()
        var windows: [AXUIElement] = []
        let apps = NSWorkspace.shared.runningApplications.filter { app in
            let bid = app.bundleIdentifier ?? ""
            if bid == browserBundleID { return true }
            let name = app.localizedName ?? ""
            return (name == "豆包浏览器" || name == "Doubao Browser")
                && !bid.contains("helper") && !bid.contains("accessory")
        }
        for app in apps where !seenPids.contains(app.processIdentifier) {
            seenPids.insert(app.processIdentifier)
            let element = AXUIElementCreateApplication(app.processIdentifier)
            if let list = copyAttribute(element, kAXWindowsAttribute as String) as? [AXUIElement] {
                windows.append(contentsOf: list)
            }
        }
        return windows
    }

    private static func windowTitle(_ window: AXUIElement) -> String {
        (copyAttribute(window, kAXTitleAttribute as String) as? String) ?? ""
    }

    private static func inspectPage() -> (window: AXUIElement?, snapshot: Snapshot?) {
        var loadingCandidate: (window: AXUIElement, snapshot: Snapshot)?
        for window in browserWindows() {
            let title = windowTitle(window)
            let isBrowserWindow = title.contains("豆包浏览器")
                || title.contains("免费用豆包") || title.contains("每日签到")
            guard isBrowserWindow else { continue }
            let snapshot = inspect(window)
            if snapshot.state == .unsigned || snapshot.state == .signed {
                return (window, snapshot)
            }
            // 只有已经停在活动页（标题带活动名）但还在加载的窗口才值得等待；
            // 其它豆包浏览器窗口（如首页）不算活动页，应重新打开活动页 URL。
            if loadingCandidate == nil && (title.contains("免费用豆包") || title.contains("每日签到")) {
                loadingCandidate = (window, snapshot)
            }
        }
        if let loadingCandidate { return (loadingCandidate.window, loadingCandidate.snapshot) }
        return (nil, nil)
    }

    private static func inspect(_ window: AXUIElement) -> Snapshot {
        var elements: [AXUIElement] = []
        collect(window, depth: 0, into: &elements)
        var hasCard = false
        var signButton: AXUIElement?
        var reloadButton: AXUIElement?
        var buttons = Set<String>()

        for element in elements {
            let role = (copyAttribute(element, kAXRoleAttribute as String) as? String) ?? ""
            if role == "AXStaticText" {
                if labels(of: element).contains(where: { $0 == "每日签到" || $0.contains("每日签到") }) {
                    hasCard = true
                }
            } else if role == "AXButton" {
                let text = text(of: element)
                if !text.isEmpty { buttons.insert(text) }
                if text == "重新加载" { reloadButton = element }
                if text.contains("签到") && !text.contains("已签") && signButton == nil {
                    signButton = element
                }
            }
        }

        let state: PageState
        if !hasCard {
            state = .noCard
        } else if signButton != nil {
            state = .unsigned
        } else {
            state = .signed
        }
        return Snapshot(state: state, signButton: signButton, reloadButton: reloadButton, buttonTexts: buttons)
    }

    private static func collect(_ element: AXUIElement, depth: Int, into out: inout [AXUIElement]) {
        guard depth <= 40, out.count < 700 else { return }
        out.append(element)
        guard let children = copyAttribute(element, kAXChildrenAttribute as String) as? [AXUIElement] else { return }
        for child in children {
            collect(child, depth: depth + 1, into: &out)
            if out.count >= 700 { return }
        }
    }

    private static func findConfirmButton(in window: AXUIElement, excluding before: Set<String>) -> AXUIElement? {
        var elements: [AXUIElement] = []
        collect(window, depth: 0, into: &elements)
        for element in elements {
            let role = (copyAttribute(element, kAXRoleAttribute as String) as? String) ?? ""
            guard role == "AXButton" else { continue }
            let text = text(of: element)
            guard !text.isEmpty, !before.contains(text) else { continue }
            if text.contains("已签") || text.contains("已领取") { continue }
            if text.contains("领取") || text.contains("收下") || text == "确定"
                || text == "确认" || text == "好的" {
                return element
            }
        }
        return nil
    }

    // MARK: - AX helpers

    private static func copyAttribute(_ element: AXUIElement, _ name: String) -> CFTypeRef? {
        var value: CFTypeRef?
        let error = AXUIElementCopyAttributeValue(element, name as CFString, &value)
        return error == .success ? value : nil
    }

    private static func labels(of element: AXUIElement) -> [String] {
        [kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute].compactMap { attribute in
            guard let value = copyAttribute(element, attribute as String) as? String else { return nil }
            let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
            return trimmed.isEmpty ? nil : trimmed
        }
    }

    private static func text(of element: AXUIElement) -> String {
        labels(of: element).joined(separator: " ")
    }

    private static func press(_ element: AXUIElement) -> Bool {
        AXUIElementPerformAction(element, kAXPressAction as CFString) == .success
    }

    // MARK: - Launch / close

    private static func openActivityPage() -> Bool {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        process.arguments = ["-g", "-a", "Doubao", activityURL]
        let errorPipe = Pipe()
        process.standardError = errorPipe
        process.standardOutput = Pipe()
        do {
            try process.run()
        } catch {
            return false
        }
        process.waitUntilExit()
        return process.terminationStatus == 0
    }

    private static func closeWindow(_ window: AXUIElement) {
        guard let value = copyAttribute(window, kAXCloseButtonAttribute as String) else { return }
        let button = value as! AXUIElement
        _ = press(button)
    }
}