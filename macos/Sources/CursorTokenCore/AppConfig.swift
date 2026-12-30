import Foundation
#if canImport(Darwin)
import Darwin
#endif

public enum AppPaths {
    public static let appSupportName = "CursorRemain"
    public static let legacyAppSupportName = "CursorTokenTray"
    public static let displayName = "余量计 Remain"
    public static let settingsTitle = "余量计设置"
    public static let launchLabel = "com.harker.cursortokentray"

    public static func supportDirectory(home: URL? = nil, name: String) -> URL {
        #if os(macOS)
        let base = home ?? FileManager.default.homeDirectoryForCurrentUser
        return base.appendingPathComponent("Library/Application Support/\(name)", isDirectory: true)
        #elseif os(Windows)
        if let appdata = ProcessInfo.processInfo.environment["APPDATA"], !appdata.isEmpty {
            return URL(fileURLWithPath: appdata, isDirectory: true).appendingPathComponent(name, isDirectory: true)
        }
        let base = home ?? FileManager.default.homeDirectoryForCurrentUser
        return base.appendingPathComponent("AppData/Roaming/\(name)", isDirectory: true)
        #else
        let base = home ?? FileManager.default.homeDirectoryForCurrentUser
        return base.appendingPathComponent(".config/\(name)", isDirectory: true)
        #endif
    }

    public static func configDirectory(home: URL? = nil) -> URL {
        supportDirectory(home: home, name: appSupportName)
    }

    @discardableResult
    public static func prepareDefaultDirectory(home: URL? = nil) -> URL {
        let dest = configDirectory(home: home)
        _ = tryMigrateLegacyDirectory(from: legacyConfigDirectory(home: home), to: dest)
        return dest
    }

    public static func legacyConfigDirectory(home: URL? = nil) -> URL {
        supportDirectory(home: home, name: legacyAppSupportName)
    }

    /// Move or copy an old CursorTokenTray config folder into CursorRemain.
    /// If dest already has config.json it wins.
    @discardableResult
    public static func tryMigrateLegacyDirectory(from source: URL, to dest: URL) -> Bool {
        let fm = FileManager.default
        let destConfig = dest.appendingPathComponent("config.json")
        if fm.fileExists(atPath: destConfig.path) { return false }
        if !fm.fileExists(atPath: source.path) { return false }
        if source.standardizedFileURL.path == dest.standardizedFileURL.path { return false }
        do {
            if !fm.fileExists(atPath: dest.path) {
                try fm.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
                do {
                    try fm.moveItem(at: source, to: dest)
                    return true
                } catch {
                    try fm.createDirectory(at: dest, withIntermediateDirectories: true)
                    try copyDirectory(from: source, to: dest)
                    return fm.fileExists(atPath: destConfig.path)
                }
            }
            try copyDirectory(from: source, to: dest)
            return fm.fileExists(atPath: destConfig.path)
        } catch {
            return false
        }
    }

    static func copyDirectory(from source: URL, to dest: URL) throws {
        let fm = FileManager.default
        try fm.createDirectory(at: dest, withIntermediateDirectories: true)
        guard let items = try? fm.contentsOfDirectory(at: source, includingPropertiesForKeys: nil) else { return }
        for item in items {
            let target = dest.appendingPathComponent(item.lastPathComponent)
            var isDir: ObjCBool = false
            if fm.fileExists(atPath: item.path, isDirectory: &isDir), isDir.boolValue {
                try copyDirectory(from: item, to: target)
            } else if !fm.fileExists(atPath: target.path) {
                try fm.copyItem(at: item, to: target)
            }
        }
    }

    public static func configPath(in directory: URL? = nil) -> URL {
        (directory ?? configDirectory()).appendingPathComponent("config.json")
    }

    public static func historyPath(accountId: String?, in directory: URL? = nil) -> URL {
        let root = directory ?? configDirectory()
        let aid = (accountId ?? "").trimmingCharacters(in: .whitespaces)
        if aid.isEmpty {
            return root.appendingPathComponent("usage_history.jsonl")
        }
        return root.appendingPathComponent("usage_history.\(Token.safeAccountId(aid)).jsonl")
    }

    public static func doubaoUsagePath(accountId: String?, in directory: URL? = nil) -> URL {
        let root = directory ?? configDirectory()
        var aid = Token.safeAccountId((accountId ?? "").trimmingCharacters(in: .whitespaces))
        if aid.isEmpty { aid = "account" }
        return root.appendingPathComponent("doubao_usage.\(aid).json")
    }

    public static func usageEventsPath(accountId: String?, teamScope: Bool, in directory: URL? = nil) -> URL {
        let root = directory ?? configDirectory()
        var aid = Token.safeAccountId((accountId ?? "").trimmingCharacters(in: .whitespaces))
        if aid.isEmpty { aid = "account" }
        let name = teamScope ? "usage_events.\(aid).team.jsonl" : "usage_events.\(aid).jsonl"
        return root.appendingPathComponent(name)
    }

    public static func logPath() -> URL {
        #if os(macOS)
        return FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Logs/CursorRemain.log")
        #else
        return configDirectory().appendingPathComponent("CursorRemain.log")
        #endif
    }

    public static func ensureDirectory(_ url: URL) {
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }
}

public enum AccountProvider {
    public static let cursor = "cursor"
    public static let doubao = "doubao"
    public static func sanitize(_ raw: String) -> String {
        RustCore.string("sanitize_provider", ["input": raw])
    }
}

public struct Account: Equatable, Sendable, Codable {
    public var id: String
    /// `cursor`（默认）或 `doubao`。旧配置没有该键时按 cursor 处理。
    public var provider: String
    public var label: String
    public var email: String
    public var password: String
    public var passwordDecryptFailed: Bool
    public var storedPassword: String
    public var token: String
    public var membershipType: String
    public var accountKind: String
    public var tempStartAt: String
    public var tempValidDays: Int
    public var tempValidHours: Int
    public var lastRemaining: Double?
    /// 豆包「可用额度」的真实剩余积分（quota_balance/detail 的 total_remaining_amount）。
    public var availablePoints: Double?
    /// 豆包「可用额度」页里未到期的积分来源明细（活动赠送/会员额度等）。
    public var quotaDetails: [DoubaoQuotaDetail]
    public var lastError: String
    public var updatedAt: String
    public var usageUpdatedAt: String
    public var syncUpdatedAt: String
    public var labelUpdatedAt: String
    public var alertNotifiedLevels: [Int]
    public var authErrorNotified: Bool
    public var exhaustionNotified: Bool
    public var lowQuotaNotified: Bool
    public var tokenDecryptFailed: Bool
    public var storedToken: String
    /// 拉额度/明细用的网页会话（cursor.com Cookie 里的 WorkosCursorSessionToken）。
    /// 与 `token`（写回客户端用的 session）分开存：客户端重新登录会轮换 session，网页会话还能继续查明细。
    public var webToken: String
    /// 最近一次刷新被判定为 token 失效（401），界面要显式提示，而不是继续显示上次的百分比。
    public var authFailed: Bool
    public var actualCny: Double
    public var channel: String
    public var billingCycleStart: String
    public var billingCycleEnd: String
    public var reportStartDate: String
    public var reportEndDate: String
    /// 豆包账号的真实头像地址（登录/刷新时从网页 SSR 取），Gork Build 账号留空。
    public var avatarURL: String
    /// 该账号在 Gork Build 客户端里的完整登录态快照（cursorAuth/* 原始键值 JSON）。
    /// 只存本机、加密落盘，不参与云同步；切换 Gork Build 账号时整份替换，避免残留上一个账号的登录字段。
    public var authSnapshot: String

    public init(
        id: String = "",
        label: String = "",
        email: String = "",
        password: String = "",
        passwordDecryptFailed: Bool = false,
        storedPassword: String = "",
        token: String = "",
        membershipType: String = "",
        accountKind: String = AccountValidity.longTerm,
        tempStartAt: String = "",
        tempValidDays: Int = 0,
        tempValidHours: Int = 0,
        lastRemaining: Double? = nil,
        availablePoints: Double? = nil,
        quotaDetails: [DoubaoQuotaDetail] = [],
        lastError: String = "",
        updatedAt: String = "",
        usageUpdatedAt: String = "",
        syncUpdatedAt: String = "",
        labelUpdatedAt: String = "",
        alertNotifiedLevels: [Int] = [],
        authErrorNotified: Bool = false,
        exhaustionNotified: Bool = false,
        lowQuotaNotified: Bool = false,
        tokenDecryptFailed: Bool = false,
        storedToken: String = "",
        webToken: String = "",
        authFailed: Bool = false,
        actualCny: Double = 0,
        channel: String = "",
        billingCycleStart: String = "",
        billingCycleEnd: String = "",
        reportStartDate: String = "",
        reportEndDate: String = "",
        avatarURL: String = "",
        provider: String = AccountProvider.cursor,
        authSnapshot: String = ""
    ) {
        self.id = id
        self.provider = AccountProvider.sanitize(provider)
        self.label = label
        self.email = CursorPasswordLogin.sanitizeEmail(email)
        self.password = password
        self.passwordDecryptFailed = passwordDecryptFailed
        self.storedPassword = storedPassword
        self.token = token
        self.membershipType = membershipType
        self.accountKind = AccountValidity.sanitizeKind(accountKind)
        self.tempStartAt = tempStartAt
        self.tempValidDays = AccountValidity.clampDays(tempValidDays)
        self.tempValidHours = AccountValidity.clampHours(tempValidHours)
        self.lastRemaining = lastRemaining
        self.availablePoints = availablePoints
        self.quotaDetails = quotaDetails
        self.lastError = lastError
        self.updatedAt = updatedAt
        self.usageUpdatedAt = usageUpdatedAt.trimmingCharacters(in: .whitespaces)
        self.syncUpdatedAt = syncUpdatedAt
        self.labelUpdatedAt = labelUpdatedAt
        self.alertNotifiedLevels = alertNotifiedLevels
        self.authErrorNotified = authErrorNotified
        self.exhaustionNotified = exhaustionNotified
        self.lowQuotaNotified = lowQuotaNotified
        self.tokenDecryptFailed = tokenDecryptFailed
        self.storedToken = storedToken
        self.webToken = webToken.trimmingCharacters(in: .whitespacesAndNewlines)
        self.authFailed = authFailed
        self.actualCny = UsageEvents.clampActualCny(actualCny)
        self.channel = UsageEvents.sanitizeChannel(channel)
        self.billingCycleStart = billingCycleStart.trimmingCharacters(in: .whitespaces)
        self.billingCycleEnd = billingCycleEnd.trimmingCharacters(in: .whitespaces)
        self.reportStartDate = UsageEvents.sanitizeReportDate(reportStartDate)
        self.reportEndDate = UsageEvents.sanitizeReportDate(reportEndDate)
        self.avatarURL = Account.sanitizeAvatarURL(avatarURL)
        self.authSnapshot = authSnapshot
    }

    /// 头像只接受 http(s) 绝对地址，其他字符串一律清掉。
    public static func sanitizeAvatarURL(_ raw: String) -> String {
        let url = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard url.lowercased().hasPrefix("https://") || url.lowercased().hasPrefix("http://") else {
            return ""
        }
        return url
    }

    public var displayLabel: String {
        let label = self.label.trimmingCharacters(in: .whitespaces)
        if !label.isEmpty { return label }
        let mail = email.trimmingCharacters(in: .whitespaces)
        if !mail.isEmpty { return mail }
        let memb = membershipType.trimmingCharacters(in: .whitespaces)
        if !memb.isEmpty { return memb }
        let aid = id.trimmingCharacters(in: .whitespaces)
        if isDoubao { return "豆包账号" }
        if aid.hasPrefix("tok_") { return "未命名账号" }
        if aid.count > 14 { return String(aid.prefix(12)) + "…" }
        return aid.isEmpty ? "未命名账号" : aid
    }

    public var isDoubao: Bool { provider == AccountProvider.doubao }
    public var isCursor: Bool { !isDoubao }

    /// 豆包账号不参与「临时账号」和「实付金额」这类 Cursor 专属设置。
    public var isTemporary: Bool { isCursor && AccountValidity.isTemporary(self) }

    public func caption(isActive: Bool) -> String {
        var parts = [displayLabel]
        let memb = membershipType.trimmingCharacters(in: .whitespaces)
        if !memb.isEmpty, memb.lowercased() != displayLabel.lowercased() {
            parts.append(memb)
        }
        if isTemporary {
            parts.append("临时")
        }
        if let remaining = lastRemaining {
            parts.append(String(format: "剩余 %.0f%%", remaining))
        }
        let err = lastError.trimmingCharacters(in: .whitespaces)
        if authFailed {
            parts.append("Token 失效")
        } else if !err.isEmpty, lastRemaining == nil {
            parts.append("已失效")
        }
        var text = parts.joined(separator: " · ")
        if isActive { text += "  (当前)" }
        return text
    }
}

public struct AppConfig: Equatable, Sendable {
    public var sessionToken: String
    public var accounts: [Account]
    public var activeAccountId: String
    public var activeAccountUpdatedAt: String
    /// 浮窗展示哪个豆包账号。不属于 Gork Build 会话，也不参与云同步。
    public var activeDoubaoAccountId: String
    public var settingsFieldUpdatedAt: [String: String]
    public var refreshIntervalMinutes: Int
    public var lowQuotaThreshold: Int
    public var alertThresholds: [Int]
    public var notifyEnabled: Bool
    public var notifyExhaustionRisk: Bool
    public var autostartEnabled: Bool
    public var autoUpdateEnabled: Bool
    public var updateLastCheckAt: String
    public var updateLastError: String
    public var updateInstalledSha: String
    public var updateInstalledAssetId: Int64
    public var trayDisplayMode: String
    /// `system`, `light`, or `dark`. Local to this machine; not part of cloud sync.
    public var colorMode: String
    public var monthlyPlanUsd: Double
    public var actualCny: Double
    public var usdCnyRate: Double
    public var lowQuotaNotified: Bool
    public var authErrorNotified: Bool
    public var alertNotifiedLevels: [Int]
    public var exhaustionNotified: Bool
    public var syncEnabled: Bool
    /// `server` stores accounts and usage on the sync server. `envelope` keeps the encrypted blob.
    public var syncStorage: String = ""
    public var syncSecret: String
    public var syncDeviceId: String
    public var syncLastAt: String
    public var syncLastError: String
    public var syncSecretDecryptFailed: Bool
    public var storedSyncSecret: String
    public var cloudEmail: String
    public var cloudAccessToken: String
    public var cloudRefreshToken: String
    public var cloudRevision: Int
    public var cloudAccessDecryptFailed: Bool
    public var cloudRefreshDecryptFailed: Bool
    public var storedCloudAccessToken: String
    public var storedCloudRefreshToken: String
    public var deletedAccounts: [DeletedAccount]
    /// True when config.json existed but could not be parsed. Save will not clobber it unless the user adds an account.
    public var loadError: Bool
    public var decryptError: Bool
    public var storedSessionToken: String
    /// 菜单栏图标固定展示的账号；空表示跟随当前账号。与 Windows 的 tray_account_id 一致，只存本机、不参与云同步。
    public var trayAccountId: String = ""
    /// 悬浮额度条：贴屏幕左/右侧的常驻额度条，点击展开与菜单栏相同的浮窗。只存本机、不参与云同步。
    public var floatingBarEnabled: Bool = true
    /// `left` or `right`。只存本机、不参与云同步。
    public var floatingBarSide: String = "right"
    /// 悬浮额度条不透明度（0.2...1.0，步进 0.05）。只存本机、不参与云同步。
    public var floatingBarOpacity: Double = 1.0
    /// 悬浮额度条进度口径：`quota`（剩余额度）或 `count`（今日已用次数 ÷ 每日目标次数）。只存本机。
    public var floatingBarMetric: String = "quota"
    public var floatingBarCursorDailyTarget: Int = 20
    public var floatingBarDoubaoDailyTarget: Int = 20
    /// 每天定时通过官方豆包桌面客户端活动页完成签到。只存本机、不参与云同步。
    public var doubaoCheckinEnabled: Bool = false
    /// 本地时间 HH:mm；默认 09:00。
    public var doubaoCheckinTime: String = AppConfig.doubaoCheckinDefaultTime
    /// 上一次尝试签到的本地日期 yyyy-MM-dd，用于每天只自动执行一轮。
    public var doubaoCheckinLastAttemptDate: String = ""
    /// 当天已尝试次数，失败后隔一段时间重试，最多 3 次。
    public var doubaoCheckinAttempts: Int = 0
    /// success / already / failed / 空。
    public var doubaoCheckinLastResult: String = ""
    public var doubaoCheckinLastMessage: String = ""
    /// 上次尝试的本地时间戳（ISO 8601）。
    public var doubaoCheckinLastAt: String = ""

    public static let displayModes: Set<String> = ["ring", "number", "dot"]
    public static let colorModes: Set<String> = ["system", "light", "dark"]
    public static let floatingBarSides: Set<String> = ["left", "right"]
    public static let floatingBarMetrics: Set<String> = ["quota", "count"]
    public static let floatingBarOpacityRange: ClosedRange<Double> = 0.2...1.0
    public static let floatingBarDailyTargetRange: ClosedRange<Int> = 1...999
    public static let floatingBarDefaultDailyTarget = 20
    public static let doubaoCheckinDefaultTime = "09:00"

    /// 接受 9:00 / 09:00 之类的输入，统一为 HH:mm；无效输入回退到默认 09:00。
    public static func normalizeDoubaoCheckinTime(_ raw: String) -> String {
        guard let parts = parseDoubaoCheckinTime(raw) else { return doubaoCheckinDefaultTime }
        return String(format: "%02d:%02d", parts.hour, parts.minute)
    }

    public static func parseDoubaoCheckinTime(_ raw: String) -> (hour: Int, minute: Int)? {
        let text = raw.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "：", with: ":")
        let parts = text.split(separator: ":", omittingEmptySubsequences: false)
        guard parts.count == 2,
              let h = Int(parts[0].trimmingCharacters(in: .whitespaces)),
              let m = Int(parts[1].trimmingCharacters(in: .whitespaces)),
              (0...23).contains(h), (0...59).contains(m) else { return nil }
        return (h, m)
    }

    public static func normalizeColorMode(_ raw: String) -> String {
        RustCore.string("normalize_appearance", ["input": raw])
    }

    public static func normalizeFloatingBarSide(_ raw: String) -> String {
        let side = raw.trimmingCharacters(in: .whitespaces).lowercased()
        return floatingBarSides.contains(side) ? side : "right"
    }

    public static func normalizeFloatingBarOpacity(_ raw: Double) -> Double {
        guard raw.isFinite else { return 1.0 }
        let clamped = min(floatingBarOpacityRange.upperBound, max(floatingBarOpacityRange.lowerBound, raw))
        return (clamped * 20).rounded() / 20
    }

    public static func normalizeFloatingBarMetric(_ raw: String) -> String {
        let metric = raw.trimmingCharacters(in: .whitespaces).lowercased()
        return floatingBarMetrics.contains(metric) ? metric : "quota"
    }

    public static func normalizeFloatingBarDailyTarget(_ raw: Int) -> Int {
        raw <= 0 ? floatingBarDefaultDailyTarget : min(floatingBarDailyTargetRange.upperBound, max(floatingBarDailyTargetRange.lowerBound, raw))
    }

    public static let `default` = AppConfig(
        sessionToken: "",
        accounts: [],
        activeAccountId: "",
        activeAccountUpdatedAt: "",
        activeDoubaoAccountId: "",
        settingsFieldUpdatedAt: [:],
        refreshIntervalMinutes: 10,
        lowQuotaThreshold: 20,
        alertThresholds: [50, 20, 5],
        notifyEnabled: true,
        notifyExhaustionRisk: true,
        autostartEnabled: true,
        autoUpdateEnabled: true,
        updateLastCheckAt: "",
        updateLastError: "",
        updateInstalledSha: "",
        updateInstalledAssetId: 0,
        trayDisplayMode: "ring",
        colorMode: "system",
        monthlyPlanUsd: 0,
        actualCny: 0,
        usdCnyRate: UsageEvents.defaultUsdCnyRate,
        lowQuotaNotified: false,
        authErrorNotified: false,
        alertNotifiedLevels: [],
        exhaustionNotified: false,
        syncEnabled: false,
        syncSecret: "",
        syncDeviceId: "",
        syncLastAt: "",
        syncLastError: "",
        syncSecretDecryptFailed: false,
        storedSyncSecret: "",
        cloudEmail: "",
        cloudAccessToken: "",
        cloudRefreshToken: "",
        cloudRevision: 0,
        cloudAccessDecryptFailed: false,
        cloudRefreshDecryptFailed: false,
        storedCloudAccessToken: "",
        storedCloudRefreshToken: "",
        deletedAccounts: [],
        loadError: false,
        decryptError: false,
        storedSessionToken: ""
    )

    public var cloudLoggedIn: Bool {
        !cloudAccessToken.trimmingCharacters(in: .whitespaces).isEmpty
            || !cloudRefreshToken.trimmingCharacters(in: .whitespaces).isEmpty
    }

    public var activeAccount: Account? {
        if let found = cursorAccounts.first(where: { $0.id == activeAccountId }) { return found }
        return cursorAccounts.first
    }

    /// 菜单栏图标/浮窗展示哪个账号：固定展示优先，没指定就跟随当前账号（同 Windows 的 DisplayAccount）。
    public var displayAccount: Account? {
        if !trayAccountId.isEmpty, let pinned = cursorAccounts.first(where: { $0.id == trayAccountId }) {
            return pinned
        }
        return activeAccount
    }

    /// 设置菜单栏固定展示的账号；传空串表示恢复「跟随当前账号」。返回是否有变化。
    @discardableResult
    public mutating func setTrayAccount(_ id: String) -> Bool {
        let trimmed = id.trimmingCharacters(in: .whitespaces)
        let target = cursorAccounts.contains(where: { $0.id == trimmed }) ? trimmed : ""
        if trayAccountId == target { return false }
        trayAccountId = target
        return true
    }

    /// 「当前账号」永远是 Gork Build 账号：菜单栏圆环、告警和历史只认它。
    public var cursorAccounts: [Account] {
        accounts.filter(\.isCursor)
    }

    public var doubaoAccounts: [Account] {
        accounts.filter(\.isDoubao)
    }

    public var activeDoubaoAccount: Account? {
        if let found = doubaoAccounts.first(where: { $0.id == activeDoubaoAccountId }) { return found }
        return doubaoAccounts.first
    }

    /// 至少有一个账号（Cursor 或豆包）就不要再弹出设置页。
    public var hasAnyAccount: Bool { !accounts.isEmpty }

    public func spendSettings(membership: String? = nil) -> CnySpendSettings {
        CnySpendSettings(
            monthlyPlanUsd: monthlyPlanUsd,
            usdCnyRate: usdCnyRate,
            membershipType: membership ?? activeAccount?.membershipType ?? "",
            actualCny: activeAccount?.actualCny ?? actualCny
        )
    }

    public mutating func setActualCny(_ accountId: String, _ amount: Double) -> Bool {
        guard let idx = accounts.firstIndex(where: { $0.id == accountId }) else { return false }
        let clamped = UsageEvents.clampActualCny(amount)
        if accounts[idx].actualCny != clamped {
            accounts[idx].actualCny = clamped
            AccountSync.touchAccount(&accounts[idx])
        } else {
            accounts[idx].actualCny = clamped
        }
        syncLegacyFields()
        return true
    }

    public mutating func setChannel(_ accountId: String, _ channel: String) -> Bool {
        guard let idx = accounts.firstIndex(where: { $0.id == accountId }) else { return false }
        let sanitized = UsageEvents.sanitizeChannel(channel)
        if accounts[idx].channel != sanitized {
            accounts[idx].channel = sanitized
            AccountSync.touchAccount(&accounts[idx])
        } else {
            accounts[idx].channel = sanitized
        }
        return true
    }

    public mutating func setReportRange(_ accountId: String, start: String, end: String) -> Bool {
        guard let idx = accounts.firstIndex(where: { $0.id == accountId }) else { return false }
        let normalized = UsageEvents.normalizeReportRange(start, end)
        accounts[idx].reportStartDate = normalized.start
        accounts[idx].reportEndDate = normalized.end
        return true
    }

    public mutating func upsertAccount(
        token rawToken: String,
        label: String? = nil,
        membershipType: String? = nil,
        remaining: Double? = nil,
        error: String? = nil,
        email: String? = nil,
        password: String? = nil,
        webToken: String? = nil,
        activate: Bool = true
    ) throws -> (Account, Bool) {
        let token = (try? Token.normalize(rawToken)) ?? rawToken.trimmingCharacters(in: .whitespaces)
        if token.isEmpty { throw CursorAPIError("Token 为空") }
        let accountId = Token.accountId(from: token)
        if accountId.isEmpty { throw CursorAPIError("无法从 Token 识别账号") }
        if let idx = accounts.firstIndex(where: { $0.id == accountId && $0.isCursor }) {
            var identityChanged = accounts[idx].token != token
            accounts[idx].token = token
            if let email {
                let newEmail = CursorPasswordLogin.sanitizeEmail(email)
                if accounts[idx].email != newEmail { identityChanged = true }
                accounts[idx].email = newEmail
                if label == nil {
                    let fallback = CursorPasswordLogin.defaultLabel(newEmail, existing: accounts[idx].label)
                    if accounts[idx].label != fallback { identityChanged = true }
                    accounts[idx].label = fallback
                }
            }
            if let password {
                if accounts[idx].password != password { identityChanged = true }
                accounts[idx].password = password
                accounts[idx].passwordDecryptFailed = false
                accounts[idx].storedPassword = ""
            }
            var labelChanged = false
            if let label {
                let newLabel = label.trimmingCharacters(in: .whitespaces)
                if accounts[idx].label != newLabel {
                    identityChanged = true
                    labelChanged = true
                }
                accounts[idx].label = newLabel
            }
            if let webToken {
                let web = webToken.trimmingCharacters(in: .whitespacesAndNewlines)
                if !web.isEmpty { accounts[idx].webToken = web }
            }
            if let membershipType { accounts[idx].membershipType = membershipType.trimmingCharacters(in: .whitespaces) }
            if let remaining {
                accounts[idx].lastRemaining = round2(remaining)
                accounts[idx].lastError = ""
                accounts[idx].authFailed = false
            }
            if let error { accounts[idx].lastError = error }
            if identityChanged || accounts[idx].syncUpdatedAt.trimmingCharacters(in: .whitespaces).isEmpty {
                AccountSync.touchAccount(&accounts[idx])
                AccountSync.forgetDeleted(&self, accountId: accountId)
            }
            if labelChanged { accounts[idx].labelUpdatedAt = accounts[idx].syncUpdatedAt }
            if activate {
                if activeAccountId != accountId { AccountSync.touchActiveAccount(&self) }
                activeAccountId = accountId
            }
            syncLegacyFields()
            return (accounts[idx], false)
        }
        var acc = Account(id: accountId, token: token)
        if let webToken { acc.webToken = webToken }
        if accounts.isEmpty { copyLegacyFlags(into: &acc) }
        if let email {
            acc.email = CursorPasswordLogin.sanitizeEmail(email)
            if label == nil { acc.label = CursorPasswordLogin.defaultLabel(acc.email, existing: acc.label) }
        }
        if let password { acc.password = password }
        let explicitLabel = label != nil
        if let label { acc.label = label.trimmingCharacters(in: .whitespaces) }
        if let membershipType { acc.membershipType = membershipType.trimmingCharacters(in: .whitespaces) }
        if let remaining { acc.lastRemaining = round2(remaining) }
        if let error { acc.lastError = error }
        AccountSync.touchAccount(&acc)
        if explicitLabel { acc.labelUpdatedAt = acc.syncUpdatedAt }
        AccountSync.forgetDeleted(&self, accountId: accountId)
        accounts.append(acc)
        if activate {
            if activeAccountId != accountId { AccountSync.touchActiveAccount(&self) }
            activeAccountId = accountId
        }
        syncLegacyFields()
        return (acc, true)
    }

    /// 添加或原地更新豆包账号。Cookie 直接放 `token`，绕开 `Token.normalize`。
    /// `existingId` 用于「重新登录」：拿不到稳定用户标识时也复用原条目。
    /// `canonicalId` 是 SSR `accountInfo.data.user_id_str` 推导出的跨设备稳定 ID；
    /// 与旧条目 ID 不同时原地迁移旧条目，避免重新登录后变成两条重复账号。
    @discardableResult
    public mutating func upsertDoubaoAccount(
        cookie rawCookie: String,
        label: String? = nil,
        membershipType: String? = nil,
        remaining: Double? = nil,
        error: String? = nil,
        existingId: String? = nil,
        canonicalId: String? = nil,
        activate: Bool = true
    ) throws -> (Account, Bool) {
        let cookie = DoubaoCredentials.normalize(rawCookie)
        if cookie.isEmpty { throw CursorAPIError("豆包 Cookie 为空") }
        let requested = (existingId ?? "").trimmingCharacters(in: .whitespaces)
        let preferred = (canonicalId ?? "").trimmingCharacters(in: .whitespaces)
        var accountId = !preferred.isEmpty ? preferred : (requested.isEmpty ? DoubaoCredentials.accountId(cookie: cookie) : requested)
        if accountId.isEmpty { accountId = DoubaoCredentials.randomAccountId() }
        if !DoubaoCredentials.isValidAccountId(accountId) { throw CursorAPIError("豆包账号标识无效") }
        if !requested.isEmpty && requested != accountId,
           let oldIdx = accounts.firstIndex(where: { $0.id == requested && $0.isDoubao }) {
            if accounts.contains(where: { $0.id == accountId && $0.isDoubao }) {
                accounts.remove(at: oldIdx)
            } else {
                accounts[oldIdx].id = accountId
            }
            if activeDoubaoAccountId == requested { activeDoubaoAccountId = accountId }
        }
        if let idx = accounts.firstIndex(where: { $0.id == accountId && $0.isDoubao }) {
            accounts[idx].token = cookie
            accounts[idx].tokenDecryptFailed = false
            accounts[idx].storedToken = ""
            accounts[idx].lastError = ""
            if let label { accounts[idx].label = label.trimmingCharacters(in: .whitespaces) }
            if let membershipType { accounts[idx].membershipType = membershipType.trimmingCharacters(in: .whitespaces) }
            if let remaining { accounts[idx].lastRemaining = round2(remaining) }
            if let error { accounts[idx].lastError = error }
            accounts[idx].updatedAt = AccountSync.nowIso()
            if activate { activeDoubaoAccountId = accountId }
            syncLegacyFields()
            return (accounts[idx], false)
        }
        var acc = Account(id: accountId, token: cookie, provider: AccountProvider.doubao)
        if let label { acc.label = label.trimmingCharacters(in: .whitespaces) }
        if let membershipType { acc.membershipType = membershipType.trimmingCharacters(in: .whitespaces) }
        if let remaining { acc.lastRemaining = round2(remaining) }
        if let error { acc.lastError = error }
        acc.updatedAt = AccountSync.nowIso()
        accounts.append(acc)
        if activate { activeDoubaoAccountId = accountId }
        syncLegacyFields()
        return (acc, true)
    }

    public mutating func setActiveDoubaoAccount(_ accountId: String) -> Bool {
        guard doubaoAccounts.contains(where: { $0.id == accountId }) else { return false }
        activeDoubaoAccountId = accountId
        return true
    }

    public mutating func setActiveAccount(_ accountId: String) -> Bool {
        guard cursorAccounts.contains(where: { $0.id == accountId }) else { return false }
        if activeAccountId != accountId { AccountSync.touchActiveAccount(&self) }
        activeAccountId = accountId
        syncLegacyFields()
        return true
    }

    public mutating func renameAccount(_ accountId: String, label: String) -> Bool {
        guard let idx = accounts.firstIndex(where: { $0.id == accountId }) else { return false }
        let newLabel = label.trimmingCharacters(in: .whitespaces)
        if accounts[idx].label != newLabel {
            accounts[idx].label = newLabel
            AccountSync.touchAccount(&accounts[idx])
            accounts[idx].labelUpdatedAt = accounts[idx].syncUpdatedAt
        } else {
            accounts[idx].label = newLabel
        }
        return true
    }

    public mutating func updateAccountValidity(
        _ accountId: String,
        kind: String,
        startAt: String,
        days: Int,
        hours: Int
    ) -> Bool {
        guard let idx = accounts.firstIndex(where: { $0.id == accountId }) else { return false }
        let newKind = AccountValidity.sanitizeKind(kind)
        let newStart = startAt.trimmingCharacters(in: .whitespaces)
        let newDays = AccountValidity.clampDays(days)
        let newHours = AccountValidity.clampHours(hours)
        let changed = accounts[idx].accountKind != newKind
            || accounts[idx].tempStartAt != newStart
            || accounts[idx].tempValidDays != newDays
            || accounts[idx].tempValidHours != newHours
        accounts[idx].accountKind = newKind
        accounts[idx].tempStartAt = newStart
        accounts[idx].tempValidDays = newDays
        accounts[idx].tempValidHours = newHours
        if changed { AccountSync.touchAccount(&accounts[idx]) }
        return true
    }

    public mutating func removeAccount(_ accountId: String) -> Bool {
        let removed = accounts.first { $0.id == accountId }
        let before = accounts.count
        accounts.removeAll { $0.id == accountId }
        if accounts.count == before { return false }
        if removed?.isDoubao == true {
            // 豆包账号不参与云同步，不能进 deletedAccounts。
            if activeDoubaoAccountId == accountId { activeDoubaoAccountId = doubaoAccounts.first?.id ?? "" }
            syncLegacyFields()
            return true
        }
        if activeAccountId == accountId {
            activeAccountId = cursorAccounts.first?.id ?? ""
            AccountSync.touchActiveAccount(&self)
        }
        AccountSync.rememberDeleted(&self, accountId: accountId)
        syncLegacyFields()
        return true
    }

    public func existingTokenVariants() -> Set<String> {
        var skip = Set<String>()
        for acc in accounts {
            for v in Token.variants(acc.token) { skip.insert(v) }
            let t = acc.token.trimmingCharacters(in: .whitespaces)
            if !t.isEmpty { skip.insert(t) }
        }
        return skip
    }

    public mutating func applySnapshot(
        to accountId: String,
        membershipType: String? = nil,
        remaining: Double? = nil,
        availablePoints: Double? = nil,
        quotaDetails: [DoubaoQuotaDetail]? = nil,
        error: String? = nil,
        updatedAt: String? = nil,
        billingCycleStart: String? = nil,
        billingCycleEnd: String? = nil,
        authFailed: Bool? = nil
    ) {
        guard let idx = accounts.firstIndex(where: { $0.id == accountId }) else { return }
        let prevRemaining = accounts[idx].lastRemaining
        let prevPoints = accounts[idx].availablePoints
        let prevDetails = DoubaoQuotaDetail.signature(accounts[idx].quotaDetails)
        let prevError = accounts[idx].lastError
        let prevStart = accounts[idx].billingCycleStart
        let prevEnd = accounts[idx].billingCycleEnd
        if let membershipType { accounts[idx].membershipType = membershipType.trimmingCharacters(in: .whitespaces) }
        if let remaining { accounts[idx].lastRemaining = round2(remaining) }
        if let availablePoints { accounts[idx].availablePoints = round2(availablePoints) }
        if let quotaDetails { accounts[idx].quotaDetails = DoubaoQuotaDetail.clean(quotaDetails) }
        if let error {
            accounts[idx].lastError = error
        } else if remaining != nil {
            accounts[idx].lastError = ""
        }
        if let authFailed {
            accounts[idx].authFailed = authFailed
            // token 失效时清掉上次剩余百分比，避免界面上继续显示「100% 待用」。
            if authFailed {
                accounts[idx].lastRemaining = nil
                accounts[idx].availablePoints = nil
                accounts[idx].quotaDetails = []
            }
        } else if remaining != nil {
            accounts[idx].authFailed = false
        }
        if let updatedAt { accounts[idx].updatedAt = updatedAt }
        if let billingCycleStart { accounts[idx].billingCycleStart = billingCycleStart.trimmingCharacters(in: .whitespaces) }
        if let billingCycleEnd { accounts[idx].billingCycleEnd = billingCycleEnd.trimmingCharacters(in: .whitespaces) }
        let detailsChanged = DoubaoQuotaDetail.signature(accounts[idx].quotaDetails) != prevDetails
        let usageTouched = remaining != nil || availablePoints != nil || quotaDetails != nil || error != nil || billingCycleStart != nil || billingCycleEnd != nil
        if usageTouched && (
            accounts[idx].lastRemaining != prevRemaining
            || accounts[idx].availablePoints != prevPoints
            || detailsChanged
            || accounts[idx].lastError != prevError
            || accounts[idx].billingCycleStart != prevStart
            || accounts[idx].billingCycleEnd != prevEnd
            || accounts[idx].usageUpdatedAt.trimmingCharacters(in: .whitespaces).isEmpty
        ) {
            accounts[idx].usageUpdatedAt = AccountSync.nowIso()
        }
    }

    public mutating func syncLegacyFields() {
        // `active_doubao_account_id` 始终指向一个豆包账号，没有豆包账号时为空。
        if !doubaoAccounts.contains(where: { $0.id == activeDoubaoAccountId }) {
            activeDoubaoAccountId = doubaoAccounts.first?.id ?? ""
        }
        guard let acc = activeAccount else {
            // 只有豆包账号时会走到这里：只清 Cursor 相关旧字段，不删账号。
            sessionToken = ""
            activeAccountId = ""
            alertNotifiedLevels = []
            authErrorNotified = false
            exhaustionNotified = false
            lowQuotaNotified = false
            return
        }
        activeAccountId = acc.id
        sessionToken = acc.token
        alertNotifiedLevels = acc.alertNotifiedLevels
        authErrorNotified = acc.authErrorNotified
        exhaustionNotified = acc.exhaustionNotified
        lowQuotaNotified = acc.lowQuotaNotified
        actualCny = UsageEvents.clampActualCny(acc.actualCny)
    }

    mutating func copyLegacyFlags(into account: inout Account) {
        account.alertNotifiedLevels = alertNotifiedLevels.filter { (1...100).contains($0) }.sorted()
        account.authErrorNotified = authErrorNotified
        account.exhaustionNotified = exhaustionNotified
        account.lowQuotaNotified = lowQuotaNotified
        if account.actualCny <= 0, actualCny > 0 {
            account.actualCny = UsageEvents.clampActualCny(actualCny)
        }
    }
}

public enum ConfigStore {
    private static var lastGood: [String: AppConfig] = [:]
    private static let cacheGate = NSLock()

    public static func load(from directory: URL? = nil) -> AppConfig {
        let dir = directory ?? AppPaths.prepareDefaultDirectory()
        AppPaths.ensureDirectory(dir)
        return withLock(dir, body: {
            remember(dir, loadUnlocked(from: dir))
        }, onLockUnavailable: {
            AppLog.log("config.lock 无法获取，返回上次已加载配置")
            return cached(dir) ?? loadErrorConfig()
        })
    }

    @discardableResult
    public static func save(_ cfg: AppConfig, to directory: URL? = nil) -> Bool {
        let dir = directory ?? AppPaths.prepareDefaultDirectory()
        AppPaths.ensureDirectory(dir)
        return withLock(dir, body: {
            let ok = saveUnlocked(cfg, to: dir)
            if ok { _ = remember(dir, cfg) }
            return ok
        }, onLockUnavailable: {
            AppLog.log("config.lock 无法获取，跳过保存")
            return false
        })
    }

    /// Reload from disk, apply `mutate`, and save under the same lock so a
    /// long-running refresh cannot clobber settings saved in the meantime.
    @discardableResult
    public static func update(from directory: URL? = nil, mutate: (inout AppConfig) -> Void) -> AppConfig {
        let dir = directory ?? AppPaths.prepareDefaultDirectory()
        AppPaths.ensureDirectory(dir)
        return withLock(dir, body: {
            var cfg = loadUnlocked(from: dir)
            if cfg.loadError && cfg.accounts.isEmpty { return cfg }
            mutate(&cfg)
            saveUnlocked(cfg, to: dir)
            return remember(dir, cfg)
        }, onLockUnavailable: {
            AppLog.log("config.lock 无法获取，跳过写入并返回上次已加载配置")
            return cached(dir) ?? loadErrorConfig()
        })
    }

    static func loadUnlocked(from dir: URL) -> AppConfig {
        let path = AppPaths.configPath(in: dir)
        guard FileManager.default.fileExists(atPath: path.path) else {
            let cfg = AppConfig.default
            saveUnlocked(cfg, to: dir)
            return cfg
        }
        guard let data = try? Data(contentsOf: path),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else {
            quarantine(path)
            var cfg = AppConfig.default
            cfg.loadError = true
            return cfg
        }
        return normalize(obj)
    }

    @discardableResult
    static func saveUnlocked(_ cfg: AppConfig, to dir: URL) -> Bool {
        if cfg.loadError && cfg.accounts.isEmpty { return true }
        var normalized = cfg
        normalized.loadError = false
        guard let first = try? toDictionary(normalized) else { return false }
        normalized = normalize(first)
        guard let dict = try? toDictionary(normalized),
              let data = try? JSONSerialization.data(withJSONObject: dict, options: [.prettyPrinted, .sortedKeys])
        else { return false }
        let path = AppPaths.configPath(in: dir)
        atomicWrite(data, to: path)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: path.path)
        return true
    }

    @discardableResult
    static func withLock<T>(_ directory: URL, _ body: () -> T) -> T {
        withLock(directory, body: body, onLockUnavailable: nil)
    }

    @discardableResult
    static func withLock<T>(_ directory: URL, body: () -> T, onLockUnavailable: (() -> T)?) -> T {
        AppPaths.ensureDirectory(directory)
        #if canImport(Darwin)
        let lockURL = directory.appendingPathComponent("config.lock")
        let fd = open(lockURL.path, O_CREAT | O_RDWR, 0o600)
        if fd >= 0 {
            flock(fd, LOCK_EX)
            defer {
                flock(fd, LOCK_UN)
                close(fd)
            }
            return body()
        }
        if let onLockUnavailable {
            return onLockUnavailable()
        }
        #endif
        return body()
    }

    static func remember(_ dir: URL, _ cfg: AppConfig) -> AppConfig {
        cacheGate.lock()
        lastGood[dir.path] = cfg
        cacheGate.unlock()
        return cfg
    }

    static func cached(_ dir: URL) -> AppConfig? {
        cacheGate.lock()
        defer { cacheGate.unlock() }
        return lastGood[dir.path]
    }

    static func loadErrorConfig() -> AppConfig {
        var cfg = AppConfig.default
        cfg.loadError = true
        return cfg
    }

    static func atomicWrite(_ data: Data, to path: URL) {
        let tmp = path.appendingPathExtension("tmp")
        do {
            try data.write(to: tmp, options: [.atomic])
            if FileManager.default.fileExists(atPath: path.path) {
                _ = try FileManager.default.replaceItemAt(path, withItemAt: tmp)
            } else {
                try FileManager.default.moveItem(at: tmp, to: path)
            }
        } catch {
            try? data.write(to: path, options: [.atomic])
        }
    }

    static func quarantine(_ path: URL) {
        let dest = path.appendingPathExtension("corrupt")
        try? FileManager.default.removeItem(at: dest)
        try? FileManager.default.copyItem(at: path, to: dest)
    }

    public static func normalize(_ raw: [String: Any]) -> AppConfig {
        var cfg = AppConfig.default
        if let v = raw["session_token"] as? String {
            let result = TokenProtector.tryUnprotect(v)
            if result.ok {
                cfg.sessionToken = result.value
            } else {
                cfg.sessionToken = ""
                cfg.decryptError = true
                cfg.storedSessionToken = v
            }
        }
        if let v = raw["active_account_id"] as? String { cfg.activeAccountId = v }
        if let v = raw["tray_account_id"] as? String { cfg.trayAccountId = v.trimmingCharacters(in: .whitespaces) }
        if let v = raw["active_doubao_account_id"] as? String { cfg.activeDoubaoAccountId = v.trimmingCharacters(in: .whitespaces) }
        if let v = raw["active_account_updated_at"] as? String { cfg.activeAccountUpdatedAt = v.trimmingCharacters(in: .whitespaces) }
        if let rawFields = raw["settings_field_updated_at"] as? [String: Any] {
            var fields: [String: String] = [:]
            for (key, value) in rawFields { fields[key] = (value as? String) ?? "" }
            cfg.settingsFieldUpdatedAt = AccountSync.sanitizeFieldUpdatedAt(fields)
        }
        if let v = intValue(raw["refresh_interval_minutes"]) { cfg.refreshIntervalMinutes = max(1, v) }
        if let v = intValue(raw["low_quota_threshold"]) { cfg.lowQuotaThreshold = min(100, max(1, v)) }
        if let v = raw["notify_enabled"] as? Bool { cfg.notifyEnabled = v }
        if let v = raw["notify_exhaustion_risk"] as? Bool { cfg.notifyExhaustionRisk = v }
        if let v = raw["autostart_enabled"] as? Bool { cfg.autostartEnabled = v }
        if let v = raw["auto_update_enabled"] as? Bool { cfg.autoUpdateEnabled = v }
        if let v = raw["update_last_check_at"] as? String { cfg.updateLastCheckAt = v.trimmingCharacters(in: .whitespaces) }
        if let v = raw["update_last_error"] as? String { cfg.updateLastError = v }
        if let v = raw["update_installed_sha"] as? String { cfg.updateInstalledSha = AppUpdate.normalizeSha(v) }
        if let v = intValue(raw["update_installed_asset_id"]) { cfg.updateInstalledAssetId = Int64(max(0, v)) }
        if let v = raw["low_quota_notified"] as? Bool { cfg.lowQuotaNotified = v }
        if let v = raw["auth_error_notified"] as? Bool { cfg.authErrorNotified = v }
        if let v = raw["exhaustion_notified"] as? Bool { cfg.exhaustionNotified = v }
        let rawToken = (cfg.sessionToken).trimmingCharacters(in: .whitespaces)
        if !rawToken.isEmpty {
            cfg.sessionToken = (try? Token.normalize(rawToken)) ?? rawToken
        }
        let mode = ((raw["tray_display_mode"] as? String) ?? "ring").trimmingCharacters(in: .whitespaces).lowercased()
        cfg.trayDisplayMode = AppConfig.displayModes.contains(mode) ? mode : "ring"
        cfg.colorMode = AppConfig.normalizeColorMode((raw["color_mode"] as? String) ?? "system")
        cfg.floatingBarEnabled = (raw["floating_bar_enabled"] as? Bool) ?? true
        cfg.floatingBarSide = AppConfig.normalizeFloatingBarSide((raw["floating_bar_side"] as? String) ?? "right")
        let rawOpacity = doubleValue(raw["floating_bar_opacity"]) ?? 1.0
        cfg.floatingBarOpacity = AppConfig.normalizeFloatingBarOpacity(rawOpacity)
        cfg.floatingBarMetric = AppConfig.normalizeFloatingBarMetric((raw["floating_bar_metric"] as? String) ?? "quota")
        cfg.floatingBarCursorDailyTarget = AppConfig.normalizeFloatingBarDailyTarget(
            intValue(raw["floating_bar_cursor_daily_target"]) ?? AppConfig.floatingBarDefaultDailyTarget
        )
        cfg.floatingBarDoubaoDailyTarget = AppConfig.normalizeFloatingBarDailyTarget(
            intValue(raw["floating_bar_doubao_daily_target"]) ?? AppConfig.floatingBarDefaultDailyTarget
        )
        cfg.doubaoCheckinEnabled = (raw["doubao_checkin_enabled"] as? Bool) ?? false
        cfg.doubaoCheckinTime = AppConfig.normalizeDoubaoCheckinTime(
            (raw["doubao_checkin_time"] as? String) ?? AppConfig.doubaoCheckinDefaultTime
        )
        cfg.doubaoCheckinLastAttemptDate = ((raw["doubao_checkin_last_attempt_date"] as? String) ?? "")
            .trimmingCharacters(in: .whitespaces)
        cfg.doubaoCheckinAttempts = max(0, intValue(raw["doubao_checkin_attempts"]) ?? 0)
        cfg.doubaoCheckinLastResult = ((raw["doubao_checkin_last_result"] as? String) ?? "")
            .trimmingCharacters(in: .whitespaces)
        cfg.doubaoCheckinLastMessage = (raw["doubao_checkin_last_message"] as? String) ?? ""
        cfg.doubaoCheckinLastAt = ((raw["doubao_checkin_last_at"] as? String) ?? "")
            .trimmingCharacters(in: .whitespaces)
        if let v = doubleValue(raw["monthly_plan_usd"]) { cfg.monthlyPlanUsd = UsageEvents.clampMonthlyPlanUsd(v) }
        if let v = doubleValue(raw["actual_cny"]) { cfg.actualCny = UsageEvents.clampActualCny(v) }
        if let v = doubleValue(raw["usd_cny_rate"]) {
            cfg.usdCnyRate = UsageEvents.clampUsdCnyRate(v)
        } else {
            cfg.usdCnyRate = UsageEvents.defaultUsdCnyRate
        }
        if raw["alert_thresholds"] == nil, raw["low_quota_threshold"] != nil {
            cfg.alertThresholds = [cfg.lowQuotaThreshold]
        } else {
            cfg.alertThresholds = parseThresholds(raw["alert_thresholds"])
        }
        cfg.alertNotifiedLevels = parseIntList(raw["alert_notified_levels"])
        cfg.accounts = parseAccounts(raw["accounts"])
        migrateLegacyActualCny(&cfg, raw: raw)
        if cfg.accounts.contains(where: \.tokenDecryptFailed) { cfg.decryptError = true }
        if let v = raw["sync_enabled"] as? Bool { cfg.syncEnabled = v }
        if let v = raw["sync_secret"] as? String {
            let result = TokenProtector.tryUnprotect(v)
            if result.ok {
                cfg.syncSecret = result.value
            } else {
                cfg.syncSecret = ""
                cfg.syncSecretDecryptFailed = true
                cfg.storedSyncSecret = v
            }
        }
        cfg.syncStorage = AccountSync.normalizeSyncStorage((raw["sync_storage"] as? String) ?? "", secret: cfg.syncSecret)
        if let v = raw["sync_device_id"] as? String { cfg.syncDeviceId = v.trimmingCharacters(in: .whitespaces) }
        if let v = raw["sync_last_at"] as? String { cfg.syncLastAt = v.trimmingCharacters(in: .whitespaces) }
        if let v = raw["sync_last_error"] as? String { cfg.syncLastError = v }
        if let v = raw["cloud_email"] as? String { cfg.cloudEmail = v.trimmingCharacters(in: .whitespaces).lowercased() }
        if let v = raw["cloud_access_token"] as? String {
            let result = TokenProtector.tryUnprotect(v)
            if result.ok { cfg.cloudAccessToken = result.value }
            else {
                cfg.cloudAccessDecryptFailed = true
                cfg.storedCloudAccessToken = v
            }
        }
        if let v = raw["cloud_refresh_token"] as? String {
            let result = TokenProtector.tryUnprotect(v)
            if result.ok { cfg.cloudRefreshToken = result.value }
            else {
                cfg.cloudRefreshDecryptFailed = true
                cfg.storedCloudRefreshToken = v
            }
        }
        if let v = intValue(raw["cloud_revision"]) { cfg.cloudRevision = max(0, v) }
        if !cfg.cloudLoggedIn { cfg.syncEnabled = false }
        cfg.deletedAccounts = parseDeleted(raw["deleted_accounts"])
        cfg = normalizeAccounts(cfg, raw: raw)
        return cfg
    }

    static func normalizeAccounts(_ input: AppConfig, raw: [String: Any]) -> AppConfig {
        var cfg = input
        var accounts = cfg.accounts
        var seen = Set<String>()
        accounts = accounts.filter { acc in
            if seen.contains(acc.id) { return false }
            seen.insert(acc.id)
            return true
        }
        cfg.accounts = accounts
        let token = (try? Token.normalize(cfg.sessionToken)) ?? cfg.sessionToken.trimmingCharacters(in: .whitespaces)
        var activeId = cfg.activeAccountId.trimmingCharacters(in: .whitespaces)
        if !token.isEmpty {
            let active = accounts.first(where: { $0.id == activeId && $0.isCursor })
            // 只有 Gork Build 账号参与 session_token 对账：豆包 Cookie 永远不是 Gork Build Token。
            if active == nil || active?.token != token {
                let createdEmpty = cfg.cursorAccounts.isEmpty
                if let result = try? cfg.upsertAccount(token: token, activate: true) {
                    if createdEmpty {
                        // flags already copied inside upsert when accounts was empty
                        _ = result
                    }
                    activeId = result.0.id
                }
            }
        }
        accounts = cfg.accounts
        let cursor = cfg.cursorAccounts
        if !cursor.isEmpty {
            let ids = Set(cursor.map(\.id))
            if !ids.contains(activeId) { activeId = cursor[0].id }
            cfg.activeAccountId = activeId
        } else {
            cfg.activeAccountId = ""
        }
        let doubao = cfg.doubaoAccounts
        if !doubao.contains(where: { $0.id == cfg.activeDoubaoAccountId }) {
            cfg.activeDoubaoAccountId = doubao.first?.id ?? ""
        }
        // 固定展示的账号被删掉后回到「跟随当前账号」，否则菜单栏会一直空着。
        if !cfg.trayAccountId.isEmpty && !cursor.contains(where: { $0.id == cfg.trayAccountId }) {
            cfg.trayAccountId = ""
        }
        cfg.syncLegacyFields()
        return cfg
    }

    static func migrateLegacyActualCny(_ cfg: inout AppConfig, raw: [String: Any]) {
        let legacy = UsageEvents.clampActualCny(cfg.actualCny)
        guard legacy > 0, let rows = raw["accounts"] as? [[String: Any]] else { return }
        var specified = Set<String>()
        for row in rows {
            let id = (row["id"] as? String ?? "").trimmingCharacters(in: .whitespaces)
            if row["actual_cny"] != nil || row["actualCny"] != nil { specified.insert(id) }
        }
        for i in cfg.accounts.indices where !specified.contains(cfg.accounts[i].id) && cfg.accounts[i].actualCny <= 0 {
            cfg.accounts[i].actualCny = legacy
        }
    }

    static func parseAccounts(_ raw: Any?) -> [Account] {
        guard let rows = raw as? [[String: Any]] else { return [] }
        return rows.compactMap(sanitizeAccount)
    }

    static func sanitizeAccount(_ raw: [String: Any]) -> Account? {
        // 先读 provider，再决定 token 怎么处理：豆包 Cookie 不能走 JWT 规范化，
        // 也不能从 token 推导 id。
        if AccountProvider.sanitize(raw["provider"] as? String ?? "") == AccountProvider.doubao {
            return sanitizeDoubaoAccount(raw)
        }
        let stored = (raw["token"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        let unpacked = TokenProtector.tryUnprotect(stored)
        let decryptFailed = !unpacked.ok
        let tokenRaw = unpacked.value
        let token = decryptFailed ? "" : ((try? Token.normalize(tokenRaw)) ?? tokenRaw)
        var accountId = (raw["id"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        if accountId.isEmpty, !token.isEmpty { accountId = Token.accountId(from: token) }
        if accountId.isEmpty { return nil }
        if token.isEmpty && !decryptFailed { return nil }
        var acc = Account(id: accountId, token: token)
        if decryptFailed {
            acc.tokenDecryptFailed = true
            acc.storedToken = stored
            acc.lastError = TokenProtector.decryptFailedMessage
        }
        acc.label = (raw["label"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        acc.email = CursorPasswordLogin.sanitizeEmail(raw["email"] as? String)
        let storedWeb = (raw["web_token"] as? String ?? raw["webToken"] as? String ?? "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        if !storedWeb.isEmpty {
            let unpackedWeb = TokenProtector.tryUnprotect(storedWeb)
            acc.webToken = unpackedWeb.ok ? unpackedWeb.value : ""
        }
        acc.authFailed = boolValue(raw["auth_failed"] ?? raw["authFailed"])
        let storedPassword = (raw["password"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if !storedPassword.isEmpty {
            let unpackedPass = TokenProtector.tryUnprotect(storedPassword)
            if unpackedPass.ok {
                acc.password = unpackedPass.value
            } else {
                acc.passwordDecryptFailed = true
                acc.storedPassword = storedPassword
            }
        }
        acc.membershipType = (raw["membershipType"] as? String ?? raw["membership_type"] as? String ?? "")
            .trimmingCharacters(in: .whitespaces)
        acc.accountKind = AccountValidity.sanitizeKind(raw["account_kind"] as? String ?? raw["accountKind"] as? String)
        acc.tempStartAt = (raw["temp_start_at"] as? String ?? raw["tempStartAt"] as? String ?? "")
            .trimmingCharacters(in: .whitespaces)
        acc.tempValidDays = AccountValidity.clampDays(raw["temp_valid_days"] ?? raw["tempValidDays"])
        acc.tempValidHours = AccountValidity.clampHours(raw["temp_valid_hours"] ?? raw["tempValidHours"])
        if !decryptFailed { acc.lastError = raw["last_error"] as? String ?? "" }
        acc.updatedAt = raw["updated_at"] as? String ?? ""
        acc.usageUpdatedAt = (raw["usage_updated_at"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        acc.syncUpdatedAt = raw["sync_updated_at"] as? String ?? ""
        acc.labelUpdatedAt = (raw["label_updated_at"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        if let remaining = raw["last_remaining"] {
            if remaining is NSNull {
                acc.lastRemaining = nil
            } else if let n = remaining as? NSNumber {
                acc.lastRemaining = round2(n.doubleValue)
            } else if let s = remaining as? String, let d = Double(s) {
                acc.lastRemaining = round2(d)
            }
        }
        if let points = raw["available_points"] ?? raw["availablePoints"] {
            if !(points is NSNull) {
                if let n = doubleValue(points) { acc.availablePoints = round2(n) }
            }
        }
        acc.quotaDetails = parseQuotaDetails(raw["quota_details"] ?? raw["quotaDetails"])
        acc.alertNotifiedLevels = parseIntList(raw["alert_notified_levels"])
        acc.authErrorNotified = boolValue(raw["auth_error_notified"])
        acc.exhaustionNotified = boolValue(raw["exhaustion_notified"])
        acc.lowQuotaNotified = boolValue(raw["low_quota_notified"])
        if raw["actual_cny"] != nil || raw["actualCny"] != nil {
            acc.actualCny = UsageEvents.clampActualCny(doubleValue(raw["actual_cny"] ?? raw["actualCny"]) ?? 0)
        }
        acc.channel = UsageEvents.sanitizeChannel(raw["channel"] as? String)
        acc.billingCycleStart = (raw["billing_cycle_start"] as? String ?? raw["billingCycleStart"] as? String ?? "")
            .trimmingCharacters(in: .whitespaces)
        acc.billingCycleEnd = (raw["billing_cycle_end"] as? String ?? raw["billingCycleEnd"] as? String ?? "")
            .trimmingCharacters(in: .whitespaces)
        acc.reportStartDate = UsageEvents.sanitizeReportDate(raw["report_start_date"] ?? raw["reportStartDate"])
        acc.reportEndDate = UsageEvents.sanitizeReportDate(raw["report_end_date"] ?? raw["reportEndDate"])
        acc.avatarURL = Account.sanitizeAvatarURL(raw["avatar_url"] as? String ?? raw["avatarURL"] as? String ?? "")
        acc.authSnapshot = sanitizeAuthSnapshot(raw["auth_snapshot"] ?? raw["authSnapshot"])
        return acc
    }

    /// 登录态快照只接受 `cursorAuth/*` 键的 JSON（落盘时由 TokenProtector 加密）。
    static func sanitizeAuthSnapshot(_ raw: Any?) -> String {
        let stored = (raw as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard !stored.isEmpty else { return "" }
        let unpacked = TokenProtector.tryUnprotect(stored)
        guard unpacked.ok, let snapshot = CursorAuth.decodeSnapshot(unpacked.value) else { return "" }
        return CursorAuth.encodeSnapshot(snapshot)
    }

    /// 豆包账号：`token` 是 Cookie 头的原值，落盘复用 TokenProtector。
    static func sanitizeDoubaoAccount(_ raw: [String: Any]) -> Account? {
        let stored = (raw["token"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        let unpacked = TokenProtector.tryUnprotect(stored)
        let decryptFailed = !unpacked.ok
        let cookie = decryptFailed ? "" : DoubaoCredentials.normalize(unpacked.value)
        if cookie.isEmpty && !decryptFailed { return nil }
        var accountId = (raw["id"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        if !DoubaoCredentials.isValidAccountId(accountId) {
            accountId = DoubaoCredentials.accountId(cookie: cookie)
        }
        if accountId.isEmpty { return nil }
        var acc = Account(id: accountId, token: cookie, provider: AccountProvider.doubao)
        if decryptFailed {
            acc.tokenDecryptFailed = true
            acc.storedToken = stored
            acc.lastError = TokenProtector.decryptFailedMessage
        }
        acc.label = (raw["label"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        acc.membershipType = (raw["membershipType"] as? String ?? raw["membership_type"] as? String ?? "")
            .trimmingCharacters(in: .whitespaces)
        acc.accountKind = AccountValidity.longTerm
        acc.tempStartAt = ""
        acc.tempValidDays = 0
        acc.tempValidHours = 0
        if !decryptFailed { acc.lastError = raw["last_error"] as? String ?? "" }
        acc.updatedAt = raw["updated_at"] as? String ?? ""
        acc.usageUpdatedAt = (raw["usage_updated_at"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        if let remaining = raw["last_remaining"] {
            if remaining is NSNull {
                acc.lastRemaining = nil
            } else if let n = remaining as? NSNumber {
                acc.lastRemaining = round2(n.doubleValue)
            } else if let s = remaining as? String, let d = Double(s) {
                acc.lastRemaining = round2(d)
            }
        }
        if let points = raw["available_points"] ?? raw["availablePoints"] {
            if !(points is NSNull) {
                if let n = doubleValue(points) { acc.availablePoints = round2(n) }
            }
        }
        acc.quotaDetails = parseQuotaDetails(raw["quota_details"] ?? raw["quotaDetails"])
        acc.alertNotifiedLevels = parseIntList(raw["alert_notified_levels"])
        acc.authErrorNotified = boolValue(raw["auth_error_notified"])
        acc.exhaustionNotified = boolValue(raw["exhaustion_notified"])
        acc.lowQuotaNotified = boolValue(raw["low_quota_notified"])
        acc.avatarURL = Account.sanitizeAvatarURL(raw["avatar_url"] as? String ?? raw["avatarURL"] as? String ?? "")
        return acc
    }

    static func parseQuotaDetails(_ value: Any?) -> [DoubaoQuotaDetail] {
        guard let arr = value as? [Any] else { return [] }
        let rows = arr.compactMap { item -> DoubaoQuotaDetail? in
            guard let dict = item as? [String: Any] else { return nil }
            return DoubaoQuotaDetail(dict: dict)
        }
        return DoubaoQuotaDetail.clean(rows)
    }

    public static func parseThresholds(_ value: Any?) -> [Int] {
        let res = RustCore.call("parse_thresholds", ["value": value ?? NSNull()])
        if let arr = res as? [Int] { return arr }
        if let arr = res as? [NSNumber] { return arr.map(\.intValue) }
        return AppConfig.default.alertThresholds
    }

    static func parseIntList(_ value: Any?) -> [Int] {
        guard let arr = value as? [Any] else { return [] }
        return Set(arr.compactMap { intValue($0) }.filter { (1...100).contains($0) }).sorted()
    }

    static func intValue(_ value: Any?) -> Int? {
        if let n = value as? NSNumber { return n.intValue }
        if let s = value as? String, let d = Double(s) { return Int(d) }
        if let i = value as? Int { return i }
        return nil
    }

    static func doubleValue(_ value: Any?) -> Double? {
        if let n = value as? NSNumber { return n.doubleValue }
        if let s = value as? String {
            let cleaned = s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "，", with: ".")
            return Double(cleaned)
        }
        if let d = value as? Double { return d }
        return nil
    }

    static func boolValue(_ value: Any?) -> Bool {
        if let b = value as? Bool { return b }
        if let n = value as? NSNumber { return n.boolValue }
        return false
    }

    public static func toDictionary(_ cfg: AppConfig) throws -> [String: Any] {
        [
            "session_token": try TokenProtector.diskToken(
                plaintext: cfg.sessionToken,
                storedRaw: cfg.storedSessionToken,
                decryptFailed: cfg.decryptError && cfg.sessionToken.isEmpty
            ),
            "accounts": try cfg.accounts.map { acc -> [String: Any] in
                var d: [String: Any] = [
                    "id": acc.id,
                    "provider": acc.provider,
                    "label": acc.label,
                    "email": acc.email,
                    "password": try TokenProtector.diskToken(
                        plaintext: acc.password,
                        storedRaw: acc.storedPassword,
                        decryptFailed: acc.passwordDecryptFailed
                    ),
                    "token": try TokenProtector.diskToken(
                        plaintext: acc.token,
                        storedRaw: acc.storedToken,
                        decryptFailed: acc.tokenDecryptFailed
                    ),
                    "membership_type": acc.membershipType,
                    "account_kind": AccountValidity.sanitizeKind(acc.accountKind),
                    "temp_start_at": acc.tempStartAt,
                    "temp_valid_days": acc.tempValidDays,
                    "temp_valid_hours": acc.tempValidHours,
                    "last_error": acc.lastError,
                    "updated_at": acc.updatedAt,
                    "usage_updated_at": acc.usageUpdatedAt,
                    "sync_updated_at": acc.syncUpdatedAt,
                    "label_updated_at": acc.labelUpdatedAt,
                    "alert_notified_levels": acc.alertNotifiedLevels,
                    "auth_error_notified": acc.authErrorNotified,
                    "exhaustion_notified": acc.exhaustionNotified,
                    "low_quota_notified": acc.lowQuotaNotified,
                ]
                if let r = acc.lastRemaining { d["last_remaining"] = r } else { d["last_remaining"] = NSNull() }
                if let p = acc.availablePoints { d["available_points"] = p } else { d.removeValue(forKey: "available_points") }
                d["quota_details"] = acc.quotaDetails.map { $0.dict }
                d["actual_cny"] = acc.actualCny
                d["channel"] = acc.channel
                d["billing_cycle_start"] = acc.billingCycleStart
                d["billing_cycle_end"] = acc.billingCycleEnd
                d["report_start_date"] = acc.reportStartDate
                d["report_end_date"] = acc.reportEndDate
                d["avatar_url"] = acc.avatarURL
                d["auth_failed"] = acc.authFailed
                if acc.authSnapshot.isEmpty {
                    d.removeValue(forKey: "auth_snapshot")
                } else if let sealed = try? TokenProtector.protect(acc.authSnapshot) {
                    d["auth_snapshot"] = sealed
                }
                if acc.webToken.isEmpty {
                    d.removeValue(forKey: "web_token")
                } else if let sealed = try? TokenProtector.protect(acc.webToken) {
                    d["web_token"] = sealed
                }
                return d
            },
            "active_account_id": cfg.activeAccountId,
            "active_account_updated_at": cfg.activeAccountUpdatedAt,
            "active_doubao_account_id": cfg.activeDoubaoAccountId,
            "tray_account_id": cfg.trayAccountId,
            "settings_field_updated_at": cfg.settingsFieldUpdatedAt,
            "refresh_interval_minutes": cfg.refreshIntervalMinutes,
            "low_quota_threshold": cfg.lowQuotaThreshold,
            "alert_thresholds": cfg.alertThresholds,
            "notify_enabled": cfg.notifyEnabled,
            "notify_exhaustion_risk": cfg.notifyExhaustionRisk,
            "autostart_enabled": cfg.autostartEnabled,
            "auto_update_enabled": cfg.autoUpdateEnabled,
            "update_last_check_at": cfg.updateLastCheckAt,
            "update_last_error": cfg.updateLastError,
            "update_installed_sha": cfg.updateInstalledSha,
            "update_installed_asset_id": cfg.updateInstalledAssetId,
            "tray_display_mode": cfg.trayDisplayMode,
            "color_mode": AppConfig.normalizeColorMode(cfg.colorMode),
            "floating_bar_enabled": cfg.floatingBarEnabled,
            "floating_bar_side": AppConfig.normalizeFloatingBarSide(cfg.floatingBarSide),
            "floating_bar_opacity": AppConfig.normalizeFloatingBarOpacity(cfg.floatingBarOpacity),
            "floating_bar_metric": AppConfig.normalizeFloatingBarMetric(cfg.floatingBarMetric),
            "floating_bar_cursor_daily_target": AppConfig.normalizeFloatingBarDailyTarget(cfg.floatingBarCursorDailyTarget),
            "floating_bar_doubao_daily_target": AppConfig.normalizeFloatingBarDailyTarget(cfg.floatingBarDoubaoDailyTarget),
            "doubao_checkin_enabled": cfg.doubaoCheckinEnabled,
            "doubao_checkin_time": AppConfig.normalizeDoubaoCheckinTime(cfg.doubaoCheckinTime),
            "doubao_checkin_last_attempt_date": cfg.doubaoCheckinLastAttemptDate,
            "doubao_checkin_attempts": max(0, cfg.doubaoCheckinAttempts),
            "doubao_checkin_last_result": cfg.doubaoCheckinLastResult,
            "doubao_checkin_last_message": cfg.doubaoCheckinLastMessage,
            "doubao_checkin_last_at": cfg.doubaoCheckinLastAt,
            "monthly_plan_usd": cfg.monthlyPlanUsd,
            "actual_cny": cfg.actualCny,
            "usd_cny_rate": cfg.usdCnyRate,
            "low_quota_notified": cfg.lowQuotaNotified,
            "auth_error_notified": cfg.authErrorNotified,
            "alert_notified_levels": cfg.alertNotifiedLevels,
            "exhaustion_notified": cfg.exhaustionNotified,
            "sync_enabled": cfg.syncEnabled,
            "sync_storage": AccountSync.normalizeSyncStorage(cfg.syncStorage, secret: cfg.syncSecret),
            "sync_secret": try TokenProtector.diskToken(
                plaintext: cfg.syncSecret,
                storedRaw: cfg.storedSyncSecret,
                decryptFailed: cfg.syncSecretDecryptFailed && cfg.syncSecret.isEmpty
            ),
            "sync_device_id": cfg.syncDeviceId,
            "sync_last_at": cfg.syncLastAt,
            "sync_last_error": cfg.syncLastError,
            "cloud_email": cfg.cloudEmail,
            "cloud_access_token": try TokenProtector.diskToken(
                plaintext: cfg.cloudAccessToken,
                storedRaw: cfg.storedCloudAccessToken,
                decryptFailed: cfg.cloudAccessDecryptFailed && cfg.cloudAccessToken.isEmpty
            ),
            "cloud_refresh_token": try TokenProtector.diskToken(
                plaintext: cfg.cloudRefreshToken,
                storedRaw: cfg.storedCloudRefreshToken,
                decryptFailed: cfg.cloudRefreshDecryptFailed && cfg.cloudRefreshToken.isEmpty
            ),
            "cloud_revision": cfg.cloudRevision,
            "deleted_accounts": cfg.deletedAccounts.map { ["id": $0.id, "deleted_at": $0.deletedAt] },
        ]
    }

    static func parseDeleted(_ raw: Any?) -> [DeletedAccount] {
        guard let rows = raw as? [[String: Any]] else { return [] }
        return AccountSync.sanitizeDeleted(rows.map {
            DeletedAccount(
                id: ($0["id"] as? String ?? "").trimmingCharacters(in: .whitespaces),
                deletedAt: ($0["deleted_at"] as? String ?? "").trimmingCharacters(in: .whitespaces)
            )
        })
    }
}
