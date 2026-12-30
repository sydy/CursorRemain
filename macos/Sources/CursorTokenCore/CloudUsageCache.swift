import Foundation

/// 云端明细的轻量内存缓存。
/// 客户端只保留界面需要的额度趋势（近 8 天）以及增量采集所需的游标/水位；
/// 全量 events、豆包记录不再拉取到客户端，采集到的新增明细仅进入 pending 队列，
/// 由同步流程增量上传云端后立即释放。
public final class CloudUsageCache: @unchecked Sendable {
    public static let shared = CloudUsageCache()

    public static let cacheHistoryDays = 8
    public static let recentHistoryDays = 7

    public struct EventState: Equatable, Sendable {
        public var watermarkMs: Int64
        public var owningUser: String
        public init(watermarkMs: Int64 = 0, owningUser: String = "") {
            self.watermarkMs = watermarkMs
            self.owningUser = owningUser
        }
    }

    private let lock = NSLock()
    private var usage: [String: SyncUsage] = [:]
    private var eventMeta: [String: UsageEventMeta] = [:]
    private var pendingUsage: [String: SyncUsage] = [:]
    private var pendingDoubao: [String: SyncDoubaoUsage] = [:]
    /// 每个豆包账号已采集到的最新明细时间，用于后续增量分页，避免每轮全量拉 30 天。
    private var doubaoWatermark: [String: Int64] = [:]
    private var pendingGeneration = 0
    private var todayStartMsKey: Int64 = 0
    private var todayCursorIds: [String: Set<String>] = [:]
    private var todayDoubaoIds: [String: Set<String>] = [:]
    private var remoteTodayCursorCounts: [String: Int] = [:]
    private var remoteTodayDoubaoCounts: [String: Int] = [:]

    private init() {}

    public func reset() {
        lock.lock()
        usage.removeAll()
        eventMeta.removeAll()
        pendingUsage.removeAll()
        pendingDoubao.removeAll()
        doubaoWatermark.removeAll()
        pendingGeneration += 1
        todayStartMsKey = 0
        todayCursorIds.removeAll()
        todayDoubaoIds.removeAll()
        remoteTodayCursorCounts.removeAll()
        remoteTodayDoubaoCounts.removeAll()
        lock.unlock()
    }

    private static func localTodayRange() -> (startMs: Int64, endMs: Int64) {
        let cal = Calendar.current
        let start = cal.startOfDay(for: Date())
        let end = cal.date(byAdding: .day, value: 1, to: start) ?? start.addingTimeInterval(86_400)
        return (Int64(start.timeIntervalSince1970 * 1000), Int64(end.timeIntervalSince1970 * 1000))
    }

    /// 调用方必须持有 lock。跨天后清空昨天累计的计数与远端结果。
    private func ensureTodayLocked() {
        let startMs = Int64(Calendar.current.startOfDay(for: Date()).timeIntervalSince1970 * 1000)
        guard startMs != todayStartMsKey else { return }
        todayStartMsKey = startMs
        todayCursorIds.removeAll()
        todayDoubaoIds.removeAll()
        remoteTodayCursorCounts.removeAll()
        remoteTodayDoubaoCounts.removeAll()
    }

    private static func usageEventKey(_ ev: UsageEvent) -> String {
        ev.id.isEmpty ? "\(ev.timestampMs)|\(ev.model)|\(ev.kind)|\(ev.tokens)" : ev.id
    }

    private static func doubaoRecordKey(_ rec: DoubaoUsageRecord) -> String {
        rec.id.isEmpty ? "\(rec.timestampMs)|\(rec.model)|\(rec.title)|\(rec.costText)" : rec.id
    }

    private func addTodayCursorLocked(accountId: String, events: [UsageEvent], startMs: Int64, endMs: Int64) {
        guard !accountId.isEmpty, !events.isEmpty else { return }
        for ev in events where ev.timestampMs >= startMs && ev.timestampMs < endMs {
            todayCursorIds[accountId, default: []].insert(Self.usageEventKey(ev))
        }
    }

    private func addTodayDoubaoLocked(accountId: String, records: [DoubaoUsageRecord], startMs: Int64, endMs: Int64) {
        guard !accountId.isEmpty, !records.isEmpty else { return }
        for rec in records where rec.timestampMs >= startMs && rec.timestampMs < endMs {
            todayDoubaoIds[accountId, default: []].insert(Self.doubaoRecordKey(rec))
        }
    }

    private static func cutoffTimestamp(days: Int = cacheHistoryDays) -> Double {
        Date().timeIntervalSince1970 - Double(days) * 86_400
    }

    private static func metaFrom(events: [UsageEvent]) -> UsageEventMeta? {
        var last: Int64 = 0
        var counts: [String: Int] = [:]
        for ev in events {
            if ev.timestampMs > last { last = ev.timestampMs }
            if !ev.owningUser.isEmpty { counts[ev.owningUser, default: 0] += 1 }
        }
        guard last > 0 || !counts.isEmpty else { return nil }
        let owner = counts.max { a, b in
            a.value == b.value ? a.key > b.key : a.value < b.value
        }?.key ?? ""
        return UsageEventMeta(lastTimestampMs: last, owningUser: owner)
    }

    // MARK: - 云端轻量快照写入内存

    public func adopt(_ snapshot: SyncSnapshot) {
        lock.lock()
        defer { lock.unlock() }
        let cutoff = Self.cutoffTimestamp()
        let pendingIds = Set(pendingUsage.keys).union(pendingDoubao.keys)
        let allowedUsage = Set(snapshot.accounts.map { $0.id }).union(pendingIds)

        var nextUsage: [String: SyncUsage] = [:]
        var derivedMeta: [String: UsageEventMeta] = [:]
        for row in snapshot.usage ?? [] {
            let aid = row.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty || !allowedUsage.contains(aid) { continue }
            let history = row.history.filter { $0.ts >= cutoff }.sorted { $0.ts < $1.ts }
            if !history.isEmpty {
                nextUsage[aid] = SyncUsage(accountId: aid, history: history)
            }
            if let meta = Self.metaFrom(events: row.events) {
                derivedMeta[aid] = meta
            }
        }
        // 客户端正在展示的未上传历史点不能被云端快照覆盖丢失。
        for (aid, pending) in pendingUsage where allowedUsage.contains(aid) {
            let history = pending.history.filter { $0.ts >= cutoff }
            if !history.isEmpty {
                var row = nextUsage[aid] ?? SyncUsage(accountId: aid)
                row.history = AccountSync.mergeHistory(row.history, history)
                nextUsage[aid] = row
            }
        }
        usage = nextUsage

        var nextMeta: [String: UsageEventMeta] = [:]
        if let serverMeta = snapshot.eventMeta {
            for (aid, meta) in serverMeta where allowedUsage.contains(aid) {
                nextMeta[aid] = meta
            }
        } else {
            for (aid, meta) in derivedMeta where allowedUsage.contains(aid) {
                nextMeta[aid] = meta
            }
        }
        for aid in pendingIds where allowedUsage.contains(aid) {
            if nextMeta[aid] == nil, let old = eventMeta[aid] {
                nextMeta[aid] = old
            }
        }
        eventMeta = nextMeta

        // 侧边条「今日次数」：全量明细不驻留，只累计当天去重计数；lite 快照不含明细时保留已有计数。
        ensureTodayLocked()
        let (todayStart, todayEnd) = Self.localTodayRange()
        for row in snapshot.usage ?? [] {
            let aid = row.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty || !allowedUsage.contains(aid) { continue }
            addTodayCursorLocked(accountId: aid, events: row.events, startMs: todayStart, endMs: todayEnd)
        }
        for (aid, pending) in pendingUsage where allowedUsage.contains(aid) {
            addTodayCursorLocked(accountId: aid, events: pending.events, startMs: todayStart, endMs: todayEnd)
        }
        for row in snapshot.doubaoUsage ?? [] {
            let aid = row.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty { continue }
            addTodayDoubaoLocked(accountId: aid, records: row.records, startMs: todayStart, endMs: todayEnd)
        }
        for (aid, pending) in pendingDoubao {
            addTodayDoubaoLocked(accountId: aid, records: pending.records, startMs: todayStart, endMs: todayEnd)
        }
    }

    public func setRemoteTodayCounts(
        cursorAccountId: String?,
        cursorCount: Int,
        doubaoAccountId: String?,
        doubaoCount: Int
    ) {
        lock.lock()
        defer { lock.unlock() }
        ensureTodayLocked()
        let cid = (cursorAccountId ?? "").trimmingCharacters(in: .whitespaces)
        if !cid.isEmpty { remoteTodayCursorCounts[cid] = max(0, cursorCount) }
        let did = (doubaoAccountId ?? "").trimmingCharacters(in: .whitespaces)
        if !did.isEmpty { remoteTodayDoubaoCounts[did] = max(0, doubaoCount) }
    }

    public func todayCursorCount(accountId: String) -> Int {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return 0 }
        lock.lock()
        defer { lock.unlock() }
        ensureTodayLocked()
        let local = todayCursorIds[aid]?.count ?? 0
        let remote = remoteTodayCursorCounts[aid] ?? 0
        return max(local, remote)
    }

    public func todayDoubaoCount(accountId: String) -> Int {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return 0 }
        lock.lock()
        defer { lock.unlock() }
        ensureTodayLocked()
        let local = todayDoubaoIds[aid]?.count ?? 0
        let remote = remoteTodayDoubaoCounts[aid] ?? 0
        return max(local, remote)
    }

    // MARK: - 采集入队（仅保留待上传增量 + 展示所需趋势）

    public func recordHistory(accountId: String, point: HistoryPoint) {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return }
        let cutoff = Self.cutoffTimestamp()
        lock.lock()
        defer { lock.unlock() }
        var row = usage[aid] ?? SyncUsage(accountId: aid)
        row.history = AccountSync.mergeHistory(row.history, [point]).filter { $0.ts >= cutoff }
        usage[aid] = row
        var pending = pendingUsage[aid] ?? SyncUsage(accountId: aid)
        pending.history = AccountSync.mergeHistory(pending.history, [point])
        pendingUsage[aid] = pending
        pendingGeneration += 1
    }

    public func recordEvents(
        accountId: String,
        teamScope: Bool,
        events: [UsageEvent],
        userId: Int?,
        minTimestampMs: Int64
    ) {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty || events.isEmpty { return }
        let uidText = userId.map(String.init) ?? ""
        let filtered = events.filter { ev in
            guard ev.timestampMs >= minTimestampMs else { return false }
            if !teamScope, let userId, !ev.owningUser.isEmpty {
                return ev.owningUser == String(userId)
            }
            return true
        }
        if filtered.isEmpty { return }

        lock.lock()
        defer { lock.unlock() }
        if teamScope {
            var pending = pendingUsage[aid] ?? SyncUsage(accountId: aid)
            let before = pending.teamEvents
            let merged = UsageEvents.merge(before, incoming: filtered)
            guard merged.count != before.count else { return }
            pending.teamEvents = merged
            pendingUsage[aid] = pending
            pendingGeneration += 1
            return
        }
        ensureTodayLocked()
        let (todayStart, todayEnd) = Self.localTodayRange()
        addTodayCursorLocked(accountId: aid, events: filtered, startMs: todayStart, endMs: todayEnd)
        var pending = pendingUsage[aid] ?? SyncUsage(accountId: aid)
        let before = pending.events
        let merged = UsageEvents.merge(before, incoming: filtered)
        let pendingChanged = merged.count != before.count
        var meta = eventMeta[aid] ?? UsageEventMeta()
        let oldMeta = meta
        let maxTs = filtered.map(\.timestampMs).max() ?? 0
        if maxTs > meta.lastTimestampMs { meta.lastTimestampMs = maxTs }
        if !uidText.isEmpty { meta.owningUser = uidText }
        if pendingChanged {
            pending.events = merged
            pendingUsage[aid] = pending
            pendingGeneration += 1
        }
        if meta != oldMeta {
            eventMeta[aid] = meta
        }
    }

    @discardableResult
    public func recordDoubao(accountId: String, label: String, records: [DoubaoUsageRecord]) -> Int {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty || records.isEmpty {
            return doubaoRecordCount(accountId: aid)
        }
        lock.lock()
        defer { lock.unlock() }
        ensureTodayLocked()
        let (todayStart, todayEnd) = Self.localTodayRange()
        addTodayDoubaoLocked(accountId: aid, records: records, startMs: todayStart, endMs: todayEnd)
        let incoming = SyncDoubaoUsage(accountId: aid, label: label, records: records)
        let pendingMerged = Self.mergeDoubaoRows([pendingDoubao[aid]].compactMap { $0 }, [incoming]).first ?? incoming
        pendingDoubao[aid] = pendingMerged
        let newest = records.map(\.timestampMs).max() ?? 0
        if newest > doubaoWatermark[aid, default: 0] { doubaoWatermark[aid] = newest }
        pendingGeneration += 1
        return pendingMerged.records.count
    }

    // MARK: - 界面/采集读取

    public func recentHistory(days: Int = recentHistoryDays, accountId: String?) -> [HistoryPoint] {
        let aid = (accountId ?? "").trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return [] }
        let cutoff = Date().timeIntervalSince1970 - Double(max(1, days)) * 86_400
        lock.lock()
        let row = usage[aid]
        lock.unlock()
        return (row?.history ?? []).filter { $0.ts >= cutoff }.sorted { $0.ts < $1.ts }
    }

    public func eventState(accountId: String) -> EventState {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return EventState() }
        lock.lock()
        let meta = eventMeta[aid]
        lock.unlock()
        return EventState(watermarkMs: meta?.lastTimestampMs ?? 0, owningUser: meta?.owningUser ?? "")
    }

    public func doubaoRecords(accountId: String) -> [DoubaoUsageRecord] {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return [] }
        lock.lock()
        defer { lock.unlock() }
        return pendingDoubao[aid]?.records ?? []
    }

    public func doubaoRecordCount(accountId: String) -> Int {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return 0 }
        lock.lock()
        defer { lock.unlock() }
        return pendingDoubao[aid]?.records.count ?? 0
    }

    public func doubaoWatermark(accountId: String) -> Int64 {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return 0 }
        lock.lock()
        defer { lock.unlock() }
        return doubaoWatermark[aid] ?? 0
    }

    // MARK: - 待上传批次

    public struct PendingBatch: Sendable {
        public var usage: [SyncUsage]
        public var doubaoUsage: [SyncDoubaoUsage]
        public var generation: Int
        public var isEmpty: Bool { usage.isEmpty && doubaoUsage.isEmpty }
    }

    public func pendingBatch() -> PendingBatch {
        lock.lock()
        defer { lock.unlock() }
        let usageRows = pendingUsage.values
            .filter { !$0.history.isEmpty || !$0.events.isEmpty || !$0.teamEvents.isEmpty }
            .sorted { $0.accountId < $1.accountId }
        let doubaoRows = pendingDoubao.values
            .filter { !$0.records.isEmpty }
            .sorted { $0.accountId < $1.accountId }
        return PendingBatch(usage: usageRows, doubaoUsage: doubaoRows, generation: pendingGeneration)
    }

    public func ackPending(generation: Int) {
        lock.lock()
        defer { lock.unlock() }
        if generation == pendingGeneration {
            pendingUsage.removeAll()
            pendingDoubao.removeAll()
        }
    }

    // MARK: - 豆包明细合并（仅待上传批次内）

    static func mergeDoubaoRows(_ left: [SyncDoubaoUsage], _ right: [SyncDoubaoUsage]) -> [SyncDoubaoUsage] {
        var byId: [String: SyncDoubaoUsage] = [:]
        for src in left + right {
            let aid = src.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty { continue }
            if let prev = byId[aid] {
                let raw = RustCore.call("merge_doubao_usage_records", [
                    "existing": prev.records.map(\.dict),
                    "incoming": src.records.map(\.dict),
                    "min_timestamp_ms": 0,
                    "max_records": 10000,
                ]) as? [[String: Any]] ?? []
                let records = raw.compactMap(DoubaoUsageRecord.init(dict:))
                let label = src.label.isEmpty ? prev.label : src.label
                byId[aid] = SyncDoubaoUsage(accountId: aid, label: label, records: records)
            } else {
                byId[aid] = src
            }
        }
        return byId.values.sorted { $0.accountId < $1.accountId }
    }
}
