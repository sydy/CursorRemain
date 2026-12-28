import Foundation

/// 一条豆包「额度消耗明细」。只保留列表展示需要的字段，不包含对话正文之外的任何账号凭证。
public struct DoubaoUsageRecord: Equatable, Sendable {
    public var id: String
    public var timestampMs: Int64
    public var model: String
    public var title: String
    public var kind: String
    public var sourceCode: String
    public var sourceName: String
    public var costText: String
    public var originalCostText: String
    public var discountText: String
    public var category: Int

    public init(
        id: String = "",
        timestampMs: Int64 = 0,
        model: String = "",
        title: String = "",
        kind: String = "chat",
        sourceCode: String = "",
        sourceName: String = "",
        costText: String = "",
        originalCostText: String = "",
        discountText: String = "",
        category: Int = 0
    ) {
        self.id = id
        self.timestampMs = timestampMs
        self.model = model
        self.title = title
        self.kind = kind
        self.sourceCode = sourceCode
        self.sourceName = sourceName
        self.costText = costText
        self.originalCostText = originalCostText
        self.discountText = discountText
        self.category = category
    }

    public init?(dict: [String: Any]) {
        func text(_ key: String) -> String {
            if let s = dict[key] as? String { return s.trimmingCharacters(in: .whitespacesAndNewlines) }
            if let n = dict[key] as? NSNumber { return n.stringValue }
            return ""
        }
        func int64(_ key: String) -> Int64 {
            if let n = dict[key] as? NSNumber { return n.int64Value }
            if let s = dict[key] as? String, let v = Int64(s) { return v }
            return 0
        }
        let rid = text("id")
        let ts = int64("timestamp_ms")
        if rid.isEmpty || ts <= 0 { return nil }
        self.init(
            id: rid,
            timestampMs: ts,
            model: text("model"),
            title: text("title"),
            kind: text("kind").isEmpty ? "chat" : text("kind"),
            sourceCode: text("source_code"),
            sourceName: text("source_name"),
            costText: text("cost_text"),
            originalCostText: text("original_cost_text"),
            discountText: text("discount_text"),
            category: Int(int64("category"))
        )
    }

    public var dict: [String: Any] {
        [
            "id": id,
            "timestamp_ms": NSNumber(value: timestampMs),
            "model": model,
            "title": title,
            "kind": kind,
            "source_code": sourceCode,
            "source_name": sourceName,
            "cost_text": costText,
            "original_cost_text": originalCostText,
            "discount_text": discountText,
            "category": category,
        ]
    }
}

public struct SyncDoubaoUsage: Equatable, Sendable {
    public var accountId: String
    public var label: String
    public var records: [DoubaoUsageRecord]

    public init(accountId: String = "", label: String = "", records: [DoubaoUsageRecord] = []) {
        self.accountId = accountId
        self.label = label
        self.records = records
    }
}

/// 豆包「可用额度」页里一笔未到期的积分来源（如活动赠送、会员额度）。
public struct DoubaoQuotaDetail: Equatable, Sendable, Codable {
    public var category: Int
    public var group: String
    public var name: String
    public var total: Double?
    public var used: Double?
    public var remaining: Double?
    public var usedPercent: Double?
    public var endTime: Int64?
    public var timeType: Int

    public init(
        category: Int = 0,
        group: String = "",
        name: String = "",
        total: Double? = nil,
        used: Double? = nil,
        remaining: Double? = nil,
        usedPercent: Double? = nil,
        endTime: Int64? = nil,
        timeType: Int = 0
    ) {
        self.category = category
        self.group = group
        self.name = name
        self.total = total
        self.used = used
        self.remaining = remaining
        self.usedPercent = usedPercent
        self.endTime = endTime
        self.timeType = timeType
    }

    public init?(dict: [String: Any]) {
        func text(_ key: String) -> String {
            if let s = dict[key] as? String { return s.trimmingCharacters(in: .whitespacesAndNewlines) }
            if let n = dict[key] as? NSNumber { return n.stringValue }
            return ""
        }
        func intValue(_ key: String) -> Int {
            if let n = dict[key] as? NSNumber { return n.intValue }
            if let s = dict[key] as? String, let v = Int(s) { return v }
            return 0
        }
        func int64(_ key: String) -> Int64? {
            if let n = dict[key] as? NSNumber { return n.int64Value }
            if let s = dict[key] as? String, let v = Int64(s) { return v }
            return nil
        }
        func number(_ key: String) -> Double? {
            if let n = dict[key] as? NSNumber { return n.doubleValue }
            if let s = dict[key] as? String {
                let cleaned = s.replacingOccurrences(of: ",", with: "").replacingOccurrences(of: "，", with: "").trimmingCharacters(in: .whitespaces)
                return Double(cleaned)
            }
            return nil
        }
        let name = text("name")
        if name.isEmpty { return nil }
        self.init(
            category: intValue("category"),
            group: text("group"),
            name: name,
            total: number("total"),
            used: number("used"),
            remaining: number("remaining"),
            usedPercent: number("used_percent"),
            endTime: int64("end_time"),
            timeType: intValue("time_type")
        )
    }

    public var dict: [String: Any] {
        var d: [String: Any] = [
            "category": category,
            "group": group,
            "name": name,
            "time_type": timeType,
        ]
        if let total { d["total"] = total } else { d["total"] = NSNull() }
        if let used { d["used"] = used } else { d["used"] = NSNull() }
        if let remaining { d["remaining"] = remaining } else { d["remaining"] = NSNull() }
        if let usedPercent { d["used_percent"] = usedPercent } else { d["used_percent"] = NSNull() }
        if let endTime { d["end_time"] = NSNumber(value: endTime) } else { d["end_time"] = NSNull() }
        return d
    }

    public static func clean(_ rows: [DoubaoQuotaDetail]) -> [DoubaoQuotaDetail] {
        func amount(_ value: Double?) -> Double? {
            guard let value, value.isFinite, value >= 0 else { return nil }
            return round2(value)
        }
        var out: [DoubaoQuotaDetail] = []
        for row in rows {
            var name = row.name.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !name.isEmpty else { continue }
            if name.count > 120 { name = String(name.prefix(120)) }
            var group = row.group.trimmingCharacters(in: .whitespacesAndNewlines)
            if group.count > 60 { group = String(group.prefix(60)) }
            let total = amount(row.total)
            let used = amount(row.used)
            let remaining = amount(row.remaining) ?? (total != nil && used != nil ? round2(max(0, total! - used!)) : nil)
            var percent: Double? = nil
            if let p = row.usedPercent, p.isFinite {
                percent = (min(max(p, 0), 100) * 10).rounded() / 10
            } else if let total, total > 0, let used {
                percent = (min(max(used / total * 100, 0), 100) * 10).rounded() / 10
            }
            out.append(DoubaoQuotaDetail(
                category: min(max(row.category, 0), 99),
                group: group,
                name: name,
                total: total,
                used: used,
                remaining: remaining,
                usedPercent: percent,
                endTime: (row.endTime ?? 0) > 0 ? row.endTime : nil,
                timeType: min(max(row.timeType, 0), 99)
            ))
            if out.count >= 200 { break }
        }
        return out
    }

    public static func signature(_ rows: [DoubaoQuotaDetail]?) -> String {
        guard let rows else { return "" }
        func n(_ value: Double?) -> String {
            guard let value else { return "-" }
            return String(format: "%.2f", value)
        }
        return rows.map { "\($0.category)|\($0.group)|\($0.name)|\(n($0.total))|\(n($0.used))|\(n($0.remaining))|\(n($0.usedPercent))|\($0.endTime.map(String.init) ?? "-")|\($0.timeType)" }
            .joined(separator: ";")
    }
}

/// 豆包账号的额度元数据（不含 Cookie），用于云端额度总览。
public struct SyncDoubaoAccount: Equatable, Sendable {
    public var id: String
    public var label: String
    public var membershipType: String
    public var lastRemaining: Double?
    public var availablePoints: Double?
    public var quotaDetails: [DoubaoQuotaDetail]
    public var usageUpdatedAt: String
    public var lastError: String
    public var hasToken: Bool

    public init(
        id: String = "",
        label: String = "",
        membershipType: String = "",
        lastRemaining: Double? = nil,
        availablePoints: Double? = nil,
        quotaDetails: [DoubaoQuotaDetail] = [],
        usageUpdatedAt: String = "",
        lastError: String = "",
        hasToken: Bool = false
    ) {
        self.id = id
        self.label = label
        self.membershipType = membershipType
        self.lastRemaining = lastRemaining
        self.availablePoints = availablePoints
        self.quotaDetails = quotaDetails
        self.usageUpdatedAt = usageUpdatedAt
        self.lastError = lastError
        self.hasToken = hasToken
    }
}

public struct DoubaoUsageSyncResult: Sendable {
    public var fetched: Int
    public var stored: Int
    public var authError: Bool
    public var error: String?

    public init(fetched: Int = 0, stored: Int = 0, authError: Bool = false, error: String? = nil) {
        self.fetched = fetched
        self.stored = stored
        self.authError = authError
        self.error = error
    }
}

/// 豆包使用明细的本地缓存与合并。缓存文件按豆包账号独立存放，不包含 Cookie。
public enum DoubaoUsageStore {
    public static let keepDays = 120
    public static let maxRecords = 2000

    public static func rawRecords(accountId: String, directory: URL? = nil) -> [[String: Any]] {
        let path = AppPaths.doubaoUsagePath(accountId: accountId, in: directory)
        guard let data = try? Data(contentsOf: path),
              let obj = try? JSONSerialization.jsonObject(with: data),
              let rows = obj as? [[String: Any]]
        else { return [] }
        return rows
    }

    public static func load(accountId: String, directory: URL? = nil) -> [DoubaoUsageRecord] {
        rawRecords(accountId: accountId, directory: directory).compactMap(DoubaoUsageRecord.init(dict:))
    }

    public static func mergeRaw(existing: [[String: Any]], incoming: [[String: Any]], nowMs: Int64? = nil) -> [[String: Any]] {
        let now = nowMs ?? Int64(Date().timeIntervalSince1970 * 1000)
        let minTs = now - Int64(max(1, keepDays)) * 86_400 * 1000
        let raw = RustCore.call("merge_doubao_usage_records", [
            "existing": existing,
            "incoming": incoming,
            "min_timestamp_ms": NSNumber(value: minTs),
            "max_records": maxRecords,
        ]) as? [[String: Any]] ?? []
        return raw
    }

    public static func saveRaw(_ rows: [[String: Any]], accountId: String, directory: URL? = nil) {
        let dir = directory ?? AppPaths.configDirectory()
        AppPaths.ensureDirectory(dir)
        let path = AppPaths.doubaoUsagePath(accountId: accountId, in: dir)
        guard JSONSerialization.isValidJSONObject(rows),
              let data = try? JSONSerialization.data(withJSONObject: rows, options: [.sortedKeys])
        else { return }
        try? data.write(to: path, options: .atomic)
    }

    @discardableResult
    public static func mergeIntoFile(_ incoming: [[String: Any]], accountId: String, directory: URL? = nil, nowMs: Int64? = nil) -> Bool {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty || incoming.isEmpty { return false }
        let existingRaw = rawRecords(accountId: aid, directory: directory)
        let existing = existingRaw.compactMap(DoubaoUsageRecord.init(dict:))
        let mergedRaw = mergeRaw(existing: existingRaw, incoming: incoming, nowMs: nowMs)
        let merged = mergedRaw.compactMap(DoubaoUsageRecord.init(dict:))
        if merged == existing { return false }
        saveRaw(mergedRaw, accountId: aid, directory: directory)
        return !merged.isEmpty
    }

    public static func rows(config: AppConfig, directory: URL? = nil) -> [SyncDoubaoUsage] {
        var out: [SyncDoubaoUsage] = []
        for acc in config.accounts where acc.isDoubao {
            let records = load(accountId: acc.id, directory: directory)
            if records.isEmpty { continue }
            out.append(SyncDoubaoUsage(accountId: acc.id, label: acc.displayLabel, records: records))
        }
        return out
    }

    @discardableResult
    public static func applyToFiles(_ rows: [SyncDoubaoUsage]?, knownIds: Set<String>, directory: URL? = nil) -> Bool {
        guard let rows, !rows.isEmpty else { return false }
        var changed = false
        for row in rows {
            let aid = row.accountId.trimmingCharacters(in: .whitespaces)
            if aid.isEmpty || !knownIds.contains(aid) || row.records.isEmpty { continue }
            let incoming = row.records.map(\.dict)
            if mergeIntoFile(incoming, accountId: aid, directory: directory) { changed = true }
        }
        return changed
    }

    public static func identity(_ rows: [SyncDoubaoUsage]?) -> String {
        guard let rows, !rows.isEmpty else { return "" }
        return rows.sorted { $0.accountId < $1.accountId }.map { row in
            let recs = row.records.sorted {
                if $0.timestampMs != $1.timestampMs { return $0.timestampMs > $1.timestampMs }
                return $0.id < $1.id
            }.map { "\($0.id):\($0.timestampMs):\($0.model):\($0.title)" }.joined(separator: ",")
            return "\(row.accountId)\n\(row.label)\n\(recs)"
        }.joined(separator: "|")
    }
}

extension DoubaoClient {
    /// 拉取豆包「额度消耗明细」全部分类（豆包订阅 + 活动赠送），分页直到结束。
    /// 接口只保留最近约 30 天；本地缓存会与已有记录按 id 合并，失败时保留已有数据。
    public func fetchUsageDetails(
        cookie rawCookie: String,
        accountId: String,
        label: String = "",
        timeout: TimeInterval? = nil,
        incrementalSinceMs: Int64 = 0
    ) async -> DoubaoUsageSyncResult {
        let cookie = DoubaoCredentials.normalize(rawCookie)
        if cookie.isEmpty { return DoubaoUsageSyncResult(error: "未配置豆包 Cookie") }
        var incoming: [[String: Any]] = []
        var fetched = 0
        var firstError: String?
        for category in [3, 7] {
            var cursor = ""
            for _ in 0..<60 {
                let payload: JSONValue
                do {
                    payload = try await requestUsageTimeline(
                        cookie: cookie,
                        category: category,
                        cursor: cursor,
                        timeout: timeout ?? self.timeout
                    )
                } catch let err as CursorAPIError {
                    if err.statusCode == 401 {
                        return DoubaoUsageSyncResult(fetched: fetched, stored: 0, authError: true, error: err.message)
                    }
                    firstError = firstError ?? err.message
                    break
                } catch {
                    firstError = firstError ?? error.localizedDescription
                    break
                }
                let parsed = RustCore.object("parse_doubao_usage_timeline", [
                    "payload": payload.raw,
                    "category": category,
                ])
                if !(parsed["ok"] as? Bool ?? false) {
                    let message = parsed["error"] as? String ?? "豆包使用明细返回格式异常"
                    if parsed["auth_error"] as? Bool ?? false {
                        return DoubaoUsageSyncResult(fetched: fetched, stored: 0, authError: true, error: message)
                    }
                    firstError = firstError ?? message
                    break
                }
                if let entries = parsed["entries"] as? [[String: Any]], !entries.isEmpty {
                    var reachedKnown = false
                    for entry in entries {
                        guard let record = DoubaoUsageRecord(dict: entry) else { continue }
                        if incrementalSinceMs > 0 && record.timestampMs < incrementalSinceMs {
                            reachedKnown = true
                            continue
                        }
                        incoming.append(entry)
                        fetched += 1
                    }
                    if reachedKnown { break }
                }
                let hasMore = parsed["has_more"] as? Bool ?? false
                let next = (parsed["next_cursor"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                if !hasMore || next.isEmpty || next == cursor { break }
                cursor = next
            }
        }
        // 明细只写进内存缓存，由云同步增量上传；本机不再落盘。
        let records = incoming.compactMap(DoubaoUsageRecord.init(dict:))
        let stored = CloudUsageCache.shared.recordDoubao(accountId: accountId, label: label, records: records)
        return DoubaoUsageSyncResult(
            fetched: fetched,
            stored: stored,
            authError: false,
            error: incoming.isEmpty ? firstError : nil
        )
    }

    func requestUsageTimeline(
        cookie: String,
        category: Int,
        cursor: String,
        timeout: TimeInterval
    ) async throws -> JSONValue {
        guard var comps = URLComponents(string: Self.usageTimelineURL) else {
            throw CursorAPIError("接口地址无效")
        }
        comps.queryItems = [URLQueryItem(name: "aid", value: Self.usageAid)]
        guard let url = comps.url else { throw CursorAPIError("接口地址无效") }
        var body: [String: Any] = [
            "page_size": Self.usagePageSize,
            "category": category,
        ]
        if !cursor.isEmpty { body["cursor"] = cursor }
        var request = URLRequest(url: url, timeoutInterval: timeout)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("https://www.doubao.com", forHTTPHeaderField: "Origin")
        request.setValue("https://www.doubao.com/member/quota-usage-detail", forHTTPHeaderField: "Referer")
        request.setValue(Self.browserUserAgent, forHTTPHeaderField: "User-Agent")
        request.setValue("zh-CN,zh;q=0.9", forHTTPHeaderField: "Accept-Language")
        request.setValue(cookie, forHTTPHeaderField: "Cookie")
        request.httpBody = try JSONSerialization.data(withJSONObject: body)

        var lastError: CursorAPIError?
        for attempt in 0..<3 {
            let data: Data
            let response: URLResponse
            do {
                (data, response) = try await session.data(for: request)
            } catch {
                lastError = CursorAPIError("网络错误: \(error.localizedDescription)")
                if attempt == 2 { throw lastError! }
                try? await Task.sleep(nanoseconds: UInt64(250 << attempt) * 1_000_000)
                continue
            }
            let status = (response as? HTTPURLResponse)?.statusCode ?? 0
            if status == 429 || status >= 500 {
                lastError = CursorAPIError("HTTP \(status)", statusCode: status)
                if attempt == 2 { throw lastError! }
                try? await Task.sleep(nanoseconds: UInt64(250 << attempt) * 1_000_000)
                continue
            }
            if status == 401 || status == 403 {
                throw CursorAPIError(DoubaoCredentials.authMessage, statusCode: 401)
            }
            if status >= 400 {
                throw CursorAPIError("HTTP \(status)", statusCode: status)
            }
            if data.isEmpty { return JSONValue([:]) }
            do {
                return try JSONValue.parseObject(data)
            } catch {
                throw CursorAPIError("接口返回非 JSON")
            }
        }
        throw lastError ?? CursorAPIError("网络错误")
    }
}
