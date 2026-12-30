import AppKit
import Combine
import Darwin
import CursorTokenCore
import Foundation
import Security
import SwiftUI
import UserNotifications

@MainActor
final class AppStore: ObservableObject {
    @Published var config: AppConfig
    @Published var usage: UsageSnapshot?
    @Published var errorMessage: String?
    /// 每个 Gork Build 账号最近一次的额度快照：菜单栏可以固定展示非当前账号。
    @Published private var usageByAccount: [String: UsageSnapshot] = [:]
    @Published var updatedAt: String?
    /// 豆包账号独立的一套状态：Gork Build 的 `usage` 只对应 Cursor 当前账号。
    @Published var doubaoUsage: UsageSnapshot?
    @Published var doubaoError: String?
    @Published var doubaoUpdatedAt: String?
    /// 当前豆包账号下一次允许拉取的时间，设置页显示「下次刷新」。
    @Published var doubaoNextRefreshAt: Date?
    @Published var doubaoLoginBusy = false
    /// 豆包定时签到：正在打开官方客户端并执行签到。
    @Published var doubaoCheckinRunning = false
    @Published var settingsVisible = false
    @Published var flyoutVisible = false
    @Published var importStatus = ""
    @Published var accountCheckStatus = ""
    /// 正在把 Gork Build 客户端切换到哪个账号（空 = 空闲）。
    @Published var switchingAccountId = ""
    /// 切换结果/进度提示（显示在账号列表下方）。
    @Published var accountSwitchStatus = ""
    @Published var accountSwitchIsError = false
    @Published var saveError = ""
    @Published var updateStatus = ""
    @Published var updateBusy = false
    @Published var focusToken = false
    @Published var pendingCursorImport = false
    @Published var settingsReloadTick = 0
    @Published var historyPoints: [HistoryPoint] = []
    @Published var dailyAvgBurn: Double?
    /// 多端采集互斥：同一账号同一时间只有一台设备采集明细并上传云端。
    @Published var collectorPrimary = true
    @Published var collectorHolderName = ""
    @Published var collectorNote = ""

    let client = CursorClient()
    let doubaoClient = DoubaoClient()
    var settingsDirectory: URL?

    private var refreshTask: Task<Void, Never>?
    private var updateTask: Task<Void, Never>?
    private var collectorTask: Task<Void, Never>?
    private var doubaoCheckinTask: Task<Void, Never>?
    private var cursorEventsNextFetch: [String: Date] = [:]
    private var cursorEventsRunning = false
    private var waitTask: Task<Void, Never>?
    private var refreshNow = false
    private var refreshGeneration = 0
    private var reconcileRunning = false
    private var reconcileAgain = false
    private var lastCloudNotify = ""
    /// 豆包额度官方约 5 分钟更新一次：每个账号至少隔 5 分钟再拉，手动刷新不受限。
    private var doubaoNextFetch: [String: Date] = [:]
    private var doubaoDetailsNextFetch: [String: Date] = [:]
    private var doubaoDetailsInFlight: Set<String> = []
    /// 豆包使用明细按增量拉取后，5 分钟检查一次即可；不跟随 Gork Build 的长重试周期等待。
    private static let doubaoDetailsInterval: TimeInterval = 300
    /// 真实用户名只拉一次；失败后不跟着每轮额度刷新反复拉整页 HTML。
    private var doubaoNameTried: Set<String> = []

    init(directory: URL? = nil) {
        settingsDirectory = directory
        config = ConfigStore.load(from: directory)
        ColorModeAppearance.apply(config.colorMode)
    }

    func start() {
        AppUpdater.confirmPending(store: self)
        LoginItem.apply(config.autostartEnabled)
        applyAppearance()
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { _, _ in }
        reloadHistory()
        loopRefresh()
        loopCollector()
        loopDoubaoCheckin()
        loopUpdates()
        enqueueReconcile(refresh: false)
        if !config.hasAnyAccount {
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: 300_000_000)
                self.openSettings(focusToken: true)
            }
        }
    }

    func stop() {
        refreshTask?.cancel()
        refreshTask = nil
        updateTask?.cancel()
        updateTask = nil
        collectorTask?.cancel()
        collectorTask = nil
        doubaoCheckinTask?.cancel()
        doubaoCheckinTask = nil
        waitTask?.cancel()
        waitTask = nil
        let snapshot = config
        if snapshot.cloudLoggedIn && snapshot.syncEnabled {
            Task.detached(priority: .utility) {
                var copy = snapshot
                CloudSync.releaseCollector(&copy)
            }
        }
        InstanceLock.release(directory: settingsDirectory)
    }

    func requestRefresh() {
        refreshGeneration += 1
        refreshNow = true
        accountCheckStatus = config.cursorAccounts.isEmpty ? "" : "正在检查账号状态…"
        waitTask?.cancel()
    }

    func openDashboard() {
        if let url = URL(string: UsageParser.dashboardURL(for: usage)) {
            NSWorkspace.shared.open(url)
        }
    }

    func openSettings(focusToken: Bool = false, startImport: Bool = false) {
        self.focusToken = focusToken
        if startImport { pendingCursorImport = true }
        settingsVisible = true
        SettingsWindowController.shared.show(store: self, focusToken: focusToken, startImport: startImport)
    }

    func openCloudWeb() {
        FlyoutWindowController.shared.close()
        if let url = URL(string: "https://remain.harker.cn/") {
            NSWorkspace.shared.open(url)
        }
    }

    func persistReportRange(accountId: String, start: String, end: String) {
        config = ConfigStore.update(from: settingsDirectory) { live in
            _ = live.setReportRange(accountId, start: start, end: end)
        }
    }

    func persistCompareCycle(accountId: String, membership: String?, start: String?, end: String?) {
        config = ConfigStore.update(from: settingsDirectory) { live in
            live.applySnapshot(to: accountId, membershipType: membership, billingCycleStart: start, billingCycleEnd: end)
        }
    }

    func applyConfig(_ cfg: AppConfig, refresh: Bool) {
        let prevToken = config.sessionToken
        let prevActive = config.activeAccountId
        let prevDisplay = config.displayAccount?.id
        let prevAuto = config.autostartEnabled
        let prevColor = config.colorMode
        config = cfg
        ColorModeAppearance.apply(cfg.colorMode)
        if !ConfigStore.save(cfg, to: settingsDirectory) {
            saveError = "无法写入配置（文件忙碌或加密失败），请稍后再试。"
            notify("保存失败", saveError)
        } else {
            saveError = ""
        }
        if prevAuto != cfg.autostartEnabled {
            LoginItem.apply(cfg.autostartEnabled)
        }
        if prevColor != cfg.colorMode {
            applyAppearance()
        }
        if refresh || prevToken != cfg.sessionToken || prevActive != cfg.activeAccountId {
            requestRefresh()
        } else if prevDisplay != cfg.displayAccount?.id {
            // 只改了「展示账号」：不重拉额度，换一下趋势数据即可。
            reloadHistory()
        }
        enqueueReconcile(refresh: false)
        objectWillChange.send()
    }

    /// 只切外观：不写同步标记、不重算报表、不重建整棵视图。
    /// 外观改成延后一轮 runloop 应用——在按钮的鼠标事件里立刻改 NSAppearance
    /// 会重绘整窗并吞掉抬起事件，表现就是「要点两下」。
    func applyColorMode(_ mode: String) {
        let normalized = AppConfig.normalizeColorMode(mode)
        guard normalized != config.colorMode else { return }
        config.colorMode = normalized
        if !ConfigStore.save(config, to: settingsDirectory) {
            saveError = "无法写入配置（文件忙碌或加密失败），请稍后再试。"
        } else {
            saveError = ""
        }
        DispatchQueue.main.async {
            self.applyAppearance()
        }
    }

    func applyAppearance() {
        ColorModeAppearance.apply(config.colorMode)
        SettingsWindowController.shared.applyAppearance(config.colorMode)
        FlyoutWindowController.shared.applyAppearance(config.colorMode)
        FloatingQuotaBarController.shared.applyAppearance(config.colorMode)
        FloatingProgressWindowController.shared.applyAppearance(config.colorMode)
    }

    func copySummary() {
        let text = StatusText.formatSummary(usage, errorMessage: errorMessage, updatedAt: updatedAt, accountLabel: config.activeAccount?.displayLabel)
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    func reloadHistory() {
        // 趋势线跟着菜单栏展示账号走；明细全部来自内存中的云端缓存，本机不落盘。
        let aid = config.displayAccount?.id
        let points = CloudUsageCache.shared.recentHistory(days: 7, accountId: aid)
        historyPoints = points
        dailyAvgBurn = UsageHistory.dailyAvgBurn(points: points)
    }

    /// 是否允许本机作为采集设备：未登录/未开启云同步时只在内存里展示；登录后由服务端租约决定主设备。
    var shouldCollectDetails: Bool {
        !config.cloudLoggedIn || !config.syncEnabled || collectorPrimary
    }

    var collectorStatusText: String {
        if !config.cloudLoggedIn || !config.syncEnabled {
            return config.cloudLoggedIn ? "云同步已暂停；本机明细不落盘" : "仅本机内存采集（未登录云端）"
        }
        if collectorPrimary { return "本机为主采集设备" }
        if collectorHolderName.isEmpty { return "其他设备采集，本机只读云端" }
        return "由「\(collectorHolderName)」采集，本机只读云端"
    }

    func loopCollector() {
        collectorTask?.cancel()
        collectorTask = Task { [weak self] in
            while let self, !Task.isCancelled {
                await self.refreshCollectorLease()
                await self.collectDueDoubaoDetails()
                do {
                    try await Task.sleep(nanoseconds: 40_000_000_000)
                } catch {
                    break
                }
            }
        }
    }

    /// 豆包每日定时签到：启动后等 15 秒开始检查，之后每 30 秒判断一次。
    /// 跨天到点、或启动/唤醒晚于设定时间都会补签；当天成功/已签到不再触发，失败隔 15 分钟重试，最多 3 次。
    func loopDoubaoCheckin() {
        doubaoCheckinTask?.cancel()
        doubaoCheckinTask = Task { [weak self] in
            do {
                try await Task.sleep(nanoseconds: 15_000_000_000)
            } catch {
                return
            }
            while let self, !Task.isCancelled {
                if !self.doubaoCheckinRunning, DoubaoCheckinPolicy.isDue(self.config) {
                    _ = await self.runDoubaoCheckin(manual: false)
                }
                do {
                    try await Task.sleep(nanoseconds: 30_000_000_000)
                } catch {
                    break
                }
            }
        }
    }

    /// 执行一次豆包签到（定时或手动）。返回给界面展示的结果消息。
    @discardableResult
    func runDoubaoCheckin(manual: Bool) async -> String {
        guard !doubaoCheckinRunning else { return "正在签到，请稍候…" }
        doubaoCheckinRunning = true
        defer { doubaoCheckinRunning = false }

        let result = await Task.detached(priority: .utility) {
            DoubaoCheckinService.run(promptForPermission: manual)
        }.value

        let now = Date()
        let today = DoubaoCheckinPolicy.dayString(now)
        if config.doubaoCheckinLastAttemptDate != today {
            config.doubaoCheckinAttempts = 0
        }
        config.doubaoCheckinLastAttemptDate = today
        config.doubaoCheckinAttempts = min(99, config.doubaoCheckinAttempts + 1)
        config.doubaoCheckinLastResult = result.status
        config.doubaoCheckinLastMessage = result.message
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        config.doubaoCheckinLastAt = formatter.string(from: now)
        if !ConfigStore.save(config, to: settingsDirectory) {
            saveError = "无法写入配置（文件忙碌或加密失败），请稍后再试。"
        } else {
            saveError = ""
        }
        objectWillChange.send()

        if result.status == "success" || result.status == "already" {
            await refreshDoubaoUsageNow(force: true)
        }
        if manual || result.status == "success" {
            notify(result.status == "failed" ? "豆包自动签到失败" : "豆包自动签到", result.message)
        }
        return result.message
    }

    /// 申请/续期采集租约（TTL 120s，每 40s 心跳）。后台线程执行网络请求。
    func refreshCollectorLease() async {
        let snapshot = config
        if !snapshot.syncEnabled || !snapshot.cloudLoggedIn {
            if !collectorPrimary { collectorPrimary = true }
            collectorHolderName = ""
            collectorNote = ""
            return
        }
        let (copy, lease) = await Task.detached(priority: .utility) {
            var copy = snapshot
            let lease = CloudSync.claimCollector(&copy)
            return (copy, lease)
        }.value
        if snapshot.cloudLoggedIn && !copy.cloudLoggedIn {
            // 心跳过程中发现登录凭证已失效：同步清理真实配置里的会话。
            CloudSync.clearSession(&config)
            config.syncLastError = lease.message
            _ = ConfigStore.save(config, to: settingsDirectory)
            collectorPrimary = false
            collectorNote = lease.message
            objectWillChange.send()
            return
        }
        if copy.cloudAccessToken != config.cloudAccessToken || copy.cloudRefreshToken != config.cloudRefreshToken {
            config.cloudAccessToken = copy.cloudAccessToken
            config.cloudRefreshToken = copy.cloudRefreshToken
            _ = ConfigStore.save(config, to: settingsDirectory)
        }
        let wasPrimary = collectorPrimary
        collectorPrimary = lease.acquired
        collectorHolderName = lease.holderDeviceName
        collectorNote = lease.acquired ? "" : lease.message
        if lease.acquired && !wasPrimary {
            requestRefresh()
        }
    }

    func switchAccount(_ id: String) {
        var cfg = config
        guard cfg.setActiveAccount(id) else { return }
        usage = nil
        errorMessage = nil
        updatedAt = nil
        applyConfig(cfg, refresh: true)
        reloadHistory()
    }

    /// 只切换浮窗展示的豆包账号，不动 Gork Build 的当前账号。
    func switchDoubaoAccount(_ id: String) {
        var cfg = config
        guard cfg.setActiveDoubaoAccount(id) else { return }
        doubaoUsage = nil
        doubaoError = nil
        doubaoUpdatedAt = nil
        doubaoNextRefreshAt = nil
        applyConfig(cfg, refresh: true)
    }

    func removeDoubaoAccount(_ id: String) {
        var cfg = config
        guard cfg.removeAccount(id) else { return }
        doubaoUsage = nil
        doubaoError = nil
        doubaoUpdatedAt = nil
        doubaoNextRefreshAt = nil
        doubaoDetailsNextFetch.removeValue(forKey: id)
        applyConfig(cfg, refresh: false)
    }

    /// 把 Gork Build 客户端真正切换到指定账号：优先无感热切（不重启、不退出登录），
    /// 不行就关闭 → 整表替换 cursorAuth/* → 重新打开 → 校验；失效则自动回滚。
    func switchCursorAccount(_ account: Account) async {
        guard !account.isDoubao, switchingAccountId.isEmpty else { return }
        switchingAccountId = account.id
        accountSwitchIsError = false
        accountSwitchStatus = "正在准备切换到「\(account.displayLabel)」…"
        defer { switchingAccountId = "" }

        guard let install = CursorAuth.resolveTarget() else {
            accountSwitchIsError = true
            accountSwitchStatus = "未找到 Gork Build 状态库，请先至少启动并登录过一次 Gork Build。"
            return
        }
        var cfg = config
        guard let targetIndex = cfg.accounts.firstIndex(where: { $0.id == account.id && !$0.isDoubao }) else {
            accountSwitchIsError = true
            accountSwitchStatus = "账号不存在或已被删除。"
            return
        }

        // 1) 切换前先把 Cursor 里当前实时登录态回写到匹配的账号，切回时不用重新登录。
        let live = CursorAuth.captureSnapshot(dbPath: install.stateDb)
        if let liveSnap = CursorAuth.cleanedSnapshot(live) {
            syncLiveCursorSnapshot(liveSnap, into: &cfg)
        }

        // 2) 解析目标账号的完整登录态快照：已存且未过期直接用；过期先用 DPoP refreshToken 续期；
        //    否则兑换 IDE session；网页登录态过期时弹出隔离登录窗口重新登录一次（拿到完整 IDE 会话快照）。
        var target = cfg.accounts[targetIndex]
        var snapshot: [String: String]?
        if let stored = storedSnapshotForAccount(target) {
            if CursorAuth.isSnapshotFresh(stored) {
                snapshot = stored
            } else {
                accountSwitchStatus = "正在续期「\(target.displayLabel)」的 Gork Build 登录态…"
                if let refreshed = await CursorSessionExchange.refreshSnapshot(stored) {
                    snapshot = refreshed
                    let refreshedEncoded = CursorAuth.encodeSnapshot(refreshed)
                    if !refreshedEncoded.isEmpty {
                        cfg.accounts[targetIndex].authSnapshot = refreshedEncoded
                        _ = ConfigStore.save(cfg, to: settingsDirectory)
                    }
                }
            }
        }
        if snapshot == nil {
            snapshot = resolvedCursorSnapshot(for: target)
        }
        if snapshot == nil {
            accountSwitchStatus = "正在向 Gork Build 兑换「\(target.displayLabel)」的 IDE 登录态…"
            let rawToken = target.token.trimmingCharacters(in: .whitespaces)
            if rawToken.isEmpty || target.tokenDecryptFailed {
                if let refreshed = await reloginSnapshotForSwitch(account: target, cfg: &cfg) {
                    snapshot = refreshed
                    target = cfg.accounts[targetIndex]
                } else {
                    accountSwitchIsError = true
                    accountSwitchStatus = "「\(target.displayLabel)」没有可用 Token，已取消切换。"
                    return
                }
            } else {
                do {
                    let ide = try await CursorSessionExchange.exchange(
                        sessionToken: rawToken,
                        email: CursorAuth.looksLikeEmail(target.label) ? target.label : target.email
                    )
                    snapshot = CursorSessionExchange.buildSnapshot(session: ide, account: target)
                } catch let error as CursorSessionExchangeError {
                    if error.isAuthFailure {
                        accountSwitchStatus = "「\(target.displayLabel)」的 Gork Build 网页登录态已过期，请在弹出的登录窗口重新登录该账号（只需一次）…"
                        if let refreshed = await reloginSnapshotForSwitch(account: target, cfg: &cfg) {
                            snapshot = refreshed
                            target = cfg.accounts[targetIndex]
                        } else {
                            cfg.accounts[targetIndex].authFailed = true
                            _ = ConfigStore.save(cfg, to: settingsDirectory)
                            applyConfig(cfg, refresh: false)
                            accountSwitchIsError = true
                            accountSwitchStatus = "登录未完成，已取消切换到「\(target.displayLabel)」。"
                            return
                        }
                    } else {
                        accountSwitchIsError = true
                        accountSwitchStatus = error.localizedDescription
                        return
                    }
                } catch {
                    accountSwitchIsError = true
                    accountSwitchStatus = "兑换 IDE 登录态失败：\(error.localizedDescription)"
                    return
                }
            }
        }
        guard let snapshot else {
            accountSwitchIsError = true
            accountSwitchStatus = "「\(target.displayLabel)」的登录态快照不完整，无法切换。"
            return
        }
        let encoded = CursorAuth.encodeSnapshot(snapshot)
        guard !encoded.isEmpty else {
            accountSwitchIsError = true
            accountSwitchStatus = "「\(target.displayLabel)」的登录态快照不完整，无法切换。"
            return
        }
        // 网页会话升级为 session 前先转存 webToken，额度查询照常走网页会话。
        if Token.jwtType(cfg.accounts[targetIndex].token) == "web", cfg.accounts[targetIndex].webToken.isEmpty {
            cfg.accounts[targetIndex].webToken = cfg.accounts[targetIndex].token
        }
        cfg.accounts[targetIndex].authSnapshot = encoded
        if let sessionToken = CursorAuth.snapshotAccessToken(snapshot), Token.canWriteToCursor(sessionToken) {
            cfg.accounts[targetIndex].token = (try? Token.normalize(sessionToken)) ?? sessionToken
            cfg.accounts[targetIndex].tokenDecryptFailed = false
        }
        // 先落盘，确保兑换到的登录态不会因为切换失败而丢失。
        _ = ConfigStore.save(cfg, to: settingsDirectory)
        target = cfg.accounts[targetIndex]

        // 3) 正在运行的 Cursor 若没带（或只带旧版）热切补丁，顺手升级到 v4（下次启动生效）。
        let running = CursorAuth.isRunning(install)
        let modeBefore = running ? CursorHotPatch.mode(for: install) : CursorHotPatch.Mode.none
        var patchNote = ""
        if running && modeBefore != .full {
            let patch = CursorHotPatch.ensureFullPatch(for: install)
            if patch.ok && patch.changed { patchNote = patch.message }
        }
        accountSwitchStatus = running && modeBefore != .none
            ? "正在无感切换到「\(target.displayLabel)」…"
            : "正在切换 Gork Build 到「\(target.displayLabel)」，可能需要重新打开 Gork Build…"
        let email = CursorAuth.snapshotEmail(snapshot)
        let signUpType = snapshot["cursorAuth/cachedSignUpType"] ?? "Auth_0"
        let outcome = await Task.detached(priority: .userInitiated) {
            CursorSwitchService.perform(
                snapshot: snapshot,
                email: email,
                signUpType: signUpType,
                install: install,
                hotMode: { _ in modeBefore }
            )
        }.value

        // 4) 回写最终登录态与切换结果。
        // 先回写切换前（热切为切换前、冷切为关闭后）抓到的最新登录态，避免当前账号的续期 token 丢失；
        // 再写目标账号最终快照，同账号失败回滚时两者顺序也不会互相覆盖错。
        if let previousSnap = CursorAuth.decodeSnapshot(outcome.previousSnapshot) {
            syncLiveCursorSnapshot(previousSnap, into: &cfg)
        }
        if let finalSnap = CursorAuth.decodeSnapshot(outcome.finalSnapshot) {
            let finalEncoded = CursorAuth.encodeSnapshot(finalSnap)
            if !finalEncoded.isEmpty {
                cfg.accounts[targetIndex].authSnapshot = finalEncoded
            }
            if let sessionToken = CursorAuth.snapshotAccessToken(finalSnap), Token.canWriteToCursor(sessionToken) {
                cfg.accounts[targetIndex].token = (try? Token.normalize(sessionToken)) ?? sessionToken
                cfg.accounts[targetIndex].tokenDecryptFailed = false
            }
        }
        if outcome.authFailed {
            cfg.accounts[targetIndex].authFailed = true
        } else if outcome.ok {
            cfg.accounts[targetIndex].authFailed = false
            _ = cfg.setActiveAccount(target.id)
            usage = nil
            errorMessage = nil
            updatedAt = nil
        }
        applyConfig(cfg, refresh: outcome.ok)
        if outcome.ok { reloadHistory() }
        var message = outcome.message
        let note = [patchNote, outcome.hotPatchNote].filter { !$0.isEmpty }.joined(separator: "；")
        if !note.isEmpty { message += "（\(note)）" }
        accountSwitchStatus = message
        accountSwitchIsError = !outcome.ok
    }

    /// 账号里已保存且归属一致的登录态快照（不检查是否过期，由调用方决定续期/重登）。
    private func storedSnapshotForAccount(_ account: Account) -> [String: String]? {
        guard let stored = CursorAuth.decodeSnapshot(account.authSnapshot) else { return nil }
        if let owner = CursorAuth.snapshotAccountId(stored), owner != account.id { return nil }
        return stored
    }

    /// 网页登录态过期/缺失时，用内置隔离登录窗口让用户重新登录该账号一次，
    /// 从 auth/poll 拿到完整 IDE 会话（含 refreshToken/authId）写入账号快照，后续切换即可无感完成。
    private func reloginSnapshotForSwitch(account: Account, cfg: inout AppConfig) async -> [String: String]? {
        var bytes = [UInt8](repeating: 0, count: 32)
        guard SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes) == errSecSuccess else { return nil }
        let verifier = Data(bytes).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
        let uuid = UUID().uuidString.lowercased()
        let url = CursorPasswordLogin.loginDeepURL(uuid: uuid, verifier: verifier)
        guard !url.isEmpty else { return nil }
        let email = CursorAuth.looksLikeEmail(account.email) ? account.email
            : (CursorAuth.looksLikeEmail(account.label) ? account.label : "")
        let profileId = LoginProfileStore.assign(email: email, accountId: account.id)
        let token = await PasswordLoginController.shared.run(
            email: "",
            password: "",
            profileId: profileId,
            startURL: url,
            pollUUID: uuid,
            pollVerifier: verifier
        )
        guard let token, !token.isEmpty else { return nil }
        let web = (await PasswordLoginController.shared.captureWebCookie()).trimmingCharacters(in: .whitespaces)
        var ide = PasswordLoginController.shared.lastPollSession
        if ide == nil {
            for _ in 0..<6 {
                let polled = await CursorPasswordLogin.pollSession(uuid: uuid, verifier: verifier)
                if let session = polled.ideSession { ide = session; break }
                try? await Task.sleep(nanoseconds: 800_000_000)
            }
        }
        if ide == nil, !web.isEmpty, Token.jwtType(web) == "web" {
            ide = try? await CursorSessionExchange.exchange(
                sessionToken: web,
                email: CursorAuth.looksLikeEmail(account.label) ? account.label : account.email
            )
        }
        let normalized = (try? Token.normalize(token)) ?? token
        var snapshot: [String: String]?
        if let ide {
            snapshot = CursorSessionExchange.buildSnapshot(session: ide, account: account)
        } else if Token.canWriteToCursor(normalized) {
            let built = CursorAuth.buildValues(
                token: normalized,
                email: email.isEmpty ? nil : email,
                membershipType: account.membershipType,
                displayName: account.displayLabel
            )
            if let values = built.values {
                snapshot = CursorAuth.cleanedSnapshot(values.filter { $0.key.hasPrefix(CursorAuth.snapshotKeyPrefix) })
            }
        }
        guard let snapshot, let idx = cfg.accounts.firstIndex(where: { $0.id == account.id }) else { return nil }
        let encoded = CursorAuth.encodeSnapshot(snapshot)
        guard !encoded.isEmpty else { return nil }
        cfg.accounts[idx].authSnapshot = encoded
        if !web.isEmpty, Token.jwtType(web) == "web" {
            cfg.accounts[idx].webToken = web
        } else if cfg.accounts[idx].webToken.isEmpty, Token.jwtType(cfg.accounts[idx].token) == "web" {
            cfg.accounts[idx].webToken = cfg.accounts[idx].token
        }
        if let sessionToken = CursorAuth.snapshotAccessToken(snapshot), Token.canWriteToCursor(sessionToken) {
            cfg.accounts[idx].token = (try? Token.normalize(sessionToken)) ?? sessionToken
            cfg.accounts[idx].tokenDecryptFailed = false
        }
        cfg.accounts[idx].authFailed = false
        _ = ConfigStore.save(cfg, to: settingsDirectory)
        return snapshot
    }

    /// 已存且未过期的完整快照优先；其次账号本身就是可写 session JWT 时直接构造；都不行返回 nil（调用方走联网兑换）。
    private func resolvedCursorSnapshot(for account: Account) -> [String: String]? {
        if let stored = CursorAuth.decodeSnapshot(account.authSnapshot),
           CursorAuth.isSnapshotFresh(stored),
           let owner = CursorAuth.snapshotAccountId(stored),
           owner == account.id
        {
            return stored
        }
        if let stored = CursorAuth.decodeSnapshot(account.authSnapshot),
           CursorAuth.isSnapshotFresh(stored),
           CursorAuth.snapshotAccountId(stored) == nil
        {
            return stored
        }
        let token = account.token.trimmingCharacters(in: .whitespaces)
        if !token.isEmpty, !account.tokenDecryptFailed, Token.canWriteToCursor(token), !isCursorTokenExpired(token) {
            let built = CursorAuth.buildValues(
                token: token,
                email: CursorAuth.looksLikeEmail(account.label) ? account.label : account.email,
                membershipType: account.membershipType,
                displayName: account.displayLabel
            )
            if let values = built.values {
                let snap = values.filter { $0.key.hasPrefix(CursorAuth.snapshotKeyPrefix) }
                if CursorAuth.cleanedSnapshot(snap) != nil { return snap }
            }
        }
        return nil
    }

    private func isCursorTokenExpired(_ token: String, margin: TimeInterval = 60) -> Bool {
        let jwt = Token.extractJWT(token)
        guard let payload = Token.jwtPayload(jwt), let exp = payload["exp"] as? NSNumber else { return false }
        return exp.doubleValue <= Date().timeIntervalSince1970 + margin
    }

    /// 每次刷新额度前，把 Gork Build 当前实时登录态回写到匹配的账号；
    /// Cursor 自己续期 token 后，号池/后续切换不会继续拿旧 token。
    private func syncLiveCursorSnapshotFromDisk() {
        guard !config.cursorAccounts.isEmpty, let install = CursorAuth.resolveTarget() else { return }
        let live = CursorAuth.captureSnapshot(dbPath: install.stateDb)
        guard let cleaned = CursorAuth.cleanedSnapshot(live),
              let owner = CursorAuth.snapshotAccountId(cleaned),
              config.accounts.contains(where: { !$0.isDoubao && $0.id == owner })
        else { return }
        var cfg = config
        syncLiveCursorSnapshot(cleaned, into: &cfg)
        guard cfg.accounts != config.accounts else { return }
        if let dir = settingsDirectory, ConfigStore.save(cfg, to: dir) {
            config = cfg
        }
    }

    /// 把 Cursor 当前实时登录态回写到对应账号（按 JWT sub 匹配），避免切走后再切回失效。
    private func syncLiveCursorSnapshot(_ snapshot: [String: String], into cfg: inout AppConfig) {
        guard let owner = CursorAuth.snapshotAccountId(snapshot),
              let idx = cfg.accounts.firstIndex(where: { !$0.isDoubao && $0.id == owner })
        else { return }
        let encoded = CursorAuth.encodeSnapshot(snapshot)
        if !encoded.isEmpty {
            cfg.accounts[idx].authSnapshot = encoded
        }
        guard let sessionToken = CursorAuth.snapshotAccessToken(snapshot), Token.canWriteToCursor(sessionToken) else { return }
        if cfg.accounts[idx].webToken.isEmpty, Token.jwtType(cfg.accounts[idx].token) == "web" {
            cfg.accounts[idx].webToken = cfg.accounts[idx].token
        }
        cfg.accounts[idx].token = (try? Token.normalize(sessionToken)) ?? sessionToken
        cfg.accounts[idx].tokenDecryptFailed = false
    }

    func loopUpdates() {
        updateTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(AppUpdate.startupDelay * 1_000_000_000))
            while let self, !Task.isCancelled {
                await self.checkForUpdate(manual: false)
                try? await Task.sleep(nanoseconds: UInt64(AppUpdate.autoCheckInterval * 1_000_000_000))
            }
        }
    }

    @discardableResult
    func checkForUpdate(manual: Bool) async -> String {
        if updateBusy { return updateStatus.isEmpty ? "正在检查更新…" : updateStatus }
        updateBusy = true
        if manual { updateStatus = "正在检查更新…" }
        let confirm: ((String) -> Bool)? = manual
            ? { [weak self] message in self?.confirmUpdate(message) ?? false }
            : nil
        let status = await AppUpdater.run(
            store: self,
            manual: manual,
            confirmApply: confirm,
            onProgress: { [weak self] progress in
                Task { @MainActor [weak self] in
                    self?.updateStatus = progress
                }
            }
        )
        updateStatus = status
        updateBusy = false
        if !manual && status.contains("发现新版本") {
            notify("自动更新", status)
        }
        return status
    }

    func confirmUpdate(_ message: String) -> Bool {
        let alert = NSAlert()
        alert.messageText = "安装更新"
        alert.informativeText = message + "。安装后会自动重启。"
        alert.addButton(withTitle: "安装并重启")
        alert.addButton(withTitle: "取消")
        return alert.runModal() == .alertFirstButtonReturn
    }

    func loopRefresh() {
        refreshTask = Task { [weak self] in
            while let self, !Task.isCancelled {
                await self.refreshCollectorLease()
                await self.refreshAll()
                if Task.isCancelled { break }
                if self.refreshNow {
                    self.refreshNow = false
                    continue
                }
                let minutes = max(1, self.config.refreshIntervalMinutes)
                let seconds = UInt64(max(60, minutes * 60))
                let waiter = Task {
                    do {
                        try await Task.sleep(nanoseconds: seconds * 1_000_000_000)
                    } catch {
                        if !Task.isCancelled {
                            AppLog.log("刷新等待被打断: \(error.localizedDescription)")
                        }
                    }
                }
                self.waitTask = waiter
                await waiter.value
                self.waitTask = nil
                self.refreshNow = false
            }
        }
    }

    func enqueueReconcile(refresh: Bool) {
        Task { await runReconcile(refresh: refresh) }
    }

    private func runReconcile(refresh: Bool) async {
        if reconcileRunning {
            reconcileAgain = true
            return
        }
        reconcileRunning = true
        defer { reconcileRunning = false }
        repeat {
            reconcileAgain = false
            let changed = await reconcileAccounts()
            if refresh || changed { requestRefresh() }
        } while reconcileAgain
    }

    @discardableResult
    func reconcileAccounts() async -> Bool {
        guard config.syncEnabled else { return false }
        let snapshot = config
        let startedActive = snapshot.activeAccountId
        let directory = settingsDirectory
        let (next, status) = await Task.detached(priority: .utility) {
            autoreleasepool {
                var copy = snapshot
                let status = CloudSync.reconcile(&copy, directory: directory)
                return (copy, status)
            }
        }.value
        #if canImport(Darwin)
        _ = malloc_zone_pressure_relief(nil, 0)
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + 2) {
            _ = malloc_zone_pressure_relief(nil, 0)
        }
        #endif
        if status.ok || status.changed {
            let liveActive = config.activeAccountId
            let diverged = AccountSync.adoptReconciled(&config, next)
            let kept = AccountSync.keepLiveActiveAccount(
                &config,
                startedActive: startedActive,
                liveActive: liveActive
            )
            if diverged { reconcileAgain = true }
            if !ConfigStore.save(config, to: settingsDirectory) {
                AppLog.log("云同步结果写入配置失败")
            }
            reloadHistory()
            notifyCloudSync(status)
            objectWillChange.send()
            return status.changed || kept || diverged
        }
        config.syncLastError = status.message
        // 服务端判定登录凭证已失效：后台副本里 clearSession 的结果必须落回真实配置，
        // 否则顶部仍按旧 token 显示「已登录」，和下面的过期提示自相矛盾。
        if status.authExpired && config.cloudLoggedIn {
            CloudSync.clearSession(&config)
            config.syncLastError = status.message
            if !ConfigStore.save(config, to: settingsDirectory) {
                AppLog.log("云同步会话清理写入配置失败")
            }
        }
        notifyCloudSync(status)
        objectWillChange.send()
        return false
    }

    func notifyCloudSync(_ status: SyncStatus) {
        let body = StatusText.formatCloudSyncNotify(ok: status.ok, message: status.message)
        if body.isEmpty {
            lastCloudNotify = ""
            return
        }
        if body == lastCloudNotify { return }
        lastCloudNotify = body
        notify("云同步失败", body)
    }

    /// 菜单栏/浮窗展示的账号（固定展示优先，否则跟随当前账号）。
    var displayAccount: Account? { config.displayAccount }

    var displayUsage: UsageSnapshot? {
        guard let id = displayAccount?.id else { return nil }
        if id == config.activeAccountId { return usage }
        return usageByAccount[id]
    }

    var displayError: String? {
        guard let id = displayAccount?.id else { return errorMessage }
        return id == config.activeAccountId ? errorMessage : nil
    }

    func refreshAll() async {
        syncLiveCursorSnapshotFromDisk()
        refreshGeneration += 1
        let generation = refreshGeneration
        let forced = refreshNow
        let targets = config.accounts.map { acc in
            // Gork Build 账号优先用网页会话查额度：客户端重新登录会轮换 session token，
            // 网页 Cookie 还能继续用，不会因为一次重新登录就把明细打空。
            let hasWeb = acc.isCursor && !acc.webToken.isEmpty
            let usageToken = hasWeb ? acc.webToken : acc.token
            let detailsDue = acc.provider == AccountProvider.doubao
                && shouldCollectDetails
                && !doubaoDetailsInFlight.contains(acc.id)
                && (forced || Self.doubaoDetailsAllowed(doubaoDetailsNextFetch[acc.id]))
            return RefreshTarget(
                id: acc.id,
                token: usageToken,
                fallbackToken: hasWeb ? acc.token : "",
                provider: acc.provider,
                decryptFailed: acc.tokenDecryptFailed,
                includeDoubaoUsage: detailsDue,
                doubaoSinceMs: detailsDue ? CloudUsageCache.shared.doubaoWatermark(accountId: acc.id) : 0,
                label: acc.displayLabel
            )
        }
        if targets.isEmpty {
            usage = nil
            errorMessage = "未配置 Token，请打开设置粘贴"
            updatedAt = nil
            historyPoints = []
            dailyAvgBurn = nil
            accountCheckStatus = ""
            doubaoUsage = nil
            doubaoError = nil
            doubaoUpdatedAt = nil
            return
        }
        let activeId = config.activeAccountId
        let cursorTargets = targets.filter { $0.provider != AccountProvider.doubao }
        let doubaoTargets = targets.filter { $0.provider == AccountProvider.doubao }.filter {
            forced || Self.doubaoFetchAllowed(doubaoNextFetch[$0.id])
        }
        // 菜单栏展示账号排在最前：圆环的数字不必等别的账号排队。
        let displayId = config.displayAccount?.id ?? activeId
        let ordered = cursorTargets.sorted { a, b in
            (a.id == displayId ? 0 : 1) < (b.id == displayId ? 0 : 1)
        } + doubaoTargets.sorted { a, b in
            (a.id == config.activeDoubaoAccount?.id ? 0 : 1) < (b.id == config.activeDoubaoAccount?.id ? 0 : 1)
        }
        let client = self.client
        let doubaoClient = self.doubaoClient
        let detailsInFlight = Set(ordered.filter(\.includeDoubaoUsage).map(\.id))
        doubaoDetailsInFlight.formUnion(detailsInFlight)
        var outcomes: [Outcome] = await RefreshGeneration.mapBounded(ordered) { acc in
            await Self.fetchOne(client: client, doubaoClient: doubaoClient, account: acc)
        }
        doubaoDetailsInFlight.subtract(detailsInFlight)
        for o in outcomes {
            applyActiveOutcome(o, generation: generation)
        }
        if shouldCollectDetails {
            let now = Date().timeIntervalSince1970
            for o in outcomes {
                if let snap = o.snap {
                    CloudUsageCache.shared.recordHistory(
                        accountId: o.id,
                        point: HistoryPoint(
                            ts: now,
                            remaining: (snap.remainingPercent * 100).rounded() / 100,
                            auto: snap.autoPercentUsed.map { ($0 * 100).rounded() / 100 },
                            api: snap.apiPercentUsed.map { ($0 * 100).rounded() / 100 }
                        )
                    )
                }
            }
            reloadHistory()
        }
        for o in outcomes where o.provider == AccountProvider.doubao {
            doubaoNextFetch[o.id] = Self.nextDoubaoFetch(config.refreshIntervalMinutes)
            if o.doubaoUsageAttempted {
                doubaoDetailsNextFetch[o.id] = Date().addingTimeInterval(Self.doubaoDetailsInterval)
            }
        }

        var notices: [(String, String)] = []
        let cfg = ConfigStore.update(from: settingsDirectory) { live in
            for o in outcomes {
                guard let idx = live.accounts.firstIndex(where: { $0.id == o.id }) else { continue }
                if live.accounts[idx].isDoubao {
                    applyDoubaoOutcomeToConfig(&live, index: idx, outcome: o, notices: &notices)
                    continue
                }
                if let snap = o.snap {
                    var adjusted = snap
                    AccountValidity.applyEndOverride(&adjusted, account: live.accounts[idx])
                    live.applySnapshot(
                        to: o.id,
                        membershipType: adjusted.membershipType,
                        remaining: adjusted.remainingPercent,
                        error: "",
                        updatedAt: o.stamp,
                        billingCycleStart: adjusted.billingCycleStart,
                        billingCycleEnd: AccountValidity.storedCycleEnd(adjusted),
                        authFailed: false
                    )
                    live.accounts[idx].authErrorNotified = false
                    var account = live.accounts[idx]
                    let found = AlertLogic.evaluate(config: live, account: &account, snapshot: adjusted)
                    live.accounts[idx] = account
                    for n in found { notices.append((n.title, n.body)) }
                    if let oi = outcomes.firstIndex(where: { $0.id == o.id }) {
                        outcomes[oi].snap = adjusted
                    }
                } else if let err = o.error {
                    live.applySnapshot(to: o.id, error: err, updatedAt: o.stamp, authFailed: o.authError ? true : nil)
                    if o.authError, !live.accounts[idx].authErrorNotified {
                        live.accounts[idx].authErrorNotified = true
                        if live.notifyEnabled {
                            let name = live.accounts[idx].displayLabel
                            notices.append(("Token 需要更新", name.isEmpty ? err : "账号「\(name)」：\(err)"))
                        }
                    }
                }
            }
            live.syncLegacyFields()
        }
        config = cfg
        // 老账号（添加时没有名字/头像）在下一轮刷新补一次真实昵称与头像。
        for doubao in cfg.doubaoAccounts where doubao.label.trimmingCharacters(in: .whitespaces).isEmpty || doubao.avatarURL.isEmpty {
            refreshDoubaoIdentity(accountId: doubao.id)
        }
        if let active = outcomes.first(where: { $0.id == cfg.activeAccountId }) {
            applyActiveOutcome(active, generation: generation)
        } else if cfg.cursorAccounts.isEmpty {
            usage = nil
            errorMessage = cfg.hasAnyAccount ? "未添加 Gork Build 账号" : "未配置 Token，请打开设置粘贴"
            updatedAt = nil
            reloadHistory()
        } else {
            reloadHistory()
        }
        if let doubao = outcomes.first(where: { $0.id == cfg.activeDoubaoAccount?.id }) {
            applyDoubaoOutcome(doubao)
            doubaoNextRefreshAt = Self.nextDoubaoFetch(config.refreshIntervalMinutes)
        } else if cfg.activeDoubaoAccount == nil {
            doubaoUsage = nil
            doubaoError = nil
            doubaoUpdatedAt = nil
            doubaoNextRefreshAt = nil
        }
        for n in notices { notify(n.0, n.1) }
        if !refreshNow { accountCheckStatus = "" }
        if shouldCollectDetails { await syncCursorEvents(outcomes: outcomes) }
        enqueueReconcile(refresh: false)
    }

    /// 主采集设备后台抓取 Gork Build 使用明细（每账号 30 分钟一次），写入内存缓存后随同步增量上传。
    private func syncCursorEvents(outcomes: [Outcome]) async {
        guard !cursorEventsRunning, shouldCollectDetails else { return }
        let now = Date()
        var jobs: [(id: String, token: String, snap: UsageSnapshot)] = []
        for o in outcomes where o.provider != AccountProvider.doubao {
            guard let snap = o.snap, !o.authError else { continue }
            guard let acc = config.accounts.first(where: { $0.id == o.id }), acc.isCursor else { continue }
            if acc.tokenDecryptFailed { continue }
            let token = acc.token.trimmingCharacters(in: .whitespaces)
            if token.isEmpty { continue }
            if let next = cursorEventsNextFetch[o.id], now < next { continue }
            jobs.append((o.id, token, snap))
        }
        if jobs.isEmpty { return }
        cursorEventsRunning = true
        defer { cursorEventsRunning = false }
        for job in jobs {
            cursorEventsNextFetch[job.id] = Date().addingTimeInterval(1800)
            let client = self.client
            let jobId = job.id
            let jobToken = job.token
            let jobSnap = job.snap
            let task = Task.detached(priority: .utility) {
                let state = CloudUsageCache.shared.eventState(accountId: jobId)
                let nowMs = Int64(Date().timeIntervalSince1970 * 1000)
                let window = UsageEvents.resolveSyncWindow(
                    billingCycleStart: jobSnap.billingCycleStart,
                    billingCycleEnd: jobSnap.billingCycleEnd,
                    endOverridden: jobSnap.billingCycleEndOverridden,
                    apiBillingCycleEnd: jobSnap.apiBillingCycleEnd,
                    nowMs: nowMs,
                    watermarkMs: state.watermarkMs
                )
                let cycleStart = Int64(UsageParser.isoToMs(jobSnap.billingCycleStart) ?? Int(nowMs - 30 * 86_400 * 1000))
                let rawTeam = UsageParser.teamId(from: jobSnap.raw)
                let teamId: Int? = rawTeam > 0 ? rawTeam : nil
                var uid = UsageParser.userId(from: jobSnap.raw)
                if uid <= 0 {
                    uid = Int(state.owningUser) ?? 0
                }
                if uid <= 0 { return }
                do {
                    let fetched = try await client.fetchUsageEvents(
                        sessionToken: jobToken,
                        startMs: window.startMs,
                        endMs: window.endMs,
                        teamId: teamId,
                        userId: uid,
                        stopAtMs: window.stopAtMs
                    )
                    let minTs = min(cycleStart, nowMs - Int64(UsageEvents.retentionDays) * 86_400 * 1000)
                    CloudUsageCache.shared.recordEvents(
                        accountId: jobId,
                        teamScope: false,
                        events: fetched.events,
                        userId: uid,
                        minTimestampMs: minTs
                    )
                } catch {
                    AppLog.log("Gork Build 使用明细采集失败(\(jobId)): \(error.localizedDescription)")
                }
            }
            await task.value
        }
    }

    /// 手动触发（或打开明细窗口时）刷新豆包使用明细，并按需同步到云端。
    func refreshDoubaoUsageNow(force: Bool = false) async {
        await refreshCollectorLease()
        guard shouldCollectDetails else {
            if config.syncEnabled { _ = await reconcileAccounts() }
            return
        }
        let accounts = config.doubaoAccounts.filter { !$0.token.trimmingCharacters(in: .whitespaces).isEmpty }
        let due = accounts.filter {
            !doubaoDetailsInFlight.contains($0.id)
                && (force || Self.doubaoDetailsAllowed(doubaoDetailsNextFetch[$0.id]))
        }
        guard !due.isEmpty else {
            if config.syncEnabled { _ = await reconcileAccounts() }
            return
        }
        await fetchDoubaoDetails(due)
        if config.syncEnabled { _ = await reconcileAccounts() }
    }

    /// 独立的豆包明细后台轮询：每 40 秒检查一次到期账号，成功/失败后 5 分钟再试。
    private func collectDueDoubaoDetails() async {
        guard shouldCollectDetails else { return }
        let due = config.doubaoAccounts.filter {
            !$0.token.trimmingCharacters(in: .whitespaces).isEmpty
                && !doubaoDetailsInFlight.contains($0.id)
                && Self.doubaoDetailsAllowed(doubaoDetailsNextFetch[$0.id])
        }
        guard !due.isEmpty else { return }
        await fetchDoubaoDetails(due)
        if config.syncEnabled { enqueueReconcile(refresh: false) }
    }

    private func fetchDoubaoDetails(_ accounts: [Account]) async {
        guard !accounts.isEmpty else { return }
        let ids = Set(accounts.map(\.id))
        doubaoDetailsInFlight.formUnion(ids)
        defer { doubaoDetailsInFlight.subtract(ids) }
        let client = doubaoClient
        for acc in accounts {
            doubaoDetailsNextFetch[acc.id] = Date().addingTimeInterval(Self.doubaoDetailsInterval)
            let result = await client.fetchUsageDetails(
                cookie: acc.token,
                accountId: acc.id,
                label: acc.displayLabel,
                timeout: 20,
                incrementalSinceMs: CloudUsageCache.shared.doubaoWatermark(accountId: acc.id)
            )
            doubaoDetailsNextFetch[acc.id] = Date().addingTimeInterval(Self.doubaoDetailsInterval)
            if let err = result.error {
                AppLog.log("豆包使用明细同步失败（\(acc.id)）: \(err)")
            }
        }
    }

    private static func nextDoubaoFetch(_ refreshMinutes: Int) -> Date {
        let seconds = max(DoubaoCredentials.maxFetchIntervalSeconds, TimeInterval(max(1, refreshMinutes) * 60))
        return Date().addingTimeInterval(seconds)
    }

    private static func doubaoDetailsAllowed(_ next: Date?) -> Bool {
        guard let next else { return true }
        return Date() >= next
    }

    private static func doubaoFetchAllowed(_ next: Date?) -> Bool {
        guard let next else { return true }
        return Date() >= next
    }

    private func applyDoubaoOutcome(_ o: Outcome) {
        if let snap = o.snap {
            doubaoUsage = snap
            doubaoError = nil
        } else if let err = o.error {
            doubaoUsage = nil
            doubaoError = err
        }
        doubaoUpdatedAt = o.stamp
    }

    private func applyDoubaoOutcomeToConfig(
        _ live: inout AppConfig,
        index: Int,
        outcome: Outcome,
        notices: inout [(String, String)]
    ) {
        let id = live.accounts[index].id
        if let snap = outcome.snap {
            live.applySnapshot(
                to: id,
                membershipType: snap.membershipType,
                remaining: snap.remainingPercent,
                availablePoints: outcome.availablePoints,
                quotaDetails: outcome.quotaDetails,
                error: "",
                updatedAt: outcome.stamp
            )
            live.accounts[index].authErrorNotified = false
            var account = live.accounts[index]
            // 豆包拿不到周期起止时间，本期对它关闭「耗尽风险」预警。
            let found = AlertLogic.evaluate(config: live, account: &account, snapshot: snap, exhaustionRisk: false)
            live.accounts[index] = account
            for n in found { notices.append((n.title, n.body)) }
        } else if let err = outcome.error {
            live.applySnapshot(to: id, error: err, updatedAt: outcome.stamp)
            if outcome.authError, !live.accounts[index].authErrorNotified {
                live.accounts[index].authErrorNotified = true
                if live.notifyEnabled {
                    notices.append(("豆包登录已失效", "账号「\(live.accounts[index].displayLabel)」：\(err)"))
                }
            }
        }
    }

    /// 从 `/chat` SSR 的豆包真实 user_id 解析跨设备稳定账号 ID；网络失败或取不到时返回 nil。
    func resolveDoubaoCanonicalId(cookie: String) async -> String? {
        guard let identity = try? await doubaoClient.fetchAccountIdentity(cookie: cookie, timeout: 12) else { return nil }
        let userId = identity.userId.trimmingCharacters(in: .whitespaces)
        guard !userId.isEmpty else { return nil }
        let id = DoubaoCredentials.accountId(userId: userId)
        return DoubaoCredentials.isValidAccountId(id) ? id : nil
    }

    /// 设置页添加/重新登录豆包账号后落盘，并立即刷新浮窗状态。
    @discardableResult
    func saveDoubaoAccount(cookie: String, existingId: String? = nil, membershipType: String? = nil, canonicalId: String? = nil) -> String {
        var cfg = config
        do {
            _ = try cfg.upsertDoubaoAccount(cookie: cookie, membershipType: membershipType, existingId: existingId, canonicalId: canonicalId)
        } catch {
            return error.localizedDescription
        }
        doubaoUsage = nil
        doubaoError = nil
        doubaoUpdatedAt = nil
        doubaoNextRefreshAt = nil
        doubaoNameTried.removeAll()
        if let existingId { doubaoDetailsNextFetch.removeValue(forKey: existingId) }
        doubaoDetailsNextFetch.removeAll()
        applyConfig(cfg, refresh: true)
        refreshDoubaoIdentity(accountId: cfg.activeDoubaoAccountId, force: true)
        return ""
    }

    /// 豆包账号真实用户名/头像来自 `/chat` 页面的 SSR 数据：登录后或账号还缺名字、头像时补一次。
    func refreshDoubaoIdentity(accountId: String? = nil, force: Bool = false) {
        let targetId = (accountId ?? config.activeDoubaoAccountId).trimmingCharacters(in: .whitespaces)
        guard let idx = config.accounts.firstIndex(where: { $0.id == targetId && $0.isDoubao }) else { return }
        if !force && doubaoNameTried.contains(targetId) { return }
        let known = config.accounts[idx]
        let hasName = !known.label.trimmingCharacters(in: .whitespaces).isEmpty
        if !force && hasName && !known.avatarURL.isEmpty { return }
        doubaoNameTried.insert(targetId)
        let token = known.token
        guard !token.isEmpty, !known.tokenDecryptFailed else { return }
        Task { @MainActor in
            let identity = (try? await self.doubaoClient.fetchAccountIdentity(cookie: token, timeout: 20))
                ?? DoubaoIdentity()
            let name = identity.name.trimmingCharacters(in: .whitespaces)
            let avatar = Account.sanitizeAvatarURL(identity.avatarURL)
            guard !name.isEmpty || !avatar.isEmpty else { return }
            guard let current = self.config.accounts.first(where: { $0.id == targetId }) else { return }
            let nameChanged = !name.isEmpty && current.label.trimmingCharacters(in: .whitespaces) != name
            let avatarChanged = !avatar.isEmpty && current.avatarURL != avatar
            guard nameChanged || avatarChanged else { return }
            let cfg = ConfigStore.update(from: self.settingsDirectory) { live in
                guard let i = live.accounts.firstIndex(where: { $0.id == targetId && $0.isDoubao }) else { return }
                if nameChanged { live.accounts[i].label = name }
                if avatarChanged { live.accounts[i].avatarURL = avatar }
            }
            self.config = cfg
            self.objectWillChange.send()
        }
    }

    /// 浮窗失效状态下的「一键重新登录」：直接开内嵌登录窗口，成功后原地换 Cookie 并刷新。
    func reloginActiveDoubao() {
        guard !doubaoLoginBusy, let account = config.activeDoubaoAccount else { return }
        doubaoLoginBusy = true
        Task { @MainActor in
            defer { doubaoLoginBusy = false }
            let cookie = await DoubaoLoginController.shared.run(accountId: account.id)
            guard let cookie, !cookie.isEmpty else { return }
            let canonicalId = await resolveDoubaoCanonicalId(cookie: cookie)
            let message = saveDoubaoAccount(cookie: cookie, existingId: account.id, canonicalId: canonicalId)
            if !message.isEmpty {
                doubaoError = message
            } else {
                requestRefresh()
            }
        }
    }

    /// 在系统浏览器打开豆包订阅页（网页侧栏有「豆包订阅」入口）。
    func openDoubaoSubscription() {
        if let url = URL(string: DoubaoCredentials.loginURL) {
            NSWorkspace.shared.open(url)
        }
    }

    private func applyActiveOutcome(_ o: Outcome, generation: Int) {
        guard o.provider != AccountProvider.doubao else { return }
        // 非当前账号的结果也留一份快照，菜单栏固定展示时才有数可显示。
        if generation == refreshGeneration, let snap = o.snap {
            usageByAccount[o.id] = snap
        }
        guard RefreshGeneration.shouldApply(
            outcomeId: o.id,
            activeId: config.activeAccountId,
            outcomeGeneration: generation,
            currentGeneration: refreshGeneration
        ) else { return }
        if let snap = o.snap {
            usage = snap
            errorMessage = nil
            updatedAt = o.stamp
        } else if let err = o.error {
            usage = nil
            errorMessage = err
            updatedAt = o.stamp
        }
        reloadHistory()
    }

    private struct RefreshTarget: Sendable {
        var id: String
        var token: String
        /// 首选凭证失败（401）时的备用凭证：网页会话失效就退回 session token，反之亦然。
        var fallbackToken: String = ""
        var provider: String
        var decryptFailed: Bool
        var includeDoubaoUsage: Bool = false
        var doubaoSinceMs: Int64 = 0
        var label: String = ""
    }

    private struct Outcome: @unchecked Sendable {
        var id: String
        var provider: String
        var snap: UsageSnapshot?
        var error: String?
        var authError: Bool
        var stamp: String
        var availablePoints: Double? = nil
        var quotaDetails: [DoubaoQuotaDetail]? = nil
        var doubaoUsageAttempted: Bool = false
        var doubaoUsageFetched: Int = 0
        var doubaoUsageStored: Int = 0
        var doubaoUsageError: String? = nil
        var doubaoUsageAuthError: Bool = false
    }

    nonisolated private static func fetchOne(client: CursorClient, doubaoClient: DoubaoClient, account: RefreshTarget) async -> Outcome {
        let stamp = AccountSync.nowIso()
        if account.decryptFailed {
            return Outcome(id: account.id, provider: account.provider, snap: nil, error: TokenProtector.decryptFailedMessage, authError: false, stamp: stamp)
        }
        if account.token.trimmingCharacters(in: .whitespaces).isEmpty {
            let message = account.provider == AccountProvider.doubao ? "未配置豆包 Cookie，请重新登录" : "未配置 Token，请打开设置粘贴"
            return Outcome(id: account.id, provider: account.provider, snap: nil, error: message, authError: false, stamp: stamp)
        }
        if account.provider == AccountProvider.doubao {
            do {
                let snap = try await doubaoClient.fetchQuota(cookie: account.token, timeout: 20)
                var availablePoints: Double? = nil
                var quotaDetails: [DoubaoQuotaDetail]? = nil
                do {
                    let balance = try await doubaoClient.fetchAvailablePoints(cookie: account.token, timeout: 20)
                    availablePoints = balance.points
                    quotaDetails = balance.quotaDetails
                } catch let err as CursorAPIError {
                    AppLog.log("豆包可用积分获取失败（\(account.id)）: \(err.message)")
                } catch {
                    AppLog.log("豆包可用积分获取失败（\(account.id)）: \(error.localizedDescription)")
                }
                var fetched = 0
                var stored = 0
                var detailError: String? = nil
                var detailAuthError = false
                if account.includeDoubaoUsage {
                    let detail = await doubaoClient.fetchUsageDetails(
                        cookie: account.token,
                        accountId: account.id,
                        label: account.label,
                        timeout: 20,
                        incrementalSinceMs: account.doubaoSinceMs
                    )
                    fetched = detail.fetched
                    stored = detail.stored
                    detailError = detail.error
                    detailAuthError = detail.authError
                    if let detailError {
                        AppLog.log("豆包使用明细同步失败（\(account.id)）: \(detailError)")
                    }
                }
                return Outcome(
                    id: account.id,
                    provider: account.provider,
                    snap: snap,
                    error: nil,
                    authError: false,
                    stamp: stamp,
                    availablePoints: availablePoints,
                    quotaDetails: quotaDetails,
                    doubaoUsageAttempted: account.includeDoubaoUsage,
                    doubaoUsageFetched: fetched,
                    doubaoUsageStored: stored,
                    doubaoUsageError: detailError,
                    doubaoUsageAuthError: detailAuthError
                )
            } catch let err as CursorAPIError {
                return Outcome(id: account.id, provider: account.provider, snap: nil, error: err.message, authError: err.isAuthError, stamp: stamp)
            } catch {
                return Outcome(id: account.id, provider: account.provider, snap: nil, error: "刷新失败：\(error.localizedDescription)", authError: false, stamp: stamp)
            }
        }
        var candidates = [account.token]
        if !account.fallbackToken.isEmpty, account.fallbackToken != account.token {
            candidates.append(account.fallbackToken)
        }
        var lastError = CursorAPIError("刷新失败")
        for candidate in candidates {
            do {
                let snap = try await client.fetchUsageSummary(sessionToken: candidate, timeout: 20)
                return Outcome(id: account.id, provider: account.provider, snap: snap, error: nil, authError: false, stamp: stamp)
            } catch let err as CursorAPIError {
                lastError = err
                if !err.isAuthError { break }
            } catch {
                return Outcome(id: account.id, provider: account.provider, snap: nil, error: "刷新失败：\(error.localizedDescription)", authError: false, stamp: stamp)
            }
        }
        return Outcome(id: account.id, provider: account.provider, snap: nil, error: lastError.message, authError: lastError.isAuthError, stamp: stamp)
    }

    func notify(_ title: String, _ body: String) {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        let req = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
        UNUserNotificationCenter.current().add(req)
    }
}

enum ColorModeAppearance {
    static func apply(_ mode: String) {
        let appearance = nsAppearance(mode)
        if NSApp.appearance !== appearance {
            NSApp.appearance = appearance
        }
    }

    static func nsAppearance(_ mode: String) -> NSAppearance? {
        switch AppConfig.normalizeColorMode(mode) {
        case "light": return NSAppearance(named: .aqua)
        case "dark": return NSAppearance(named: .darkAqua)
        default: return nil
        }
    }

    static func colorScheme(_ mode: String) -> ColorScheme? {
        switch AppConfig.normalizeColorMode(mode) {
        case "light": return .light
        case "dark": return .dark
        default: return nil
        }
    }

    static func apply(to window: NSWindow?, mode: String) {
        window?.appearance = nsAppearance(mode)
        // 外观切换后主动触发一次重绘，避免窗口底色/自绘按钮停在旧主题。
        window?.contentView?.needsDisplay = true
    }
}
