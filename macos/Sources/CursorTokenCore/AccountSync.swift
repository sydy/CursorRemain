import Foundation
import Security
#if canImport(CryptoKit)
import CryptoKit
#endif
#if canImport(CommonCrypto)
import CommonCrypto
#endif

public struct DeletedAccount: Equatable, Sendable {
    public var id: String
    public var deletedAt: String
    public init(id: String = "", deletedAt: String = "") {
        self.id = id
        self.deletedAt = deletedAt
    }
}

public struct SyncAccount: Equatable, Sendable {
    public var id: String
    public var label: String
    public var email: String
    public var password: String
    public var token: String
    public var membershipType: String
    public var accountKind: String
    public var tempStartAt: String
    public var tempValidDays: Int
    public var tempValidHours: Int
    public var actualCny: Double
    public var channel: String
    public var syncUpdatedAt: String
    public var labelUpdatedAt: String
    public var lastRemaining: Double?
    public var lastError: String
    public var usageUpdatedAt: String
    public var billingCycleStart: String
    public var billingCycleEnd: String
    public init(
        id: String = "",
        label: String = "",
        email: String = "",
        password: String = "",
        token: String = "",
        membershipType: String = "",
        accountKind: String = AccountValidity.longTerm,
        tempStartAt: String = "",
        tempValidDays: Int = 0,
        tempValidHours: Int = 0,
        actualCny: Double = 0,
        channel: String = "",
        syncUpdatedAt: String = "",
        labelUpdatedAt: String = "",
        lastRemaining: Double? = nil,
        lastError: String = "",
        usageUpdatedAt: String = "",
        billingCycleStart: String = "",
        billingCycleEnd: String = ""
    ) {
        self.id = id
        self.label = label
        self.email = CursorPasswordLogin.sanitizeEmail(email)
        self.password = password
        self.token = token
        self.membershipType = membershipType
        self.accountKind = AccountValidity.sanitizeKind(accountKind)
        self.tempStartAt = tempStartAt
        self.tempValidDays = AccountValidity.clampDays(tempValidDays)
        self.tempValidHours = AccountValidity.clampHours(tempValidHours)
        self.actualCny = UsageEvents.clampActualCny(actualCny)
        self.channel = UsageEvents.sanitizeChannel(channel)
        self.syncUpdatedAt = syncUpdatedAt
        self.labelUpdatedAt = labelUpdatedAt
        self.lastRemaining = lastRemaining
        self.lastError = lastError
        self.usageUpdatedAt = usageUpdatedAt.trimmingCharacters(in: .whitespaces)
        self.billingCycleStart = billingCycleStart.trimmingCharacters(in: .whitespaces)
        self.billingCycleEnd = billingCycleEnd.trimmingCharacters(in: .whitespaces)
    }
}

public struct SyncUsage: Equatable, Sendable {
    public var accountId: String
    public var history: [HistoryPoint]
    public var events: [UsageEvent]
    public var teamEvents: [UsageEvent]
    public init(accountId: String = "", history: [HistoryPoint] = [], events: [UsageEvent] = [], teamEvents: [UsageEvent] = []) {
        self.accountId = accountId
        self.history = history
        self.events = events
        self.teamEvents = teamEvents
    }
}

public struct SyncSettings: Equatable, Sendable {
    public var refreshIntervalMinutes: Int
    public var alertThresholds: [Int]
    public var notifyEnabled: Bool
    public var notifyExhaustionRisk: Bool
    public var trayDisplayMode: String
    public var monthlyPlanUsd: Double
    public var usdCnyRate: Double
    public var fieldUpdatedAt: [String: String]
    public init(
        refreshIntervalMinutes: Int = 10,
        alertThresholds: [Int] = [50, 20, 5],
        notifyEnabled: Bool = true,
        notifyExhaustionRisk: Bool = true,
        trayDisplayMode: String = "ring",
        monthlyPlanUsd: Double = 0,
        usdCnyRate: Double = UsageEvents.defaultUsdCnyRate,
        fieldUpdatedAt: [String: String] = [:]
    ) {
        self.refreshIntervalMinutes = max(1, refreshIntervalMinutes)
        self.alertThresholds = alertThresholds.isEmpty ? [50, 20, 5] : alertThresholds
        self.notifyEnabled = notifyEnabled
        self.notifyExhaustionRisk = notifyExhaustionRisk
        let mode = trayDisplayMode.trimmingCharacters(in: .whitespaces).lowercased()
        self.trayDisplayMode = AppConfig.displayModes.contains(mode) ? mode : "ring"
        self.monthlyPlanUsd = UsageEvents.clampMonthlyPlanUsd(monthlyPlanUsd)
        self.usdCnyRate = UsageEvents.clampUsdCnyRate(usdCnyRate)
        self.fieldUpdatedAt = AccountSync.sanitizeFieldUpdatedAt(fieldUpdatedAt)
    }
}

public struct UsageEventMeta: Equatable, Sendable {
    public var lastTimestampMs: Int64
    public var owningUser: String
    public init(lastTimestampMs: Int64 = 0, owningUser: String = "") {
        self.lastTimestampMs = max(0, lastTimestampMs)
        self.owningUser = owningUser
    }
}

public struct SyncSnapshot: Equatable, Sendable {
    public var version: Int
    public var updatedAt: String
    public var deviceId: String
    public var activeAccountId: String
    public var activeAccountUpdatedAt: String
    public var accounts: [SyncAccount]
    public var deleted: [DeletedAccount]
    public var settings: SyncSettings?
    public var usage: [SyncUsage]?
    public var doubaoUsage: [SyncDoubaoUsage]?
    public var doubaoAccounts: [SyncDoubaoAccount]?
    public var eventMeta: [String: UsageEventMeta]?
    public init(
        version: Int = 1,
        updatedAt: String = "",
        deviceId: String = "",
        activeAccountId: String = "",
        activeAccountUpdatedAt: String = "",
        accounts: [SyncAccount] = [],
        deleted: [DeletedAccount] = [],
        settings: SyncSettings? = nil,
        usage: [SyncUsage]? = nil,
        doubaoUsage: [SyncDoubaoUsage]? = nil,
        doubaoAccounts: [SyncDoubaoAccount]? = nil,
        eventMeta: [String: UsageEventMeta]? = nil
    ) {
        self.version = version
        self.updatedAt = updatedAt
        self.deviceId = deviceId
        self.activeAccountId = activeAccountId
        self.activeAccountUpdatedAt = activeAccountUpdatedAt
        self.accounts = accounts
        self.deleted = deleted
        self.settings = settings
        self.usage = usage
        self.doubaoUsage = doubaoUsage
        self.doubaoAccounts = doubaoAccounts
        self.eventMeta = eventMeta
    }
}

public struct SyncStatus: Sendable {
    public var ok: Bool
    public var changed: Bool
    public var pushed: Bool
    public var message: String
    public var path: String
    /// 服务端判定登录凭证失效（refresh token 已被轮换/注销），调用方需要把清空后的会话落回真实配置。
    public var authExpired: Bool
    public init(
        ok: Bool = false,
        changed: Bool = false,
        pushed: Bool = false,
        message: String = "",
        path: String = "",
        authExpired: Bool = false
    ) {
        self.ok = ok
        self.changed = changed
        self.pushed = pushed
        self.message = message
        self.path = path
        self.authExpired = authExpired
    }
}

public enum AccountSync {
    public static let format = "cursortokentray.accounts.v1"
    public static let formatV2 = "cursortokentray.sync.v2"
    public static let filename = "CursorRemain.accounts.sync"
    public static let kdf = "pbkdf2-sha256"
    public static let defaultIterations = 600_000
    public static let minimumDataPassphraseLength = 16
    public static let keyLen = 32
    public static let saltLen = 16
    public static let nonceLen = 12
    public static let tagLen = 16
    public static let syncUsageHistoryDays = 21
    public static let syncUsageEventDays = 120
    public static let syncPlaintextBudget = 360_000
    /// 服务器保存明细（/v1/store）上限 8MB，但弱网下 2MB+ 上传容易超时；上传前裁剪到约 4MB（完整覆盖当前月明细）。
    public static let syncStorePlaintextBudget = 4_000_000
    public static let syncCompressMinBytes = 2048
    public static let settingsFieldKeys = [
        "refresh_interval_minutes",
        "alert_thresholds",
        "notify_enabled",
        "notify_exhaustion_risk",
        "tray_display_mode",
        "monthly_plan_usd",
        "usd_cny_rate",
    ]
    static let fileSuffixes: Set<String> = [".sync", ".json"]

    public static func nowIso(_ now: Date? = nil) -> String {
        let stamp = now ?? Date()
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.timeZone = TimeZone(secondsFromGMT: 0)
        fmt.dateFormat = "yyyy-MM-dd'T'HH:mm:ss.SSS'Z'"
        return fmt.string(from: stamp)
    }

    public static func formatLocal(_ value: String?, format: String = "yyyy-MM-dd HH:mm:ss") -> String {
        guard let stamp = parseIso(value) else {
            return (value ?? "").trimmingCharacters(in: .whitespaces)
        }
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.timeZone = .current
        fmt.dateFormat = format
        return fmt.string(from: stamp)
    }

    public static func parseIso(_ value: String?) -> Date? {
        let text = (value ?? "").trimmingCharacters(in: .whitespaces)
        if text.isEmpty { return nil }
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.timeZone = TimeZone(secondsFromGMT: 0)
        for pattern in ["yyyy-MM-dd'T'HH:mm:ss.SSSXXXXX", "yyyy-MM-dd'T'HH:mm:ssXXXXX", "yyyy-MM-dd'T'HH:mm:ss.SSSZ", "yyyy-MM-dd'T'HH:mm:ssZ"] {
            fmt.dateFormat = pattern
            if let date = fmt.date(from: text) { return date }
        }
        return ISO8601DateFormatter().date(from: text)
    }

    public static func compareIso(_ left: String?, _ right: String?) -> Int {
        RustCore.intValue("compare_iso", ["left": left ?? "", "right": right ?? ""])
    }

    public static func newerIso(_ left: String?, _ right: String?) -> String {
        RustCore.string("newer_iso", ["left": left ?? "", "right": right ?? ""])
    }

    public static func resolveSyncPath(_ path: String) -> String {
        var raw = path.trimmingCharacters(in: .whitespaces)
        if raw.isEmpty { return "" }
        if raw.hasPrefix("~") {
            let home = FileManager.default.homeDirectoryForCurrentUser.path
            let rest = String(raw.dropFirst()).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
            raw = rest.isEmpty ? home : (home as NSString).appendingPathComponent(rest)
        }
        let url = URL(fileURLWithPath: raw)
        let suffix = url.pathExtension.lowercased()
        if raw.hasSuffix("/") || raw.hasSuffix("\\") || url.hasDirectoryPath || !fileSuffixes.contains("." + suffix) {
            return url.appendingPathComponent(filename).path
        }
        if (try? url.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true {
            return url.appendingPathComponent(filename).path
        }
        return url.path
    }

    public static func ensureDeviceId(_ cfg: inout AppConfig) -> String {
        let current = cfg.syncDeviceId.trimmingCharacters(in: .whitespaces)
        if !current.isEmpty { return current }
        cfg.syncDeviceId = UUID().uuidString
        return cfg.syncDeviceId
    }

    public static func sanitizeDeleted(_ raw: [DeletedAccount]) -> [DeletedAccount] {
        var best: [String: String] = [:]
        for item in raw {
            let id = item.id.trimmingCharacters(in: .whitespaces)
            let deletedAt = item.deletedAt.trimmingCharacters(in: .whitespaces)
            if id.isEmpty || deletedAt.isEmpty { continue }
            if let prev = best[id], compareIso(deletedAt, prev) < 0 { continue }
            best[id] = deletedAt
        }
        return best.keys.sorted().map { DeletedAccount(id: $0, deletedAt: best[$0]!) }
    }

    public static func rememberDeleted(_ cfg: inout AppConfig, accountId: String, deletedAt: String? = nil) {
        let id = accountId.trimmingCharacters(in: .whitespaces)
        if id.isEmpty { return }
        var rows = sanitizeDeleted(cfg.deletedAccounts).filter { $0.id != id }
        rows.append(DeletedAccount(id: id, deletedAt: deletedAt ?? nowIso()))
        cfg.deletedAccounts = sanitizeDeleted(rows)
    }

    public static func forgetDeleted(_ cfg: inout AppConfig, accountId: String) {
        let id = accountId.trimmingCharacters(in: .whitespaces)
        cfg.deletedAccounts = sanitizeDeleted(cfg.deletedAccounts).filter { $0.id != id }
    }

    public static func touchAccount(_ account: inout Account, stamp: String? = nil) {
        account.syncUpdatedAt = stamp ?? nowIso()
    }

    public static func snapshotAccount(_ account: Account) -> SyncAccount {
        SyncAccount(
            id: account.id.trimmingCharacters(in: .whitespaces),
            label: account.label.trimmingCharacters(in: .whitespaces),
            email: CursorPasswordLogin.sanitizeEmail(account.email),
            password: account.password,
            token: account.token.trimmingCharacters(in: .whitespaces),
            membershipType: account.membershipType.trimmingCharacters(in: .whitespaces),
            accountKind: account.accountKind,
            tempStartAt: account.tempStartAt.trimmingCharacters(in: .whitespaces),
            tempValidDays: account.tempValidDays,
            tempValidHours: account.tempValidHours,
            actualCny: account.actualCny,
            channel: account.channel,
            syncUpdatedAt: account.syncUpdatedAt.trimmingCharacters(in: .whitespaces),
            labelUpdatedAt: account.labelUpdatedAt.trimmingCharacters(in: .whitespaces),
            lastRemaining: account.lastRemaining,
            lastError: account.lastError,
            usageUpdatedAt: account.usageUpdatedAt,
            billingCycleStart: account.billingCycleStart,
            billingCycleEnd: account.billingCycleEnd
        )
    }

    public static func snapshotAccount(_ account: SyncAccount) -> SyncAccount {
        SyncAccount(
            id: account.id.trimmingCharacters(in: .whitespaces),
            label: account.label.trimmingCharacters(in: .whitespaces),
            email: CursorPasswordLogin.sanitizeEmail(account.email),
            password: account.password,
            token: account.token.trimmingCharacters(in: .whitespaces),
            membershipType: account.membershipType.trimmingCharacters(in: .whitespaces),
            accountKind: account.accountKind,
            tempStartAt: account.tempStartAt.trimmingCharacters(in: .whitespaces),
            tempValidDays: account.tempValidDays,
            tempValidHours: account.tempValidHours,
            actualCny: account.actualCny,
            channel: account.channel,
            syncUpdatedAt: account.syncUpdatedAt.trimmingCharacters(in: .whitespaces),
            labelUpdatedAt: account.labelUpdatedAt.trimmingCharacters(in: .whitespaces),
            lastRemaining: account.lastRemaining,
            lastError: account.lastError,
            usageUpdatedAt: account.usageUpdatedAt,
            billingCycleStart: account.billingCycleStart,
            billingCycleEnd: account.billingCycleEnd
        )
    }

    static func hasUsageFields(_ row: SyncAccount) -> Bool {
        !row.usageUpdatedAt.trimmingCharacters(in: .whitespaces).isEmpty
            || row.lastRemaining != nil
            || !row.billingCycleStart.isEmpty
            || !row.billingCycleEnd.isEmpty
            || !row.lastError.trimmingCharacters(in: .whitespaces).isEmpty
    }

    static func combineAccounts(_ left: SyncAccount, _ right: SyncAccount) -> SyncAccount {
        let identCmp = compareIso(left.syncUpdatedAt, right.syncUpdatedAt)
        let ident = identCmp > 0 ? left : identCmp < 0 ? right : (left.token.isEmpty && !right.token.isEmpty ? right : left)
        let usageCmp = compareIso(left.usageUpdatedAt, right.usageUpdatedAt)
        let usage: SyncAccount
        if usageCmp > 0 { usage = left }
        else if usageCmp < 0 { usage = right }
        else { usage = left.lastRemaining != nil || right.lastRemaining == nil ? left : right }
        var merged = snapshotAccount(ident)
        if merged.email.isEmpty {
            merged.email = CursorPasswordLogin.sanitizeEmail(left.email.isEmpty ? right.email : left.email)
        }
        if merged.password.isEmpty {
            merged.password = left.password.isEmpty ? right.password : left.password
        }
        let labelFrom = Self.chooseLabel(left, right, ident)
        merged.label = labelFrom.label
        merged.labelUpdatedAt = labelFrom.labelUpdatedAt
        merged.lastRemaining = usage.lastRemaining
        merged.lastError = usage.lastError
        merged.usageUpdatedAt = usage.usageUpdatedAt
        merged.billingCycleStart = usage.billingCycleStart
        merged.billingCycleEnd = usage.billingCycleEnd
        return merged
    }

    /// A renamed account keeps its name when the other copy only has a blank or the
    /// email-shaped default. An explicit `labelUpdatedAt` still wins, including a clear.
    static func chooseLabel(_ left: SyncAccount, _ right: SyncAccount, _ ident: SyncAccount) -> SyncAccount {
        if !left.labelUpdatedAt.isEmpty || !right.labelUpdatedAt.isEmpty {
            let cmp = compareIso(left.labelUpdatedAt, right.labelUpdatedAt)
            return cmp > 0 ? left : cmp < 0 ? right : ident
        }
        let leftCustom = isCustomLabel(left.label, email: left.email)
        let rightCustom = isCustomLabel(right.label, email: right.email)
        if leftCustom && !rightCustom { return left }
        if rightCustom && !leftCustom { return right }
        return ident
    }

    static func isCustomLabel(_ label: String, email: String) -> Bool {
        let label = label.trimmingCharacters(in: .whitespaces)
        if label.isEmpty { return false }
        let email = CursorPasswordLogin.sanitizeEmail(email)
        return email.isEmpty || label.caseInsensitiveCompare(email) != .orderedSame
    }

    static func mergeHistory(_ left: [HistoryPoint], _ right: [HistoryPoint]) -> [HistoryPoint] {
        var best: [Int64: HistoryPoint] = [:]
        for src in left + right {
            let key = Int64((src.ts * 1000).rounded())
            if let prev = best[key] {
                if (src.auto != nil || src.api != nil) && prev.auto == nil && prev.api == nil {
                    best[key] = src
                }
            } else {
                best[key] = src
            }
        }
        return best.keys.sorted().compactMap { best[$0] }
    }

    public static func mergeUsage(_ local: [SyncUsage]?, _ remote: [SyncUsage]?, keepIds: Set<String>) -> [SyncUsage]? {
        if local == nil && remote == nil { return nil }
        var rows: [String: SyncUsage] = [:]
        for src in (local ?? []) + (remote ?? []) {
            let aid = src.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty || (!keepIds.isEmpty && !keepIds.contains(aid)) { continue }
            let row = SyncUsage(accountId: aid, history: src.history, events: UsageEvents.merge(src.events, incoming: []), teamEvents: UsageEvents.merge(src.teamEvents, incoming: []))
            if let prev = rows[aid] {
                rows[aid] = SyncUsage(
                    accountId: aid,
                    history: mergeHistory(prev.history, row.history),
                    events: UsageEvents.merge(prev.events, incoming: row.events),
                    teamEvents: UsageEvents.merge(prev.teamEvents, incoming: row.teamEvents)
                )
            } else {
                rows[aid] = row
            }
        }
        return rows.keys.sorted().compactMap { rows[$0] }
    }

    static func snapshotUsageFromFiles(_ accountIds: [String], directory: URL? = nil) -> [SyncUsage] {
        let cutoff = Int64((Date().timeIntervalSince1970 - Double(syncUsageEventDays) * 86_400) * 1000)
        var rows: [SyncUsage] = []
        for aid in accountIds {
            let history = UsageHistory.loadRecent(days: syncUsageHistoryDays, accountId: aid, directory: directory)
            let events = UsageEvents.prune(UsageEvents.load(accountId: aid, teamScope: false, directory: directory), minTimestampMs: cutoff)
            let team = UsageEvents.prune(UsageEvents.load(accountId: aid, teamScope: true, directory: directory), minTimestampMs: cutoff)
            if history.isEmpty && events.isEmpty && team.isEmpty { continue }
            rows.append(SyncUsage(accountId: aid, history: history, events: events, teamEvents: team))
        }
        return rows
    }

    static func applyUsageToFiles(_ usage: [SyncUsage]?, keepIds: Set<String>, directory: URL? = nil) -> Bool {
        guard let usage else { return false }
        var changed = false
        let nowMs = Int64(Date().timeIntervalSince1970 * 1000)
        for src in usage {
            let aid = src.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty || !keepIds.contains(aid) { continue }
            if UsageHistory.replace(src.history, accountId: aid, directory: directory) { changed = true }
            // 同步快照为了体积只带近 21 天，回写时必须并进本地已有明细，
            // 否则每轮云同步都会把更早的历史从本地删掉（报表里那些日期就永远空了）。
            // 只有真正写入/裁剪了文件才算 changed，否则每轮同步都会白白刷新一次。
            if UsageEvents.mergeIntoFile(src.events, accountId: aid, teamScope: false, directory: directory, nowMs: nowMs) { changed = true }
            if UsageEvents.mergeIntoFile(src.teamEvents, accountId: aid, teamScope: true, directory: directory, nowMs: nowMs) { changed = true }
        }
        return changed
    }

    static func usageIdentity(_ usage: [SyncUsage]?) -> String {
        guard let usage else { return "" }
        return usage.sorted { $0.accountId < $1.accountId }.map { row in
            let hist = row.history.sorted { $0.ts < $1.ts }.map { p in
                let ts = Int64((p.ts * 100).rounded())
                let rem = Int64((p.remaining * 10000).rounded())
                let auto = p.auto.map { String(Int64(($0 * 10000).rounded())) } ?? "-1"
                let api = p.api.map { String(Int64(($0 * 10000).rounded())) } ?? "-1"
                return "\(ts):\(rem):\(auto):\(api)"
            }.joined(separator: ",")
            let events = row.events.map(\.id).sorted().joined(separator: ",")
            let team = row.teamEvents.map(\.id).sorted().joined(separator: ",")
            return "\(row.accountId)\n\(hist)\n\(events)\n\(team)"
        }.joined(separator: "|")
    }

    public static func sanitizeFieldUpdatedAt(_ raw: [String: String]?) -> [String: String] {
        var out: [String: String] = [:]
        guard let raw else { return out }
        for key in settingsFieldKeys {
            let stamp = (raw[key] ?? "").trimmingCharacters(in: .whitespaces)
            if !stamp.isEmpty, parseIso(stamp) != nil { out[key] = stamp }
        }
        return out
    }

    public static func snapshotSettings(_ cfg: AppConfig) -> SyncSettings {
        SyncSettings(
            refreshIntervalMinutes: max(1, cfg.refreshIntervalMinutes),
            alertThresholds: cfg.alertThresholds.isEmpty ? [50, 20, 5] : cfg.alertThresholds,
            notifyEnabled: cfg.notifyEnabled,
            notifyExhaustionRisk: cfg.notifyExhaustionRisk,
            trayDisplayMode: cfg.trayDisplayMode,
            monthlyPlanUsd: cfg.monthlyPlanUsd,
            usdCnyRate: cfg.usdCnyRate,
            fieldUpdatedAt: cfg.settingsFieldUpdatedAt
        )
    }

    public static func applySettings(_ cfg: inout AppConfig, _ settings: SyncSettings?) {
        guard let settings else { return }
        let row = SyncSettings(
            refreshIntervalMinutes: settings.refreshIntervalMinutes,
            alertThresholds: settings.alertThresholds,
            notifyEnabled: settings.notifyEnabled,
            notifyExhaustionRisk: settings.notifyExhaustionRisk,
            trayDisplayMode: settings.trayDisplayMode,
            monthlyPlanUsd: settings.monthlyPlanUsd,
            usdCnyRate: settings.usdCnyRate,
            fieldUpdatedAt: settings.fieldUpdatedAt
        )
        cfg.refreshIntervalMinutes = row.refreshIntervalMinutes
        cfg.alertThresholds = row.alertThresholds
        cfg.notifyEnabled = row.notifyEnabled
        cfg.notifyExhaustionRisk = row.notifyExhaustionRisk
        cfg.trayDisplayMode = row.trayDisplayMode
        cfg.monthlyPlanUsd = row.monthlyPlanUsd
        cfg.usdCnyRate = row.usdCnyRate
        if !row.fieldUpdatedAt.isEmpty { cfg.settingsFieldUpdatedAt = row.fieldUpdatedAt }
    }

    public static func touchActiveAccount(_ cfg: inout AppConfig, stamp: String? = nil) {
        cfg.activeAccountUpdatedAt = stamp ?? nowIso()
    }

    public static func touchChangedSettings(_ cfg: inout AppConfig, previous: SyncSettings, stamp: String? = nil) {
        let when = stamp ?? nowIso()
        let before = previous
        let after = snapshotSettings(cfg)
        var stamps = sanitizeFieldUpdatedAt(cfg.settingsFieldUpdatedAt)
        for key in settingsFieldKeys {
            if settingsFieldValue(before, key) != settingsFieldValue(after, key) {
                stamps[key] = when
            }
        }
        cfg.settingsFieldUpdatedAt = stamps
    }

    static func settingsFieldValue(_ row: SyncSettings, _ key: String) -> String {
        switch key {
        case "refresh_interval_minutes": return String(row.refreshIntervalMinutes)
        case "alert_thresholds": return row.alertThresholds.map(String.init).joined(separator: ",")
        case "notify_enabled": return row.notifyEnabled ? "1" : "0"
        case "notify_exhaustion_risk": return row.notifyExhaustionRisk ? "1" : "0"
        case "tray_display_mode": return row.trayDisplayMode
        case "monthly_plan_usd": return String(row.monthlyPlanUsd)
        case "usd_cny_rate": return String(row.usdCnyRate)
        default: return ""
        }
    }

    static func setSettingsField(_ row: inout SyncSettings, _ key: String, from src: SyncSettings) {
        switch key {
        case "refresh_interval_minutes": row.refreshIntervalMinutes = src.refreshIntervalMinutes
        case "alert_thresholds": row.alertThresholds = src.alertThresholds
        case "notify_enabled": row.notifyEnabled = src.notifyEnabled
        case "notify_exhaustion_risk": row.notifyExhaustionRisk = src.notifyExhaustionRisk
        case "tray_display_mode": row.trayDisplayMode = src.trayDisplayMode
        case "monthly_plan_usd": row.monthlyPlanUsd = src.monthlyPlanUsd
        case "usd_cny_rate": row.usdCnyRate = src.usdCnyRate
        default: break
        }
    }

    public static func mergeSettings(_ local: SyncSettings?, _ remote: SyncSettings?, localFallback: String, remoteFallback: String) -> SyncSettings? {
        if local == nil && remote == nil { return nil }
        guard let local else { return remote }
        guard let remote else { return local }
        var merged = SyncSettings()
        var stamps: [String: String] = [:]
        for key in settingsFieldKeys {
            let lAt = local.fieldUpdatedAt[key] ?? localFallback
            let rAt = remote.fieldUpdatedAt[key] ?? remoteFallback
            if compareIso(rAt, lAt) > 0 {
                setSettingsField(&merged, key, from: remote)
                if !rAt.isEmpty { stamps[key] = rAt }
            } else {
                setSettingsField(&merged, key, from: local)
                if !lAt.isEmpty { stamps[key] = lAt }
            }
        }
        merged.fieldUpdatedAt = sanitizeFieldUpdatedAt(stamps)
        return merged
    }

    public static func settingsIdentity(_ settings: SyncSettings?) -> String {
        guard let settings else { return "" }
        return "\(settings.refreshIntervalMinutes)\n\(settings.alertThresholds.map(String.init).joined(separator: ","))\n\(settings.notifyEnabled)\n\(settings.notifyExhaustionRisk)\n\(settings.trayDisplayMode)\n\(settings.monthlyPlanUsd)\n\(settings.usdCnyRate)"
    }

    /// 只含账号、设置和豆包元数据的轻量快照：不含用量明细，用于同步完成后的配置合并。
    public static func snapshotConfigOnly(_ cfg: AppConfig) -> SyncSnapshot {
        var accounts: [SyncAccount] = []
        for acc in cfg.accounts where acc.isCursor {
            let row = snapshotAccount(acc)
            if row.id.isEmpty || row.token.isEmpty { continue }
            accounts.append(row)
        }
        let doubaoAccounts = cfg.doubaoAccounts.map { acc in
            SyncDoubaoAccount(
                id: acc.id,
                label: acc.displayLabel,
                membershipType: acc.membershipType,
                lastRemaining: acc.lastRemaining,
                availablePoints: acc.availablePoints,
                quotaDetails: acc.quotaDetails,
                usageUpdatedAt: acc.usageUpdatedAt,
                lastError: acc.lastError,
                hasToken: !acc.token.trimmingCharacters(in: .whitespaces).isEmpty
            )
        }
        return SyncSnapshot(
            updatedAt: cfg.syncLastAt,
            deviceId: cfg.syncDeviceId,
            activeAccountId: cfg.activeAccountId,
            activeAccountUpdatedAt: cfg.activeAccountUpdatedAt,
            accounts: accounts,
            deleted: sanitizeDeleted(cfg.deletedAccounts),
            settings: snapshotSettings(cfg),
            usage: nil,
            doubaoUsage: nil,
            doubaoAccounts: doubaoAccounts.isEmpty ? nil : doubaoAccounts
        )
    }

    public static func snapshotFromConfig(_ cfg: AppConfig, directory: URL? = nil) -> SyncSnapshot {
        var accounts: [SyncAccount] = []
        for acc in cfg.accounts {
            // 豆包账号本期不参与云同步：旧客户端不认识 provider，会把 Cookie
            // 当成 Gork Build Token 发给 cursor.com。
            guard acc.isCursor else { continue }
            let row = snapshotAccount(acc)
            if row.id.isEmpty || row.token.isEmpty { continue }
            accounts.append(row)
        }
        let doubaoRows = DoubaoUsageStore.rows(config: cfg, directory: directory)
        let doubaoAccounts = cfg.doubaoAccounts.map { acc in
            SyncDoubaoAccount(
                id: acc.id,
                label: acc.displayLabel,
                membershipType: acc.membershipType,
                lastRemaining: acc.lastRemaining,
                availablePoints: acc.availablePoints,
                quotaDetails: acc.quotaDetails,
                usageUpdatedAt: acc.usageUpdatedAt,
                lastError: acc.lastError,
                hasToken: !acc.token.trimmingCharacters(in: .whitespaces).isEmpty
            )
        }
        return SyncSnapshot(
            updatedAt: cfg.syncLastAt,
            deviceId: cfg.syncDeviceId,
            activeAccountId: cfg.activeAccountId,
            activeAccountUpdatedAt: cfg.activeAccountUpdatedAt,
            accounts: accounts,
            deleted: sanitizeDeleted(cfg.deletedAccounts),
            settings: snapshotSettings(cfg),
            usage: snapshotUsageFromFiles(accounts.map(\.id), directory: directory),
            doubaoUsage: doubaoRows.isEmpty ? nil : doubaoRows,
            doubaoAccounts: doubaoAccounts.isEmpty ? nil : doubaoAccounts
        )
    }

    public static func doubaoAccountsIdentity(_ rows: [SyncDoubaoAccount]?) -> String {
        guard let rows, !rows.isEmpty else { return "" }
        return rows.sorted { $0.id < $1.id }.map { row in
            "\(row.id)\n\(row.label)\n\(row.membershipType)\n\(row.lastRemaining ?? -1)\n\(row.availablePoints ?? -1)\n\(DoubaoQuotaDetail.signature(row.quotaDetails))\n\(row.usageUpdatedAt)\n\(row.lastError)\n\(row.hasToken)"
        }.joined(separator: "|")
    }

    public static func snapshotIdentity(_ snap: SyncSnapshot) -> String {
        let accounts = snap.accounts.sorted { $0.id < $1.id }.map {
            "\($0.id)\n\($0.label)\n\($0.email)\n\($0.password)\n\($0.token)\n\($0.membershipType)\n\($0.accountKind)\n\($0.tempStartAt)\n\($0.tempValidDays)\n\($0.tempValidHours)\n\($0.actualCny)\n\($0.channel)\n\($0.syncUpdatedAt)\n\($0.labelUpdatedAt)\n\($0.lastRemaining ?? -1)\n\($0.lastError)\n\($0.usageUpdatedAt)\n\($0.billingCycleStart)\n\($0.billingCycleEnd)"
        }.joined(separator: "|")
        let deleted = snap.deleted.sorted { $0.id < $1.id }.map { "\($0.id)\n\($0.deletedAt)" }.joined(separator: "|")
        return "\(snap.activeAccountId)\n\(accounts)\n\(deleted)\n\(settingsIdentity(snap.settings))\n\(usageIdentity(snap.usage))\n\(DoubaoUsageStore.identity(snap.doubaoUsage))\n\(doubaoAccountsIdentity(snap.doubaoAccounts))"
    }

    public static func mergeSnapshots(_ local: SyncSnapshot, _ remote: SyncSnapshot) -> SyncSnapshot {
        snapshotFromRust(RustCore.object("merge_sync_snapshots", ["local": snapshotPayload(local), "remote": snapshotPayload(remote)]))
    }

    static func usagePayload(_ rows: [SyncUsage]) -> [[String: Any]] {
        rows.map { row in
            [
                "account_id": row.accountId,
                "history": row.history.map { ["ts": $0.ts, "remaining": $0.remaining, "auto": $0.auto as Any, "api": $0.api as Any] },
                "events": row.events.map(eventPayload),
                "team_events": row.teamEvents.map(eventPayload),
            ]
        }
    }

    static func doubaoUsagePayload(_ rows: [SyncDoubaoUsage]) -> [[String: Any]] {
        rows.map { row in
            [
                "account_id": row.accountId,
                "label": row.label,
                "records": row.records.map(\.dict),
            ]
        }
    }

    static func snapshotPayload(_ snap: SyncSnapshot) -> [String: Any] {
        [
            "updated_at": snap.updatedAt,
            "device_id": snap.deviceId,
            "active_account_id": snap.activeAccountId,
            "active_account_updated_at": snap.activeAccountUpdatedAt,
            "accounts": snap.accounts.map { account in
                [
                    "id": account.id, "label": account.label, "email": account.email, "password": account.password,
                    "token": account.token, "membership_type": account.membershipType, "account_kind": account.accountKind,
                    "temp_start_at": account.tempStartAt, "temp_valid_days": account.tempValidDays,
                    "temp_valid_hours": account.tempValidHours, "actual_cny": account.actualCny, "channel": account.channel,
                    "sync_updated_at": account.syncUpdatedAt, "label_updated_at": account.labelUpdatedAt,
                    "last_remaining": account.lastRemaining as Any,
                    "last_error": account.lastError, "usage_updated_at": account.usageUpdatedAt,
                    "billing_cycle_start": account.billingCycleStart, "billing_cycle_end": account.billingCycleEnd,
                ]
            },
            "deleted": snap.deleted.map { ["id": $0.id, "deleted_at": $0.deletedAt] },
            "settings": snap.settings.map { settings in
                [
                    "refresh_interval_minutes": settings.refreshIntervalMinutes,
                    "alert_thresholds": settings.alertThresholds,
                    "notify_enabled": settings.notifyEnabled,
                    "notify_exhaustion_risk": settings.notifyExhaustionRisk,
                    "tray_display_mode": settings.trayDisplayMode,
                    "monthly_plan_usd": settings.monthlyPlanUsd,
                    "usd_cny_rate": settings.usdCnyRate,
                    "field_updated_at": settings.fieldUpdatedAt,
                ] as [String: Any]
            } as Any,
            "usage": snap.usage.map(usagePayload) as Any,
            "doubao_usage": snap.doubaoUsage.map(doubaoUsagePayload) as Any,
            "doubao_accounts": snap.doubaoAccounts?.map { row in
                [
                    "id": row.id,
                    "label": row.label,
                    "membership_type": row.membershipType,
                    "last_remaining": row.lastRemaining as Any,
                    "available_points": row.availablePoints.map { $0 as Any } ?? NSNull(),
                    "quota_details": row.quotaDetails.map(\.dict),
                    "usage_updated_at": row.usageUpdatedAt,
                    "last_error": row.lastError,
                    "has_token": row.hasToken,
                ] as [String: Any]
            } as Any,
        ]
    }

    static func eventPayload(_ event: UsageEvent) -> [String: Any] {
        [
            "id": event.id, "timestamp_ms": NSNumber(value: event.timestampMs), "model": event.model, "kind": event.kind,
            "user_email": event.userEmail, "owning_user": event.owningUser, "tokens": event.tokens,
            "input_tokens": event.inputTokens, "output_tokens": event.outputTokens,
            "cache_write_tokens": event.cacheWriteTokens, "cache_read_tokens": event.cacheReadTokens,
            "charged_cents": event.chargedCents as Any, "total_cents": event.totalCents as Any,
            "is_headless": event.isHeadless, "is_chargeable": event.isChargeable,
        ]
    }

    static func snapshotFromRust(_ raw: [String: Any]) -> SyncSnapshot {
        var snap = parseSnapshot(raw)
        if let rows = raw["usage"] as? [[String: Any]] {
            snap.usage = rows.map { row in
                let history = (row["history"] as? [[String: Any]] ?? []).compactMap { point -> HistoryPoint? in
                    guard let ts = point["ts"] as? Double ?? (point["ts"] as? NSNumber)?.doubleValue,
                          let remaining = point["remaining"] as? Double ?? (point["remaining"] as? NSNumber)?.doubleValue else { return nil }
                    return HistoryPoint(ts: ts, remaining: remaining, auto: point["auto"] as? Double ?? (point["auto"] as? NSNumber)?.doubleValue, api: point["api"] as? Double ?? (point["api"] as? NSNumber)?.doubleValue)
                }
                return SyncUsage(
                    accountId: row["account_id"] as? String ?? "",
                    history: history,
                    events: (row["events"] as? [[String: Any]] ?? []).map(UsageEvents.eventFromRust),
                    teamEvents: (row["team_events"] as? [[String: Any]] ?? []).map(UsageEvents.eventFromRust)
                )
            }
        }
        return snap
    }

    @discardableResult
    public static func applySnapshotToConfig(_ cfg: inout AppConfig, _ snap: SyncSnapshot, directory: URL? = nil, writeUsageFiles: Bool = true) -> Bool {
        let before = cfg.accounts.map { "\($0.id)\n\($0.token)\n\($0.label)\n\($0.labelUpdatedAt)\n\($0.email)\n\($0.password)\n\($0.membershipType)\n\($0.accountKind)\n\($0.tempStartAt)\n\($0.tempValidDays)\n\($0.tempValidHours)\n\($0.actualCny)\n\($0.channel)\n\($0.syncUpdatedAt)\n\($0.lastRemaining ?? -1)\n\($0.usageUpdatedAt)\n\($0.billingCycleStart)\n\($0.billingCycleEnd)" }.joined(separator: "|")
        let beforeSettings = settingsIdentity(snapshotSettings(cfg))
        var existing: [String: Account] = [:]
        for acc in cfg.accounts { existing[acc.id] = acc }
        var merged: [Account] = []
        for row in snap.accounts {
            let ident = snapshotAccount(row)
            if ident.id.isEmpty || ident.token.isEmpty { continue }
            if var old = existing[ident.id] {
                old.token = ident.token
                old.label = ident.label
                if !ident.email.isEmpty { old.email = ident.email }
                if !ident.password.isEmpty { old.password = ident.password }
                if !ident.membershipType.isEmpty { old.membershipType = ident.membershipType }
                old.accountKind = ident.accountKind
                old.tempStartAt = ident.tempStartAt
                old.tempValidDays = ident.tempValidDays
                old.tempValidHours = ident.tempValidHours
                old.actualCny = ident.actualCny
                old.channel = ident.channel
                old.syncUpdatedAt = ident.syncUpdatedAt
                old.labelUpdatedAt = ident.labelUpdatedAt
                applyUsageFields(&old, ident)
                merged.append(old)
            } else {
                var acc = Account(
                    id: ident.id,
                    label: ident.label,
                    email: ident.email,
                    password: ident.password,
                    token: ident.token,
                    membershipType: ident.membershipType,
                    accountKind: ident.accountKind,
                    tempStartAt: ident.tempStartAt,
                    tempValidDays: ident.tempValidDays,
                    tempValidHours: ident.tempValidHours,
                    actualCny: ident.actualCny,
                    channel: ident.channel
                )
                acc.syncUpdatedAt = ident.syncUpdatedAt
                acc.labelUpdatedAt = ident.labelUpdatedAt
                applyUsageFields(&acc, ident)
                merged.append(acc)
            }
        }
        // 不参与同步的本地账号（豆包）原样保留，不能被整体替换删掉。
        let localOnly = cfg.accounts.filter { !$0.isCursor }
        cfg.accounts = merged + localOnly
        cfg.deletedAccounts = sanitizeDeleted(snap.deleted)
        let ids = Set(merged.map(\.id))
        if ids.contains(snap.activeAccountId) { cfg.activeAccountId = snap.activeAccountId }
        else { cfg.activeAccountId = merged.first?.id ?? "" }
        applySettings(&cfg, snap.settings)
        cfg.activeAccountUpdatedAt = snap.activeAccountUpdatedAt
        let usageChanged = writeUsageFiles ? applyUsageToFiles(snap.usage, keepIds: ids, directory: directory) : false
        let doubaoIds = Set(cfg.accounts.filter(\.isDoubao).map(\.id))
        let doubaoChanged = writeUsageFiles ? DoubaoUsageStore.applyToFiles(snap.doubaoUsage, knownIds: doubaoIds, directory: directory) : false
        let doubaoMetaChanged = applyDoubaoAccounts(snap.doubaoAccounts, to: &cfg)
        cfg.syncLegacyFields()
        let after = cfg.accounts.map { "\($0.id)\n\($0.token)\n\($0.label)\n\($0.labelUpdatedAt)\n\($0.email)\n\($0.password)\n\($0.membershipType)\n\($0.accountKind)\n\($0.tempStartAt)\n\($0.tempValidDays)\n\($0.tempValidHours)\n\($0.actualCny)\n\($0.channel)\n\($0.syncUpdatedAt)\n\($0.lastRemaining ?? -1)\n\($0.usageUpdatedAt)\n\($0.billingCycleStart)\n\($0.billingCycleEnd)" }.joined(separator: "|")
        return before != after || beforeSettings != settingsIdentity(snapshotSettings(cfg)) || usageChanged || doubaoChanged || doubaoMetaChanged
    }

    /// 把云端合并后的豆包额度元数据写回本机账号（只更新比本机更新的额度快照；Cookie 永远只留在本机）。
    @discardableResult
    static func applyDoubaoAccounts(_ rows: [SyncDoubaoAccount]?, to cfg: inout AppConfig) -> Bool {
        guard let rows, !rows.isEmpty else { return false }
        var changed = false
        let byId = Dictionary(uniqueKeysWithValues: rows.map { ($0.id, $0) })
        for idx in cfg.accounts.indices where cfg.accounts[idx].isDoubao {
            let id = cfg.accounts[idx].id
            guard let row = byId[id] else { continue }
            if !row.membershipType.isEmpty, cfg.accounts[idx].membershipType != row.membershipType {
                cfg.accounts[idx].membershipType = row.membershipType
                changed = true
            }
            if cfg.accounts[idx].label.trimmingCharacters(in: .whitespaces).isEmpty, !row.label.isEmpty {
                cfg.accounts[idx].label = row.label
                changed = true
            }
            var localAt = cfg.accounts[idx].usageUpdatedAt
            let remoteAt = row.usageUpdatedAt
            if remoteAt > localAt || (remoteAt == localAt && cfg.accounts[idx].lastRemaining == nil && row.lastRemaining != nil) {
                cfg.accounts[idx].lastRemaining = row.lastRemaining
                cfg.accounts[idx].availablePoints = row.availablePoints
                cfg.accounts[idx].quotaDetails = DoubaoQuotaDetail.clean(row.quotaDetails)
                cfg.accounts[idx].usageUpdatedAt = remoteAt
                cfg.accounts[idx].lastError = row.lastError
                localAt = remoteAt
                changed = true
            } else {
                if remoteAt == localAt, cfg.accounts[idx].availablePoints == nil, row.availablePoints != nil {
                    cfg.accounts[idx].availablePoints = row.availablePoints
                    changed = true
                }
                if remoteAt == localAt, cfg.accounts[idx].quotaDetails.isEmpty, !row.quotaDetails.isEmpty {
                    cfg.accounts[idx].quotaDetails = DoubaoQuotaDetail.clean(row.quotaDetails)
                    changed = true
                }
            }
        }
        return changed
    }

    /// Fold a finished sync back onto the config the user has open.
    /// Accounts imported or deleted after the request started stay with that live copy.
    /// Returns whether the live account set differed from the synced copy, so the
    /// caller can upload the accounts the in-flight request never saw.
    @discardableResult
    public static func adoptReconciled(_ live: inout AppConfig, _ reconciled: AppConfig) -> Bool {
        // 只比较 Gork Build 账号：豆包账号不参与同步，不能被当成「同步后多出来的账号」。
        let reconciledIds = Set(reconciled.cursorAccounts.map(\.id))
        // 账号/设置做一次轻量合并即可；用量文件在同步阶段已经写入，没必要在主线程再读一遍
        // 十几 MB 的 JSONL 并重新跑一次完整快照。
        let combined = mergeSnapshots(snapshotConfigOnly(live), snapshotConfigOnly(reconciled))
        _ = applySnapshotToConfig(&live, combined, writeUsageFiles: false)
        live.syncLastAt = reconciled.syncLastAt
        live.syncLastError = reconciled.syncLastError
        live.cloudRevision = reconciled.cloudRevision
        live.syncStorage = reconciled.syncStorage
        if !reconciled.syncDeviceId.isEmpty { live.syncDeviceId = reconciled.syncDeviceId }
        live.cloudEmail = reconciled.cloudEmail
        live.cloudAccessToken = reconciled.cloudAccessToken
        live.cloudRefreshToken = reconciled.cloudRefreshToken
        live.syncSecret = reconciled.syncSecret
        live.syncEnabled = reconciled.syncEnabled
        live.syncSecretDecryptFailed = reconciled.syncSecretDecryptFailed
        live.cloudAccessDecryptFailed = reconciled.cloudAccessDecryptFailed
        live.cloudRefreshDecryptFailed = reconciled.cloudRefreshDecryptFailed
        live.decryptError = reconciled.decryptError
        return Set(live.cursorAccounts.map(\.id)) != reconciledIds
    }

    /// Restore the account the user picked while a merge was applying the snapshot.
    /// Settings and background reconcile work on a copied `AppConfig`, so callers
    /// must pass the live store's `activeAccountId` rather than the copy.
    @discardableResult
    public static func keepLiveActiveAccount(_ cfg: inout AppConfig, startedActive: String, liveActive: String) -> Bool {
        let started = startedActive.trimmingCharacters(in: .whitespaces)
        let live = liveActive.trimmingCharacters(in: .whitespaces)
        if live.isEmpty || live == started { return false }
        guard cfg.cursorAccounts.contains(where: { $0.id == live }) else { return false }
        if cfg.activeAccountId == live { return false }
        cfg.activeAccountId = live
        cfg.syncLegacyFields()
        return true
    }

    static func applyUsageFields(_ account: inout Account, _ ident: SyncAccount) {
        guard hasUsageFields(ident) else { return }
        account.lastRemaining = ident.lastRemaining
        account.lastError = ident.lastError
        account.usageUpdatedAt = ident.usageUpdatedAt
        account.billingCycleStart = ident.billingCycleStart
        account.billingCycleEnd = ident.billingCycleEnd
        if parseIso(account.usageUpdatedAt) != nil, compareIso(account.updatedAt, account.usageUpdatedAt) < 0 {
            account.updatedAt = account.usageUpdatedAt
        }
    }

    public static func deriveKey(passphrase: String, salt: Data, iterations: Int = defaultIterations) throws -> Data {
        if passphrase.isEmpty { throw CursorAPIError("同步口令不能为空") }
        if iterations < 1000 { throw CursorAPIError("KDF 迭代次数过低") }
        #if canImport(CommonCrypto)
        var derived = Data(count: keyLen)
        let status = derived.withUnsafeMutableBytes { derivedPtr in
            salt.withUnsafeBytes { saltPtr in
                passphrase.withCString { passPtr in
                    CCKeyDerivationPBKDF(
                        CCPBKDFAlgorithm(kCCPBKDF2),
                        passPtr,
                        passphrase.lengthOfBytes(using: .utf8),
                        saltPtr.bindMemory(to: UInt8.self).baseAddress,
                        salt.count,
                        CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA256),
                        UInt32(iterations),
                        derivedPtr.bindMemory(to: UInt8.self).baseAddress,
                        keyLen
                    )
                }
            }
        }
        if status != kCCSuccess { throw CursorAPIError("无法派生同步密钥") }
        return derived
        #else
        throw CursorAPIError("当前平台无法加密同步文件")
        #endif
    }

    public static func generateDataPassphrase() -> String {
        var bytes = [UInt8](repeating: 0, count: 32)
        guard SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes) == errSecSuccess else {
            return UUID().uuidString + UUID().uuidString
        }
        return Data(bytes).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }

    static func canonicalString(_ value: String) -> String {
        var out: [UInt8] = []
        out.reserveCapacity(value.utf8.count + 2)
        out.append(0x22)
        for byte in value.utf8 {
            switch byte {
            case 0x22: out.append(contentsOf: [0x5c, 0x22])
            case 0x5c: out.append(contentsOf: [0x5c, 0x5c])
            case 0x08: out.append(contentsOf: [0x5c, 0x62])
            case 0x09: out.append(contentsOf: [0x5c, 0x74])
            case 0x0a: out.append(contentsOf: [0x5c, 0x6e])
            case 0x0c: out.append(contentsOf: [0x5c, 0x66])
            case 0x0d: out.append(contentsOf: [0x5c, 0x72])
            case 0x00...0x1f:
                let hex: [UInt8] = Array("0123456789abcdef".utf8)
                out.append(contentsOf: [0x5c, 0x75, 0x30, 0x30, hex[Int(byte >> 4)], hex[Int(byte & 0x0f)]])
            default:
                out.append(byte)
            }
        }
        out.append(0x22)
        return String(decoding: out, as: UTF8.self)
    }

    public static func canonicalJSON(_ snap: SyncSnapshot) -> String {
        let q = canonicalString
        let accounts = snap.accounts.map { acc in
            var extra = ""
            if AccountValidity.sanitizeKind(acc.accountKind) != AccountValidity.longTerm
                || !acc.tempStartAt.isEmpty
                || acc.tempValidDays != 0
                || acc.tempValidHours != 0
            {
                extra += ",\"account_kind\":\(q(AccountValidity.sanitizeKind(acc.accountKind))),\"temp_start_at\":\(q(acc.tempStartAt)),\"temp_valid_days\":\(acc.tempValidDays),\"temp_valid_hours\":\(acc.tempValidHours)"
            }
            if acc.actualCny != 0 {
                extra += ",\"actual_cny\":\(canonicalNumber(acc.actualCny))"
            }
            if !acc.channel.isEmpty {
                extra += ",\"channel\":\(q(acc.channel))"
            }
            if !acc.labelUpdatedAt.isEmpty {
                extra += ",\"label_updated_at\":\(q(acc.labelUpdatedAt))"
            }
            if !acc.email.isEmpty {
                extra += ",\"email\":\(q(acc.email))"
            }
            if !acc.password.isEmpty {
                extra += ",\"password\":\(q(acc.password))"
            }
            if let remaining = acc.lastRemaining {
                extra += ",\"last_remaining\":\(canonicalNumber(remaining))"
            }
            if !acc.lastError.isEmpty {
                extra += ",\"last_error\":\(q(acc.lastError))"
            }
            if !acc.usageUpdatedAt.isEmpty {
                extra += ",\"usage_updated_at\":\(q(acc.usageUpdatedAt))"
            }
            if !acc.billingCycleStart.isEmpty {
                extra += ",\"billing_cycle_start\":\(q(acc.billingCycleStart))"
            }
            if !acc.billingCycleEnd.isEmpty {
                extra += ",\"billing_cycle_end\":\(q(acc.billingCycleEnd))"
            }
            return "{\"id\":\(q(acc.id)),\"label\":\(q(acc.label)),\"membership_type\":\(q(acc.membershipType)),\"sync_updated_at\":\(q(acc.syncUpdatedAt)),\"token\":\(q(acc.token))\(extra)}"
        }.joined(separator: ",")
        let deleted = snap.deleted.map { d in
            "{\"deleted_at\":\(q(d.deletedAt)),\"id\":\(q(d.id))}"
        }.joined(separator: ",")
        var settings = ""
        if let row = snap.settings {
            let thresholds = row.alertThresholds.map(String.init).joined(separator: ",")
            var fieldAt = ""
            if !row.fieldUpdatedAt.isEmpty {
                let pairs = row.fieldUpdatedAt.keys.sorted().map { key in
                    "\(q(key)):\(q(row.fieldUpdatedAt[key] ?? ""))"
                }.joined(separator: ",")
                fieldAt = ",\"field_updated_at\":{\(pairs)}"
            }
            settings = ",\"settings\":{\"alert_thresholds\":[\(thresholds)]\(fieldAt),\"monthly_plan_usd\":\(canonicalNumber(row.monthlyPlanUsd)),\"notify_enabled\":\(row.notifyEnabled),\"notify_exhaustion_risk\":\(row.notifyExhaustionRisk),\"refresh_interval_minutes\":\(row.refreshIntervalMinutes),\"tray_display_mode\":\(q(row.trayDisplayMode)),\"usd_cny_rate\":\(canonicalNumber(row.usdCnyRate))}"
        }
        var usage = ""
        if let rows = snap.usage, !rows.isEmpty {
            let packed = rows.map { u -> String in
                let hist = u.history.map { p -> String in
                    let auto = p.auto.map(canonicalNumber) ?? "null"
                    let api = p.api.map(canonicalNumber) ?? "null"
                    return "{\"api\":\(api),\"auto\":\(auto),\"remaining\":\(canonicalNumber(p.remaining)),\"ts\":\(canonicalNumber(p.ts))}"
                }.joined(separator: ",")
                let evs = u.events.map { canonicalEvent($0, q: q) }.joined(separator: ",")
                let team = u.teamEvents.map { canonicalEvent($0, q: q) }.joined(separator: ",")
                return "{\"account_id\":\(q(u.accountId)),\"events\":[\(evs)],\"history\":[\(hist)],\"team_events\":[\(team)]}"
            }.joined(separator: ",")
            usage = ",\"usage\":[\(packed)]"
        }
        var doubaoUsage = ""
        if let rows = snap.doubaoUsage, !rows.isEmpty {
            let packed = rows.sorted { $0.accountId < $1.accountId }.map { row -> String in
                let records = row.records.sorted {
                    $0.timestampMs != $1.timestampMs ? $0.timestampMs > $1.timestampMs : $0.id < $1.id
                }.map { canonicalDoubaoRecord($0, q: q) }.joined(separator: ",")
                return "{\"account_id\":\(q(row.accountId)),\"label\":\(q(row.label)),\"records\":[\(records)]}"
            }.joined(separator: ",")
            doubaoUsage = ",\"doubao_usage\":[\(packed)]"
        }
        var doubaoAccounts = ""
        if let rows = snap.doubaoAccounts, !rows.isEmpty {
            let packed = rows.sorted { $0.id < $1.id }.map { row -> String in
                let remaining = row.lastRemaining.map(canonicalNumber) ?? "null"
                let points = row.availablePoints.map(canonicalNumber) ?? "null"
                let tokenFlag = row.hasToken ? "true" : "false"
                let details = DoubaoQuotaDetail.clean(row.quotaDetails)
                var detailsJson = ""
                if !details.isEmpty {
                    let packedDetails = details.map { d -> String in
                        let end = d.endTime.map(String.init) ?? "null"
                        return "{\"category\":\(d.category),\"end_time\":\(end),\"group\":\(q(d.group)),\"name\":\(q(d.name)),\"remaining\":\(d.remaining.map(canonicalNumber) ?? "null"),\"time_type\":\(d.timeType),\"total\":\(d.total.map(canonicalNumber) ?? "null"),\"used\":\(d.used.map(canonicalNumber) ?? "null"),\"used_percent\":\(d.usedPercent.map(canonicalNumber) ?? "null")}"
                    }.joined(separator: ",")
                    detailsJson = ",\"quota_details\":[\(packedDetails)]"
                }
                return "{\"available_points\":\(points),\"has_token\":\(tokenFlag),\"id\":\(q(row.id)),\"label\":\(q(row.label)),\"last_error\":\(q(row.lastError)),\"last_remaining\":\(remaining),\"membership_type\":\(q(row.membershipType))\(detailsJson),\"usage_updated_at\":\(q(row.usageUpdatedAt))}"
            }.joined(separator: ",")
            doubaoAccounts = ",\"doubao_accounts\":[\(packed)]"
        }
        let activeAt = snap.activeAccountUpdatedAt.isEmpty ? "" : ",\"active_account_updated_at\":\(q(snap.activeAccountUpdatedAt))"
        return "{\"accounts\":[\(accounts)],\"active_account_id\":\(q(snap.activeAccountId))\(activeAt),\"deleted\":[\(deleted)],\"device_id\":\(q(snap.deviceId))\(doubaoAccounts)\(doubaoUsage)\(settings),\"updated_at\":\(q(snap.updatedAt))\(usage),\"version\":\(snap.version)}"
    }

    static func canonicalDoubaoRecord(_ r: DoubaoUsageRecord, q: (String) -> String) -> String {
        "{\"category\":\(r.category),\"cost_text\":\(q(r.costText)),\"discount_text\":\(q(r.discountText)),\"id\":\(q(r.id)),\"kind\":\(q(r.kind)),\"model\":\(q(r.model)),\"original_cost_text\":\(q(r.originalCostText)),\"source_code\":\(q(r.sourceCode)),\"source_name\":\(q(r.sourceName)),\"timestamp_ms\":\(r.timestampMs),\"title\":\(q(r.title))}"
    }

    static func canonicalEvent(_ ev: UsageEvent, q: (String) -> String) -> String {
        let charged = ev.chargedCents.map(canonicalNumber) ?? "null"
        let total = ev.totalCents.map(canonicalNumber) ?? "null"
        return "{\"cache_read_tokens\":\(ev.cacheReadTokens),\"cache_write_tokens\":\(ev.cacheWriteTokens),\"charged_cents\":\(charged),\"id\":\(q(ev.id)),\"input_tokens\":\(ev.inputTokens),\"is_chargeable\":\(ev.isChargeable),\"is_headless\":\(ev.isHeadless),\"kind\":\(q(ev.kind)),\"model\":\(q(ev.model)),\"output_tokens\":\(ev.outputTokens),\"owning_user\":\(q(ev.owningUser)),\"timestamp_ms\":\(ev.timestampMs),\"tokens\":\(ev.tokens),\"total_cents\":\(total),\"user_email\":\(q(ev.userEmail))}"
    }

    public static func usageRecordCount(_ snap: SyncSnapshot) -> Int {
        let cursor = (snap.usage ?? []).reduce(0) { $0 + $1.history.count + $1.events.count + $1.teamEvents.count }
        let doubao = (snap.doubaoUsage ?? []).reduce(0) { $0 + $1.records.count }
        return cursor + doubao
    }

    public static func formatTrimNote(_ dropped: Int) -> String {
        RustCore.string("format_trim_note", ["dropped": dropped])
    }

    public static func isTrimNote(_ text: String) -> Bool {
        RustCore.bool("is_trim_note", ["text": text])
    }

    public static func trimNote(_ original: SyncSnapshot, budget: Int = syncPlaintextBudget) -> String {
        let trimmed = trimSnapshotForUpload(original, budget: budget)
        return formatTrimNote(max(0, usageRecordCount(original) - usageRecordCount(trimmed)))
    }

    public static func appendTrimNote(_ message: String, _ note: String) -> String {
        RustCore.string("append_trim_note", ["message": message, "note": note])
    }

    public static func trimSnapshotForUpload(_ snap: SyncSnapshot, budget: Int = syncPlaintextBudget) -> SyncSnapshot {
        var clone = snap
        // 先给豆包明细预留最多 40% 预算，避免 Cursor 事件把预算吃光后豆包记录被全部裁掉。
        if let rows = snap.doubaoUsage, !rows.isEmpty {
            let doubaoCap = max(0, budget * 2 / 5)
            var probe = snap
            probe.usage = nil
            probe.doubaoUsage = rows
            if canonicalJSON(probe).utf8.count > doubaoCap {
                let all = collectDoubaoTrimItems(rows)
                var lo = 0
                var hi = all.count
                while lo < hi {
                    let mid = lo + (hi - lo + 1) / 2
                    var test = snap
                    test.usage = nil
                    test.doubaoUsage = rebuildDoubaoRows(all, keepNewest: mid)
                    if canonicalJSON(test).utf8.count <= doubaoCap { lo = mid }
                    else { hi = mid - 1 }
                }
                clone.doubaoUsage = rebuildDoubaoRows(all, keepNewest: lo)
            } else {
                clone.doubaoUsage = rows
            }
        }
        if let usage = snap.usage {
            let items = collectUsageTrimItems(usage)
            clone.usage = rebuildUsage(items, keepNewest: items.count)
            if canonicalJSON(clone).utf8.count > budget {
                var lo = 0
                var hi = items.count
                while lo < hi {
                    let mid = lo + (hi - lo + 1) / 2
                    var probe = clone
                    probe.usage = rebuildUsage(items, keepNewest: mid)
                    if canonicalJSON(probe).utf8.count <= budget { lo = mid }
                    else { hi = mid - 1 }
                }
                clone.usage = rebuildUsage(items, keepNewest: lo)
                if canonicalJSON(clone).utf8.count > budget { clone.usage = [] }
            }
        }
        if canonicalJSON(clone).utf8.count > budget {
            clone.doubaoUsage = []
            clone.usage = []
        }
        return clone
    }

    struct DoubaoTrimItem {
        var accountId: String
        var label: String
        var record: DoubaoUsageRecord
    }

    static func collectDoubaoTrimItems(_ rows: [SyncDoubaoUsage]) -> [DoubaoTrimItem] {
        var items: [DoubaoTrimItem] = []
        for row in rows {
            for rec in row.records {
                items.append(DoubaoTrimItem(accountId: row.accountId, label: row.label, record: rec))
            }
        }
        return items.sorted {
            if $0.record.timestampMs != $1.record.timestampMs { return $0.record.timestampMs < $1.record.timestampMs }
            if $0.accountId != $1.accountId { return $0.accountId < $1.accountId }
            return $0.record.id < $1.record.id
        }
    }

    static func rebuildDoubaoRows(_ items: [DoubaoTrimItem], keepNewest: Int) -> [SyncDoubaoUsage] {
        let start = max(0, items.count - max(0, keepNewest))
        if start >= items.count { return [] }
        var grouped: [String: SyncDoubaoUsage] = [:]
        for item in items[start...] {
            var row = grouped[item.accountId] ?? SyncDoubaoUsage(accountId: item.accountId, label: item.label, records: [])
            if row.label.isEmpty { row.label = item.label }
            row.records.append(item.record)
            grouped[item.accountId] = row
        }
        return grouped.values.sorted { $0.accountId < $1.accountId }.map { row in
            var copy = row
            copy.records.sort { $0.timestampMs != $1.timestampMs ? $0.timestampMs > $1.timestampMs : $0.id < $1.id }
            return copy
        }
    }

    struct UsageTrimItem {
        var ts: Double
        var kindOrder: Int
        var accountId: String
        var kind: String
        var history: HistoryPoint?
        var event: UsageEvent?
    }

    static func collectUsageTrimItems(_ usage: [SyncUsage]) -> [UsageTrimItem] {
        var items: [UsageTrimItem] = []
        for row in usage {
            for point in row.history {
                items.append(UsageTrimItem(ts: point.ts, kindOrder: 0, accountId: row.accountId, kind: "history", history: point, event: nil))
            }
            for ev in row.events {
                items.append(UsageTrimItem(ts: Double(ev.timestampMs) / 1000, kindOrder: 1, accountId: row.accountId, kind: "events", history: nil, event: ev))
            }
            for ev in row.teamEvents {
                items.append(UsageTrimItem(ts: Double(ev.timestampMs) / 1000, kindOrder: 2, accountId: row.accountId, kind: "team", history: nil, event: ev))
            }
        }
        return items.sorted {
            if $0.ts != $1.ts { return $0.ts < $1.ts }
            if $0.kindOrder != $1.kindOrder { return $0.kindOrder < $1.kindOrder }
            return $0.accountId < $1.accountId
        }
    }

    static func rebuildUsage(_ items: [UsageTrimItem], keepNewest: Int) -> [SyncUsage] {
        let start = max(0, items.count - max(0, keepNewest))
        var rows: [String: SyncUsage] = [:]
        var order: [String] = []
        if start < items.count {
            for item in items[start...] {
                var row = rows[item.accountId] ?? SyncUsage(accountId: item.accountId)
                if rows[item.accountId] == nil { order.append(item.accountId) }
                switch item.kind {
                case "history":
                    if let point = item.history { row.history.append(point) }
                case "events":
                    if let ev = item.event { row.events.append(ev) }
                default:
                    if let ev = item.event { row.teamEvents.append(ev) }
                }
                rows[item.accountId] = row
            }
        }
        return order.compactMap { id in
            guard var row = rows[id] else { return nil }
            row.history.sort { $0.ts < $1.ts }
            row.events.sort { $0.timestampMs < $1.timestampMs }
            row.teamEvents.sort { $0.timestampMs < $1.timestampMs }
            return row.history.isEmpty && row.events.isEmpty && row.teamEvents.isEmpty ? nil : row
        }
    }

    public static func encryptEnvelope(
        _ payload: SyncSnapshot,
        passphrase: String,
        salt: Data? = nil,
        nonce: Data? = nil,
        iterations: Int = defaultIterations
    ) throws -> [String: Any] {
        #if canImport(CryptoKit)
        let saltB = salt ?? Data((0..<saltLen).map { _ in UInt8.random(in: 0...255) })
        let nonceB = nonce ?? Data((0..<nonceLen).map { _ in UInt8.random(in: 0...255) })
        if saltB.count != saltLen || nonceB.count != nonceLen { throw CursorAPIError("salt/nonce 长度不正确") }
        let toSeal = trimSnapshotForUpload(payload)
        var raw = Data(canonicalJSON(toSeal).utf8)
        var compression = ""
        #if canImport(Compression)
        if raw.count >= syncCompressMinBytes {
            raw = try GzipCodec.compress(raw)
            compression = "gzip"
        }
        #endif
        let key = SymmetricKey(data: try deriveKey(passphrase: passphrase, salt: saltB, iterations: iterations))
        let sealed = try AES.GCM.seal(raw, using: key, nonce: AES.GCM.Nonce(data: nonceB))
        let blob = sealed.ciphertext + sealed.tag
        var envelope: [String: Any] = [
            "format": toSeal.settings == nil && (toSeal.usage == nil || toSeal.usage?.isEmpty == true) && (toSeal.doubaoUsage == nil || toSeal.doubaoUsage?.isEmpty == true) ? format : formatV2,
            "kdf": kdf,
            "iterations": iterations,
            "salt": saltB.base64EncodedString(),
            "nonce": nonceB.base64EncodedString(),
            "ciphertext": blob.base64EncodedString(),
        ]
        if !compression.isEmpty { envelope["compression"] = compression }
        return envelope
        #else
        throw CursorAPIError("当前平台无法加密同步文件")
        #endif
    }

    public static func decryptEnvelope(_ envelope: [String: Any], passphrase: String) throws -> SyncSnapshot {
        let fmt = str(envelope["format"])
        if fmt != format && fmt != formatV2 { throw CursorAPIError("不是余量计 Remain 账号同步文件") }
        if str(envelope["kdf"]) != kdf { throw CursorAPIError("不支持的同步文件密钥算法") }
        guard let salt = Data(base64Encoded: str(envelope["salt"])),
              let nonce = Data(base64Encoded: str(envelope["nonce"])),
              let blob = Data(base64Encoded: str(envelope["ciphertext"]))
        else { throw CursorAPIError("同步文件损坏") }
        let iterations = intValue(envelope["iterations"]) ?? 0
        if salt.count != saltLen || nonce.count != nonceLen || blob.count < tagLen {
            throw CursorAPIError("同步文件损坏")
        }
        #if canImport(CryptoKit)
        let key = SymmetricKey(data: try deriveKey(passphrase: passphrase, salt: salt, iterations: iterations))
        let cipher = Data(blob.prefix(blob.count - tagLen))
        let tag = Data(blob.suffix(tagLen))
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: Data(nonce)), ciphertext: cipher, tag: tag)
            var opened = try AES.GCM.open(box, using: key)
            opened = try maybeGunzip(opened, compression: str(envelope["compression"]))
            let obj: Any
            do {
                obj = try JSONSerialization.jsonObject(with: opened)
            } catch {
                guard str(envelope["compression"]).isEmpty else { throw error }
                opened = try GzipCodec.decompress(Data(opened))
                obj = try JSONSerialization.jsonObject(with: opened)
            }
            guard let dict = obj as? [String: Any] else { throw CursorAPIError("同步文件内容无法解析") }
            return parseSnapshot(dict)
        } catch let err as CursorAPIError {
            throw err
        } catch {
            throw CursorAPIError("同步口令不正确或文件已损坏")
        }
        #else
        throw CursorAPIError("当前平台无法解密同步文件")
        #endif
    }

    public static func parseSnapshot(_ raw: [String: Any]) -> SyncSnapshot {
        var snap = SyncSnapshot(
            updatedAt: str(raw["updated_at"]),
            deviceId: str(raw["device_id"]),
            activeAccountId: str(raw["active_account_id"]),
            activeAccountUpdatedAt: str(raw["active_account_updated_at"])
        )
        if let arr = raw["accounts"] as? [[String: Any]] {
            snap.accounts = arr.map {
                SyncAccount(
                    id: str($0["id"]).trimmingCharacters(in: .whitespaces),
                    label: str($0["label"]).trimmingCharacters(in: .whitespaces),
                    email: CursorPasswordLogin.sanitizeEmail($0["email"] as? String),
                    password: str($0["password"]),
                    token: str($0["token"]).trimmingCharacters(in: .whitespaces),
                    membershipType: str($0["membership_type"]).trimmingCharacters(in: .whitespaces),
                    accountKind: str($0["account_kind"]),
                    tempStartAt: str($0["temp_start_at"]).trimmingCharacters(in: .whitespaces),
                    tempValidDays: AccountValidity.clampDays($0["temp_valid_days"]),
                    tempValidHours: AccountValidity.clampHours($0["temp_valid_hours"]),
                    actualCny: UsageEvents.clampActualCny(num($0["actual_cny"]) ?? num($0["actualCny"]) ?? 0),
                    channel: UsageEvents.sanitizeChannel($0["channel"] as? String),
                    syncUpdatedAt: str($0["sync_updated_at"]).trimmingCharacters(in: .whitespaces),
                    labelUpdatedAt: str($0["label_updated_at"]).trimmingCharacters(in: .whitespaces),
                    lastRemaining: num($0["last_remaining"]),
                    lastError: str($0["last_error"]),
                    usageUpdatedAt: str($0["usage_updated_at"]).trimmingCharacters(in: .whitespaces),
                    billingCycleStart: str($0["billing_cycle_start"]).trimmingCharacters(in: .whitespaces),
                    billingCycleEnd: str($0["billing_cycle_end"]).trimmingCharacters(in: .whitespaces)
                )
            }.filter { !$0.id.isEmpty }
        }
        if let arr = raw["deleted"] as? [[String: Any]] {
            snap.deleted = sanitizeDeleted(arr.map {
                DeletedAccount(id: str($0["id"]).trimmingCharacters(in: .whitespaces), deletedAt: str($0["deleted_at"]).trimmingCharacters(in: .whitespaces))
            })
        }
        if let rawSettings = raw["settings"] as? [String: Any] {
            let mode = str(rawSettings["tray_display_mode"]).trimmingCharacters(in: .whitespaces).lowercased()
            var fields: [String: String] = [:]
            if let rawFields = rawSettings["field_updated_at"] as? [String: Any] {
                for (key, value) in rawFields { fields[key] = str(value) }
            }
            snap.settings = SyncSettings(
                refreshIntervalMinutes: intValue(rawSettings["refresh_interval_minutes"]) ?? 10,
                alertThresholds: ConfigStore.parseThresholds(rawSettings["alert_thresholds"]),
                notifyEnabled: boolValue(rawSettings["notify_enabled"], default: true),
                notifyExhaustionRisk: boolValue(rawSettings["notify_exhaustion_risk"], default: true),
                trayDisplayMode: mode,
                monthlyPlanUsd: num(rawSettings["monthly_plan_usd"]) ?? 0,
                usdCnyRate: num(rawSettings["usd_cny_rate"]) ?? UsageEvents.defaultUsdCnyRate,
                fieldUpdatedAt: fields
            )
        }
        if let rawDoubaoAccounts = raw["doubao_accounts"] as? [[String: Any]] {
            snap.doubaoAccounts = rawDoubaoAccounts.compactMap { row -> SyncDoubaoAccount? in
                let aid = str(row["id"]).trimmingCharacters(in: .whitespaces)
                if aid.isEmpty { return nil }
                return SyncDoubaoAccount(
                    id: aid,
                    label: str(row["label"]).trimmingCharacters(in: .whitespaces),
                    membershipType: str(row["membership_type"]).trimmingCharacters(in: .whitespaces),
                    lastRemaining: num(row["last_remaining"]),
                    availablePoints: num(row["available_points"]),
                    quotaDetails: ConfigStore.parseQuotaDetails(row["quota_details"]),
                    usageUpdatedAt: str(row["usage_updated_at"]).trimmingCharacters(in: .whitespaces),
                    lastError: str(row["last_error"]),
                    hasToken: (row["has_token"] as? Bool) ?? (row["has_token"] as? NSNumber)?.boolValue ?? false
                )
            }
        }
        if let rawDoubao = raw["doubao_usage"] as? [[String: Any]] {
            snap.doubaoUsage = rawDoubao.compactMap { row -> SyncDoubaoUsage? in
                let aid = str(row["account_id"]).trimmingCharacters(in: .whitespaces)
                if aid.isEmpty { return nil }
                let records = (row["records"] as? [[String: Any]] ?? []).compactMap(DoubaoUsageRecord.init(dict:))
                return SyncDoubaoUsage(accountId: aid, label: str(row["label"]), records: records)
            }
        }
        if let rawUsage = raw["usage"] as? [[String: Any]] {
            snap.usage = rawUsage.compactMap { item in
                let aid = str(item["account_id"]).trimmingCharacters(in: .whitespaces)
                if aid.isEmpty { return nil }
                var history: [HistoryPoint] = []
                if let rows = item["history"] as? [[String: Any]] {
                    for p in rows {
                        guard let ts = num(p["ts"]), let remaining = num(p["remaining"]) else { continue }
                        history.append(HistoryPoint(ts: ts, remaining: remaining, auto: num(p["auto"]), api: num(p["api"])))
                    }
                }
                let events = ((item["events"] as? [[String: Any]]) ?? []).compactMap(UsageEvents.fromDict)
                let team = ((item["team_events"] as? [[String: Any]]) ?? []).compactMap(UsageEvents.fromDict)
                return SyncUsage(
                    accountId: aid,
                    history: history,
                    events: UsageEvents.merge(events, incoming: []),
                    teamEvents: UsageEvents.merge(team, incoming: [])
                )
            }
        }
        if let rawMeta = raw["event_meta"] as? [String: Any] {
            var metaMap: [String: UsageEventMeta] = [:]
            for (aid, value) in rawMeta {
                let key = aid.trimmingCharacters(in: .whitespaces)
                guard !key.isEmpty, let m = value as? [String: Any] else { continue }
                let ts = Int64(num(m["last_timestamp_ms"]) ?? 0)
                metaMap[key] = UsageEventMeta(lastTimestampMs: ts, owningUser: str(m["owning_user"]).trimmingCharacters(in: .whitespaces))
            }
            snap.eventMeta = metaMap.isEmpty ? nil : metaMap
        }
        return snap
    }

    public static func readEnvelope(_ path: String) throws -> [String: Any]? {
        let url = URL(fileURLWithPath: path)
        if !FileManager.default.fileExists(atPath: url.path) { return nil }
        guard let data = try? Data(contentsOf: url),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else { throw CursorAPIError("无法读取同步文件") }
        return obj
    }

    public static func writeEnvelope(_ path: String, _ envelope: [String: Any]) throws {
        let url = URL(fileURLWithPath: path)
        AppPaths.ensureDirectory(url.deletingLastPathComponent())
        let data = try JSONSerialization.data(withJSONObject: envelope, options: [.prettyPrinted, .sortedKeys])
        ConfigStore.atomicWrite(data, to: url)
    }

    public static func normalizeSyncStorage(_ raw: String, secret: String = "") -> String {
        let value = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if value == "server" || value == "envelope" { return value }
        return secret.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "server" : "envelope"
    }

    public static func usesServerStore(_ cfg: AppConfig) -> Bool {
        normalizeSyncStorage(cfg.syncStorage, secret: cfg.syncSecret) == "server"
    }

    public static func syncReady(_ cfg: AppConfig) -> String {
        if !cfg.syncEnabled || !cfg.cloudLoggedIn { return "请先登录云同步" }
        if usesServerStore(cfg) { return "" }
        if cfg.syncSecret.trimmingCharacters(in: .whitespaces).isEmpty { return "请重新登录以解锁同步密钥" }
        return ""
    }

    public static func reconcile(_ cfg: inout AppConfig, now: Date? = nil, write: Bool = true) -> SyncStatus {
        CloudSync.reconcile(&cfg, now: now, write: write)
    }

    public static func exportToFile(_ cfg: inout AppConfig, path: String, passphrase: String? = nil) throws -> String {
        let secret = (passphrase ?? cfg.syncSecret).trimmingCharacters(in: .whitespaces)
        if secret.isEmpty { throw CursorAPIError("请设置同步口令") }
        let ext = URL(fileURLWithPath: path).pathExtension.lowercased()
        let dest = fileSuffixes.contains("." + ext) ? path : resolveSyncPath(path)
        var snap = snapshotFromConfig(cfg)
        snap.updatedAt = nowIso()
        snap.deviceId = ensureDeviceId(&cfg)
        try writeEnvelope(dest, try encryptEnvelope(snap, passphrase: secret))
        return dest
    }

    public static func importFromFile(_ cfg: inout AppConfig, path: String, passphrase: String? = nil) throws {
        let secret = (passphrase ?? cfg.syncSecret).trimmingCharacters(in: .whitespaces)
        if secret.isEmpty { throw CursorAPIError("请设置同步口令") }
        guard let envelope = try readEnvelope(path) else { throw CursorAPIError("找不到同步文件") }
        let remote = try decryptEnvelope(envelope, passphrase: secret)
        applySnapshotToConfig(&cfg, mergeSnapshots(snapshotFromConfig(cfg), remote))
        cfg.syncLastAt = nowIso()
        cfg.syncLastError = ""
    }

    static func looksLikeGzip(_ raw: Data) -> Bool {
        Array(raw.prefix(2)) == [0x1f, 0x8b]
    }

    static func maybeGunzip(_ raw: Data, compression: String) throws -> Data {
        let kind = compression.trimmingCharacters(in: .whitespaces).lowercased()
        if kind == "gzip" || (kind.isEmpty && looksLikeGzip(raw)) {
            do { return try GzipCodec.decompress(Data(raw)) }
            catch { throw CursorAPIError("同步文件损坏") }
        }
        if !kind.isEmpty { throw CursorAPIError("不支持的同步压缩") }
        return raw
    }

    static func str(_ value: Any?) -> String {
        if let s = value as? String { return s }
        return ""
    }

    static func intValue(_ value: Any?) -> Int? {
        if let n = value as? Int { return n }
        if let n = value as? Int64 { return Int(n) }
        if let n = value as? NSNumber { return n.intValue }
        if let s = value as? String, let n = Int(s) { return n }
        return nil
    }

    static func boolValue(_ value: Any?, default fallback: Bool) -> Bool {
        if let b = value as? Bool { return b }
        if let n = value as? NSNumber { return n.boolValue }
        if value == nil { return fallback }
        return fallback
    }

    static func num(_ value: Any?) -> Double? {
        if let n = value as? NSNumber { return n.doubleValue }
        if let d = value as? Double { return d }
        if let s = value as? String {
            let cleaned = s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "，", with: ".")
            return Double(cleaned)
        }
        return nil
    }

    static func canonicalNumber(_ value: Double) -> String {
        guard value.isFinite else { return "0" }
        let rounded = (value * 1_000_000).rounded()
        if abs(rounded) < 9_000_000_000_000_000 {
            let scaled = Int64(rounded)
            if scaled == 0 { return "0" }
            let sign = scaled < 0 ? "-" : ""
            let magnitude = scaled.magnitude
            let whole = magnitude / 1_000_000
            let fraction = magnitude % 1_000_000
            if fraction == 0 { return "\(sign)\(whole)" }
            var digits = String(fraction)
            if digits.count < 6 { digits = String(repeating: "0", count: 6 - digits.count) + digits }
            while digits.hasSuffix("0") { digits.removeLast() }
            return "\(sign)\(whole).\(digits)"
        }
        return String(value)
    }
}
