import Foundation

/// 一次性迁移旧版本留在本机的明细文件：读取后增量上传到云端，成功后删除本机明细文件。
/// 之后本机不再创建或保留任何 usage_history / usage_events / doubao_usage 明细文件。
public struct LegacyUsageBatch: Sendable {
    public var usage: [SyncUsage] = []
    public var doubaoUsage: [SyncDoubaoUsage] = []
    public var files: [URL] = []
    public var isEmpty: Bool { files.isEmpty }
}

public enum LegacyUsageMigration {
    public static let historyPrefix = "usage_history."
    public static let eventsPrefix = "usage_events."
    public static let doubaoPrefix = "doubao_usage."

    public static func detailFiles(in directory: URL) -> [URL] {
        let items = (try? FileManager.default.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isRegularFileKey],
            options: [.skipsHiddenFiles]
        )) ?? []
        return items.filter { url in
            let name = url.lastPathComponent
            if name == "usage_history.jsonl" { return true }
            if name.hasPrefix(historyPrefix) && name.hasSuffix(".jsonl") { return true }
            if name.hasPrefix(eventsPrefix) && name.hasSuffix(".jsonl") { return true }
            if name.hasPrefix(doubaoPrefix) && name.hasSuffix(".json") { return true }
            return false
        }
    }

    public static func collect(config: AppConfig, directory: URL? = nil) -> LegacyUsageBatch {
        let dir = directory ?? AppPaths.configDirectory()
        let files = detailFiles(in: dir)
        var batch = LegacyUsageBatch()
        batch.files = files
        if files.isEmpty { return batch }

        // 用账号 ID 计算的 safe 文件名反查真实账号 ID，兼容旧文件的命名规则。
        var safeToId: [String: String] = [:]
        var labelById: [String: String] = [:]
        for acc in config.accounts {
            let safe = Token.safeAccountId(acc.id)
            safeToId[safe] = acc.id
            labelById[acc.id] = acc.displayLabel
        }
        var historyById: [String: [HistoryPoint]] = [:]
        var eventsById: [String: [UsageEvent]] = [:]
        var teamEventsById: [String: [UsageEvent]] = [:]
        var doubaoRecordsById: [String: [DoubaoUsageRecord]] = [:]
        let activeId = config.activeAccountId.isEmpty ? (config.cursorAccounts.first?.id ?? "") : config.activeAccountId

        for url in files {
            let name = url.lastPathComponent
            if name == "usage_history.jsonl" {
                for raw in lines(of: url) {
                    if let point = UsageHistory.parseHistoryLine(Substring(raw)) {
                        let aid = activeId
                        if aid.isEmpty { continue }
                        historyById[aid, default: []].append(point)
                    }
                }
                continue
            }
            if name.hasPrefix(historyPrefix) && name.hasSuffix(".jsonl") {
                let safe = String(name.dropFirst(historyPrefix.count).dropLast(".jsonl".count))
                let aid = safeToId[safe] ?? safe
                if aid.isEmpty { continue }
                for raw in lines(of: url) {
                    if let point = UsageHistory.parseHistoryLine(Substring(raw)) {
                        historyById[aid, default: []].append(point)
                    }
                }
                continue
            }
            if name.hasPrefix(eventsPrefix) && name.hasSuffix(".jsonl") {
                let isTeam = name.hasSuffix(".team.jsonl")
                let suffixCount = isTeam ? ".team.jsonl".count : ".jsonl".count
                let safe = String(name.dropFirst(eventsPrefix.count).dropLast(suffixCount))
                let aid = safeToId[safe] ?? safe
                if aid.isEmpty { continue }
                for raw in lines(of: url) {
                    guard let data = raw.data(using: .utf8),
                          let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                          let ev = UsageEvents.fromDict(obj)
                    else { continue }
                    if isTeam {
                        teamEventsById[aid, default: []].append(ev)
                    } else {
                        eventsById[aid, default: []].append(ev)
                    }
                }
                continue
            }
            if name.hasPrefix(doubaoPrefix) && name.hasSuffix(".json") {
                let safe = String(name.dropFirst(doubaoPrefix.count).dropLast(".json".count))
                let aid = safeToId[safe] ?? safe
                if aid.isEmpty { continue }
                guard let data = try? Data(contentsOf: url),
                      let arr = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]]
                else { continue }
                let records = arr.compactMap(DoubaoUsageRecord.init(dict:))
                if !records.isEmpty { doubaoRecordsById[aid, default: []].append(contentsOf: records) }
            }
        }

        let usageIds = Set(historyById.keys).union(eventsById.keys).union(teamEventsById.keys)
        for aid in usageIds.sorted() {
            let history = AccountSync.mergeHistory([], historyById[aid] ?? [])
            let events = UsageEvents.merge([], incoming: eventsById[aid] ?? [])
            let team = UsageEvents.merge([], incoming: teamEventsById[aid] ?? [])
            if history.isEmpty && events.isEmpty && team.isEmpty { continue }
            batch.usage.append(SyncUsage(accountId: aid, history: history, events: events, teamEvents: team))
        }
        for aid in doubaoRecordsById.keys.sorted() {
            let records = CloudUsageCache.mergeDoubaoRows(
                [],
                [SyncDoubaoUsage(accountId: aid, label: labelById[aid] ?? "", records: doubaoRecordsById[aid] ?? [])]
            ).first?.records ?? []
            if records.isEmpty { continue }
            batch.doubaoUsage.append(SyncDoubaoUsage(accountId: aid, label: labelById[aid] ?? "", records: records))
        }
        return batch
    }

    public static func delete(_ files: [URL]) {
        for url in files {
            do {
                try FileManager.default.removeItem(at: url)
            } catch {
                AppLog.log("删除旧本机明细失败(\(url.lastPathComponent)): \(error.localizedDescription)")
            }
        }
    }

    static func lines(of url: URL) -> [String] {
        guard let text = try? String(contentsOf: url, encoding: .utf8) else { return [] }
        return text.split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
    }
}