import AppKit
import Combine
import CursorTokenCore
import SwiftUI

/// 3A「余量看板」弹窗的尺寸与高度计算。
/// 视图内部每个区块都使用固定高度，窗口控制器据此同步 NSPanel 尺寸。
enum FlyoutLayout {
    static let width: CGFloat = 420
    static let cornerRadius: CGFloat = 24
    static let padding: CGFloat = 14
    static let headerHeight: CGFloat = 34
    static let headerGap: CGFloat = 9
    static let cardGap: CGFloat = 10
    static let cardRadius: CGFloat = 18
    static let cardPadding: CGFloat = 13
    static let cardHeaderHeight: CGFloat = 29
    static let cardHeaderGap: CGFloat = 8
    static let cardSectionGap: CGFloat = 8
    static let cursorHeroHeight: CGFloat = 68
    static let cursorFactsHeight: CGFloat = 34
    static let cursorTrendHeight: CGFloat = 84
    static let cursorErrorHeight: CGFloat = 44
    static let doubaoDetailRowHeight: CGFloat = 20
    static let doubaoDetailGap: CGFloat = 4
    static let doubaoDetailPanelPad: CGFloat = 5
    static let doubaoBodyMinHeight: CGFloat = 82
    static let doubaoErrorHeight: CGFloat = 44
    static let toolbarHeight: CGFloat = 34
    static let toolbarGap: CGFloat = 10

    static let size = CGSize(width: width, height: 535)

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
        var inner = cardHeaderHeight + cardHeaderGap + cursorHeroHeight + cardSectionGap + cursorTrendHeight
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
        cardPadding * 2 + cardHeaderHeight + cardHeaderGap + doubaoBodyHeight(rowCount: rowCount, hasError: hasError)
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

private extension Color {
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

private struct FlyoutTheme {
    let dark: Bool

    // 面板
    var panelTop: Color { dark ? Color(hex: 0x101827, alpha: 0.56) : Color(hex: 0xF5F8FD, alpha: 0.60) }
    var panelBottom: Color { dark ? Color(hex: 0x080D15, alpha: 0.64) : Color(hex: 0xE8EEF7, alpha: 0.50) }
    var panelOuterBorder: Color { dark ? Color.white.opacity(0.16) : Color(hex: 0x9FB4D1, alpha: 0.42) }
    var panelSpecularRim: Color { Color.white.opacity(dark ? 0.34 : 0.96) }
    var panelRefractionRim: Color { Color(hex: dark ? 0x8BB2EA : 0xBFD3EE, alpha: dark ? 0.38 : 0.68) }
    var panelBottomReflection: Color { Color.white.opacity(dark ? 0.07 : 0.30) }
    var panelEdgeLight: Color { Color.white.opacity(dark ? 0.07 : 0.34) }
    var panelGlassSheen: Color { Color.white.opacity(dark ? 0.14 : 0.46) }
    var panelGlassStreak: Color { Color.white.opacity(dark ? 0.20 : 0.54) }
    var headerDivider: Color { dark ? Color.white.opacity(0.07) : Color(hex: 0x1E293B, alpha: 0.06) }
    var sparkleGold: Color { dark ? Color(hex: 0xE6CC96, alpha: 0.80) : Color(hex: 0xD9B678, alpha: 0.75) }
    var sparkleBlue: Color { dark ? Color(hex: 0x9EC0F0, alpha: 0.60) : Color(hex: 0x8DAEDB, alpha: 0.55) }
    var panelTopHighlight: Color { Color.white.opacity(dark ? 0.20 : 0.94) }
    var panelGlowBlue: Color { Color(hex: 0xC6DDF8, alpha: dark ? 0.20 : 0.40) }
    var panelGlowGold: Color { Color(hex: 0xF7E2C4, alpha: dark ? 0.14 : 0.28) }
    var panelGlowMint: Color { Color(hex: 0xD2E7D8, alpha: dark ? 0.08 : 0.20) }

    // 头部
    var headerTitle: Color { dark ? Color(hex: 0xF4F7FC) : Color(hex: 0x101827) }
    var headerSubtitle: Color { dark ? Color(hex: 0x99A6B9) : Color(hex: 0x7B8799) }
    var headerClock: Color { dark ? Color(hex: 0x94A1B5) : Color(hex: 0x7B8799) }
    var brandTop: Color { dark ? Color(hex: 0x7FA98E) : Color(hex: 0x6F8F76) }
    var brandBottom: Color { dark ? Color(hex: 0xB2D0B7) : Color(hex: 0xA6C0A8) }
    var brandCenter: Color { dark ? Color(hex: 0x5C8B72) : Color(hex: 0x587A63) }

    // 通用
    var primaryText: Color { dark ? Color(hex: 0xF2F5FA) : Color(hex: 0x141C2B) }
    var secondaryText: Color { dark ? Color(hex: 0xA5B2C5) : Color(hex: 0x6F7C90) }
    var tertiaryText: Color { dark ? Color(hex: 0x7D8BA0) : Color(hex: 0x98A4B5) }

    // Cursor
    var cursorNumber: Color { dark ? Color(hex: 0xEAF2FF) : Color(hex: 0x10244C) }
    var cursorLabel: Color { dark ? Color(hex: 0x98AECF) : Color(hex: 0x6C80A1) }
    var cursorErrorText: Color { dark ? Color(hex: 0xB8C7DC) : Color(hex: 0x4A6088) }
    var cursorHeaderTitle: Color { dark ? Color(hex: 0xF1F6FF) : Color(hex: 0x15233D) }
    var cursorAccent: Color { dark ? Color(hex: 0x8AB4FF) : Color(hex: 0x2B5CC5) }
    var cursorBorder: Color { dark ? Color(hex: 0x3A577F, alpha: 0.94) : Color(hex: 0xA9BFDF, alpha: 0.94) }
    var cursorTop: Color { dark ? Color(hex: 0x17243A, alpha: 0.66) : Color(hex: 0xE8F1FD, alpha: 0.70) }
    var cursorBottom: Color { dark ? Color(hex: 0x0F1929, alpha: 0.72) : Color(hex: 0xDCE7F7, alpha: 0.58) }
    var cursorSheen: Color { Color.white.opacity(dark ? 0.10 : 0.50) }
    var cursorGlow: Color { Color(hex: 0x9EC0F0, alpha: dark ? 0.24 : 0.46) }
    var cursorTopHighlight: Color { Color.white.opacity(dark ? 0.24 : 0.88) }
    var cursorSpecularRim: Color { Color.white.opacity(dark ? 0.30 : 0.95) }
    var cursorRefractionRim: Color { Color(hex: dark ? 0x7CA6E8 : 0x9DBBE6, alpha: dark ? 0.34 : 0.62) }
    var cursorBottomShade: Color { Color(hex: 0x315887, alpha: dark ? 0.18 : 0.08) }
    var cursorCardShadow: Color { Color(hex: 0x2E4F82, alpha: dark ? 0.30 : 0.13) }
    var cursorPillBg: Color { Color(hex: 0xDCE6F6, alpha: dark ? 0.16 : 0.86) }
    var cursorPillBorder: Color { Color(hex: 0xB4C7E3, alpha: dark ? 0.30 : 0.80) }
    var cursorPillText: Color { dark ? Color(hex: 0xA9C8FF) : Color(hex: 0x2C57B4) }
    var cursorIconButtonBg: Color { Color.white.opacity(dark ? 0.08 : 0.58) }
    var cursorIconButtonBorder: Color { Color(hex: 0xBFCFE5, alpha: dark ? 0.30 : 0.82) }
    var cursorMetricTitle: Color { dark ? Color(hex: 0xBED0EB) : Color(hex: 0x274A86) }
    var cursorMetricValue: Color { dark ? Color(hex: 0x95BCFF) : Color(hex: 0x2459BE) }
    var cursorMetricSub: Color { dark ? Color(hex: 0x8196B6) : Color(hex: 0x7487A2) }
    var cursorMetricBg: Color { dark ? Color.white.opacity(0.07) : Color(hex: 0xEBF2FC, alpha: 0.44) }
    var cursorMetricTop: Color { Color.white.opacity(dark ? 0.10 : 0.54) }
    var cursorMetricBorder: Color { dark ? Color(hex: 0x5A7DAC, alpha: 0.42) : Color(hex: 0xB9CDE8, alpha: 0.88) }
    var cursorTileShadow: Color { Color(hex: 0x34568A, alpha: dark ? 0.0 : 0.05) }
    var cursorTrack: Color { dark ? Color.white.opacity(0.10) : Color(hex: 0xCBD8EA, alpha: 0.60) }
    var cursorBarColors: [Color] { [Color(hex: 0x2F63F2), Color(hex: 0x32A8D6), Color(hex: 0x55CDB4)] }
    var cursorFactBg: Color { dark ? Color.white.opacity(0.065) : Color(hex: 0xEDF3FC, alpha: 0.44) }
    var cursorFactTop: Color { Color.white.opacity(dark ? 0.09 : 0.50) }
    var cursorFactBorder: Color { dark ? Color(hex: 0x5A7CAA, alpha: 0.38) : Color(hex: 0xBED0E9, alpha: 0.82) }
    var cursorFactText: Color { dark ? Color(hex: 0xDCE8FB) : Color(hex: 0x1B345F) }
    var cursorFactIconBg: Color { dark ? Color(hex: 0x223B61) : Color(hex: 0xE4EDFA) }
    var cursorFactIconColor: Color { dark ? Color(hex: 0x9CC0FF) : Color(hex: 0x2D60C6) }
    var cursorTrendTitle: Color { dark ? Color(hex: 0xE4EEFF) : Color(hex: 0x1E3A6B) }
    var cursorTrendIconBg: Color { Color(hex: 0x3E9B6B, alpha: dark ? 0.22 : 0.12) }
    var trendLine: Color { dark ? Color(hex: 0x57C793) : Color(hex: 0x3D956B) }
    var trendAxis: Color { dark ? Color(hex: 0x8191A8) : Color(hex: 0x8B98AC) }
    var trendGrid: Color { dark ? Color.white.opacity(0.085) : Color(hex: 0x16233B, alpha: 0.075) }
    var trendDotCore: Color { dark ? Color(hex: 0x142033) : Color.white }
    var pillNeutralBg: Color { dark ? Color.white.opacity(0.08) : Color(hex: 0xE9EEF5) }
    var pillNeutralText: Color { dark ? Color(hex: 0xA9B7CA) : Color(hex: 0x66758A) }
    var pillGoodBg: Color { dark ? Color(hex: 0x1C3D30) : Color(hex: 0xDCF2E5) }
    var pillGoodText: Color { dark ? Color(hex: 0x73DCA9) : Color(hex: 0x2A7E55) }
    var pillBadBg: Color { dark ? Color(hex: 0x412321) : Color(hex: 0xFBE5E2) }
    var pillBadText: Color { dark ? Color(hex: 0xFF9488) : Color(hex: 0xB33F35) }
    var cursorErrorBg: Color { dark ? Color(hex: 0x2A2226, alpha: 0.55) : Color(hex: 0xFFF3F1, alpha: 0.72) }
    var cursorErrorBorder: Color { dark ? Color(hex: 0x6B4048, alpha: 0.5) : Color(hex: 0xF3C9C2, alpha: 0.8) }

    // 豆包
    var doubaoNumber: Color { dark ? Color(hex: 0xFFE2B4) : Color(hex: 0x6E3D0D) }
    var doubaoLabel: Color { dark ? Color(hex: 0xC9A678) : Color(hex: 0xA27B4C) }
    var doubaoTitle: Color { dark ? Color(hex: 0xFFE6BE) : Color(hex: 0x4B2B09) }
    var doubaoAccent: Color { dark ? Color(hex: 0xF3BE6E) : Color(hex: 0xA25F14) }
    var doubaoBorder: Color { dark ? Color(hex: 0x6A5030, alpha: 0.92) : Color(hex: 0xDCC196, alpha: 0.94) }
    var doubaoTop: Color { dark ? Color(hex: 0x2A2115, alpha: 0.66) : Color(hex: 0xFCF3E4, alpha: 0.72) }
    var doubaoBottom: Color { dark ? Color(hex: 0x19130C, alpha: 0.72) : Color(hex: 0xEFDFC5, alpha: 0.58) }
    var doubaoSheen: Color { Color.white.opacity(dark ? 0.08 : 0.50) }
    var doubaoGlow: Color { Color(hex: 0xF0CB96, alpha: dark ? 0.24 : 0.42) }
    var doubaoTopHighlight: Color { Color.white.opacity(dark ? 0.22 : 0.86) }
    var doubaoSpecularRim: Color { Color.white.opacity(dark ? 0.26 : 0.92) }
    var doubaoRefractionRim: Color { Color(hex: dark ? 0xE2B878 : 0xE6C28B, alpha: dark ? 0.32 : 0.60) }
    var doubaoBottomShade: Color { Color(hex: 0xA87834, alpha: dark ? 0.16 : 0.07) }
    var doubaoCardShadow: Color { Color(hex: 0x8E6938, alpha: dark ? 0.26 : 0.12) }
    var doubaoPillBg: Color { Color(hex: 0xF0E1C8, alpha: dark ? 0.26 : 0.82) }
    var doubaoPillBorder: Color { Color(hex: 0xDFC8A1, alpha: dark ? 0.42 : 0.88) }
    var doubaoPillText: Color { dark ? Color(hex: 0xF2C582) : Color(hex: 0x84511C) }
    var doubaoAccount: Color { dark ? Color(hex: 0xB99D77) : Color(hex: 0xA2835C) }
    var doubaoDetailBg: Color { dark ? Color.white.opacity(0.065) : Color(hex: 0xFDF7EC, alpha: 0.46) }
    var doubaoDetailTop: Color { Color.white.opacity(dark ? 0.09 : 0.46) }
    var doubaoDetailBorder: Color { dark ? Color(hex: 0x96764A, alpha: 0.55) : Color(hex: 0xDFC8A2, alpha: 0.88) }
    var doubaoDetailShadow: Color { Color(hex: 0xA67C3D, alpha: dark ? 0.0 : 0.045) }
    var doubaoDetailLabel: Color { dark ? Color(hex: 0xF1DAB8) : Color(hex: 0x6D4B26) }
    var doubaoDetailCaption: Color { dark ? Color(hex: 0xA88F6E) : Color(hex: 0xAE9370) }
    var doubaoDetailValue: Color { dark ? Color(hex: 0xFFD38F) : Color(hex: 0x8B4E0F) }
    var doubaoDetailSub: Color { dark ? Color(hex: 0xC4A77F) : Color(hex: 0x8E6D44) }
    var doubaoBarTrack: Color { dark ? Color.white.opacity(0.10) : Color(hex: 0xEADBC2, alpha: 0.66) }
    var doubaoBarColors: [Color] { [Color(hex: 0xE2BE7D), Color(hex: 0xC2904C)] }
    var doubaoErrorBg: Color { Color(hex: 0xB94135, alpha: dark ? 0.18 : 0.075) }
    var doubaoErrorBorder: Color { Color(hex: 0xC95A4D, alpha: dark ? 0.35 : 0.22) }
    var doubaoErrorText: Color { dark ? Color(hex: 0xFFA095) : Color(hex: 0xB94135) }

    // 底部按钮
    var toolbarBg: Color { Color.white.opacity(dark ? 0.08 : 0.42) }
    var toolbarTop: Color { Color.white.opacity(dark ? 0.14 : 0.60) }
    var toolbarBorder: Color { dark ? Color.white.opacity(0.16) : Color(hex: 0xFFFFFF, alpha: 0.84) }
    var toolbarShadow: Color { Color(hex: 0x30466A, alpha: dark ? 0.16 : 0.10) }
    var toolbarText: Color { dark ? Color(hex: 0xCBD4E1) : Color(hex: 0x36465C) }
    var toolbarIcon: Color { dark ? Color(hex: 0xA9B6C9) : Color(hex: 0x4A5C75) }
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
            ZStack {
                FlyoutGlassBackdrop(dark: dark)
                FlyoutPanelBackground(theme: theme)
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous)
                .strokeBorder(
                    LinearGradient(
                        stops: [
                            .init(color: theme.panelSpecularRim, location: 0.0),
                            .init(color: theme.panelOuterBorder, location: 0.42),
                            .init(color: theme.panelRefractionRim, location: 0.86),
                            .init(color: theme.panelSpecularRim.opacity(0.75), location: 1.0),
                        ],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    ),
                    lineWidth: 1.1
                )
        )
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous)
                .inset(by: 1.15)
                .strokeBorder(
                    LinearGradient(
                        colors: [theme.panelTopHighlight, Color.white.opacity(0.0)],
                        startPoint: .topLeading,
                        endPoint: .center
                    ),
                    lineWidth: 0.9
                )
        )
    }

    // MARK: - 顶部标题

    private func header(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            FlyoutBrandMark(theme: theme)
            VStack(alignment: .leading, spacing: 0.2) {
                Text("余量看板")
                    .font(.system(size: 18, weight: .bold))
                    .tracking(-0.3)
                    .foregroundStyle(theme.headerTitle)
                Text("多平台额度总览")
                    .font(.system(size: 10, weight: .regular))
                    .foregroundStyle(theme.headerSubtitle)
            }
            Spacer(minLength: 8)
            HStack(spacing: 4) {
                Image(systemName: "clock")
                    .font(.system(size: 9.3, weight: .medium))
                Text(headerUpdatedText)
                    .font(.system(size: 9.8, weight: .medium))
                    .monospacedDigit()
            }
            .foregroundStyle(theme.headerClock)
        }
        .frame(height: FlyoutLayout.headerHeight)
        .overlay(alignment: .bottom) {
            Rectangle()
                .fill(theme.headerDivider)
                .frame(height: 0.7)
        }
    }

    private var headerUpdatedText: String {
        if let clock = FlyoutFormat.clock(store.updatedAt) {
            return "\(clock) 更新"
        }
        return "等待更新"
    }

    // MARK: - Cursor 卡片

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
                    .padding(.top, FlyoutLayout.cardSectionGap)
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
        .overlay(
            shape.strokeBorder(
                LinearGradient(
                    stops: [
                        .init(color: theme.cursorSpecularRim, location: 0.0),
                        .init(color: theme.cursorBorder, location: 0.44),
                        .init(color: theme.cursorRefractionRim, location: 0.86),
                        .init(color: theme.cursorSpecularRim.opacity(0.55), location: 1.0),
                    ],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                ),
                lineWidth: 1.0
            )
        )
        .overlay(
            shape.inset(by: 1)
                .strokeBorder(
                    LinearGradient(
                        colors: [theme.cursorTopHighlight, Color.white.opacity(0.0)],
                        startPoint: .topLeading,
                        endPoint: .center
                    ),
                    lineWidth: 0.95
                )
        )
        .shadow(color: theme.cursorCardShadow, radius: 10, x: 0, y: 4)
    }

    private func cursorHeader(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            PlatformAppIcon(kind: .cursor, dark: dark, size: 26)

            Text("Cursor")
                .font(.system(size: 17, weight: .bold))
                .tracking(-0.3)
                .foregroundStyle(theme.cursorHeaderTitle)

            if let pill = cursorPlanPill {
                Text(pill)
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(theme.cursorPillText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 8)
                    .frame(height: 21)
                    .background(theme.cursorPillBg, in: Capsule())
                    .overlay(Capsule().strokeBorder(theme.cursorPillBorder, lineWidth: 0.8))
            }

            Spacer(minLength: 4)

            if cursorReady {
                Button {
                    store.openDashboard()
                } label: {
                    Image(systemName: "arrow.up.right")
                        .font(.system(size: 9.5, weight: .bold))
                        .foregroundStyle(theme.cursorAccent)
                        .frame(width: 23, height: 23)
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

    private var cursorMetrics: [CursorMetric] {
        guard let usage = store.displayUsage, !usage.isXSubscription else { return [] }
        var items: [CursorMetric] = []
        if let auto = usage.autoPercentUsed {
            items.append(CursorMetric(id: "first-party", title: "First-party", percent: auto, color: Color(hex: 0x3F74D9)))
        }
        if let api = usage.apiPercentUsed {
            items.append(CursorMetric(id: "api", title: "API", percent: api, color: Color(hex: 0x4A90C8)))
        }
        if let grok = usage.grokBotPercentUsed {
            items.append(CursorMetric(id: "grok", title: "Grok Bot", percent: grok, color: Color(hex: 0x6B73D2)))
        }
        return items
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
                            .font(.system(size: 36, weight: .bold))
                            .tracking(-1.2)
                            .monospacedDigit()
                            .foregroundStyle(theme.cursorNumber)
                            .lineLimit(1)
                            .minimumScaleFactor(0.68)
                        Text("%")
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundStyle(theme.cursorLabel)
                    }
                }
                .frame(height: 39, alignment: .leading)

                Text(usage.isXSubscription ? "本周剩余" : "本期剩余")
                    .font(.system(size: 11.3, weight: .medium))
                    .foregroundStyle(theme.cursorLabel)
                    .padding(.top, -2)

                FlyoutBar(
                    fraction: usage.isUnlimited ? 1 : usage.remainingPercent / 100,
                    colors: theme.cursorBarColors,
                    height: 7,
                    track: theme.cursorTrack
                )
                .padding(.top, 5)
            }
            .frame(width: 124, alignment: .leading)

            if !cursorMetrics.isEmpty {
                let compact = cursorMetrics.count >= 3
                HStack(spacing: 5) {
                    ForEach(cursorMetrics) { metric in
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
        let shape = RoundedRectangle(cornerRadius: 11, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 3) {
                cursorMetricBadge(metric, size: 13.5, theme: theme)
                Text(metric.title)
                    .font(.system(size: compact ? 9.1 : 10.5, weight: .semibold))
                    .foregroundStyle(theme.cursorMetricTitle)
                    .lineLimit(1)
                    .minimumScaleFactor(0.66)
            }
            .frame(height: 14)

            Text(FlyoutFormat.percent(metric.percent))
                .font(.system(size: compact ? 17.5 : 20, weight: .bold))
                .tracking(-0.45)
                .monospacedDigit()
                .foregroundStyle(theme.cursorMetricValue)
                .lineLimit(1)
                .minimumScaleFactor(0.72)
                .padding(.top, 0.5)

            Text("已使用")
                .font(.system(size: compact ? 8.6 : 9.2, weight: .medium))
                .foregroundStyle(theme.cursorMetricSub)
                .lineLimit(1)
                .padding(.top, 0)
        }
        .padding(.horizontal, compact ? 5.5 : 8)
        .frame(maxWidth: .infinity, minHeight: 56, maxHeight: 56, alignment: .leading)
        .background {
            shape.fill(
                LinearGradient(
                    colors: [theme.cursorMetricTop, theme.cursorMetricBg],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
            )
        }
        .overlay(shape.strokeBorder(theme.cursorMetricBorder, lineWidth: 0.8))
        .overlay(
            shape.inset(by: 0.6)
                .strokeBorder(
                    LinearGradient(colors: [Color.white.opacity(theme.dark ? 0.16 : 0.78), .clear], startPoint: .topLeading, endPoint: .center),
                    lineWidth: 0.8
                )
        )
        .shadow(color: theme.cursorTileShadow, radius: 4, x: 0, y: 2)
    }

    private func cursorMetricBadge(_ metric: CursorMetric, size: CGFloat, theme: FlyoutTheme) -> some View {
        let symbol: String
        switch metric.id {
        case "first-party": symbol = "cube.fill"
        case "api": symbol = "cloud.fill"
        case "grok": symbol = "sparkles"
        default: symbol = "circle.fill"
        }
        return ZStack {
            Circle()
                .fill(
                    LinearGradient(
                        colors: [metric.color.opacity(theme.dark ? 0.30 : 0.16), metric.color.opacity(theme.dark ? 0.16 : 0.08)],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    )
                )
            Circle()
                .strokeBorder(metric.color.opacity(theme.dark ? 0.35 : 0.18), lineWidth: 0.6)
            Image(systemName: symbol)
                .font(.system(size: size * 0.48, weight: .bold))
                .foregroundStyle(metric.color)
        }
        .frame(width: size, height: size)
    }

    private func cursorFacts(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        HStack(spacing: 7) {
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
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        return HStack(spacing: 6) {
            FlyoutFactIcon(systemName: icon, theme: theme)
                .frame(width: 21, height: 21)

            Text(text)
                .font(.system(size: 12.8, weight: .semibold))
                .monospacedDigit()
                .foregroundStyle(theme.cursorFactText)
                .lineLimit(1)
                .minimumScaleFactor(0.62)

            Spacer(minLength: 0)
        }
        .padding(.horizontal, 8)
        .frame(maxWidth: .infinity, minHeight: FlyoutLayout.cursorFactsHeight, maxHeight: FlyoutLayout.cursorFactsHeight)
        .background {
            shape.fill(
                LinearGradient(
                    colors: [theme.cursorFactTop, theme.cursorFactBg],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
            )
        }
        .overlay(shape.strokeBorder(theme.cursorFactBorder, lineWidth: 0.8))
        .overlay(
            shape.inset(by: 0.6)
                .strokeBorder(
                    LinearGradient(colors: [Color.white.opacity(theme.dark ? 0.14 : 0.72), .clear], startPoint: .topLeading, endPoint: .center),
                    lineWidth: 0.7
                )
        )
    }

    private func cursorTrend(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 5) {
                FlyoutTrendIcon(style: trendStyle, theme: theme)
                    .frame(width: 18, height: 18)

                Text("近 7 天消耗")
                    .font(.system(size: 12.2, weight: .semibold))
                    .foregroundStyle(theme.cursorTrendTitle)

                Spacer(minLength: 5)
                estimatePill(usage, theme: theme)
                FlyoutTrendSwitch(selected: trendStyle, theme: theme) { style in
                    guard style != trendStyle else { return }
                    trendStyle = style
                    FlyoutTrendChartStyle.persist(style)
                }
            }
            .frame(height: 20)

            Group {
                switch trendStyle {
                case .bars:
                    FlyoutTrendBars(points: store.historyPoints, theme: theme)
                case .line:
                    FlyoutTrendLine(points: store.historyPoints, theme: theme)
                }
            }
            .frame(height: 62)
            .padding(.top, 2)
        }
        .frame(height: FlyoutLayout.cursorTrendHeight, alignment: .top)
    }

    private func estimatePill(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        let text = StatusText.formatEstimateCaption(usage)
        let style = estimateStyle(text, theme: theme)
        return HStack(spacing: 4) {
            Circle()
                .fill(style.dot)
                .frame(width: 4, height: 4)
            Text(text)
                .font(.system(size: 9.6, weight: .semibold))
                .lineLimit(1)
        }
        .foregroundStyle(style.text)
        .padding(.horizontal, 7)
        .frame(height: 18)
        .background(style.bg, in: Capsule())
    }

    private func estimateStyle(_ text: String, theme: FlyoutTheme) -> (bg: Color, text: Color, dot: Color) {
        if text.contains("撑到") || text.contains("可撑过") {
            return (theme.pillGoodBg, theme.pillGoodText, Color(hex: 0x3E9B6B))
        }
        if text.contains("耗尽") || text.contains("紧张") {
            return (theme.pillBadBg, theme.pillBadText, Color(hex: 0xD4584D))
        }
        return (theme.pillNeutralBg, theme.pillNeutralText, Color(hex: 0x8D9AAF))
    }

    private func cursorErrorBody(_ theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: 13, style: .continuous)
        return VStack(alignment: .leading, spacing: 5) {
            Text(StatusText.formatFlyoutError(store.displayError ?? store.errorMessage))
                .font(.system(size: 11.5, weight: .medium))
                .foregroundStyle(theme.cursorErrorText)
                .lineLimit(2)
            Button(UsageParser.dashboardLinkLabel(store.displayUsage)) {
                store.openDashboard()
            }
            .buttonStyle(.plain)
            .font(.system(size: 11.5, weight: .semibold))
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
                .padding(.top, FlyoutLayout.cardHeaderGap)
        }
        .padding(FlyoutLayout.cardPadding)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .frame(height: doubaoCardHeight, alignment: .top)
        .background {
            DoubaoCardBackground(theme: theme)
                .clipShape(shape)
        }
        .overlay(
            shape.strokeBorder(
                LinearGradient(
                    stops: [
                        .init(color: theme.doubaoSpecularRim, location: 0.0),
                        .init(color: theme.doubaoBorder, location: 0.44),
                        .init(color: theme.doubaoRefractionRim, location: 0.86),
                        .init(color: theme.doubaoSpecularRim.opacity(0.55), location: 1.0),
                    ],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                ),
                lineWidth: 1.0
            )
        )
        .overlay(
            shape.inset(by: 1)
                .strokeBorder(
                    LinearGradient(
                        colors: [theme.doubaoTopHighlight, Color.white.opacity(0.0)],
                        startPoint: .topLeading,
                        endPoint: .center
                    ),
                    lineWidth: 0.95
                )
        )
        .shadow(color: theme.doubaoCardShadow, radius: 10, x: 0, y: 4)
    }

    private func doubaoHeader(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 8) {
            PlatformAppIcon(kind: .doubao, dark: dark, size: 26)

            Text("豆包")
                .font(.system(size: 17, weight: .bold))
                .tracking(-0.3)
                .foregroundStyle(theme.doubaoTitle)

            if let membership = store.config.activeDoubaoAccount?.membershipType, !membership.isEmpty {
                Text(membership)
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(theme.doubaoPillText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 8)
                    .frame(height: 21)
                    .background(theme.doubaoPillBg, in: Capsule())
                    .overlay(Capsule().strokeBorder(theme.doubaoPillBorder, lineWidth: 0.8))
            }

            Spacer(minLength: 4)

            if store.doubaoError != nil {
                Button(store.doubaoLoginBusy ? "正在登录…" : "重新登录") {
                    FlyoutWindowController.shared.close()
                    store.reloginActiveDoubao()
                }
                .buttonStyle(FlyoutPressButtonStyle())
                .font(.system(size: 10, weight: .semibold))
                .foregroundStyle(theme.doubaoPillText)
                .padding(.horizontal, 8)
                .frame(height: 21)
                .background(theme.doubaoPillBg, in: Capsule())
                .overlay(Capsule().strokeBorder(theme.doubaoPillBorder, lineWidth: 0.8))
                .disabled(store.doubaoLoginBusy)
            } else if let label = store.config.activeDoubaoAccount?.displayLabel, !label.isEmpty {
                Text(label)
                    .font(.system(size: 10.5, weight: .medium))
                    .foregroundStyle(theme.doubaoAccount)
                    .lineLimit(1)
            }
        }
        .frame(height: FlyoutLayout.cardHeaderHeight)
    }

    @ViewBuilder
    private func doubaoBody(_ theme: FlyoutTheme) -> some View {
        if let error = store.doubaoError {
            let shape = RoundedRectangle(cornerRadius: 11, style: .continuous)
            Text(error)
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(theme.doubaoErrorText)
                .lineLimit(2)
                .padding(.horizontal, 10)
                .frame(maxWidth: .infinity, minHeight: FlyoutLayout.doubaoErrorHeight, maxHeight: FlyoutLayout.doubaoErrorHeight, alignment: .leading)
                .background(theme.doubaoErrorBg, in: shape)
                .overlay(shape.strokeBorder(theme.doubaoErrorBorder, lineWidth: 0.8))
        } else if let headline = doubaoHeadlineWindow {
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
                        .font(.system(size: 11.3, weight: .medium))
                        .foregroundStyle(theme.doubaoLabel)
                        .padding(.top, -2)
                    FlyoutBar(fraction: 0, colors: theme.doubaoBarColors, height: 7, track: theme.doubaoBarTrack)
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
                        .font(.system(size: 10.5, weight: .medium))
                        .foregroundStyle(theme.doubaoDetailCaption)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .frame(height: FlyoutLayout.doubaoBodyMinHeight)
        }
    }

    private var doubaoHeadlineWindow: UsageWindow? {
        for key in ["1m", "package", "7d", "5h"] {
            if let window = doubaoRows.first(where: { $0.key == key }) { return window }
        }
        return doubaoRows.first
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

            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 7, track: theme.doubaoBarTrack)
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
                        .font(.system(size: 9.0, weight: .medium))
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
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(theme.doubaoDetailCaption)
                }
                Spacer(minLength: 2)
                Text(doubaoUsedText(window))
                    .font(.system(size: 9.5, weight: .medium))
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
        .background {
            shape.fill(
                LinearGradient(
                    colors: [theme.doubaoDetailTop, theme.doubaoDetailBg],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
            )
        }
        .overlay(shape.strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8))
        .overlay(
            shape.inset(by: 0.6)
                .strokeBorder(
                    LinearGradient(colors: [Color.white.opacity(theme.dark ? 0.14 : 0.72), .clear], startPoint: .topLeading, endPoint: .center),
                    lineWidth: 0.7
                )
        )
        .overlay(alignment: .bottomTrailing) {
            FlyoutSparkle()
                .fill(theme.sparkleGold.opacity(theme.dark ? 0.45 : 0.6))
                .frame(width: 5, height: 5)
                .offset(x: -6, y: -4)
        }
        .shadow(color: theme.doubaoDetailShadow, radius: 3, x: 0, y: 1.5)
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
        .background {
            shape.fill(
                LinearGradient(
                    colors: [theme.doubaoDetailTop, theme.doubaoDetailBg],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
            )
        }
        .overlay(shape.strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8))
        .overlay(
            shape.inset(by: 0.6)
                .strokeBorder(
                    LinearGradient(colors: [Color.white.opacity(theme.dark ? 0.14 : 0.72), .clear], startPoint: .topLeading, endPoint: .center),
                    lineWidth: 0.7
                )
        )
        .shadow(color: theme.doubaoDetailShadow, radius: 3, x: 0, y: 1.5)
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
        HStack(spacing: 6) {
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
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        return Button(action: action) {
            HStack(spacing: 4.5) {
                Image(systemName: systemImage)
                    .font(.system(size: 11.2, weight: .semibold))
                    .foregroundStyle(theme.toolbarIcon)
                Text(title)
                    .font(.system(size: 11.2, weight: .semibold))
                    .foregroundStyle(theme.toolbarText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .frame(maxWidth: .infinity)
            .frame(height: FlyoutLayout.toolbarHeight)
            .background {
                shape.fill(
                    LinearGradient(
                        colors: [theme.toolbarTop, theme.toolbarBg],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    )
                )
            }
            .overlay(shape.strokeBorder(theme.toolbarBorder, lineWidth: 0.8))
            .overlay(
                shape.inset(by: 0.6)
                    .strokeBorder(
                        LinearGradient(colors: [Color.white.opacity(theme.dark ? 0.16 : 0.82), .clear], startPoint: .topLeading, endPoint: .center),
                        lineWidth: 0.7
                    )
            )
            .shadow(color: theme.toolbarShadow, radius: 4, x: 0, y: 2)
        }
        .buttonStyle(FlyoutPressButtonStyle())
        .help(title)
    }
}

private struct CursorMetric: Identifiable {
    let id: String
    let title: String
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

private struct FlyoutGlassBackdrop: NSViewRepresentable {
    let dark: Bool

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.blendingMode = .behindWindow
        view.state = .active
        view.material = dark ? .hudWindow : .popover
        view.wantsLayer = true
        view.layer?.cornerCurve = .continuous
        view.layer?.cornerRadius = FlyoutLayout.cornerRadius
        view.layer?.masksToBounds = true
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {
        view.material = dark ? .hudWindow : .popover
        view.layer?.cornerRadius = FlyoutLayout.cornerRadius
    }
}

private struct FlyoutPanelBackground: View {
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            LinearGradient(
                colors: [theme.panelTop, theme.panelBottom],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            GeometryReader { geo in
                ZStack {
                    // 冷暖光晕：让磨砂底呈现折射层次
                    RadialGradient(
                        colors: [theme.panelGlowBlue, .clear],
                        center: .topTrailing,
                        startRadius: 0,
                        endRadius: geo.size.width * 0.92
                    )
                    RadialGradient(
                        colors: [theme.panelGlowGold, .clear],
                        center: UnitPoint(x: 0.84, y: 0.94),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.84
                    )
                    RadialGradient(
                        colors: [theme.panelGlowMint, .clear],
                        center: UnitPoint(x: 0.06, y: 0.42),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.70
                    )

                    // 大面积斜向高光，让面板像一块有弧度的玻璃
                    RoundedRectangle(cornerRadius: 120, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [theme.panelGlassSheen, Color.white.opacity(0.0)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .frame(width: geo.size.width * 1.08, height: geo.size.height * 0.42)
                        .rotationEffect(.degrees(-15))
                        .position(x: geo.size.width * 0.42, y: geo.size.height * 0.03)
                        .blur(radius: 12)

                    // 一条清晰的镜面反光带
                    Capsule()
                        .fill(
                            LinearGradient(
                                colors: [.clear, theme.panelGlassStreak, .clear],
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                        )
                        .frame(width: geo.size.width * 0.64, height: 24)
                        .rotationEffect(.degrees(-31))
                        .position(x: geo.size.width * 0.35, y: geo.size.height * 0.155)
                        .blur(radius: 4.5)

                    // 底部玻璃回光
                    LinearGradient(
                        stops: [
                            .init(color: .clear, location: 0.68),
                            .init(color: theme.panelBottomReflection, location: 0.93),
                            .init(color: theme.panelBottomReflection.opacity(0.5), location: 1.0),
                        ],
                        startPoint: .top,
                        endPoint: .bottom
                    )

                    // 左缘冷光、右缘暖光包边
                    LinearGradient(
                        colors: [theme.panelEdgeLight, .clear],
                        startPoint: .leading,
                        endPoint: .trailing
                    )
                    .frame(width: 46)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)

                    LinearGradient(
                        colors: [.clear, theme.panelGlowGold.opacity(0.36)],
                        startPoint: .leading,
                        endPoint: .trailing
                    )
                    .frame(width: 64)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .trailing)

                    // 柔和光斑与星点
                    Circle()
                        .fill(theme.panelGlowBlue.opacity(0.52))
                        .frame(width: 92, height: 92)
                        .blur(radius: 26)
                        .position(x: geo.size.width * 0.93, y: geo.size.height * 0.16)
                    Circle()
                        .fill(theme.panelGlowGold.opacity(0.52))
                        .frame(width: 76, height: 76)
                        .blur(radius: 24)
                        .position(x: geo.size.width * 0.08, y: geo.size.height * 0.78)

                    FlyoutSparkle()
                        .fill(theme.sparkleBlue)
                        .frame(width: 5.5, height: 5.5)
                        .position(x: geo.size.width - 8, y: geo.size.height * 0.36)
                    FlyoutSparkle()
                        .fill(theme.sparkleGold)
                        .frame(width: 5.5, height: 5.5)
                        .position(x: 8, y: geo.size.height * 0.40)
                    FlyoutSparkle()
                        .fill(theme.sparkleBlue)
                        .frame(width: 4.5, height: 4.5)
                        .position(x: geo.size.width - 7.5, y: geo.size.height * 0.68)
                    Circle()
                        .fill(theme.sparkleGold)
                        .frame(width: 2.2, height: 2.2)
                        .position(x: 18, y: geo.size.height * 0.92)
                    Circle()
                        .fill(theme.sparkleBlue)
                        .frame(width: 2.0, height: 2.0)
                        .position(x: geo.size.width - 18, y: geo.size.height * 0.90)
                }
            }
        }
    }
}

private struct CursorCardBackground: View {
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            LinearGradient(
                colors: [theme.cursorTop, theme.cursorBottom],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            GeometryReader { geo in
                ZStack {
                    // 大块斜向磨砂反光
                    RoundedRectangle(cornerRadius: 46, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [theme.cursorSheen, Color.white.opacity(theme.dark ? 0.015 : 0.10), .clear],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .frame(width: geo.size.width * 0.64, height: geo.size.height * 1.40)
                        .rotationEffect(.degrees(32))
                        .offset(x: geo.size.width * 0.48, y: -geo.size.height * 0.28)
                        .blur(radius: 7)

                    // 镜面高光带
                    Capsule()
                        .fill(
                            LinearGradient(
                                colors: [.clear, Color.white.opacity(theme.dark ? 0.14 : 0.54), .clear],
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                        )
                        .frame(width: geo.size.width * 0.62, height: 15)
                        .rotationEffect(.degrees(31))
                        .position(x: geo.size.width * 0.36, y: geo.size.height * 0.12)
                        .blur(radius: 2.4)

                    // 冷色与暖色折射光晕
                    RadialGradient(
                        colors: [theme.cursorGlow, .clear],
                        center: UnitPoint(x: 0.90, y: 0.06),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.68
                    )
                    RadialGradient(
                        colors: [Color.white.opacity(theme.dark ? 0.07 : 0.42), .clear],
                        center: UnitPoint(x: 0.10, y: 0.02),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.56
                    )

                    // 玻璃底缘回光 + 底部微暗边
                    LinearGradient(
                        stops: [
                            .init(color: .clear, location: 0.68),
                            .init(color: Color.white.opacity(theme.dark ? 0.05 : 0.20), location: 0.92),
                            .init(color: Color.white.opacity(theme.dark ? 0.03 : 0.12), location: 1.0),
                        ],
                        startPoint: .top,
                        endPoint: .bottom
                    )
                    LinearGradient(
                        colors: [.clear, theme.cursorBottomShade],
                        startPoint: .center,
                        endPoint: .bottom
                    )
                }
            }
        }
    }
}

private struct DoubaoCardBackground: View {
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            LinearGradient(
                colors: [theme.doubaoTop, theme.doubaoBottom],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            GeometryReader { geo in
                ZStack {
                    RadialGradient(
                        colors: [theme.doubaoGlow, .clear],
                        center: UnitPoint(x: 0.90, y: 0.82),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.68
                    )
                    RadialGradient(
                        colors: [Color.white.opacity(theme.dark ? 0.06 : 0.46), .clear],
                        center: UnitPoint(x: 0.12, y: 0.04),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.56
                    )

                    // 斜向高光，让暖色玻璃有通透感
                    RoundedRectangle(cornerRadius: 46, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [theme.doubaoSheen, Color.white.opacity(theme.dark ? 0.015 : 0.10), .clear],
                                startPoint: .top,
                                endPoint: .bottomTrailing
                            )
                        )
                        .frame(width: geo.size.width * 0.48, height: geo.size.height * 1.55)
                        .rotationEffect(.degrees(-28))
                        .offset(x: -geo.size.width * 0.34, y: -geo.size.height * 0.28)
                        .blur(radius: 6)

                    // 清晰的镜面反光带
                    Capsule()
                        .fill(
                            LinearGradient(
                                colors: [.clear, Color.white.opacity(theme.dark ? 0.12 : 0.52), .clear],
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                        )
                        .frame(width: geo.size.width * 0.56, height: 14)
                        .rotationEffect(.degrees(-27))
                        .position(x: geo.size.width * 0.42, y: geo.size.height * 0.12)
                        .blur(radius: 2.4)

                    // 2C 风格的金色流线与星屑背景
                    FlyoutArtworkImage(image: FlyoutArtwork.swirl)
                        .frame(width: min(geo.size.width * 0.80, 336), height: min(geo.size.width * 0.40, 168))
                        .opacity(theme.dark ? 0.26 : 0.72)
                        .position(x: geo.size.width * 0.79, y: geo.size.height * 0.60)

                    // 底部回光 + 暖色微暗边
                    LinearGradient(
                        stops: [
                            .init(color: .clear, location: 0.70),
                            .init(color: Color.white.opacity(theme.dark ? 0.04 : 0.18), location: 0.94),
                            .init(color: Color.white.opacity(theme.dark ? 0.02 : 0.10), location: 1.0),
                        ],
                        startPoint: .top,
                        endPoint: .bottom
                    )
                    LinearGradient(
                        colors: [.clear, theme.doubaoBottomShade],
                        startPoint: .center,
                        endPoint: .bottom
                    )

                    FlyoutSparkle()
                        .fill(theme.sparkleGold.opacity(theme.dark ? 0.5 : 0.72))
                        .frame(width: 5.5, height: 5.5)
                        .position(x: geo.size.width * 0.955, y: geo.size.height * 0.33)
                    FlyoutSparkle()
                        .fill(theme.sparkleGold.opacity(theme.dark ? 0.45 : 0.58))
                        .frame(width: 4, height: 4)
                        .position(x: geo.size.width * 0.705, y: geo.size.height * 0.27)
                    FlyoutSparkle()
                        .fill(theme.sparkleGold.opacity(theme.dark ? 0.45 : 0.62))
                        .frame(width: 4.5, height: 4.5)
                        .position(x: geo.size.width * 0.93, y: geo.size.height * 0.86)
                    Circle()
                        .fill(theme.sparkleGold.opacity(theme.dark ? 0.35 : 0.5))
                        .frame(width: 2.2, height: 2.2)
                        .position(x: geo.size.width * 0.62, y: geo.size.height * 0.86)
                }
            }
        }
    }
}

private struct FlyoutBrandMark: View {
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            ForEach(0..<6, id: \.self) { index in
                Ellipse()
                    .fill(
                        LinearGradient(
                            colors: [theme.brandTop, theme.brandBottom],
                            startPoint: .top,
                            endPoint: .bottom
                        )
                    )
                    .frame(width: 6.8, height: 12.8)
                    .offset(y: -4.7)
                    .rotationEffect(.degrees(Double(index) * 60 + 30))
            }
            Circle()
                .fill(Color(hex: 0xF7F3E8, alpha: theme.dark ? 0.85 : 0.95))
                .frame(width: 2.9, height: 2.9)
        }
        .frame(width: 22, height: 22)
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
            RoundedRectangle(cornerRadius: 5.5, style: .continuous)
                .fill(theme.cursorTrendIconBg)
            GeometryReader { geo in
                let w = geo.size.width
                let h = geo.size.height
                switch style {
                case .bars:
                    HStack(alignment: .bottom, spacing: 1.4) {
                        ForEach([0.34, 0.54, 0.74, 0.96], id: \.self) { ratio in
                            Capsule()
                                .fill(theme.trendLine.opacity(ratio > 0.9 ? 0.95 : 0.72))
                                .frame(width: 2.4, height: h * ratio)
                        }
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
                case .line:
                    ZStack {
                        Path { path in
                            path.move(to: CGPoint(x: w * 0.20, y: h * 0.72))
                            path.addLine(to: CGPoint(x: w * 0.40, y: h * 0.46))
                            path.addLine(to: CGPoint(x: w * 0.62, y: h * 0.58))
                            path.addLine(to: CGPoint(x: w * 0.82, y: h * 0.26))
                        }
                        .stroke(theme.trendLine, style: StrokeStyle(lineWidth: 1.5, lineCap: .round, lineJoin: .round))
                        Circle()
                            .fill(theme.trendLine)
                            .frame(width: 3, height: 3)
                            .position(x: w * 0.82, y: h * 0.26)
                    }
                }
            }
            .padding(3.4)
        }
        .overlay(
            RoundedRectangle(cornerRadius: 5.5, style: .continuous)
                .strokeBorder(Color.white.opacity(theme.dark ? 0.06 : 0.45), lineWidth: 0.6)
        )
    }
}

private struct FlyoutTrendSwitch: View {
    let selected: FlyoutTrendChartStyle
    let theme: FlyoutTheme
    let onSelect: (FlyoutTrendChartStyle) -> Void

    var body: some View {
        HStack(spacing: 1) {
            ForEach(FlyoutTrendChartStyle.allCases, id: \.self) { style in
                let active = style == selected
                Button {
                    onSelect(style)
                } label: {
                    Image(systemName: style == .bars ? "chart.bar.fill" : "chart.line.uptrend.xyaxis")
                        .font(.system(size: 8.8, weight: .semibold))
                        .foregroundStyle(active ? theme.trendLine : theme.trendAxis.opacity(0.85))
                        .frame(width: 20, height: 16)
                        .background {
                            if active {
                                RoundedRectangle(cornerRadius: 5, style: .continuous)
                                    .fill(theme.dark ? Color.white.opacity(0.11) : Color.white.opacity(0.86))
                                    .shadow(color: theme.trendLine.opacity(theme.dark ? 0.20 : 0.13), radius: 1.5, x: 0, y: 0.7)
                            }
                        }
                }
                .buttonStyle(.plain)
                .help(style == .bars ? "柱状图" : "折线图")
                .accessibilityLabel(style == .bars ? "切换为柱状图" : "切换为折线图")
            }
        }
        .padding(2)
        .background(
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .fill(theme.trendLine.opacity(theme.dark ? 0.13 : 0.085))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .strokeBorder(theme.trendLine.opacity(theme.dark ? 0.18 : 0.14), lineWidth: 0.7)
        )
    }
}

private struct FlyoutFactIcon: View {
    let systemName: String
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            Circle()
                .fill(
                    LinearGradient(
                        colors: [
                            theme.cursorFactIconBg,
                            theme.cursorFactIconBg.opacity(theme.dark ? 0.75 : 0.78)
                        ],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    )
                )
            Circle()
                .fill(
                    LinearGradient(
                        colors: [Color.white.opacity(theme.dark ? 0.08 : 0.55), .clear],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    )
                )
            glyph
        }
        .overlay(
            Circle()
                .strokeBorder(Color.white.opacity(theme.dark ? 0.08 : 0.62), lineWidth: 0.7)
        )
    }

    @ViewBuilder
    private var glyph: some View {
        switch systemName {
        case "calendar":
            ZStack {
                RoundedRectangle(cornerRadius: 2.3, style: .continuous)
                    .strokeBorder(theme.cursorFactIconColor, lineWidth: 1.25)
                    .frame(width: 11.2, height: 10.2)
                    .offset(y: 0.8)
                Rectangle()
                    .fill(theme.cursorFactIconColor)
                    .frame(width: 10.2, height: 1.05)
                    .offset(y: -1.8)
                HStack(spacing: 2.2) {
                    Circle().frame(width: 1.5, height: 1.5)
                    Circle().frame(width: 1.5, height: 1.5)
                }
                .foregroundStyle(theme.cursorFactIconColor)
                .offset(y: 2.5)
                HStack(spacing: 4.2) {
                    Capsule().frame(width: 1.25, height: 2.5)
                    Capsule().frame(width: 1.25, height: 2.5)
                }
                .foregroundStyle(theme.cursorFactIconColor)
                .offset(y: -5.4)
            }
        case "creditcard":
            ZStack {
                RoundedRectangle(cornerRadius: 2.4, style: .continuous)
                    .strokeBorder(theme.cursorFactIconColor, lineWidth: 1.25)
                    .frame(width: 14, height: 10)
                Rectangle()
                    .fill(theme.cursorFactIconColor)
                    .frame(width: 11, height: 1.2)
                    .offset(y: -1.7)
                HStack(spacing: 2) {
                    Capsule().frame(width: 4.6, height: 1.25)
                    Circle().frame(width: 1.5, height: 1.5)
                }
                .foregroundStyle(theme.cursorFactIconColor)
                .offset(y: 2.2)
            }
        default:
            Image(systemName: systemName)
                .font(.system(size: 10, weight: .bold))
                .foregroundStyle(theme.cursorFactIconColor)
        }
    }
}

private enum PlatformIconKind {
    case cursor
    case doubao
}

private struct PlatformAppIcon: View {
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

private struct FlyoutBar: View {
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

    private let labelHeight: CGFloat = 10
    private let barHeight: CGFloat = 36
    private let barWidth: CGFloat = 17

    var body: some View {
        let bars = FlyoutFormat.trendBars(points)
        let maxUsed = bars.map(\.used).max() ?? 0
        let hasData = points.count >= 2
        let hasUsage = hasData && maxUsed > 0.05

        VStack(spacing: 0) {
            ZStack {
                HStack(alignment: .top, spacing: 0) {
                    ForEach(bars) { bar in
                        VStack(spacing: 1.5) {
                            Text(hasUsage ? FlyoutFormat.barValueText(bar.used) : " ")
                                .font(.system(size: 8.2, weight: bar.isToday ? .bold : .semibold))
                                .monospacedDigit()
                                .foregroundStyle(bar.isToday ? theme.trendLine : theme.trendAxis)
                                .lineLimit(1)
                                .minimumScaleFactor(0.75)
                                .frame(height: labelHeight, alignment: .bottom)

                            ZStack(alignment: .bottom) {
                                Capsule()
                                    .fill(theme.trendLine.opacity(theme.dark ? 0.11 : 0.09))
                                    .frame(width: barWidth, height: barHeight)
                                if hasUsage, bar.used > 0.02 {
                                    Capsule()
                                        .fill(
                                            LinearGradient(
                                                colors: [
                                                    theme.trendLine.opacity(theme.dark ? 0.98 : 0.94),
                                                    theme.trendLine.opacity(theme.dark ? 0.62 : 0.56)
                                                ],
                                                startPoint: .top,
                                                endPoint: .bottom
                                            )
                                        )
                                        .frame(
                                            width: barWidth,
                                            height: max(4, barHeight * CGFloat(bar.used / maxUsed))
                                        )
                                        .shadow(
                                            color: theme.trendLine.opacity(theme.dark ? 0.22 : 0.16),
                                            radius: 2.5,
                                            x: 0,
                                            y: 1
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
                        .foregroundStyle(theme.trendAxis)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(theme.cursorFactBg.opacity(0.9), in: Capsule())
                        .offset(y: 4)
                }
            }
            .frame(height: labelHeight + 1.5 + barHeight)

            HStack(spacing: 0) {
                ForEach(bars) { bar in
                    Text(bar.label)
                        .font(.system(size: 9.0, weight: bar.isToday ? .semibold : .medium))
                        .monospacedDigit()
                        .foregroundStyle(bar.isToday ? theme.cursorTrendTitle.opacity(0.82) : theme.trendAxis)
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                        .frame(maxWidth: .infinity)
                }
            }
            .frame(height: 12)
            .padding(.top, 2.5)
        }
    }
}

private struct FlyoutTrendLine: View {
    let points: [HistoryPoint]
    let theme: FlyoutTheme

    private let labelHeight: CGFloat = 10
    private let plotHeight: CGFloat = 36
    private let topPad: CGFloat = 12
    private let bottomPad: CGFloat = 1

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
                            .stroke(theme.trendLine.opacity(theme.dark ? 0.16 : 0.13), style: StrokeStyle(lineWidth: 0.6, dash: [2.5, 3]))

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
                                        theme.trendLine.opacity(theme.dark ? 0.30 : 0.24),
                                        theme.trendLine.opacity(theme.dark ? 0.07 : 0.04)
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
                            .shadow(color: theme.trendLine.opacity(theme.dark ? 0.28 : 0.20), radius: 2.5, x: 0, y: 1)
                        }

                        ForEach(Array(days.enumerated()), id: \.element.id) { index, day in
                            if index < positions.count {
                                let point = positions[index]
                                if hasUsage {
                                    Circle()
                                        .fill(theme.dark ? Color(hex: 0x152238) : Color.white)
                                        .frame(width: day.isToday ? 6.4 : 5.4, height: day.isToday ? 6.4 : 5.4)
                                        .overlay(
                                            Circle()
                                                .fill(theme.trendLine)
                                                .frame(width: day.isToday ? 4.2 : 3.4, height: day.isToday ? 4.2 : 3.4)
                                        )
                                        .position(point)
                                }
                                Text(hasUsage ? FlyoutFormat.barValueText(day.used) : " ")
                                    .font(.system(size: 8.2, weight: day.isToday ? .bold : .semibold))
                                    .monospacedDigit()
                                    .foregroundStyle(day.isToday ? theme.trendLine : theme.trendAxis)
                                    .lineLimit(1)
                                    .minimumScaleFactor(0.75)
                                    .frame(width: 30, height: labelHeight, alignment: .center)
                                    .position(x: point.x, y: max(5, point.y - 9.5))
                            }
                        }
                    }
                }

                if !hasUsage {
                    Text(points.count >= 2 ? "近 7 天暂无消耗" : "刷新几次后显示每日消耗")
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(theme.trendAxis)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(theme.cursorFactBg.opacity(0.9), in: Capsule())
                        .offset(y: 4)
                }
            }
            .frame(height: labelHeight + 1.5 + plotHeight)

            HStack(spacing: 0) {
                ForEach(days) { day in
                    Text(day.label)
                        .font(.system(size: 9.0, weight: day.isToday ? .semibold : .medium))
                        .monospacedDigit()
                        .foregroundStyle(day.isToday ? theme.cursorTrendTitle.opacity(0.82) : theme.trendAxis)
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                        .frame(maxWidth: .infinity)
                }
            }
            .frame(height: 12)
            .padding(.top, 2.5)
        }
    }
}

// MARK: - Window controller

@MainActor
final class FlyoutWindowController: NSObject, NSWindowDelegate {
    static let shared = FlyoutWindowController()
    private var window: NSPanel?
    private var monitor: Any?
    private var keyMonitor: Any?
    private weak var store: AppStore?
    private weak var statusButton: NSStatusBarButton?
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

    func toggle(store: AppStore, statusButton: NSStatusBarButton?) {
        if window?.isVisible == true {
            // 多次点击只打开，不关闭
            update(store: store)
            position(statusButton: statusButton)
            window?.makeKeyAndOrderFront(nil)
            return
        }
        show(store: store, statusButton: statusButton)
    }

    func show(store: AppStore, statusButton: NSStatusBarButton?) {
        self.store = store
        self.statusButton = statusButton
        store.flyoutVisible = true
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
    }

    func windowDidResignKey(_ notification: Notification) { close() }

    func position(statusButton: NSStatusBarButton?) {
        guard let window else { return }
        let size = store.map(contentSize(store:)) ?? FlyoutLayout.size
        var icon = NSRect(x: 0, y: 0, width: 22, height: 22)
        if let button = statusButton, let win = button.window {
            icon = win.convertToScreen(button.convert(button.bounds, to: nil))
        }
        let screen = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let origin = popupOrigin(icon: icon, popup: size, visible: screen)
        window.setFrame(NSRect(origin: origin, size: size), display: true)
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