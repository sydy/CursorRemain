import AppKit
import Combine
import CursorTokenCore
import SwiftUI

/// 「云白极简」余量计 Remain 弹窗的尺寸与高度计算（方案 A，与 Windows 端对齐）。
/// 视图内部每个区块都使用固定高度，窗口控制器据此同步 NSPanel 尺寸。
enum FlyoutLayout {
    static let width: CGFloat = 420
    static let cornerRadius: CGFloat = 26
    static let padding: CGFloat = 16
    static let headerHeight: CGFloat = 36
    static let headerGap: CGFloat = 10
    static let cardGap: CGFloat = 10
    static let cardRadius: CGFloat = 20
    static let cardPadding: CGFloat = 14
    static let cardHeaderHeight: CGFloat = 28
    static let cardHeaderGap: CGFloat = 10
    static let doubaoHeaderGap: CGFloat = 8
    static let cardSectionGap: CGFloat = 10
    static let cursorTrendGap: CGFloat = 12
    static let cursorHeroHeight: CGFloat = 62
    static let cursorFactsHeight: CGFloat = 36
    static let cursorTrendHeight: CGFloat = 95
    static let cursorErrorHeight: CGFloat = 44
    static let doubaoDetailRowHeight: CGFloat = 20
    static let doubaoDetailGap: CGFloat = 4
    static let doubaoDetailPanelPad: CGFloat = 5
    static let doubaoBodyMinHeight: CGFloat = 82
    static let doubaoErrorHeight: CGFloat = 44
    static let toolbarHeight: CGFloat = 36
    static let toolbarGap: CGFloat = 10

    static let size = CGSize(width: width, height: 520)

    static func cursorFactCount(_ usage: UsageSnapshot?) -> Int {
        guard let usage else { return 0 }
        var count = 0
        if FlyoutFormat.cursorPrimaryFact(usage) != nil { count += 1 }
        if FlyoutFormat.cursorResetFact(usage) != nil { count += 1 }
        return count
    }

    static func cursorCardHeight(hasUsage: Bool, factCount: Int) -> CGFloat {
        guard hasUsage else {
            return cardPadding * 2 + cardHeaderHeight + cardHeaderGap + cursorErrorHeight
        }
        var inner = cardHeaderHeight + cardHeaderGap + cursorHeroHeight + cursorTrendGap + cursorTrendHeight
        if factCount > 0 {
            inner += cardSectionGap + cursorFactsHeight
        }
        return cardPadding * 2 + inner
    }

    static func doubaoBodyHeight(rowCount: Int, hasError: Bool) -> CGFloat {
        if hasError { return doubaoErrorHeight }
        let others = max(0, rowCount - 1)
        if others <= 1 { return doubaoBodyMinHeight }
        let content = CGFloat(others) * doubaoDetailRowHeight
            + CGFloat(others - 1) * doubaoDetailGap
            + doubaoDetailPanelPad * 2
        return max(doubaoBodyMinHeight, content)
    }

    static func doubaoCardHeight(rowCount: Int, hasError: Bool) -> CGFloat {
        cardPadding * 2 + cardHeaderHeight + doubaoHeaderGap + doubaoBodyHeight(rowCount: rowCount, hasError: hasError)
    }

    static func panelHeight(cursorCardHeight: CGFloat, doubaoCardHeight: CGFloat?) -> CGFloat {
        var height = padding * 2 + headerHeight + headerGap + cursorCardHeight
        if let doubaoCardHeight {
            height += cardGap + doubaoCardHeight
        }
        height += toolbarGap + toolbarHeight
        return height
    }
}

struct FlyoutTrendBar: Identifiable {
    let id: Int
    let ts: Double
    let used: Double
    let label: String
    let isToday: Bool
}

enum FlyoutTrendChartStyle: String, CaseIterable {
    case bars
    case line

    static let storageKey = "flyoutTrendChartStyle"

    static var persisted: FlyoutTrendChartStyle {
        if let raw = UserDefaults.standard.string(forKey: storageKey),
           let style = FlyoutTrendChartStyle(rawValue: raw) {
            return style
        }
        return .bars
    }

    static func persist(_ style: FlyoutTrendChartStyle) {
        UserDefaults.standard.set(style.rawValue, forKey: storageKey)
    }
}

enum FlyoutFormat {
    static func percent(_ value: Double, showLessThanOne: Bool = false) -> String {
        let clamped = min(100, max(0, value))
        if showLessThanOne, clamped > 0, clamped < 1 { return "<1%" }
        let rounded = (clamped * 10).rounded() / 10
        if abs(rounded - rounded.rounded()) < 0.05 {
            return "\(Int(rounded.rounded()))%"
        }
        return String(format: "%.1f%%", rounded)
    }

    static func bigNumber(_ value: Double) -> String {
        let clamped = min(100, max(0, value))
        let rounded = (clamped * 10).rounded() / 10
        if abs(rounded - rounded.rounded()) < 0.05 {
            return "\(Int(rounded.rounded()))"
        }
        return String(format: "%.1f", rounded)
    }

    static func preciseLocalDateTime(_ iso: String) -> String? {
        guard let date = AccountSync.parseIso(iso) else { return nil }
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = .current
        formatter.dateFormat = "yyyy-MM-dd HH:mm"
        return formatter.string(from: date)
    }

    static func cursorPrimaryFact(_ usage: UsageSnapshot) -> (icon: String, text: String)? {
        if usage.showsAmount {
            return ("creditcard", UsageParser.formatSpendRange(used: usage.usedCents, limit: usage.limitCents))
        }
        if usage.isXSubscription, let prepaid = usage.prepaidRemainingCents {
            return ("creditcard", "预付 " + UsageParser.formatUSDCents(prepaid))
        }
        if let tokens = usage.totalTokens, tokens > 0 {
            return ("number", "Token " + UsageParser.formatTokenCount(Double(tokens)))
        }
        return nil
    }

    static func cursorResetFact(_ usage: UsageSnapshot) -> (icon: String, text: String)? {
        if usage.isXSubscription {
            guard let reset = usage.usageResetAt else { return nil }
            let precise = preciseLocalDateTime(reset) ?? StatusText.formatResetDate(reset, includeTime: true)
            return ("calendar", "重置 \(precise)")
        }
        guard let end = usage.billingCycleEnd else { return nil }
        return (
            "calendar",
            "\(StatusText.cycleEndLabel(usage)) \(preciseLocalDateTime(end) ?? StatusText.formatResetDate(end, includeTime: true))"
        )
    }

    static func cursorMetrics(_ usage: UsageSnapshot?) -> [CursorMetric] {
        guard let usage, !usage.isXSubscription else { return [] }
        var items: [CursorMetric] = []
        if let auto = usage.autoPercentUsed {
            items.append(CursorMetric(id: "first-party", title: "First-party", shortTitle: "First", symbol: "cube", percent: auto, color: Color(hex: 0x3B82F6)))
        }
        if let api = usage.apiPercentUsed {
            items.append(CursorMetric(id: "api", title: "API", shortTitle: "API", symbol: "cloud", percent: api, color: Color(hex: 0x0EA5E9)))
        }
        if let grok = usage.grokBotPercentUsed {
            items.append(CursorMetric(id: "grok", title: "Grok Bot", shortTitle: "Grok", symbol: "sparkles", percent: grok, color: Color(hex: 0x6366F1)))
        }
        return items
    }

    static func doubaoHeadlineWindow(_ rows: [UsageWindow]) -> UsageWindow? {
        for key in ["1m", "package", "7d", "5h"] {
            if let window = rows.first(where: { $0.key == key }) { return window }
        }
        return rows.first
    }

    static func doubaoBarLabel(_ window: UsageWindow) -> String {
        window.label.replacingOccurrences(of: "额度", with: "")
    }

    static func doubaoBarValue(_ window: UsageWindow) -> String {
        if window.unlimited { return "不限量" }
        if window.exhausted { return "用完" }
        let remaining = max(0, min(100, 100 - window.usedPercent))
        return percent(remaining, showLessThanOne: window.lessThanOnePercent)
    }

    static func clock(_ iso: String?) -> String? {
        guard let iso, let date = AccountSync.parseIso(iso) else { return nil }
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm"
        return formatter.string(from: date)
    }

    static func shortDay(_ unixSeconds: Double) -> String {
        let date = Date(timeIntervalSince1970: unixSeconds)
        let calendar = Calendar.current
        return "\(calendar.component(.month, from: date))/\(calendar.component(.day, from: date))"
    }

    static func trendBars(_ points: [HistoryPoint], now: Date = Date()) -> [FlyoutTrendBar] {
        let calendar = Calendar.current
        let today = calendar.startOfDay(for: now)
        let days: [Date] = (0..<7).compactMap { offset in
            calendar.date(byAdding: .day, value: offset - 6, to: today)
        }
        let daySet = Set(days)
        var consumed: [Date: Double] = [:]
        let sorted = points.sorted { $0.ts < $1.ts }
        if sorted.count >= 2 {
            for index in 1..<sorted.count {
                let previous = sorted[index - 1]
                let current = sorted[index]
                let drop = previous.remaining - current.remaining
                guard drop > 0.02 else { continue }
                let day = calendar.startOfDay(for: Date(timeIntervalSince1970: current.ts))
                guard daySet.contains(day) else { continue }
                consumed[day, default: 0] += drop
            }
        }
        return days.enumerated().map { index, day in
            FlyoutTrendBar(
                id: index,
                ts: day.timeIntervalSince1970,
                used: min(100, max(0, consumed[day] ?? 0)),
                label: shortDay(day.timeIntervalSince1970),
                isToday: day == today
            )
        }
    }

    static func barValueText(_ value: Double) -> String {
        if value < 0.05 { return "0" }
        let rounded = (value * 10).rounded() / 10
        if abs(rounded - rounded.rounded()) < 0.05 {
            return "\(Int(rounded.rounded()))%"
        }
        return String(format: "%.1f%%", rounded)
    }

    static func axisLabels(_ points: [HistoryPoint]) -> [String] {
        guard !points.isEmpty else { return [] }
        let sorted = points.sorted { $0.ts < $1.ts }
        var dates: [String] = []
        for point in sorted {
            let label = shortDay(point.ts)
            if dates.last != label { dates.append(label) }
        }
        guard dates.count > 7 else { return dates }
        return (0..<7).map { index in
            let position = Double(index) * Double(dates.count - 1) / 6.0
            return dates[Int(position.rounded())]
        }
    }
}

// MARK: - Palette

extension Color {
    init(hex: UInt32, alpha: Double = 1) {
        self.init(
            .sRGB,
            red: Double((hex >> 16) & 0xFF) / 255.0,
            green: Double((hex >> 8) & 0xFF) / 255.0,
            blue: Double(hex & 0xFF) / 255.0,
            opacity: alpha
        )
    }
}

struct FlyoutTheme {
    let dark: Bool

    // 面板
    var panelBase: Color { dark ? Color(hex: 0x0B121D) : Color(hex: 0xF7FAFE) }
    var panelGlowBlue: Color { dark ? Color(hex: 0x437DFF, alpha: 0.16) : Color(hex: 0x5C96FF, alpha: 0.115) }
    var panelGlowGold: Color { dark ? Color(hex: 0xF5AA46, alpha: 0.085) : Color(hex: 0xF5C074, alpha: 0.085) }
    var panelOuterBorder: Color { dark ? Color.white.opacity(0.085) : Color.white.opacity(0.96) }

    // 头部
    var headerTitle: Color { dark ? Color(hex: 0xF2F6FC) : Color(hex: 0x0F172A) }
    var headerSubtitle: Color { dark ? Color(hex: 0x8595AD) : Color(hex: 0x7B8BA0) }
    var headerClock: Color { dark ? Color(hex: 0x9AABC2) : Color(hex: 0x64748B) }
    var headerClockBg: Color { dark ? Color.white.opacity(0.055) : Color.white.opacity(0.78) }
    var headerClockBorder: Color { dark ? Color.white.opacity(0.075) : Color(hex: 0x94A3B8, alpha: 0.16) }
    var brandBg: Color { dark ? Color(hex: 0x162A23) : Color(hex: 0xE5F2EA) }
    var brandFg: Color { dark ? Color(hex: 0x8AC2A4) : Color(hex: 0x5F8D72) }
    var brandHole: Color { dark ? Color(hex: 0x162A23) : Color(hex: 0xE5F2EA) }

    // Gork Build 卡片
    var cursorCardBg: Color { dark ? Color(hex: 0x111C2D) : Color.white }
    var cursorCardGlow: Color { dark ? Color(hex: 0x4380FF, alpha: 0.13) : Color(hex: 0x3B82F6, alpha: 0.06) }
    var cursorBorder: Color { dark ? Color.white.opacity(0.085) : Color(hex: 0x94A3B8, alpha: 0.18) }
    var cursorCardShadow: Color { dark ? Color.black.opacity(0.24) : Color(hex: 0x0F172A, alpha: 0.10) }
    var cursorHeaderTitle: Color { dark ? Color(hex: 0xF3F7FF) : Color(hex: 0x0F172A) }
    var cursorNumber: Color { dark ? Color(hex: 0xF4F8FF) : Color(hex: 0x0F172A) }
    var cursorLabel: Color { dark ? Color(hex: 0x8FA3BF) : Color(hex: 0x74849A) }
    var cursorAccent: Color { dark ? Color(hex: 0xA8C6FF) : Color(hex: 0x2B5CC5) }
    var cursorPillBg: Color { dark ? Color(hex: 0x6EA0FF, alpha: 0.13) : Color(hex: 0xEEF4FF) }
    var cursorPillBorder: Color { dark ? Color(hex: 0x6EA0FF, alpha: 0.10) : .clear }
    var cursorPillText: Color { dark ? Color(hex: 0xA8C6FF) : Color(hex: 0x2B5CC5) }
    var cursorIconButtonBg: Color { dark ? Color.white.opacity(0.055) : Color(hex: 0xF3F6FB) }
    var cursorIconButtonBorder: Color { dark ? Color.white.opacity(0.065) : .clear }
    var cursorIconButtonFg: Color { dark ? Color(hex: 0x9BB0CC) : Color(hex: 0x5B6B82) }
    var cursorTrack: Color { dark ? Color.white.opacity(0.085) : Color(hex: 0xEDF1F7) }
    var cursorBarColors: [Color] { [Color(hex: 0x60A5FA), Color(hex: 0x22D3EE)] }
    var cursorMetricBg: Color { dark ? Color.white.opacity(0.045) : Color(hex: 0xF7F9FC) }
    var cursorMetricBorder: Color { dark ? Color.white.opacity(0.055) : Color(hex: 0x94A3B8, alpha: 0.07) }
    var cursorMetricTitle: Color { dark ? Color(hex: 0x9EB0C8) : Color(hex: 0x62738A) }
    var cursorMetricValue: Color { dark ? Color(hex: 0xE8F1FF) : Color(hex: 0x1D4ED8) }
    var cursorMetricSub: Color { dark ? Color(hex: 0x7386A0) : Color(hex: 0x95A3B6) }
    var cursorFactBg: Color { dark ? Color.white.opacity(0.04) : Color(hex: 0xF7F9FC) }
    var cursorFactBorder: Color { dark ? Color.white.opacity(0.05) : .clear }
    var cursorFactIconColor: Color { dark ? Color(hex: 0x8BA3C6) : Color(hex: 0x64748B) }
    var cursorFactLabel: Color { dark ? Color(hex: 0x8799B2) : Color(hex: 0x7C8BA1) }
    var cursorFactText: Color { dark ? Color(hex: 0xDCE8F8) : Color(hex: 0x1E293B) }
    var cursorTrendIconBg: Color { dark ? Color(hex: 0x5EEAD4, alpha: 0.12) : Color(hex: 0xE8F8EF) }
    var cursorTrendIconFg: Color { dark ? Color(hex: 0x5EEAD4) : Color(hex: 0x14996A) }
    var cursorTrendTitle: Color { dark ? Color(hex: 0xEAF2FF) : Color(hex: 0x0F172A) }
    var cursorErrorBg: Color { dark ? Color(hex: 0xF87171, alpha: 0.075) : Color(hex: 0xFFF7F5) }
    var cursorErrorBorder: Color { dark ? Color(hex: 0xF87171, alpha: 0.16) : Color(hex: 0xFCE4DC) }
    var cursorErrorText: Color { dark ? Color(hex: 0xFCA9A3) : Color(hex: 0xB42318) }

    // 趋势图
    var trendLine: Color { dark ? Color(hex: 0x5EEAD4) : Color(hex: 0x10B981) }
    var trendAxis: Color { dark ? Color(hex: 0x71829A) : Color(hex: 0x94A3B8) }
    var trendGrid: Color { dark ? Color.white.opacity(0.085) : Color(hex: 0x16233B, alpha: 0.075) }
    var trendDotCore: Color { dark ? Color(hex: 0x111C2D) : Color.white }
    var chartTrack: Color { dark ? Color.white.opacity(0.075) : Color(hex: 0xEEF2F7) }
    var chartFillTop: Color { dark ? Color(hex: 0x5EEAD4) : Color(hex: 0x34D399) }
    var chartFillBottom: Color { dark ? Color(hex: 0x2EBF9A) : Color(hex: 0x10B981) }
    var chartVal: Color { dark ? Color(hex: 0x7588A2) : Color(hex: 0x94A3B8) }
    var chartValToday: Color { dark ? Color(hex: 0x5EEAD4) : Color(hex: 0x0F9F6E) }
    var chartDate: Color { dark ? Color(hex: 0x71829A) : Color(hex: 0x98A5B6) }
    var chartDateToday: Color { dark ? Color(hex: 0xF3F7FF) : Color(hex: 0x0F172A) }
    var toggleBg: Color { dark ? Color.white.opacity(0.07) : Color(hex: 0xEEF2F7) }
    var toggleBorder: Color { .clear }
    var toggleFg: Color { dark ? Color(hex: 0x71839D) : Color(hex: 0x94A3B8) }
    var toggleOnBg: Color { dark ? Color(hex: 0x25344B) : Color.white }
    var toggleOnFg: Color { dark ? Color(hex: 0xECF4FF) : Color(hex: 0x1E293B) }
    var toggleShadow: Color { dark ? Color.black.opacity(0.25) : Color(hex: 0x0F172A, alpha: 0.12) }
    var pillNeutralBg: Color { dark ? Color.white.opacity(0.07) : Color(hex: 0xEEF2F7) }
    var pillNeutralText: Color { dark ? Color(hex: 0x9EB0C8) : Color(hex: 0x66758A) }
    var pillNeutralDot: Color { dark ? Color(hex: 0x8FA3BF) : Color(hex: 0x8D9AAF) }
    var pillGoodBg: Color { dark ? Color(hex: 0x34D399, alpha: 0.13) : Color(hex: 0xE8F8EF) }
    var pillGoodText: Color { dark ? Color(hex: 0x6EE7B7) : Color(hex: 0x0F8F62) }
    var pillGoodDot: Color { dark ? Color(hex: 0x34D399) : Color(hex: 0x10B981) }
    var pillBadBg: Color { dark ? Color(hex: 0xF87171, alpha: 0.12) : Color(hex: 0xFFF0F1) }
    var pillBadText: Color { dark ? Color(hex: 0xFFA09A) : Color(hex: 0xBE123C) }
    var pillBadDot: Color { dark ? Color(hex: 0xFF7A7A) : Color(hex: 0xE11D48) }

    // 豆包卡片
    var doubaoCardBg: Color { dark ? Color(hex: 0x1A1B24) : Color.white }
    var doubaoCardGlow: Color { dark ? Color(hex: 0xF5B45A, alpha: 0.11) : Color(hex: 0xFBBF24, alpha: 0.09) }
    var doubaoBorder: Color { dark ? Color.white.opacity(0.08) : Color(hex: 0xB48C5A, alpha: 0.16) }
    var doubaoCardShadow: Color { dark ? Color.black.opacity(0.28) : Color(hex: 0x0F172A, alpha: 0.10) }
    var doubaoSwirlOpacity: Double { dark ? 0.16 : 0.10 }
    var doubaoTitle: Color { dark ? Color(hex: 0xF3F7FF) : Color(hex: 0x0F172A) }
    var doubaoNumber: Color { dark ? Color(hex: 0xFFE2B4) : Color(hex: 0x8F4F12) }
    var doubaoLabel: Color { dark ? Color(hex: 0xC9A678) : Color(hex: 0xA17A50) }
    var doubaoAccent: Color { dark ? Color(hex: 0xF2C27D) : Color(hex: 0xB45309) }
    var doubaoAccount: Color { dark ? Color(hex: 0xB99D77) : Color(hex: 0xA2835C) }
    var doubaoPillBg: Color { dark ? Color(hex: 0xF5B45A, alpha: 0.13) : Color(hex: 0xFFF4E4) }
    var doubaoPillBorder: Color { dark ? Color(hex: 0xF5B45A, alpha: 0.10) : .clear }
    var doubaoPillText: Color { dark ? Color(hex: 0xF2C27D) : Color(hex: 0xB45309) }
    var doubaoReloginBg: Color { dark ? Color(hex: 0xF5B45A, alpha: 0.12) : Color(hex: 0xFFF7EB) }
    var doubaoReloginBorder: Color { dark ? Color(hex: 0xF5B45A, alpha: 0.26) : Color(hex: 0xD97706, alpha: 0.22) }
    var doubaoReloginText: Color { dark ? Color(hex: 0xFFD396) : Color(hex: 0xB45309) }
    var doubaoDetailBg: Color { dark ? Color.white.opacity(0.045) : Color(hex: 0xFFF8EE) }
    var doubaoDetailBorder: Color { dark ? Color.white.opacity(0.06) : Color(hex: 0xD9A45B, alpha: 0.18) }
    var doubaoDetailLabel: Color { dark ? Color(hex: 0xF1DAB8) : Color(hex: 0x5F4526) }
    var doubaoDetailCaption: Color { dark ? Color(hex: 0xA88F6E) : Color(hex: 0xA18461) }
    var doubaoDetailValue: Color { dark ? Color(hex: 0xFFD38F) : Color(hex: 0xB45309) }
    var doubaoDetailSub: Color { dark ? Color(hex: 0xC4A77F) : Color(hex: 0x9A7A54) }
    var doubaoBarTrack: Color { dark ? Color.white.opacity(0.10) : Color(hex: 0xF4EADF) }
    var doubaoBarColors: [Color] { [Color(hex: 0xF2C47D), Color(hex: 0xD79B52)] }
    var doubaoErrorBg: Color { dark ? Color(hex: 0xF87171, alpha: 0.085) : Color(hex: 0xFFF7F5) }
    var doubaoErrorBorder: Color { dark ? Color(hex: 0xF87171, alpha: 0.18) : Color(hex: 0xFCE4DC) }
    var doubaoErrorText: Color { dark ? Color(hex: 0xFCA9A3) : Color(hex: 0xB42318) }
    var doubaoErrorIcon: Color { dark ? Color(hex: 0xFF8B84) : Color(hex: 0xE5484D) }

    // 底部按钮
    var toolbarBg: Color { dark ? Color.white.opacity(0.055) : Color.white.opacity(0.80) }
    var toolbarBorder: Color { dark ? Color.white.opacity(0.07) : Color(hex: 0x94A3B8, alpha: 0.14) }
    var toolbarText: Color { dark ? Color(hex: 0xC2D0E2) : Color(hex: 0x3D4C61) }
    var toolbarIcon: Color { dark ? Color(hex: 0x8FA3BE) : Color(hex: 0x64748B) }
}

// MARK: - Main view

struct FlyoutView: View {
    @ObservedObject var store: AppStore
    @Environment(\.colorScheme) private var colorScheme
    @State private var trendStyle: FlyoutTrendChartStyle = .persisted

    private var dark: Bool { colorScheme == .dark }

    var showsDoubao: Bool { store.config.activeDoubaoAccount != nil }
    var doubaoRows: [UsageWindow] { store.doubaoUsage?.windows ?? [] }
    var cursorReady: Bool { store.displayUsage != nil }
    var cursorFactCount: Int { FlyoutLayout.cursorFactCount(store.displayUsage) }

    var cursorCardHeight: CGFloat {
        FlyoutLayout.cursorCardHeight(hasUsage: cursorReady, factCount: cursorFactCount)
    }

    var doubaoCardHeight: CGFloat {
        FlyoutLayout.doubaoCardHeight(rowCount: doubaoRows.count, hasError: store.doubaoError != nil)
    }

    var contentHeight: CGFloat {
        FlyoutLayout.panelHeight(
            cursorCardHeight: cursorCardHeight,
            doubaoCardHeight: showsDoubao ? doubaoCardHeight : nil
        )
    }

    var body: some View {
        let theme = FlyoutTheme(dark: dark)
        VStack(spacing: 0) {
            header(theme)
            cursorCard(theme)
                .padding(.top, FlyoutLayout.headerGap)
            if showsDoubao {
                doubaoCard(theme)
                    .padding(.top, FlyoutLayout.cardGap)
            }
            toolBar(theme)
                .padding(.top, FlyoutLayout.toolbarGap)
        }
        .padding(FlyoutLayout.padding)
        .frame(width: FlyoutLayout.width, height: contentHeight, alignment: .top)
        .background {
            FlyoutPanelBackground(theme: theme)
        }
        .clipShape(RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous)
                .strokeBorder(theme.panelOuterBorder, lineWidth: 1)
        )
    }

    // MARK: - 顶部标题

    private func header(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 9) {
            FlyoutBrandMark(theme: theme)
                .frame(width: 26, height: 26)
            VStack(alignment: .leading, spacing: 0.5) {
                Text("余量计 Remain")
                    .font(.system(size: 16.6, weight: .bold))
                    .tracking(-0.3)
                    .foregroundStyle(theme.headerTitle)
                Text("多平台额度总览")
                    .font(.system(size: 9.9, weight: .regular))
                    .foregroundStyle(theme.headerSubtitle)
            }
            Spacer(minLength: 8)
            HStack(spacing: 5) {
                Image(systemName: "clock")
                    .font(.system(size: 11.2, weight: .regular))
                Text(headerUpdatedText)
                    .font(.system(size: 10.2, weight: .medium))
                    .monospacedDigit()
            }
            .foregroundStyle(theme.headerClock)
            .padding(.horizontal, 9)
            .frame(height: 26)
            .background(theme.headerClockBg, in: Capsule())
            .overlay(Capsule().strokeBorder(theme.headerClockBorder, lineWidth: 0.8))
        }
        .padding(.horizontal, 2)
        .frame(height: FlyoutLayout.headerHeight)
    }

    private var headerUpdatedText: String {
        if let clock = FlyoutFormat.clock(store.updatedAt) {
            return "\(clock) 更新"
        }
        return "等待更新"
    }

    // MARK: - Gork Build 卡片

    private func cursorCard(_ theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: FlyoutLayout.cardRadius, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            cursorHeader(theme)
            if cursorReady, let usage = store.displayUsage {
                cursorHero(usage, theme: theme)
                    .padding(.top, FlyoutLayout.cardHeaderGap)
                if cursorFactCount > 0 {
                    cursorFacts(usage, theme: theme)
                        .padding(.top, FlyoutLayout.cardSectionGap)
                }
                cursorTrend(usage, theme: theme)
                    .padding(.top, FlyoutLayout.cursorTrendGap)
            } else {
                cursorErrorBody(theme)
                    .padding(.top, FlyoutLayout.cardHeaderGap)
            }
        }
        .padding(FlyoutLayout.cardPadding)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .frame(height: cursorCardHeight, alignment: .top)
        .background {
            CursorCardBackground(theme: theme)
                .clipShape(shape)
        }
        .overlay(shape.strokeBorder(theme.cursorBorder, lineWidth: 1))
        .shadow(color: theme.cursorCardShadow, radius: 7, x: 0, y: 3)
    }

    private func cursorHeader(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            PlatformAppIcon(kind: .cursor, dark: dark, size: 26)

            Text("Gork Build")
                .font(.system(size: 16, weight: .bold))
                .tracking(-0.3)
                .foregroundStyle(theme.cursorHeaderTitle)

            if let pill = cursorPlanPill {
                Text(pill)
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(theme.cursorPillText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 8)
                    .frame(height: 22)
                    .background(theme.cursorPillBg, in: Capsule())
                    .overlay(Capsule().strokeBorder(theme.cursorPillBorder, lineWidth: 0.8))
            }

            Spacer(minLength: 4)

            if cursorReady {
                Button {
                    store.openDashboard()
                } label: {
                    Image(systemName: "arrow.up.right")
                        .font(.system(size: 10.5, weight: .bold))
                        .foregroundStyle(theme.cursorIconButtonFg)
                        .frame(width: 26, height: 26)
                        .background(theme.cursorIconButtonBg, in: Circle())
                        .overlay(Circle().strokeBorder(theme.cursorIconButtonBorder, lineWidth: 0.8))
                }
                .buttonStyle(FlyoutPressButtonStyle())
                .help(UsageParser.dashboardLinkLabel(store.displayUsage))
            }
        }
        .frame(height: FlyoutLayout.cardHeaderHeight)
    }

    private var cursorPlanPill: String? {
        let raw = store.displayUsage?.membershipType ?? store.displayAccount?.membershipType ?? ""
        let plan = UsageParser.formatMembershipType(raw)
        let label = store.displayAccount?.displayLabel ?? ""
        let parts = [plan, label].filter { !$0.isEmpty }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }


    private func cursorHero(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        HStack(alignment: .center, spacing: 8) {
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .firstTextBaseline, spacing: 1.5) {
                    if usage.isUnlimited {
                        Text("不限量")
                            .font(.system(size: 25, weight: .bold))
                            .tracking(-0.7)
                            .foregroundStyle(theme.cursorNumber)
                    } else {
                        Text(FlyoutFormat.bigNumber(usage.remainingPercent))
                            .font(.system(size: 38, weight: .bold))
                            .tracking(-1.2)
                            .monospacedDigit()
                            .foregroundStyle(theme.cursorNumber)
                            .lineLimit(1)
                            .minimumScaleFactor(0.68)
                        Text("%")
                            .font(.system(size: 16.5, weight: .semibold))
                            .foregroundStyle(theme.cursorLabel)
                    }
                }
                .frame(height: 39, alignment: .leading)

                Text(usage.isXSubscription ? "本周剩余" : "本期剩余")
                    .font(.system(size: 10.7, weight: .regular))
                    .foregroundStyle(theme.cursorLabel)
                    .padding(.top, -3)

                FlyoutBar(
                    fraction: usage.isUnlimited ? 1 : usage.remainingPercent / 100,
                    colors: theme.cursorBarColors,
                    height: 6,
                    track: theme.cursorTrack
                )
                .frame(width: 110)
                .padding(.top, 5)
            }
            .frame(width: 122, alignment: .leading)

            let metrics = FlyoutFormat.cursorMetrics(store.displayUsage)
            if !metrics.isEmpty {
                let compact = metrics.count >= 3
                HStack(spacing: 6) {
                    ForEach(metrics) { metric in
                        cursorMetricTile(metric, compact: compact, theme: theme)
                    }
                }
                .frame(maxWidth: .infinity)
            } else {
                Spacer(minLength: 0)
            }
        }
        .frame(height: FlyoutLayout.cursorHeroHeight, alignment: .center)
    }

    private func cursorMetricTile(_ metric: CursorMetric, compact: Bool, theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        let symbol = metric.symbol
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 3) {
                Image(systemName: symbol)
                    .font(.system(size: compact ? 8.6 : 9.6, weight: .semibold))
                    .foregroundStyle(metric.color)
                    .frame(width: compact ? 10 : 11, height: 11)
                Text(metric.title)
                    .font(.system(size: compact ? 8.6 : 10.3, weight: .bold))
                    .foregroundStyle(theme.cursorMetricTitle)
                    .lineLimit(1)
                    .minimumScaleFactor(0.66)
            }
            .frame(height: 13)

            Text(FlyoutFormat.percent(metric.percent))
                .font(.system(size: compact ? 16 : 19, weight: .bold))
                .tracking(-0.4)
                .monospacedDigit()
                .foregroundStyle(theme.cursorMetricValue)
                .lineLimit(1)
                .minimumScaleFactor(0.72)
                .padding(.top, 0.5)

            Text("已使用")
                .font(.system(size: compact ? 8.4 : 9.1, weight: .regular))
                .foregroundStyle(theme.cursorMetricSub)
                .lineLimit(1)
                .padding(.top, 1)

            Spacer(minLength: 0)
        }
        .padding(.horizontal, compact ? 6 : 8)
        .padding(.top, 6.5)
        .frame(maxWidth: .infinity, minHeight: 62, maxHeight: 62, alignment: .topLeading)
        .background(shape.fill(theme.cursorMetricBg))
        .overlay(shape.strokeBorder(theme.cursorMetricBorder, lineWidth: 0.8))
    }

    private func cursorFacts(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            if let primary = FlyoutFormat.cursorPrimaryFact(usage) {
                cursorFactTile(icon: primary.icon, text: primary.text, theme: theme)
            }
            if let reset = FlyoutFormat.cursorResetFact(usage) {
                cursorFactTile(icon: reset.icon, text: reset.text, theme: theme)
            }
        }
        .frame(height: FlyoutLayout.cursorFactsHeight)
    }

    private func cursorFactTile(icon: String, text: String, theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: 11, style: .continuous)
        let parts = text.split(separator: " ", maxSplits: 1, omittingEmptySubsequences: false)
        return HStack(spacing: 6) {
            FlyoutFactIcon(systemName: icon, theme: theme)
                .frame(width: 13, height: 13)

            if parts.count == 2 {
                HStack(spacing: 4) {
                    Text(String(parts[0]))
                        .font(.system(size: 10.5, weight: .regular))
                        .foregroundStyle(theme.cursorFactLabel)
                        .lineLimit(1)
                    Text(String(parts[1]))
                        .font(.system(size: 10.9, weight: .bold))
                        .monospacedDigit()
                        .foregroundStyle(theme.cursorFactText)
                        .lineLimit(1)
                        .minimumScaleFactor(0.66)
                }
            } else {
                Text(text)
                    .font(.system(size: 10.9, weight: .bold))
                    .monospacedDigit()
                    .foregroundStyle(theme.cursorFactText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.66)
            }

            Spacer(minLength: 0)
        }
        .padding(.horizontal, 9)
        .frame(maxWidth: .infinity, minHeight: FlyoutLayout.cursorFactsHeight, maxHeight: FlyoutLayout.cursorFactsHeight)
        .background(shape.fill(theme.cursorFactBg))
        .overlay(shape.strokeBorder(theme.cursorFactBorder, lineWidth: 0.8))
    }

    private func cursorTrend(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 7) {
                FlyoutTrendIcon(style: trendStyle, theme: theme)
                    .frame(width: 22, height: 22)

                Text("近 7 天消耗")
                    .font(.system(size: 12.5, weight: .bold))
                    .foregroundStyle(theme.cursorTrendTitle)

                Spacer(minLength: 6)
                estimatePill(usage, theme: theme)
                FlyoutTrendSwitch(selected: trendStyle, theme: theme) { style in
                    guard style != trendStyle else { return }
                    trendStyle = style
                    FlyoutTrendChartStyle.persist(style)
                }
            }
            .frame(height: 24)

            Group {
                switch trendStyle {
                case .bars:
                    FlyoutTrendBars(points: store.historyPoints, theme: theme)
                case .line:
                    FlyoutTrendLine(points: store.historyPoints, theme: theme)
                }
            }
            .frame(height: 67)
            .padding(.top, 4)
        }
        .frame(height: FlyoutLayout.cursorTrendHeight, alignment: .top)
    }

    private func estimatePill(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        let text = StatusText.formatEstimateCaption(usage)
        let style = estimateStyle(text, theme: theme)
        return HStack(spacing: 5) {
            Circle()
                .fill(style.dot)
                .frame(width: 5, height: 5)
            Text(text)
                .font(.system(size: 9.9, weight: .bold))
                .lineLimit(1)
        }
        .foregroundStyle(style.text)
        .padding(.horizontal, 8)
        .frame(height: 22)
        .background(style.bg, in: Capsule())
    }

    private func estimateStyle(_ text: String, theme: FlyoutTheme) -> (bg: Color, text: Color, dot: Color) {
        if text.contains("撑到") || text.contains("可撑过") {
            return (theme.pillGoodBg, theme.pillGoodText, theme.pillGoodDot)
        }
        if text.contains("耗尽") || text.contains("紧张") {
            return (theme.pillBadBg, theme.pillBadText, theme.pillBadDot)
        }
        return (theme.pillNeutralBg, theme.pillNeutralText, theme.pillNeutralDot)
    }

    private func cursorErrorBody(_ theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        return VStack(alignment: .leading, spacing: 5) {
            Text(StatusText.formatFlyoutError(store.displayError ?? store.errorMessage))
                .font(.system(size: 11.4, weight: .regular))
                .foregroundStyle(theme.cursorErrorText)
                .lineLimit(2)
            Button(UsageParser.dashboardLinkLabel(store.displayUsage)) {
                store.openDashboard()
            }
            .buttonStyle(.plain)
            .font(.system(size: 11.2, weight: .semibold))
            .foregroundStyle(theme.cursorAccent)
        }
        .padding(.horizontal, 12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .frame(height: FlyoutLayout.cursorErrorHeight, alignment: .center)
        .background(theme.cursorErrorBg, in: shape)
        .overlay(shape.strokeBorder(theme.cursorErrorBorder, lineWidth: 0.8))
    }

    // MARK: - 豆包卡片

    private func doubaoCard(_ theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: FlyoutLayout.cardRadius, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            doubaoHeader(theme)
            doubaoBody(theme)
                .padding(.top, FlyoutLayout.doubaoHeaderGap)
        }
        .padding(FlyoutLayout.cardPadding)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .frame(height: doubaoCardHeight, alignment: .top)
        .background {
            DoubaoCardBackground(theme: theme)
                .clipShape(shape)
        }
        .overlay(shape.strokeBorder(theme.doubaoBorder, lineWidth: 1))
        .shadow(color: theme.doubaoCardShadow, radius: 7, x: 0, y: 3)
    }

    private func doubaoHeader(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            PlatformAppIcon(kind: .doubao, dark: dark, size: 26)

            Text("豆包")
                .font(.system(size: 16, weight: .bold))
                .tracking(-0.3)
                .foregroundStyle(theme.doubaoTitle)

            if let membership = store.config.activeDoubaoAccount?.membershipType, !membership.isEmpty {
                Text(membership)
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(theme.doubaoPillText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 8)
                    .frame(height: 22)
                    .background(theme.doubaoPillBg, in: Capsule())
                    .overlay(Capsule().strokeBorder(theme.doubaoPillBorder, lineWidth: 0.8))
            }

            Spacer(minLength: 4)

            if store.doubaoError != nil {
                Button {
                    FlyoutWindowController.shared.close()
                    store.reloginActiveDoubao()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "rectangle.portrait.and.arrow.right")
                            .font(.system(size: 10, weight: .semibold))
                        Text(store.doubaoLoginBusy ? "正在登录…" : "重新登录")
                            .font(.system(size: 10.2, weight: .semibold))
                            .lineLimit(1)
                    }
                    .foregroundStyle(theme.doubaoReloginText)
                    .padding(.horizontal, 10)
                    .frame(height: 26)
                    .background(theme.doubaoReloginBg, in: Capsule())
                    .overlay(Capsule().strokeBorder(theme.doubaoReloginBorder, lineWidth: 0.8))
                }
                .buttonStyle(FlyoutPressButtonStyle())
                .disabled(store.doubaoLoginBusy)
            } else if let label = store.config.activeDoubaoAccount?.displayLabel, !label.isEmpty {
                Text(label)
                    .font(.system(size: 10.5, weight: .regular))
                    .foregroundStyle(theme.doubaoAccount)
                    .lineLimit(1)
            }
        }
        .frame(height: FlyoutLayout.cardHeaderHeight)
    }

    @ViewBuilder
    private func doubaoBody(_ theme: FlyoutTheme) -> some View {
        if let error = store.doubaoError {
            let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
            HStack(spacing: 8) {
                Image(systemName: "exclamationmark.circle")
                    .font(.system(size: 13.5, weight: .medium))
                    .foregroundStyle(theme.doubaoErrorIcon)
                Text(error)
                    .font(.system(size: 11.4, weight: .regular))
                    .foregroundStyle(theme.doubaoErrorText)
                    .lineLimit(2)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 12)
            .frame(maxWidth: .infinity, minHeight: FlyoutLayout.doubaoErrorHeight, maxHeight: FlyoutLayout.doubaoErrorHeight, alignment: .leading)
            .background(theme.doubaoErrorBg, in: shape)
            .overlay(shape.strokeBorder(theme.doubaoErrorBorder, lineWidth: 0.8))
        } else if let headline = FlyoutFormat.doubaoHeadlineWindow(doubaoRows) {
            HStack(alignment: .center, spacing: 8) {
                doubaoHeadlineBlock(headline, theme: theme)
                doubaoDetailArea(headline, theme: theme)
            }
            .frame(height: FlyoutLayout.doubaoBodyHeight(rowCount: doubaoRows.count, hasError: false))
        } else {
            HStack(alignment: .center, spacing: 8) {
                VStack(alignment: .leading, spacing: 0) {
                    HStack(alignment: .center, spacing: 0) {
                        Text("—")
                            .font(.system(size: 34, weight: .bold))
                            .foregroundStyle(theme.doubaoLabel)
                            .frame(height: 38, alignment: .leading)
                        Spacer(minLength: 0)
                        FlyoutArtworkImage(image: FlyoutArtwork.mascot)
                            .frame(width: 38, height: 38)
                            .offset(y: 2)
                    }
                    .frame(height: 41)
                    Text("剩余额度")
                        .font(.system(size: 11.3, weight: .regular))
                        .foregroundStyle(theme.doubaoLabel)
                        .padding(.top, -2)
                    FlyoutBar(fraction: 0, colors: theme.doubaoBarColors, height: 6, track: theme.doubaoBarTrack)
                        .padding(.top, 5)
                }
                .frame(width: 124, alignment: .leading)

                ZStack {
                    RoundedRectangle(cornerRadius: 11, style: .continuous)
                        .fill(theme.doubaoDetailBg)
                        .overlay(
                            RoundedRectangle(cornerRadius: 11, style: .continuous)
                                .strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8)
                        )
                    Text("等待刷新…")
                        .font(.system(size: 10.5, weight: .regular))
                        .foregroundStyle(theme.doubaoDetailCaption)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .frame(height: FlyoutLayout.doubaoBodyMinHeight)
        }
    }

    private func doubaoHeadlineBlock(_ window: UsageWindow, theme: FlyoutTheme) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        return VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .center, spacing: 0) {
                HStack(alignment: .firstTextBaseline, spacing: 1) {
                    if window.unlimited {
                        Text("不限量")
                            .font(.system(size: 23, weight: .bold))
                            .tracking(-0.7)
                            .foregroundStyle(theme.doubaoNumber)
                    } else {
                        Text(FlyoutFormat.bigNumber(remaining))
                            .font(.system(size: 36, weight: .bold))
                            .tracking(-1.2)
                            .monospacedDigit()
                            .foregroundStyle(theme.doubaoNumber)
                            .lineLimit(1)
                            .minimumScaleFactor(0.62)
                            .layoutPriority(1)
                        Text("%")
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundStyle(theme.doubaoLabel)
                    }
                }
                .frame(height: 39, alignment: .leading)

                Spacer(minLength: 0)

                FlyoutArtworkImage(image: FlyoutArtwork.mascot)
                    .frame(width: 42, height: 42)
                    .offset(y: 3)
                    .shadow(color: Color(hex: 0x8A6A3A, alpha: theme.dark ? 0.0 : 0.14), radius: 3.5, x: 0, y: 1.5)
            }
            .frame(height: 41)

            Text("剩余额度")
                .font(.system(size: 11.3, weight: .medium))
                .foregroundStyle(theme.doubaoLabel)
                .padding(.top, -2)

            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 6, track: theme.doubaoBarTrack)
                .padding(.top, 5)
        }
        .frame(width: 124, alignment: .leading)
    }

    @ViewBuilder
    private func doubaoDetailArea(_ headline: UsageWindow, theme: FlyoutTheme) -> some View {
        let others = doubaoRows.filter { $0.key != headline.key }
        if others.count <= 1 {
            doubaoDetailTile(others.first ?? headline, theme: theme)
        } else {
            doubaoDetailRowsPanel(others, theme: theme)
        }
    }

    private func doubaoDetailTile(_ window: UsageWindow, theme: FlyoutTheme) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        let shape = RoundedRectangle(cornerRadius: 11, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 5) {
                Text(doubaoWindowLabel(window))
                    .font(.system(size: 11.2, weight: .semibold))
                    .foregroundStyle(theme.doubaoDetailLabel)
                    .lineLimit(1)
                    .minimumScaleFactor(0.68)
                Spacer(minLength: 3)
                let caption = doubaoWindowCaption(window)
                if !caption.isEmpty {
                    Text(caption)
                        .font(.system(size: 9.0, weight: .regular))
                        .foregroundStyle(theme.doubaoDetailCaption)
                        .lineLimit(1)
                        .minimumScaleFactor(0.76)
                }
            }
            .frame(height: 15)

            HStack(alignment: .firstTextBaseline, spacing: 3) {
                Text(doubaoBigValueText(window))
                    .font(.system(size: 20.5, weight: .bold))
                    .tracking(-0.35)
                    .monospacedDigit()
                    .foregroundStyle(theme.doubaoDetailValue)
                    .lineLimit(1)
                    .minimumScaleFactor(0.75)
                if !window.unlimited {
                    Text("剩余")
                        .font(.system(size: 10, weight: .regular))
                        .foregroundStyle(theme.doubaoDetailCaption)
                }
                Spacer(minLength: 2)
                Text(doubaoUsedText(window))
                    .font(.system(size: 9.5, weight: .regular))
                    .monospacedDigit()
                    .foregroundStyle(theme.doubaoDetailSub)
                    .lineLimit(1)
            }
            .padding(.top, 1)

            Spacer(minLength: 2)

            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 5, track: theme.doubaoBarTrack)
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 7)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(shape.fill(theme.doubaoDetailBg))
        .overlay(shape.strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8))
    }

    private func doubaoDetailRowsPanel(_ rows: [UsageWindow], theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: 11, style: .continuous)
        return VStack(spacing: FlyoutLayout.doubaoDetailGap) {
            ForEach(rows, id: \.key) { window in
                doubaoDetailRow(window, theme: theme)
            }
        }
        .padding(.horizontal, 9)
        .padding(.vertical, FlyoutLayout.doubaoDetailPanelPad)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
        .background(shape.fill(theme.doubaoDetailBg))
        .overlay(shape.strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8))
    }

    private func doubaoDetailRow(_ window: UsageWindow, theme: FlyoutTheme) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        return VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 4) {
                Circle()
                    .fill(theme.doubaoAccent)
                    .frame(width: 4, height: 4)
                Text(doubaoRowLabel(window))
                    .font(.system(size: 10.0, weight: .semibold))
                    .foregroundStyle(theme.doubaoDetailLabel)
                    .lineLimit(1)
                    .minimumScaleFactor(0.82)
                let caption = doubaoRowCaption(window)
                if !caption.isEmpty {
                    Text(caption)
                        .font(.system(size: 8.8, weight: .medium))
                        .foregroundStyle(theme.doubaoDetailCaption)
                        .lineLimit(1)
                        .minimumScaleFactor(0.82)
                }
                Spacer(minLength: 4)
                Text(doubaoRemainingText(window))
                    .font(.system(size: 10.0, weight: .bold))
                    .monospacedDigit()
                    .foregroundStyle(theme.doubaoDetailValue)
                    .lineLimit(1)
            }
            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 3.5, track: theme.doubaoBarTrack)
        }
        .frame(height: FlyoutLayout.doubaoDetailRowHeight, alignment: .center)
    }

    private func doubaoWindowLabel(_ window: UsageWindow) -> String {
        guard let count = window.count, count > 1 else { return window.label }
        return "\(window.label)（\(count) 项）"
    }

    private func doubaoRowLabel(_ window: UsageWindow) -> String {
        guard let count = window.count, count > 1 else { return window.label }
        let short = window.label.replacingOccurrences(of: "额度", with: "")
        return "\(short)（\(count) 项）"
    }

    private func doubaoRowCaption(_ window: UsageWindow) -> String {
        if let reset = window.resetAt, !reset.isEmpty, let precise = FlyoutFormat.preciseLocalDateTime(reset) {
            if window.isCurrentPeriod {
                return "\(precise) 重置"
            }
            if window.key == "incentive" {
                return precise
            }
        }
        return doubaoWindowCaption(window)
    }

    private func doubaoBigValueText(_ window: UsageWindow) -> String {
        if window.unlimited { return "不限量" }
        let remaining = max(0, min(100, 100 - window.usedPercent))
        return FlyoutFormat.bigNumber(remaining) + "%"
    }

    private func doubaoUsedText(_ window: UsageWindow) -> String {
        if window.unlimited { return "不限量" }
        return "已用 " + FlyoutFormat.percent(window.usedPercent, showLessThanOne: window.lessThanOnePercent)
    }

    private func doubaoRemainingText(_ window: UsageWindow) -> String {
        if window.unlimited { return "不限量" }
        if window.exhausted { return "已用完" }
        let remaining = max(0, min(100, 100 - window.usedPercent))
        return "剩 " + FlyoutFormat.percent(remaining, showLessThanOne: window.lessThanOnePercent)
    }

    private func doubaoWindowCaption(_ window: UsageWindow) -> String {
        if window.isCurrentPeriod {
            return doubaoResetCaption(window)
        }
        if window.key == "incentive", let reset = window.resetAt, !reset.isEmpty {
            return doubaoExpiryCaption(reset).replacingOccurrences(of: "· ", with: "")
        }
        return ""
    }

    private func doubaoResetCaption(_ window: UsageWindow) -> String {
        if let reset = window.resetAt, !reset.isEmpty, let precise = FlyoutFormat.preciseLocalDateTime(reset) {
            return "\(precise) 重置"
        }
        let text = UsageParser.doubaoResetText(window)
        return text.isEmpty ? "开始使用后计时" : text
    }

    private func doubaoExpiryCaption(_ iso: String) -> String {
        guard let precise = FlyoutFormat.preciseLocalDateTime(iso) else { return "" }
        return "· \(precise) 到期"
    }

    // MARK: - 底部操作

    private func toolBar(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            toolButton("复制", "doc.on.doc", theme: theme) { store.copySummary() }
            toolButton("刷新", "arrow.clockwise", theme: theme) { store.requestRefresh() }
            toolButton("明细", "list.bullet.rectangle", theme: theme) {
                FlyoutWindowController.shared.close()
                store.openCloudWeb()
            }
            toolButton(StatusText.flyoutSettingsTitle(store.errorMessage), "gearshape", theme: theme) {
                FlyoutWindowController.shared.close()
                store.openSettings(focusToken: false)
            }
        }
        .frame(height: FlyoutLayout.toolbarHeight)
    }

    private func toolButton(_ title: String, _ systemImage: String, theme: FlyoutTheme, action: @escaping () -> Void) -> some View {
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        return Button(action: action) {
            HStack(spacing: 5) {
                Image(systemName: systemImage)
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundStyle(theme.toolbarIcon)
                Text(title)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(theme.toolbarText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .frame(maxWidth: .infinity)
            .frame(height: FlyoutLayout.toolbarHeight)
            .background(shape.fill(theme.toolbarBg))
            .overlay(shape.strokeBorder(theme.toolbarBorder, lineWidth: 0.8))
        }
        .buttonStyle(FlyoutPressButtonStyle())
        .help(title)
    }
}

struct CursorMetric: Identifiable {
    let id: String
    let title: String
    let shortTitle: String
    let symbol: String
    let percent: Double
    let color: Color
}

private struct FlyoutPressButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.965 : 1)
            .opacity(configuration.isPressed ? 0.80 : 1)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}

// MARK: - Backgrounds & icons

struct FlyoutPanelBackground: View {
    let theme: FlyoutTheme

    var body: some View {
        GeometryReader { geo in
            ZStack {
                theme.panelBase
                RadialGradient(
                    colors: [theme.panelGlowBlue, .clear],
                    center: UnitPoint(x: 54 / FlyoutLayout.width, y: 42 / max(geo.size.height, 1)),
                    startRadius: 0,
                    endRadius: 240
                )
                RadialGradient(
                    colors: [theme.panelGlowGold, .clear],
                    center: UnitPoint(x: 1.0, y: 1.0 - 84 / max(geo.size.height, 1)),
                    startRadius: 0,
                    endRadius: 230
                )
            }
        }
    }
}

struct CursorCardBackground: View {
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            theme.cursorCardBg
            RadialGradient(
                colors: [theme.cursorCardGlow, .clear],
                center: .topLeading,
                startRadius: 0,
                endRadius: 210
            )
        }
    }
}

struct DoubaoCardBackground: View {
    let theme: FlyoutTheme

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .topLeading) {
                theme.doubaoCardBg
                RadialGradient(
                    colors: [theme.doubaoCardGlow, .clear],
                    center: .topTrailing,
                    startRadius: 0,
                    endRadius: 190
                )
                FlyoutArtworkImage(image: FlyoutArtwork.swirl)
                    .frame(width: 216, height: 108)
                    .opacity(theme.doubaoSwirlOpacity)
                    .position(x: geo.size.width - 86, y: geo.size.height - 28)
            }
        }
    }
}

struct FlyoutBrandMark: View {
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .fill(theme.brandBg)
                .shadow(color: Color(hex: 0x2F5E44, alpha: theme.dark ? 0.10 : 0.055), radius: 1.2, x: 0, y: 1)
            ForEach(0..<6, id: \.self) { index in
                Circle()
                    .fill(theme.brandFg)
                    .frame(width: 4.7, height: 4.7)
                    .offset(y: -4.45)
                    .rotationEffect(.degrees(Double(index) * 60))
            }
            Circle()
                .fill(theme.brandHole)
                .frame(width: 4.2, height: 4.2)
        }
        .frame(width: 26, height: 26)
    }
}

private struct FlyoutSparkle: Shape {
    func path(in rect: CGRect) -> Path {
        let center = CGPoint(x: rect.midX, y: rect.midY)
        let radius = min(rect.width, rect.height) / 2
        let pinch = radius * 0.26
        var path = Path()
        path.move(to: CGPoint(x: center.x, y: center.y - radius))
        path.addQuadCurve(
            to: CGPoint(x: center.x + radius, y: center.y),
            control: CGPoint(x: center.x + pinch, y: center.y - pinch)
        )
        path.addQuadCurve(
            to: CGPoint(x: center.x, y: center.y + radius),
            control: CGPoint(x: center.x + pinch, y: center.y + pinch)
        )
        path.addQuadCurve(
            to: CGPoint(x: center.x - radius, y: center.y),
            control: CGPoint(x: center.x - pinch, y: center.y + pinch)
        )
        path.addQuadCurve(
            to: CGPoint(x: center.x, y: center.y - radius),
            control: CGPoint(x: center.x - pinch, y: center.y - pinch)
        )
        path.closeSubpath()
        return path
    }
}

private struct FlyoutTrendIcon: View {
    let style: FlyoutTrendChartStyle
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .fill(theme.cursorTrendIconBg)
            GeometryReader { geo in
                let w = geo.size.width
                let h = geo.size.height
                switch style {
                case .bars:
                    HStack(alignment: .bottom, spacing: 1.3) {
                        ForEach([0.36, 0.56, 0.76, 0.96], id: \.self) { ratio in
                            Capsule()
                                .fill(theme.cursorTrendIconFg.opacity(ratio > 0.9 ? 1.0 : 0.78))
                                .frame(width: 2.3, height: h * ratio)
                        }
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
                case .line:
                    ZStack {
                        Path { path in
                            path.move(to: CGPoint(x: w * 0.16, y: h * 0.72))
                            path.addLine(to: CGPoint(x: w * 0.40, y: h * 0.44))
                            path.addLine(to: CGPoint(x: w * 0.62, y: h * 0.58))
                            path.addLine(to: CGPoint(x: w * 0.86, y: h * 0.24))
                        }
                        .stroke(theme.cursorTrendIconFg, style: StrokeStyle(lineWidth: 1.5, lineCap: .round, lineJoin: .round))
                        Circle()
                            .fill(theme.cursorTrendIconFg)
                            .frame(width: 3, height: 3)
                            .position(x: w * 0.86, y: h * 0.24)
                    }
                }
            }
            .padding(5)
        }
        .frame(width: 22, height: 22)
    }
}

private struct FlyoutTrendSwitch: View {
    let selected: FlyoutTrendChartStyle
    let theme: FlyoutTheme
    let onSelect: (FlyoutTrendChartStyle) -> Void

    var body: some View {
        HStack(spacing: 2) {
            ForEach(FlyoutTrendChartStyle.allCases, id: \.self) { style in
                let active = style == selected
                Button {
                    onSelect(style)
                } label: {
                    Image(systemName: style == .bars ? "chart.bar.fill" : "chart.line.uptrend.xyaxis")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(active ? theme.toggleOnFg : theme.toggleFg)
                        .frame(width: 20, height: 20)
                        .background {
                            if active {
                                Capsule()
                                    .fill(theme.toggleOnBg)
                                    .shadow(color: theme.toggleShadow, radius: 1.5, x: 0, y: 1)
                            }
                        }
                }
                .buttonStyle(.plain)
                .help(style == .bars ? "柱状图" : "折线图")
                .accessibilityLabel(style == .bars ? "切换为柱状图" : "切换为折线图")
            }
        }
        .padding(2)
        .background(Capsule().fill(theme.toggleBg))
        .overlay(Capsule().strokeBorder(theme.toggleBorder, lineWidth: 0.7))
    }
}

private struct FlyoutFactIcon: View {
    let systemName: String
    let theme: FlyoutTheme

    var body: some View {
        Group {
            if systemName == "number" {
                ZStack {
                    Circle()
                        .strokeBorder(theme.cursorFactIconColor, lineWidth: 1.05)
                    Text("¥")
                        .font(.system(size: 7.4, weight: .semibold))
                        .foregroundStyle(theme.cursorFactIconColor)
                }
            } else {
                Image(systemName: systemName)
                    .font(.system(size: 12.4, weight: .regular))
                    .foregroundStyle(theme.cursorFactIconColor)
            }
        }
        .frame(width: 13, height: 13)
    }
}

enum PlatformIconKind {
    case cursor
    case doubao
}

struct PlatformAppIcon: View {
    let kind: PlatformIconKind
    let dark: Bool
    let size: CGFloat
    @Environment(\.colorScheme) private var colorScheme

    private var image: NSImage? {
        switch kind {
        case .cursor: return FlyoutArtwork.cursorAppIcon
        case .doubao: return FlyoutArtwork.doubaoAppIcon
        }
    }

    private var shadowColor: Color {
        switch kind {
        case .cursor: return Color(hex: 0x2E5FE0, alpha: colorScheme == .dark ? 0.30 : 0.24)
        case .doubao: return Color(hex: 0xA97838, alpha: colorScheme == .dark ? 0.20 : 0.22)
        }
    }

    var body: some View {
        Group {
            if let image {
                Image(nsImage: image)
                    .resizable()
                    .interpolation(.high)
                    .antialiased(true)
            } else {
                Color.clear
            }
        }
        .frame(width: size, height: size)
        .shadow(color: shadowColor, radius: 3.5, x: 0, y: 1.8)
    }
}

struct FlyoutBar: View {
    let fraction: Double
    let colors: [Color]
    let height: CGFloat
    let track: Color

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(track)
                Capsule()
                    .fill(
                        LinearGradient(
                            colors: colors,
                            startPoint: .leading,
                            endPoint: .trailing
                        )
                    )
                    .frame(width: geo.size.width * min(1, max(0, fraction)))
            }
        }
        .frame(height: height)
    }
}

private struct FlyoutTrendBars: View {
    let points: [HistoryPoint]
    let theme: FlyoutTheme

    private let valueHeight: CGFloat = 11
    private let barHeight: CGFloat = 34
    private let barWidth: CGFloat = 14

    var body: some View {
        let bars = FlyoutFormat.trendBars(points)
        let maxUsed = bars.map(\.used).max() ?? 0
        let hasData = points.count >= 2
        let hasUsage = hasData && maxUsed > 0.05

        VStack(spacing: 0) {
            ZStack {
                HStack(alignment: .top, spacing: 0) {
                    ForEach(bars) { bar in
                        VStack(spacing: 2) {
                            Text(hasUsage ? FlyoutFormat.barValueText(bar.used) : " ")
                                .font(.system(size: 9, weight: bar.isToday ? .bold : .regular))
                                .monospacedDigit()
                                .foregroundStyle(bar.isToday ? theme.chartValToday : theme.chartVal)
                                .lineLimit(1)
                                .minimumScaleFactor(0.75)
                                .frame(height: valueHeight, alignment: .bottom)

                            ZStack(alignment: .bottom) {
                                Capsule()
                                    .fill(theme.chartTrack)
                                    .frame(width: barWidth, height: barHeight)
                                if hasUsage, bar.used > 0.02 {
                                    Capsule()
                                        .fill(
                                            LinearGradient(
                                                colors: [theme.chartFillTop, theme.chartFillBottom],
                                                startPoint: .top,
                                                endPoint: .bottom
                                            )
                                        )
                                        .frame(
                                            width: barWidth,
                                            height: max(4, barHeight * CGFloat(bar.used / maxUsed))
                                        )
                                }
                            }
                            .frame(height: barHeight, alignment: .bottom)
                        }
                        .frame(maxWidth: .infinity)
                    }
                }

                if !hasUsage {
                    Text(points.count >= 2 ? "近 7 天暂无消耗" : "刷新几次后显示每日消耗")
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(theme.pillNeutralText)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(theme.pillNeutralBg, in: Capsule())
                        .offset(y: 4)
                }
            }
            .frame(height: 49)

            HStack(spacing: 0) {
                ForEach(bars) { bar in
                    Text(bar.label)
                        .font(.system(size: 9.3, weight: bar.isToday ? .bold : .regular))
                        .monospacedDigit()
                        .foregroundStyle(bar.isToday ? theme.chartDateToday : theme.chartDate)
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                        .frame(maxWidth: .infinity)
                }
            }
            .frame(height: 11)
            .padding(.top, 5)
            .frame(maxHeight: .infinity, alignment: .top)
        }
    }
}

private struct FlyoutTrendLine: View {
    let points: [HistoryPoint]
    let theme: FlyoutTheme

    private let valueHeight: CGFloat = 11
    private let plotHeight: CGFloat = 49
    private let topPad: CGFloat = 10
    private let bottomPad: CGFloat = 2

    var body: some View {
        let days = FlyoutFormat.trendBars(points)
        let maxUsed = days.map(\.used).max() ?? 0
        let hasData = points.count >= 2
        let hasUsage = hasData && maxUsed > 0.05

        VStack(spacing: 0) {
            ZStack {
                GeometryReader { geo in
                    let w = geo.size.width
                    let h = geo.size.height
                    let usableHeight = max(1, h - topPad - bottomPad)
                    let baseline = h - bottomPad
                    let step = w / CGFloat(max(1, days.count))
                    let scaleMax = max(0.05, maxUsed)
                    let positions: [CGPoint] = days.enumerated().map { index, day in
                        CGPoint(
                            x: step * (CGFloat(index) + 0.5),
                            y: topPad + usableHeight * CGFloat(1 - min(1, max(0, day.used / scaleMax)))
                        )
                    }

                    ZStack(alignment: .topLeading) {
                        if hasUsage {
                            Path { path in
                                let ys = [topPad + usableHeight * 0.33, topPad + usableHeight * 0.68]
                                for y in ys {
                                    path.move(to: CGPoint(x: step * 0.5, y: y))
                                    path.addLine(to: CGPoint(x: w - step * 0.5, y: y))
                                }
                            }
                            .stroke(theme.trendGrid, style: StrokeStyle(lineWidth: 0.6, dash: [2.5, 3]))

                            Path { path in
                                guard let first = positions.first, let last = positions.last else { return }
                                path.move(to: CGPoint(x: first.x, y: baseline))
                                for point in positions {
                                    path.addLine(to: point)
                                }
                                path.addLine(to: CGPoint(x: last.x, y: baseline))
                                path.closeSubpath()
                            }
                            .fill(
                                LinearGradient(
                                    colors: [
                                        theme.trendLine.opacity(theme.dark ? 0.22 : 0.18),
                                        theme.trendLine.opacity(0.02)
                                    ],
                                    startPoint: .top,
                                    endPoint: .bottom
                                )
                            )

                            Path { path in
                                guard let first = positions.first else { return }
                                path.move(to: first)
                                for point in positions.dropFirst() {
                                    path.addLine(to: point)
                                }
                            }
                            .stroke(theme.trendLine, style: StrokeStyle(lineWidth: 2.2, lineCap: .round, lineJoin: .round))
                        }

                        ForEach(Array(days.enumerated()), id: \.element.id) { index, day in
                            if index < positions.count {
                                let point = positions[index]
                                if hasUsage {
                                    Circle()
                                        .fill(theme.trendDotCore)
                                        .frame(width: day.isToday ? 6.6 : 5.4, height: day.isToday ? 6.6 : 5.4)
                                        .overlay(
                                            Circle()
                                                .fill(theme.trendLine)
                                                .frame(width: day.isToday ? 4.4 : 3.4, height: day.isToday ? 4.4 : 3.4)
                                        )
                                        .position(point)
                                }
                                Text(hasUsage ? FlyoutFormat.barValueText(day.used) : " ")
                                    .font(.system(size: 9, weight: day.isToday ? .bold : .regular))
                                    .monospacedDigit()
                                    .foregroundStyle(day.isToday ? theme.chartValToday : theme.chartVal)
                                    .lineLimit(1)
                                    .minimumScaleFactor(0.75)
                                    .frame(width: 30, height: valueHeight, alignment: .center)
                                    .position(x: point.x, y: max(5.5, point.y - 8.5))
                            }
                        }
                    }
                }

                if !hasUsage {
                    Text(points.count >= 2 ? "近 7 天暂无消耗" : "刷新几次后显示每日消耗")
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(theme.pillNeutralText)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(theme.pillNeutralBg, in: Capsule())
                        .offset(y: 4)
                }
            }
            .frame(height: valueHeight + 1.5 + plotHeight - 1)

            HStack(spacing: 0) {
                ForEach(days) { day in
                    Text(day.label)
                        .font(.system(size: 9.3, weight: day.isToday ? .bold : .regular))
                        .monospacedDigit()
                        .foregroundStyle(day.isToday ? theme.chartDateToday : theme.chartDate)
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                        .frame(maxWidth: .infinity)
                }
            }
            .frame(height: 11)
            .padding(.top, 5)
            .frame(maxHeight: .infinity, alignment: .top)
        }
    }
}

// MARK: - Window controller

enum FlyoutAnchor: Equatable {
    case statusItem
    case floatingBar(FloatingQuotaBarSide)
}

@MainActor
final class FlyoutWindowController: NSObject, NSWindowDelegate {
    static let shared = FlyoutWindowController()
    private var window: NSPanel?
    private var monitor: Any?
    private var keyMonitor: Any?
    private weak var store: AppStore?
    private weak var statusButton: NSStatusBarButton?
    private var anchor: FlyoutAnchor = .statusItem
    private var renderedHeight: CGFloat = 0

    /// 平台卡片可能随豆包窗口数量变化：窗口尺寸与 SwiftUI 根视图必须一起更新。
    func contentSize(store: AppStore) -> NSSize {
        let cursorReady = store.displayUsage != nil
        let cursor = FlyoutLayout.cursorCardHeight(
            hasUsage: cursorReady,
            factCount: cursorReady ? FlyoutLayout.cursorFactCount(store.displayUsage) : 0
        )
        var doubao: CGFloat?
        if store.config.activeDoubaoAccount != nil {
            doubao = FlyoutLayout.doubaoCardHeight(
                rowCount: store.doubaoUsage?.windows.count ?? 0,
                hasError: store.doubaoError != nil
            )
        }
        let height = FlyoutLayout.panelHeight(cursorCardHeight: cursor, doubaoCardHeight: doubao)
        return CGSize(width: FlyoutLayout.width, height: height)
    }

    func applyAppearance(_ mode: String) {
        ColorModeAppearance.apply(to: window, mode: mode)
    }

    func toggle(store: AppStore, statusButton: NSStatusBarButton?, anchor: FlyoutAnchor = .statusItem) {
        self.anchor = anchor
        if window?.isVisible == true {
            // 多次点击只打开，不关闭
            update(store: store)
            position(statusButton: statusButton)
            window?.makeKeyAndOrderFront(nil)
            return
        }
        show(store: store, statusButton: statusButton, anchor: anchor)
    }

    func show(store: AppStore, statusButton: NSStatusBarButton?, anchor: FlyoutAnchor = .statusItem) {
        self.store = store
        self.statusButton = statusButton
        self.anchor = anchor
        store.flyoutVisible = true
        FloatingQuotaBarController.shared.refresh(store: store)
        if NSApp.isHidden {
            NSApp.unhideWithoutActivation()
        }
        let size = contentSize(store: store)
        renderedHeight = size.height
        if window == nil {
            let panel = NSPanel(
                contentRect: NSRect(origin: .zero, size: size),
                styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered,
                defer: false
            )
            panel.isFloatingPanel = true
            panel.level = .floating
            panel.isOpaque = false
            panel.backgroundColor = .clear
            panel.hasShadow = true
            panel.hidesOnDeactivate = false
            panel.delegate = self
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            ColorModeAppearance.apply(to: panel, mode: store.config.colorMode)
            window = panel
        }
        window?.setContentSize(size)
        window?.contentView = hostedView(store: store)
        position(statusButton: statusButton)
        window?.makeKeyAndOrderFront(nil)
        installMonitor()
    }

    func update(store: AppStore) {
        self.store = store
        guard let window, window.isVisible else { return }
        let size = contentSize(store: store)
        if abs(size.height - renderedHeight) > 0.5 {
            renderedHeight = size.height
            window.setContentSize(size)
            window.contentView = hostedView(store: store)
            position(statusButton: statusButton)
        }
    }

    func hostedView(store: AppStore) -> NSView {
        let root = FlyoutView(store: store)
            .clipShape(RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous))
        return NSHostingView(rootView: root)
    }

    func close() {
        store?.flyoutVisible = false
        window?.orderOut(nil)
        removeMonitor()
        if let store { FloatingQuotaBarController.shared.refresh(store: store) }
    }

    func windowDidResignKey(_ notification: Notification) { close() }

    func position(statusButton: NSStatusBarButton?) {
        guard let window else { return }
        let size = store.map(contentSize(store:)) ?? FlyoutLayout.size
        if case .floatingBar(let side) = anchor, let store {
            let layout = FloatingQuotaBarController.shared.expectedLayout(store: store, side: side)
            let origin = floatingPopupOrigin(bar: layout.frame, popup: size, visible: layout.visible, side: side)
            window.setFrame(NSRect(origin: origin, size: size), display: true)
            return
        }
        var icon = NSRect(x: 0, y: 0, width: 22, height: 22)
        if let button = statusButton, let win = button.window {
            icon = win.convertToScreen(button.convert(button.bounds, to: nil))
        }
        let screen = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let origin = popupOrigin(icon: icon, popup: size, visible: screen)
        window.setFrame(NSRect(origin: origin, size: size), display: true)
    }

    /// 悬浮额度条展开的浮窗：与额度条同高同中心，从贴边一侧原地铺开。
    func floatingPopupOrigin(bar: NSRect, popup: NSSize, visible: NSRect, side: FloatingQuotaBarSide, margin: CGFloat = 8) -> NSPoint {
        let minX = visible.minX + margin
        let maxX = max(minX, visible.maxX - margin - popup.width)
        let x = side == .right ? maxX : minX
        let minY = visible.minY + margin
        let maxY = visible.maxY - margin - popup.height
        var y = bar.midY - popup.height / 2
        if maxY >= minY {
            y = min(max(y, minY), maxY)
        } else {
            y = minY
        }
        return NSPoint(x: x, y: y)
    }

    /// 屏幕参数或额度条贴边位置变化时，重新把由额度条展开的浮窗对齐到它。
    func floatingBarLayoutDidChange() {
        guard window?.isVisible == true, case .floatingBar = anchor, let store else { return }
        position(statusButton: nil)
        _ = store
    }

    func popupOrigin(icon: NSRect, popup: NSSize, visible: NSRect, gap: CGFloat = 10, margin: CGFloat = 8) -> NSPoint {
        let left = visible.minX + margin
        let right = visible.maxX - margin
        let bottom = visible.minY + margin
        let top = visible.maxY
        var x = icon.maxX - popup.width
        if x < left { x = left }
        if x + popup.width > right { x = right - popup.width }
        if x < left { x = left }
        var y = top - gap - popup.height
        if y + popup.height > icon.minY - 2 {
            y = icon.minY - gap - popup.height
        }
        if y < bottom { y = bottom }
        return NSPoint(x: x, y: y)
    }

    func installMonitor() {
        removeMonitor()
        monitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            let loc = NSEvent.mouseLocation
            Task { @MainActor in
                guard let self, let window = self.window, window.isVisible else { return }
                if !window.frame.contains(loc) {
                    self.close()
                }
            }
        }
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            if event.keyCode == 53 {
                Task { @MainActor in self?.close() }
                return nil
            }
            return event
        }
    }

    func removeMonitor() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
    }
}