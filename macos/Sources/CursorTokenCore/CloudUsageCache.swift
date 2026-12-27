import Foundation

/// 云端明细的内存缓存。
/// 本机不再把 history / events / 豆包使用明细落盘：启动后从云端拉取快照放进内存，
/// 采集到的新增明细先进入 pending 队列，由同步流程增量上传云端；界面所有读取都走这里。
public final class CloudUsageCache: @unchecked Sendable {
    public static let shared = CloudUsageCache()

    private let lock = NSLock()
    private var usage: [String: SyncUsage] = [:]
    private var doubaoUsage: [String: SyncDoubaoUsage] = [:]
    private var pendingUsage: [String: SyncUsage] = [:]
    private var pendingDoubao: [String: SyncDoubaoUsage] = [:]
    private var pendingGeneration = 0

    private init() {}

    public func reset() {
        lock.lock()
        usage.removeAll()
        doubaoUsage.removeAll()
        pendingUsage.removeAll()
        pendingDoubao.removeAll()
        pendingGeneration += 1
        lock.unlock()
    }

    // MARK: - 云端快照写入内存

    public func adopt(_ snapshot: SyncSnapshot) {
        lock.lock()
        defer { lock.unlock() }
        let pendingIds = Set(pendingUsage.keys).union(pendingDoubao.keys)
        let remoteAccountIds = Set(snapshot.accounts.map { $0.id })
        let allowedUsage = remoteAccountIds.union(pendingIds)
        let currentRows = Array(usage.values)
        let mergedUsage = AccountSync.mergeUsage(currentRows, snapshot.usage ?? [], keepIds: []) ?? []
        var nextUsage: [String: SyncUsage] = [:]
        for row in mergedUsage where allowedUsage.contains(row.accountId) {
            if !row.history.isEmpty || !row.events.isEmpty || !row.teamEvents.isEmpty {
                nextUsage[row.accountId] = row
            }
        }
        usage = nextUsage

        let remoteDoubaoIds = Set((snapshot.doubaoAccounts ?? []).map { $0.id }).union((snapshot.doubaoUsage ?? []).map { $0.accountId })
        let allowedDoubao = remoteDoubaoIds.union(pendingIds)
        let currentDoubao = Array(doubaoUsage.values)
        let mergedDoubao = Self.mergeDoubaoRows(currentDoubao, snapshot.doubaoUsage ?? [])
        var nextDoubao: [String: SyncDoubaoUsage] = [:]
        for row in mergedDoubao where allowedDoubao.contains(row.accountId) && !row.records.isEmpty {
            nextDoubao[row.accountId] = row
        }
        doubaoUsage = nextDoubao
    }

    // MARK: - 采集入队（内存 + 待上传）

    public func recordHistory(accountId: String, point: HistoryPoint) {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return }
        lock.lock()
        defer { lock.unlock() }
        var row = usage[aid] ?? SyncUsage(accountId: aid)
        row.history = AccountSync.mergeHistory(row.history, [point])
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
        lock.lock()
        defer { lock.unlock() }
        func mergedAndFiltered(_ existing: [UsageEvent]) -> [UsageEvent] {
            var merged = UsageEvents.merge(existing, incoming: events)
            if !teamScope, let userId {
                let uid = String(userId)
                merged = merged.filter { $0.owningUser.isEmpty || $0.owningUser == uid }
            }
            return UsageEvents.prune(merged, minTimestampMs: minTimestampMs)
        }
        var row = usage[aid] ?? SyncUsage(accountId: aid)
        if teamScope {
            let next = mergedAndFiltered(row.teamEvents)
            if next != row.teamEvents {
                row.teamEvents = next
                usage[aid] = row
                var pending = pendingUsage[aid] ?? SyncUsage(accountId: aid)
                pending.teamEvents = UsageEvents.merge(pending.teamEvents, incoming: events)
                pendingUsage[aid] = pending
                pendingGeneration += 1
            }
        } else {
            let next = mergedAndFiltered(row.events)
            if next != row.events {
                row.events = next
                usage[aid] = row
                var pending = pendingUsage[aid] ?? SyncUsage(accountId: aid)
                pending.events = UsageEvents.merge(pending.events, incoming: events)
                pendingUsage[aid] = pending
                pendingGeneration += 1
            }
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
        let incoming = SyncDoubaoUsage(accountId: aid, label: label, records: records)
        let merged = Self.mergeDoubaoRows([doubaoUsage[aid]].compactMap { $0 }, [incoming]).first
            ?? SyncDoubaoUsage(accountId: aid, label: label, records: records)
        doubaoUsage[aid] = merged
        let pendingMerged = Self.mergeDoubaoRows([pendingDoubao[aid]].compactMap { $0 }, [incoming]).first
            ?? incoming
        pendingDoubao[aid] = pendingMerged
        pendingGeneration += 1
        return merged.records.count
    }

    // MARK: - 界面读取（只读内存）

    public func recentHistory(days: Int, accountId: String?) -> [HistoryPoint] {
        let aid = (accountId ?? "").trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return [] }
        let cutoff = Date().timeIntervalSince1970 - Double(max(1, days)) * 86_400
        lock.lock()
        let row = usage[aid]
        lock.unlock()
        return (row?.history ?? []).filter { $0.ts >= cutoff }.sorted { $0.ts < $1.ts }
    }

    public func events(accountId: String, teamScope: Bool) -> [UsageEvent] {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return [] }
        lock.lock()
        let row = usage[aid]
        lock.unlock()
        return teamScope ? (row?.teamEvents ?? []) : (row?.events ?? [])
    }

    public func doubaoRecords(accountId: String) -> [DoubaoUsageRecord] {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return [] }
        lock.lock()
        let row = doubaoUsage[aid]
        lock.unlock()
        return row?.records ?? []
    }

    public func doubaoRecordCount(accountId: String) -> Int {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return 0 }
        lock.lock()
        defer { lock.unlock() }
        return doubaoUsage[aid]?.records.count ?? 0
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
        // 上传期间又有新采集时保留全部 pending，下一轮会幂等重传，服务端按 id/时间戳去重。
        if generation == pendingGeneration {
            pendingUsage.removeAll()
            pendingDoubao.removeAll()
        }
    }

    // MARK: - 豆包明细合并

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