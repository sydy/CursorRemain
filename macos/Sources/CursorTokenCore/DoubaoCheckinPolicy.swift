import Foundation

/// 豆包每日签到的纯策略：何时触发、失败重试节奏与状态文案。
/// 签到动作本身由桌面端自动化完成（macOS AX / Windows UIA），这里只做无副作用的判定。
public enum DoubaoCheckinPolicy {
    /// 每个自然日最多自动尝试 3 次（失败后才重试；成功 / 已签到当天不再触发）。
    public static let maxAttemptsPerDay = 3

    /// 失败后的第一次重试间隔；第 n 次失败后等待 n × 15 分钟。
    public static let retryDelay: TimeInterval = 15 * 60

    /// 当前是否到点需要一个自动签到。
    public static func isDue(_ cfg: AppConfig, now: Date = Date()) -> Bool {
        guard cfg.doubaoCheckinEnabled else { return false }

        let today = dayString(now)
        if cfg.doubaoCheckinLastAttemptDate == today {
            guard cfg.doubaoCheckinLastResult == "failed",
                  cfg.doubaoCheckinAttempts > 0,
                  cfg.doubaoCheckinAttempts < maxAttemptsPerDay else { return false }
            // 时间戳损坏时不把重试卡死：直接允许再试一次。
            guard let last = parseISO(cfg.doubaoCheckinLastAt) else { return true }
            return now >= last.addingTimeInterval(retryDelay * Double(cfg.doubaoCheckinAttempts))
        }

        let parts = AppConfig.parseDoubaoCheckinTime(cfg.doubaoCheckinTime) ?? (9, 0)
        var comps = Calendar.current.dateComponents([.year, .month, .day], from: now)
        comps.hour = parts.hour
        comps.minute = parts.minute
        comps.second = 0
        guard let scheduled = Calendar.current.date(from: comps) else { return false }
        return now >= scheduled
    }

    /// 设置页里显示的「上次签到」摘要。
    public static func formatStatus(_ cfg: AppConfig) -> String {
        if cfg.doubaoCheckinLastAt.isEmpty && cfg.doubaoCheckinLastResult.isEmpty {
            return "尚未签到"
        }
        let label: String
        switch cfg.doubaoCheckinLastResult {
        case "success": label = "签到成功"
        case "already": label = "今日已签到"
        case "failed": label = "签到失败"
        default: label = ""
        }
        var when = ""
        if let at = parseISO(cfg.doubaoCheckinLastAt) {
            let formatter = DateFormatter()
            formatter.locale = Locale(identifier: "en_US_POSIX")
            formatter.dateFormat = "MM-dd HH:mm"
            when = formatter.string(from: at)
        }
        var text = (when.isEmpty ? "" : when + " ") + label
        if cfg.doubaoCheckinLastResult == "failed", !cfg.doubaoCheckinLastMessage.isEmpty {
            text += "：" + shorten(cfg.doubaoCheckinLastMessage, max: 96)
        }
        return text.isEmpty ? "尚未签到" : text
    }

    public static func dayString(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd"
        return formatter.string(from: date)
    }

    public static func parseISO(_ raw: String) -> Date? {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = formatter.date(from: raw) { return date }
        formatter.formatOptions = [.withInternetDateTime]
        return formatter.date(from: raw)
    }

    static func shorten(_ text: String, max: Int) -> String {
        let clean = text.split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
        guard clean.count > max else { return clean }
        return String(clean.prefix(max - 1)) + "…"
    }
}