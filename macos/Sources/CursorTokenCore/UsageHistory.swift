import Foundation

public struct HistoryPoint: Equatable, Sendable {
    public var ts: Double
    public var remaining: Double
    public var auto: Double?
    public var api: Double?

    public init(ts: Double, remaining: Double, auto: Double? = nil, api: Double? = nil) {
        self.ts = ts
        self.remaining = remaining
        self.auto = auto
        self.api = api
    }
}

public enum UsageHistory {
    public static let keepDays = 90
    public static let pruneInterval: TimeInterval = 6 * 3_600
    static var lastPruneAt: [String: TimeInterval] = [:]
    static let pruneLock = NSLock()

    public static func adoptLegacyHistory(accountId: String, directory: URL) {
        let dest = AppPaths.historyPath(accountId: accountId, in: directory)
        let legacy = directory.appendingPathComponent("usage_history.jsonl")
        if accountId.isEmpty { return }
        if FileManager.default.fileExists(atPath: dest.path) { return }
        if !FileManager.default.fileExists(atPath: legacy.path) { return }
        let others = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil)) ?? []
        // Match usage_history.<id>.jsonl only — the legacy file is usage_history.jsonl
        // and must not count as "another account already claimed history".
        if others.contains(where: { isPerAccountHistoryFile($0) && $0.standardizedFileURL != dest.standardizedFileURL }) {
            return
        }
        try? FileManager.default.moveItem(at: legacy, to: dest)
    }

    static func isPerAccountHistoryFile(_ url: URL) -> Bool {
        let name = url.lastPathComponent
        return name.hasPrefix("usage_history.")
            && name.hasSuffix(".jsonl")
            && name != "usage_history.jsonl"
    }

    public static func append(
        remaining: Double,
        auto: Double? = nil,
        api: Double? = nil,
        ts: Double? = nil,
        accountId: String? = nil,
        directory: URL? = nil
    ) {
        let dir = directory ?? AppPaths.configDirectory()
        AppPaths.ensureDirectory(dir)
        var aid = (accountId ?? "").trimmingCharacters(in: .whitespaces)
        if aid.isEmpty {
            aid = ConfigStore.load(from: dir).activeAccount?.id ?? ""
        }
        if !aid.isEmpty { adoptLegacyHistory(accountId: aid, directory: dir) }
        let path = AppPaths.historyPath(accountId: aid.isEmpty ? nil : aid, in: dir)
        let point = HistoryPoint(
            ts: ts ?? Date().timeIntervalSince1970,
            remaining: round2(remaining),
            auto: auto.map(round2),
            api: api.map(round2)
        )
        let line = formattedLine(point, accountId: aid) + "\n"
        if let handle = try? FileHandle(forWritingTo: path) {
            defer { try? handle.close() }
            _ = try? handle.seekToEnd()
            try? handle.write(contentsOf: Data(line.utf8))
        } else {
            try? line.write(to: path, atomically: true, encoding: .utf8)
        }
        if ts == nil { maybePrune(path) }
    }

    static func maybePrune(_ path: URL) {
        let now = Date().timeIntervalSince1970
        let key = path.standardizedFileURL.path
        pruneLock.lock()
        if let last = lastPruneAt[key], now - last < pruneInterval {
            pruneLock.unlock()
            return
        }
        lastPruneAt[key] = now
        pruneLock.unlock()
        prune(path)
    }

    public static func prune(_ path: URL, keepDays: Int = keepDays) {
        let cutoff = Date().timeIntervalSince1970 - Double(max(1, keepDays)) * 86_400
        let aid = path.lastPathComponent
            .replacingOccurrences(of: "usage_history.", with: "")
            .replacingOccurrences(of: ".jsonl", with: "")
        var kept: [String] = []
        if let text = try? String(contentsOf: path, encoding: .utf8) {
            for raw in text.split(whereSeparator: \.isNewline) {
                guard let p = parseHistoryLine(raw), p.ts >= cutoff else { continue }
                kept.append(formattedLine(p, accountId: aid))
            }
        }
        let text = kept.isEmpty ? "" : kept.joined(separator: "\n") + "\n"
        try? text.write(to: path, atomically: true, encoding: .utf8)
    }

    static func formatJSONNumber(_ value: Double) -> String {
        guard value.isFinite else { return "0" }
        let rounded = (value * 1_000_000).rounded()
        guard abs(rounded) < 9_000_000_000_000_000 else { return String(value) }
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

    static func escapeJSONString(_ value: String) -> String {
        var out = "\""
        for scalar in value.unicodeScalars {
            switch scalar.value {
            case 0x22: out += "\\\""
            case 0x5c: out += "\\\\"
            case 0x08: out += "\\b"
            case 0x09: out += "\\t"
            case 0x0a: out += "\\n"
            case 0x0c: out += "\\f"
            case 0x0d: out += "\\r"
            case 0x00...0x1f: out += String(format: "\\u%04x", scalar.value)
            default: out.unicodeScalars.append(scalar)
            }
        }
        return out + "\""
    }

    static func formattedLine(_ point: HistoryPoint, accountId: String) -> String {
        let auto = point.auto.map(formatJSONNumber) ?? "null"
        let api = point.api.map(formatJSONNumber) ?? "null"
        return "{\"ts\":\(formatJSONNumber(point.ts)),\"remaining\":\(formatJSONNumber(point.remaining)),\"auto\":\(auto),\"api\":\(api),\"account_id\":\(escapeJSONString(accountId))}"
    }

    /// 从本机历史 JSONL 行里轻量读取时间/额度和值，避免每条明细走一次 JSONSerialization。
    static func parseHistoryLine(_ line: Substring) -> HistoryPoint? {
        func value(after key: String) -> (Double?, Bool)? {
            guard let r = line.range(of: key) else { return nil }
            var i = r.upperBound
            while i < line.endIndex, line[i] == " " { i = line.index(after: i) }
            if line[i...].hasPrefix("null") { return (nil, true) }
            let start = i
            while i < line.endIndex {
                let c = line[i]
                if (c >= "0" && c <= "9") || c == "-" || c == "+" || c == "." || c == "e" || c == "E" {
                    i = line.index(after: i)
                } else { break }
            }
            guard i > start, let v = Double(line[start..<i]) else { return (nil, false) }
            return (v, true)
        }
        guard let tsV = value(after: "\"ts\":"), tsV.1, let ts = tsV.0,
              let remV = value(after: "\"remaining\":"), remV.1, let remaining = remV.0
        else { return nil }
        let auto = value(after: "\"auto\":")?.0
        let api = value(after: "\"api\":")?.0
        return HistoryPoint(ts: ts, remaining: remaining, auto: auto, api: api)
    }

    @discardableResult
    public static func replace(_ points: [HistoryPoint], accountId: String, directory: URL? = nil) -> Bool {
        let aid = accountId.trimmingCharacters(in: .whitespaces)
        if aid.isEmpty { return false }
        let dir = directory ?? AppPaths.configDirectory()
        AppPaths.ensureDirectory(dir)
        let path = AppPaths.historyPath(accountId: aid, in: dir)
        let cutoff = Date().timeIntervalSince1970 - Double(keepDays) * 86_400
        // 云快照只带近 21 天；本机文件保留 90 天。回写必须把本机更早的明细并回去，
        // 否则每次云同步都会把旧历史删掉，并且会在 21 天线附近反复抖动形成同步循环。
        var byKey: [Int64: HistoryPoint] = [:]
        var existingText: String?
        if let existing = try? String(contentsOf: path, encoding: .utf8) {
            existingText = existing
            for raw in existing.split(whereSeparator: \.isNewline) {
                let line = raw.trimmingCharacters(in: .whitespaces)
                guard !line.isEmpty, let p = parseHistoryLine(Substring(line)), p.ts >= cutoff else { continue }
                let key = Int64((p.ts * 1000).rounded())
                if byKey[key] == nil { byKey[key] = p }
            }
        }
        for point in points where point.ts >= cutoff {
            let p = HistoryPoint(
                ts: point.ts,
                remaining: round2(point.remaining),
                auto: point.auto.map(round2),
                api: point.api.map(round2)
            )
            byKey[Int64((p.ts * 1000).rounded())] = p
        }
        let ordered = byKey.keys.sorted().compactMap { byKey[$0] }
        // 固定字段顺序和数字格式，直接比较文本即可；不再每行做一次 JSONSerialization。
        var lines: [String] = []
        lines.reserveCapacity(ordered.count)
        for point in ordered {
            lines.append(formattedLine(point, accountId: aid))
        }
        let text = lines.isEmpty ? "" : lines.joined(separator: "\n") + "\n"
        if existingText == text { return false }
        do {
            try text.write(to: path, atomically: true, encoding: .utf8)
            return true
        } catch {
            return false
        }
    }

    public static func loadRecent(days: Int = 7, accountId: String? = nil, directory: URL? = nil) -> [HistoryPoint] {
        let dir = directory ?? AppPaths.configDirectory()
        var aid = (accountId ?? "").trimmingCharacters(in: .whitespaces)
        if aid.isEmpty {
            aid = ConfigStore.load(from: dir).activeAccount?.id ?? ""
        }
        if !aid.isEmpty { adoptLegacyHistory(accountId: aid, directory: dir) }
        let cutoff = Date().timeIntervalSince1970 - Double(max(1, days)) * 86_400
        var points: [HistoryPoint] = []
        if let text = try? String(contentsOf: AppPaths.historyPath(accountId: aid.isEmpty ? nil : aid, in: dir), encoding: .utf8) {
            for raw in text.split(whereSeparator: \.isNewline) {
                guard let p = parseHistoryLine(raw), p.ts >= cutoff else { continue }
                points.append(p)
            }
        }
        points.sort { $0.ts < $1.ts }
        return points
    }

    public static func dailyAvgBurn(days: Int = 7, accountId: String? = nil, directory: URL? = nil) -> Double? {
        dailyAvgBurn(points: loadRecent(days: days, accountId: accountId, directory: directory))
    }

    public static func dailyAvgBurn(points: [HistoryPoint]) -> Double? {
        RustCore.doubleValue("daily_avg_burn", ["points": points.map { ["ts": $0.ts, "remaining": $0.remaining] }])
    }

    static func iterRaw(_ path: URL) -> [[String: Any]] {
        guard let text = try? String(contentsOf: path, encoding: .utf8) else { return [] }
        var rows: [[String: Any]] = []
        for line in text.split(whereSeparator: \.isNewline) {
            let t = line.trimmingCharacters(in: .whitespaces)
            guard !t.isEmpty, let data = t.data(using: .utf8),
                  let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
            else { continue }
            rows.append(obj)
        }
        return rows
    }

    static func number(_ value: Any?) -> Double? {
        if value == nil || value is NSNull { return nil }
        if let n = value as? NSNumber { return n.doubleValue }
        if let s = value as? String { return Double(s) }
        return nil
    }
}

public enum AlertLogic {
    public static func isExhaustionRisk(_ snapshot: UsageSnapshot) -> Bool {
        RustCore.bool("is_exhaustion_risk", [
            "estimated_usable_days": snapshot.estimatedUsableDays as Any,
            "days_remaining": snapshot.daysRemaining as Any,
        ])
    }

    public struct Notice: Equatable {
        public var title: String
        public var body: String
    }

    public static func evaluate(
        config: AppConfig,
        account: inout Account,
        snapshot: UsageSnapshot,
        exhaustionRisk: Bool = true
    ) -> [Notice] {
        guard config.notifyEnabled else { return [] }
        var notices: [Notice] = []
        let remaining = snapshot.remainingPercent
        let thresholds = Set(config.alertThresholds.filter { (1...100).contains($0) }).sorted(by: >)
        var notified = Set(account.alertNotifiedLevels)
        var changed = false
        let name = account.displayLabel
        let who = name.isEmpty ? "套餐" : "账号「\(name)」"

        let still = notified.filter { remaining < Double($0) }
        if still != notified {
            notified = still
            changed = true
        }
        let newly = thresholds.filter { remaining < Double($0) && !notified.contains($0) }
        if !newly.isEmpty {
            let hit = newly.min() ?? newly[0]
            notices.append(Notice(title: "额度告警", body: String(format: "%@剩余 %.1f%%，已低于 %d%% 档。", who, remaining, hit)))
            newly.forEach { notified.insert($0) }
            changed = true
        }
        if config.notifyExhaustionRisk && exhaustionRisk {
            let atRisk = isExhaustionRisk(snapshot)
            let was = account.exhaustionNotified
            if atRisk && !was {
                notices.append(Notice(title: "耗尽风险", body: String(format: "%@按当前速度可能提前耗尽（剩余 %.1f%%）。", who, remaining)))
                account.exhaustionNotified = true
                changed = true
            } else if !atRisk && was {
                account.exhaustionNotified = false
                changed = true
            }
        }
        if changed {
            account.alertNotifiedLevels = notified.sorted()
            let minThr = thresholds.min() ?? 20
            account.lowQuotaNotified = remaining < Double(minThr)
        }
        return notices
    }
}
