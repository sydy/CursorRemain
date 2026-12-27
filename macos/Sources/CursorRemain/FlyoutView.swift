import AppKit
import Combine
import CursorTokenCore
import SwiftUI

/// 3A「余量看板」弹窗的尺寸与高度计算。
/// 视图内部每个区块都使用固定高度，窗口控制器据此同步 NSPanel 尺寸。
enum FlyoutLayout {
    static let width: CGFloat = 480
    static let cornerRadius: CGFloat = 26
    static let padding: CGFloat = 18
    static let headerHeight: CGFloat = 42
    static let headerGap: CGFloat = 12
    static let cardGap: CGFloat = 12
    static let cardRadius: CGFloat = 20
    static let cardPadding: CGFloat = 16
    static let cardHeaderHeight: CGFloat = 34
    static let cardHeaderGap: CGFloat = 10
    static let cardSectionGap: CGFloat = 10
    static let cursorHeroHeight: CGFloat = 78
    static let cursorFactsHeight: CGFloat = 40
    static let cursorTrendHeight: CGFloat = 106
    static let cursorErrorHeight: CGFloat = 48
    static let doubaoDetailRowHeight: CGFloat = 24
    static let doubaoDetailGap: CGFloat = 5
    static let doubaoDetailPanelPad: CGFloat = 7
    static let doubaoBodyMinHeight: CGFloat = 96
    static let doubaoErrorHeight: CGFloat = 48
    static let toolbarHeight: CGFloat = 38
    static let toolbarGap: CGFloat = 12

    static let size = CGSize(width: width, height: 644)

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
    var panelTop: Color { dark ? Color(hex: 0x0E1420) : Color(hex: 0xF8F9FB) }
    var panelBottom: Color { dark ? Color(hex: 0x090D15) : Color(hex: 0xEEF0F3) }
    var panelOuterBorder: Color { dark ? Color.white.opacity(0.12) : Color(hex: 0x22324D, alpha: 0.10) }
    var headerDivider: Color { dark ? Color.white.opacity(0.07) : Color(hex: 0x1E293B, alpha: 0.06) }
    var sparkleGold: Color { dark ? Color(hex: 0xE6CC96, alpha: 0.80) : Color(hex: 0xD9B678, alpha: 0.75) }
    var sparkleBlue: Color { dark ? Color(hex: 0x9EC0F0, alpha: 0.60) : Color(hex: 0x8DAEDB, alpha: 0.55) }
    var panelTopHighlight: Color { Color.white.opacity(dark ? 0.14 : 0.88) }
    var panelGlowBlue: Color { Color(hex: 0xD2E1F4, alpha: dark ? 0.13 : 0.32) }
    var panelGlowGold: Color { Color(hex: 0xF7E6CE, alpha: dark ? 0.10 : 0.22) }
    var panelGlowMint: Color { Color(hex: 0xDAE8DD, alpha: dark ? 0.06 : 0.16) }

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
    var cursorBorder: Color { dark ? Color(hex: 0x304B72, alpha: 0.95) : Color(hex: 0xBDCFE8, alpha: 0.95) }
    var cursorTop: Color { dark ? Color(hex: 0x162236) : Color(hex: 0xECF1F8) }
    var cursorBottom: Color { dark ? Color(hex: 0x101A2A) : Color(hex: 0xF1F2F6) }
    var cursorSheen: Color { Color.white.opacity(dark ? 0.05 : 0.34) }
    var cursorGlow: Color { Color(hex: 0xA6C4EE, alpha: dark ? 0.16 : 0.36) }
    var cursorTopHighlight: Color { Color(hex: 0xF4F8FE, alpha: dark ? 0.05 : 0.30) }
    var cursorCardShadow: Color { Color(hex: 0x34568A, alpha: dark ? 0.22 : 0.075) }
    var cursorPillBg: Color { Color(hex: 0xDCE6F6, alpha: dark ? 0.16 : 0.86) }
    var cursorPillBorder: Color { Color(hex: 0xB4C7E3, alpha: dark ? 0.30 : 0.80) }
    var cursorPillText: Color { dark ? Color(hex: 0xA9C8FF) : Color(hex: 0x2C57B4) }
    var cursorIconButtonBg: Color { Color.white.opacity(dark ? 0.08 : 0.58) }
    var cursorIconButtonBorder: Color { Color(hex: 0xBFCFE5, alpha: dark ? 0.30 : 0.82) }
    var cursorMetricTitle: Color { dark ? Color(hex: 0xBED0EB) : Color(hex: 0x274A86) }
    var cursorMetricValue: Color { dark ? Color(hex: 0x95BCFF) : Color(hex: 0x2459BE) }
    var cursorMetricSub: Color { dark ? Color(hex: 0x8196B6) : Color(hex: 0x7487A2) }
    var cursorMetricBg: Color { dark ? Color.white.opacity(0.065) : Color(hex: 0xF0F4FB, alpha: 0.80) }
    var cursorMetricBorder: Color { dark ? Color(hex: 0x5074A3, alpha: 0.34) : Color(hex: 0xCBD7E9, alpha: 0.86) }
    var cursorTileShadow: Color { Color(hex: 0x34568A, alpha: dark ? 0.0 : 0.05) }
    var cursorTrack: Color { dark ? Color.white.opacity(0.10) : Color(hex: 0xCBD8EA, alpha: 0.60) }
    var cursorBarColors: [Color] { [Color(hex: 0x2F63F2), Color(hex: 0x32A8D6), Color(hex: 0x55CDB4)] }
    var cursorFactBg: Color { dark ? Color.white.opacity(0.06) : Color(hex: 0xF4F5F9, alpha: 0.76) }
    var cursorFactBorder: Color { dark ? Color(hex: 0x51729F, alpha: 0.30) : Color(hex: 0xD3DBE7, alpha: 0.80) }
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
    var doubaoBorder: Color { dark ? Color(hex: 0x5C4527, alpha: 0.95) : Color(hex: 0xE7D2B1, alpha: 0.95) }
    var doubaoTop: Color { dark ? Color(hex: 0x241C12) : Color(hex: 0xFCF7EF) }
    var doubaoBottom: Color { dark ? Color(hex: 0x19130C) : Color(hex: 0xF5E9D7) }
    var doubaoSheen: Color { Color.white.opacity(dark ? 0.04 : 0.36) }
    var doubaoGlow: Color { Color(hex: 0xF0CFA0, alpha: dark ? 0.16 : 0.32) }
    var doubaoTopHighlight: Color { Color(hex: 0xFFFAF0, alpha: dark ? 0.04 : 0.32) }
    var doubaoCardShadow: Color { Color(hex: 0x9E7A45, alpha: dark ? 0.18 : 0.065) }
    var doubaoPillBg: Color { Color(hex: 0xF0E1C8, alpha: dark ? 0.26 : 0.82) }
    var doubaoPillBorder: Color { Color(hex: 0xDFC8A1, alpha: dark ? 0.42 : 0.88) }
    var doubaoPillText: Color { dark ? Color(hex: 0xF2C582) : Color(hex: 0x84511C) }
    var doubaoAccount: Color { dark ? Color(hex: 0xB99D77) : Color(hex: 0xA2835C) }
    var doubaoDetailBg: Color { dark ? Color.white.opacity(0.06) : Color(hex: 0xFBF4E8, alpha: 0.74) }
    var doubaoDetailBorder: Color { dark ? Color(hex: 0x8A6A3B, alpha: 0.52) : Color(hex: 0xE7D3B4, alpha: 0.84) }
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
    var toolbarBg: Color { Color.white.opacity(dark ? 0.06 : 0.44) }
    var toolbarBorder: Color { dark ? Color.white.opacity(0.10) : Color(hex: 0x1D2A44, alpha: 0.06) }
    var toolbarShadow: Color { Color(hex: 0x3A4A63, alpha: dark ? 0.0 : 0.045) }
    var toolbarText: Color { dark ? Color(hex: 0xCBD4E1) : Color(hex: 0x36465C) }
    var toolbarIcon: Color { dark ? Color(hex: 0xA9B6C9) : Color(hex: 0x4A5C75) }
}

// MARK: - Main view

struct FlyoutView: View {
    @ObservedObject var store: AppStore
    @Environment(\.colorScheme) private var colorScheme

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
        .background(FlyoutPanelBackground(theme: theme))
        .clipShape(RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous)
                .strokeBorder(theme.panelOuterBorder, lineWidth: 1)
        )
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous)
                .inset(by: 1)
                .strokeBorder(
                    LinearGradient(
                        colors: [theme.panelTopHighlight, Color.white.opacity(0.0)],
                        startPoint: .top,
                        endPoint: .center
                    ),
                    lineWidth: 0.8
                )
        )
    }

    // MARK: - 顶部标题

    private func header(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 9) {
            FlyoutBrandMark(theme: theme)
            VStack(alignment: .leading, spacing: 0.5) {
                Text("余量看板")
                    .font(.system(size: 21, weight: .bold))
                    .tracking(-0.3)
                    .foregroundStyle(theme.headerTitle)
                Text("多平台额度总览")
                    .font(.system(size: 11.5, weight: .regular))
                    .foregroundStyle(theme.headerSubtitle)
            }
            Spacer(minLength: 8)
            HStack(spacing: 4.5) {
                Image(systemName: "clock")
                    .font(.system(size: 10.5, weight: .medium))
                Text(headerUpdatedText)
                    .font(.system(size: 11.2, weight: .medium))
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
        .overlay(shape.strokeBorder(theme.cursorBorder, lineWidth: 1))
        .overlay(
            shape.inset(by: 1)
                .strokeBorder(
                    LinearGradient(
                        colors: [theme.cursorTopHighlight, Color.white.opacity(0.0)],
                        startPoint: .topLeading,
                        endPoint: .center
                    ),
                    lineWidth: 0.8
                )
        )
        .shadow(color: theme.cursorCardShadow, radius: 10, x: 0, y: 4)
    }

    private func cursorHeader(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 9) {
            PlatformAppIcon(kind: .cursor, dark: dark, size: 30)

            Text("Cursor")
                .font(.system(size: 18.5, weight: .bold))
                .tracking(-0.3)
                .foregroundStyle(theme.cursorHeaderTitle)

            if let pill = cursorPlanPill {
                Text(pill)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(theme.cursorPillText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 9)
                    .frame(height: 23)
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
                        .foregroundStyle(theme.cursorAccent)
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
        HStack(alignment: .center, spacing: 10) {
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .firstTextBaseline, spacing: 2) {
                    if usage.isUnlimited {
                        Text("不限量")
                            .font(.system(size: 28, weight: .bold))
                            .tracking(-0.7)
                            .foregroundStyle(theme.cursorNumber)
                    } else {
                        Text(FlyoutFormat.bigNumber(usage.remainingPercent))
                            .font(.system(size: 40, weight: .bold))
                            .tracking(-1.4)
                            .monospacedDigit()
                            .foregroundStyle(theme.cursorNumber)
                            .lineLimit(1)
                            .minimumScaleFactor(0.68)
                        Text("%")
                            .font(.system(size: 18, weight: .semibold))
                            .foregroundStyle(theme.cursorLabel)
                    }
                }
                .frame(height: 43, alignment: .leading)

                Text(usage.isXSubscription ? "本周剩余" : "本期剩余")
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundStyle(theme.cursorLabel)
                    .padding(.top, -2)

                FlyoutBar(
                    fraction: usage.isUnlimited ? 1 : usage.remainingPercent / 100,
                    colors: theme.cursorBarColors,
                    height: 8,
                    track: theme.cursorTrack
                )
                .padding(.top, 6)
            }
            .frame(width: 140, alignment: .leading)

            if !cursorMetrics.isEmpty {
                let compact = cursorMetrics.count >= 3
                HStack(spacing: 6) {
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
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 4) {
                cursorMetricBadge(metric, size: 15.5, theme: theme)
                Text(metric.title)
                    .font(.system(size: compact ? 10.5 : 11.5, weight: .semibold))
                    .foregroundStyle(theme.cursorMetricTitle)
                    .lineLimit(1)
                    .minimumScaleFactor(0.68)
            }
            .frame(height: 16)

            Text(FlyoutFormat.percent(metric.percent))
                .font(.system(size: compact ? 19.5 : 21.5, weight: .bold))
                .tracking(-0.45)
                .monospacedDigit()
                .foregroundStyle(theme.cursorMetricValue)
                .lineLimit(1)
                .minimumScaleFactor(0.72)
                .padding(.top, 1)

            Text("已使用")
                .font(.system(size: compact ? 9.3 : 10, weight: .medium))
                .foregroundStyle(theme.cursorMetricSub)
                .lineLimit(1)
                .padding(.top, 0)
        }
        .padding(.horizontal, compact ? 6 : 9)
        .frame(maxWidth: .infinity, minHeight: 66, maxHeight: 66, alignment: .leading)
        .background(theme.cursorMetricBg, in: shape)
        .overlay(shape.strokeBorder(theme.cursorMetricBorder, lineWidth: 0.8))
        .overlay(
            shape.inset(by: 0.6)
                .strokeBorder(
                    LinearGradient(colors: [Color.white.opacity(theme.dark ? 0.08 : 0.55), .clear], startPoint: .top, endPoint: .center),
                    lineWidth: 0.7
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
        return HStack(spacing: 7) {
            FlyoutFactIcon(systemName: icon, theme: theme)
                .frame(width: 24, height: 24)

            Text(text)
                .font(.system(size: 13.5, weight: .semibold))
                .monospacedDigit()
                .foregroundStyle(theme.cursorFactText)
                .lineLimit(1)
                .minimumScaleFactor(0.66)

            Spacer(minLength: 0)
        }
        .padding(.horizontal, 9)
        .frame(maxWidth: .infinity, minHeight: FlyoutLayout.cursorFactsHeight, maxHeight: FlyoutLayout.cursorFactsHeight)
        .background(theme.cursorFactBg, in: shape)
        .overlay(shape.strokeBorder(theme.cursorFactBorder, lineWidth: 0.8))
    }

    private func cursorTrend(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                FlyoutTrendIcon(theme: theme)
                    .frame(width: 20, height: 20)

                Text("近 7 天趋势")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(theme.cursorTrendTitle)

                Spacer(minLength: 6)
                estimatePill(usage, theme: theme)
            }
            .frame(height: 22)

            FlyoutTrendChart(points: store.historyPoints, theme: theme)
                .frame(height: 60)
                .padding(.top, 3)

            FlyoutAxisLabels(points: store.historyPoints, theme: theme)
                .frame(height: 16)
                .padding(.top, 2)
        }
        .frame(height: FlyoutLayout.cursorTrendHeight, alignment: .top)
    }

    private func estimatePill(_ usage: UsageSnapshot, theme: FlyoutTheme) -> some View {
        let text = StatusText.formatEstimateCaption(usage)
        let style = estimateStyle(text, theme: theme)
        return HStack(spacing: 5) {
            Circle()
                .fill(style.dot)
                .frame(width: 4.5, height: 4.5)
            Text(text)
                .font(.system(size: 10.5, weight: .semibold))
                .lineLimit(1)
        }
        .foregroundStyle(style.text)
        .padding(.horizontal, 8)
        .frame(height: 20)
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
        .overlay(shape.strokeBorder(theme.doubaoBorder, lineWidth: 1))
        .overlay(
            shape.inset(by: 1)
                .strokeBorder(
                    LinearGradient(
                        colors: [theme.doubaoTopHighlight, Color.white.opacity(0.0)],
                        startPoint: .topLeading,
                        endPoint: .center
                    ),
                    lineWidth: 0.8
                )
        )
        .shadow(color: theme.doubaoCardShadow, radius: 10, x: 0, y: 4)
    }

    private func doubaoHeader(_ theme: FlyoutTheme) -> some View {
        HStack(spacing: 9) {
            PlatformAppIcon(kind: .doubao, dark: dark, size: 30)

            Text("豆包")
                .font(.system(size: 18.5, weight: .bold))
                .tracking(-0.3)
                .foregroundStyle(theme.doubaoTitle)

            if let membership = store.config.activeDoubaoAccount?.membershipType, !membership.isEmpty {
                Text(membership)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(theme.doubaoPillText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 9)
                    .frame(height: 23)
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
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(theme.doubaoPillText)
                .padding(.horizontal, 9)
                .frame(height: 23)
                .background(theme.doubaoPillBg, in: Capsule())
                .overlay(Capsule().strokeBorder(theme.doubaoPillBorder, lineWidth: 0.8))
                .disabled(store.doubaoLoginBusy)
            } else if let label = store.config.activeDoubaoAccount?.displayLabel, !label.isEmpty {
                Text(label)
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(theme.doubaoAccount)
                    .lineLimit(1)
            }
        }
        .frame(height: FlyoutLayout.cardHeaderHeight)
    }

    @ViewBuilder
    private func doubaoBody(_ theme: FlyoutTheme) -> some View {
        if let error = store.doubaoError {
            let shape = RoundedRectangle(cornerRadius: 13, style: .continuous)
            Text(error)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(theme.doubaoErrorText)
                .lineLimit(2)
                .padding(.horizontal, 12)
                .frame(maxWidth: .infinity, minHeight: FlyoutLayout.doubaoErrorHeight, maxHeight: FlyoutLayout.doubaoErrorHeight, alignment: .leading)
                .background(theme.doubaoErrorBg, in: shape)
                .overlay(shape.strokeBorder(theme.doubaoErrorBorder, lineWidth: 0.8))
        } else if let headline = doubaoHeadlineWindow {
            HStack(alignment: .center, spacing: 10) {
                doubaoHeadlineBlock(headline, theme: theme)
                doubaoDetailArea(headline, theme: theme)
            }
            .frame(height: FlyoutLayout.doubaoBodyHeight(rowCount: doubaoRows.count, hasError: false))
        } else {
            HStack(alignment: .center, spacing: 10) {
                VStack(alignment: .leading, spacing: 0) {
                    HStack(alignment: .center, spacing: 0) {
                        Text("—")
                            .font(.system(size: 40, weight: .bold))
                            .foregroundStyle(theme.doubaoLabel)
                            .frame(height: 43, alignment: .leading)
                        Spacer(minLength: 0)
                        FlyoutArtworkImage(image: FlyoutArtwork.mascot)
                            .frame(width: 44, height: 44)
                            .offset(y: 3)
                    }
                    .frame(height: 46)
                    Text("剩余额度")
                        .font(.system(size: 12.5, weight: .medium))
                        .foregroundStyle(theme.doubaoLabel)
                        .padding(.top, -2)
                    FlyoutBar(fraction: 0, colors: theme.doubaoBarColors, height: 8, track: theme.doubaoBarTrack)
                        .padding(.top, 6)
                }
                .frame(width: 140, alignment: .leading)

                ZStack {
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .fill(theme.doubaoDetailBg)
                        .overlay(
                            RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8)
                        )
                    Text("等待刷新…")
                        .font(.system(size: 11.5, weight: .medium))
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
                            .font(.system(size: 26, weight: .bold))
                            .tracking(-0.7)
                            .foregroundStyle(theme.doubaoNumber)
                    } else {
                        Text(FlyoutFormat.bigNumber(remaining))
                            .font(.system(size: 40, weight: .bold))
                            .tracking(-1.4)
                            .monospacedDigit()
                            .foregroundStyle(theme.doubaoNumber)
                            .lineLimit(1)
                            .minimumScaleFactor(0.62)
                            .layoutPriority(1)
                        Text("%")
                            .font(.system(size: 18, weight: .semibold))
                            .foregroundStyle(theme.doubaoLabel)
                    }
                }
                .frame(height: 43, alignment: .leading)

                Spacer(minLength: 0)

                FlyoutArtworkImage(image: FlyoutArtwork.mascot)
                    .frame(width: 48, height: 48)
                    .offset(y: 4)
                    .shadow(color: Color(hex: 0x8A6A3A, alpha: theme.dark ? 0.0 : 0.14), radius: 4, x: 0, y: 2)
            }
            .frame(height: 47)

            Text("剩余额度")
                .font(.system(size: 12.5, weight: .medium))
                .foregroundStyle(theme.doubaoLabel)
                .padding(.top, -2)

            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 8, track: theme.doubaoBarTrack)
                .padding(.top, 6)
        }
        .frame(width: 140, alignment: .leading)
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
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                Text(doubaoWindowLabel(window))
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(theme.doubaoDetailLabel)
                    .lineLimit(1)
                    .minimumScaleFactor(0.72)
                Spacer(minLength: 4)
                let caption = doubaoWindowCaption(window)
                if !caption.isEmpty {
                    Text(caption)
                        .font(.system(size: 9.8, weight: .medium))
                        .foregroundStyle(theme.doubaoDetailCaption)
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                }
            }
            .frame(height: 17)

            HStack(alignment: .firstTextBaseline, spacing: 4) {
                Text(doubaoBigValueText(window))
                    .font(.system(size: 23, weight: .bold))
                    .tracking(-0.4)
                    .monospacedDigit()
                    .foregroundStyle(theme.doubaoDetailValue)
                    .lineLimit(1)
                    .minimumScaleFactor(0.75)
                if !window.unlimited {
                    Text("剩余")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(theme.doubaoDetailCaption)
                }
                Spacer(minLength: 2)
                Text(doubaoUsedText(window))
                    .font(.system(size: 10.5, weight: .medium))
                    .monospacedDigit()
                    .foregroundStyle(theme.doubaoDetailSub)
                    .lineLimit(1)
            }
            .padding(.top, 2)

            Spacer(minLength: 3)

            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 6, track: theme.doubaoBarTrack)
        }
        .padding(.horizontal, 11)
        .padding(.vertical, 9)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(theme.doubaoDetailBg, in: shape)
        .overlay(shape.strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8))
        .overlay(alignment: .topTrailing) {
            FlyoutSparkle()
                .fill(theme.sparkleGold.opacity(theme.dark ? 0.5 : 0.65))
                .frame(width: 7, height: 7)
                .offset(x: -6, y: 6)
        }
        .shadow(color: theme.doubaoDetailShadow, radius: 4, x: 0, y: 2)
    }

    private func doubaoDetailRowsPanel(_ rows: [UsageWindow], theme: FlyoutTheme) -> some View {
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        return VStack(spacing: FlyoutLayout.doubaoDetailGap) {
            ForEach(rows, id: \.key) { window in
                doubaoDetailRow(window, theme: theme)
            }
        }
        .padding(.horizontal, 11)
        .padding(.vertical, FlyoutLayout.doubaoDetailPanelPad)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
        .background(theme.doubaoDetailBg, in: shape)
        .overlay(shape.strokeBorder(theme.doubaoDetailBorder, lineWidth: 0.8))
        .shadow(color: theme.doubaoDetailShadow, radius: 5, x: 0, y: 2)
    }

    private func doubaoDetailRow(_ window: UsageWindow, theme: FlyoutTheme) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        return VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 5) {
                Circle()
                    .fill(theme.doubaoAccent)
                    .frame(width: 5, height: 5)
                Text(doubaoRowLabel(window))
                    .font(.system(size: 10.8, weight: .semibold))
                    .foregroundStyle(theme.doubaoDetailLabel)
                    .lineLimit(1)
                    .minimumScaleFactor(0.85)
                let caption = doubaoRowCaption(window)
                if !caption.isEmpty {
                    Text(caption)
                        .font(.system(size: 9.8, weight: .medium))
                        .foregroundStyle(theme.doubaoDetailCaption)
                        .lineLimit(1)
                        .minimumScaleFactor(0.85)
                }
                Spacer(minLength: 4)
                Text(doubaoRemainingText(window))
                    .font(.system(size: 10.8, weight: .bold))
                    .monospacedDigit()
                    .foregroundStyle(theme.doubaoDetailValue)
                    .lineLimit(1)
            }
            FlyoutBar(fraction: remaining / 100, colors: theme.doubaoBarColors, height: 4, track: theme.doubaoBarTrack)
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
            HStack(spacing: 5.5) {
                Image(systemName: systemImage)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(theme.toolbarIcon)
                Text(title)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(theme.toolbarText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .frame(maxWidth: .infinity)
            .frame(height: FlyoutLayout.toolbarHeight)
            .background(theme.toolbarBg, in: shape)
            .overlay(shape.strokeBorder(theme.toolbarBorder, lineWidth: 0.8))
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
                    RadialGradient(
                        colors: [theme.panelGlowBlue, .clear],
                        center: .topTrailing,
                        startRadius: 0,
                        endRadius: geo.size.width * 0.88
                    )
                    RadialGradient(
                        colors: [theme.panelGlowGold, .clear],
                        center: UnitPoint(x: 0.84, y: 0.92),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.80
                    )
                    RadialGradient(
                        colors: [theme.panelGlowMint, .clear],
                        center: UnitPoint(x: 0.08, y: 0.44),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.68
                    )

                    // 轻盈的玻璃光斑与星点，让面板不显得平
                    Circle()
                        .fill(theme.panelGlowBlue.opacity(0.55))
                        .frame(width: 86, height: 86)
                        .blur(radius: 26)
                        .position(x: geo.size.width * 0.93, y: geo.size.height * 0.16)
                    Circle()
                        .fill(theme.panelGlowGold.opacity(0.55))
                        .frame(width: 70, height: 70)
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
                    RoundedRectangle(cornerRadius: 34, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [theme.cursorSheen, Color.white.opacity(0.0)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .frame(width: geo.size.width * 0.58, height: geo.size.height * 1.55)
                        .rotationEffect(.degrees(30))
                        .offset(x: geo.size.width * 0.58, y: -geo.size.height * 0.34)

                    RadialGradient(
                        colors: [theme.cursorGlow, .clear],
                        center: UnitPoint(x: 0.90, y: 0.06),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.62
                    )
                    RadialGradient(
                        colors: [Color.white.opacity(theme.dark ? 0.06 : 0.38), .clear],
                        center: UnitPoint(x: 0.10, y: 0.02),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.54
                    )
                    LinearGradient(
                        stops: [
                            .init(color: Color.white.opacity(0.0), location: 0.36),
                            .init(color: Color.white.opacity(theme.dark ? 0.022 : 0.24), location: 0.52),
                            .init(color: Color.white.opacity(theme.dark ? 0.035 : 0.16), location: 1.0),
                        ],
                        startPoint: .top,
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
                        endRadius: geo.size.width * 0.62
                    )
                    RadialGradient(
                        colors: [Color.white.opacity(theme.dark ? 0.045 : 0.42), .clear],
                        center: UnitPoint(x: 0.12, y: 0.04),
                        startRadius: 0,
                        endRadius: geo.size.width * 0.52
                    )
                    RoundedRectangle(cornerRadius: 34, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [theme.doubaoSheen, Color.white.opacity(0.0)],
                                startPoint: .top,
                                endPoint: .bottom
                            )
                        )
                        .frame(width: geo.size.width * 0.48, height: geo.size.height * 1.5)
                        .rotationEffect(.degrees(-28))
                        .offset(x: -geo.size.width * 0.36, y: -geo.size.height * 0.26)

                    // 2C 风格的金色流线与星屑背景
                    FlyoutArtworkImage(image: FlyoutArtwork.swirl)
                        .frame(width: min(geo.size.width * 0.78, 330), height: min(geo.size.width * 0.39, 165))
                        .opacity(theme.dark ? 0.22 : 0.64)
                        .position(x: geo.size.width * 0.79, y: geo.size.height * 0.60)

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
                    .frame(width: 8.0, height: 15.2)
                    .offset(y: -5.6)
                    .rotationEffect(.degrees(Double(index) * 60 + 30))
            }
            Circle()
                .fill(Color(hex: 0xF7F3E8, alpha: theme.dark ? 0.85 : 0.95))
                .frame(width: 3.4, height: 3.4)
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
    let theme: FlyoutTheme

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 6, style: .continuous)
                .fill(theme.cursorTrendIconBg)
            GeometryReader { geo in
                let w = geo.size.width
                let h = geo.size.height
                ZStack {
                    Path { path in
                        path.move(to: CGPoint(x: w * 0.20, y: h * 0.68))
                        path.addLine(to: CGPoint(x: w * 0.42, y: h * 0.44))
                        path.addLine(to: CGPoint(x: w * 0.58, y: h * 0.56))
                        path.addLine(to: CGPoint(x: w * 0.82, y: h * 0.27))
                    }
                    .stroke(theme.trendLine, style: StrokeStyle(lineWidth: 1.5, lineCap: .round, lineJoin: .round))
                    Circle()
                        .fill(theme.trendLine)
                        .frame(width: 3.2, height: 3.2)
                        .position(x: w * 0.82, y: h * 0.27)
                }
            }
        }
        .overlay(
            RoundedRectangle(cornerRadius: 6, style: .continuous)
                .strokeBorder(Color.white.opacity(theme.dark ? 0.06 : 0.45), lineWidth: 0.6)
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

    private var gradient: LinearGradient {
        switch kind {
        case .cursor:
            return LinearGradient(
                colors: [Color(hex: 0x74A6FF), Color(hex: 0x477BF2), Color(hex: 0x315DD8)],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
        case .doubao:
            return LinearGradient(
                colors: [Color(hex: 0xEFD6A8), Color(hex: 0xDFC08A), Color(hex: 0xD1AA70)],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
        }
    }

    private var shadowColor: Color {
        switch kind {
        case .cursor: return Color(hex: 0x2E5FE0, alpha: colorScheme == .dark ? 0.28 : 0.26)
        case .doubao: return Color(hex: 0xA97838, alpha: colorScheme == .dark ? 0.20 : 0.22)
        }
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: size * 0.30, style: .continuous)
        return ZStack {
            shape.fill(gradient)
            shape.fill(
                LinearGradient(
                    colors: [Color.white.opacity(kind == .cursor ? 0.30 : 0.36), Color.white.opacity(0.0)],
                    startPoint: .topLeading,
                    endPoint: .center
                )
            )
            shape.fill(
                LinearGradient(
                    colors: [Color.black.opacity(0.0), Color.black.opacity(kind == .doubao ? 0.10 : 0.14)],
                    startPoint: .center,
                    endPoint: .bottomTrailing
                )
            )
            glyph
                .frame(width: size * (kind == .cursor ? 0.64 : 0.68), height: size * (kind == .cursor ? 0.64 : 0.68))
            shape.strokeBorder(
                LinearGradient(
                    colors: [Color.white.opacity(0.66), Color.white.opacity(0.12)],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                ),
                lineWidth: 0.9
            )
        }
        .frame(width: size, height: size)
        .shadow(color: shadowColor, radius: 4, x: 0, y: 2)
    }

    @ViewBuilder
    private var glyph: some View {
        switch kind {
        case .cursor: CursorCubeGlyph()
        case .doubao: DoubaoMascotGlyph()
        }
    }
}

private struct CursorCubeGlyph: View {
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            ZStack {
                Path { path in
                    path.move(to: CGPoint(x: w * 0.50, y: h * 0.04))
                    path.addLine(to: CGPoint(x: w * 0.94, y: h * 0.27))
                    path.addLine(to: CGPoint(x: w * 0.50, y: h * 0.50))
                    path.addLine(to: CGPoint(x: w * 0.06, y: h * 0.27))
                    path.closeSubpath()
                }
                .fill(Color.white)

                Path { path in
                    path.move(to: CGPoint(x: w * 0.06, y: h * 0.31))
                    path.addLine(to: CGPoint(x: w * 0.50, y: h * 0.54))
                    path.addLine(to: CGPoint(x: w * 0.50, y: h * 0.96))
                    path.addLine(to: CGPoint(x: w * 0.06, y: h * 0.73))
                    path.closeSubpath()
                }
                .fill(Color.white.opacity(0.84))

                Path { path in
                    path.move(to: CGPoint(x: w * 0.94, y: h * 0.31))
                    path.addLine(to: CGPoint(x: w * 0.50, y: h * 0.54))
                    path.addLine(to: CGPoint(x: w * 0.50, y: h * 0.96))
                    path.addLine(to: CGPoint(x: w * 0.94, y: h * 0.73))
                    path.closeSubpath()
                }
                .fill(Color.white.opacity(0.58))
            }
        }
    }
}

private struct DoubaoMascotGlyph: View {
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            ZStack {
                // soft blob body, side nubs and a little top curl
                ZStack {
                    Ellipse()
                        .fill(Color.white)
                        .frame(width: w * 0.26, height: h * 0.25)
                        .position(x: w * 0.15, y: h * 0.57)
                    Ellipse()
                        .fill(Color.white)
                        .frame(width: w * 0.27, height: h * 0.24)
                        .position(x: w * 0.85, y: h * 0.55)
                    RoundedRectangle(cornerRadius: w * 0.40, style: .continuous)
                        .fill(Color.white)
                        .frame(width: w * 0.75, height: h * 0.68)
                        .position(x: w * 0.50, y: h * 0.59)
                    Capsule()
                        .fill(Color.white)
                        .frame(width: w * 0.14, height: h * 0.27)
                        .rotationEffect(.degrees(22))
                        .position(x: w * 0.55, y: h * 0.18)
                }
                .compositingGroup()
                .shadow(color: Color.black.opacity(0.18), radius: 1.6, x: 0, y: 1.1)

                Circle()
                    .fill(Color(hex: 0xE89A86, alpha: 0.62))
                    .frame(width: w * 0.13, height: w * 0.10)
                    .position(x: w * 0.27, y: h * 0.65)
                Circle()
                    .fill(Color(hex: 0xE89A86, alpha: 0.62))
                    .frame(width: w * 0.13, height: w * 0.10)
                    .position(x: w * 0.73, y: h * 0.65)

                HStack(spacing: w * 0.19) {
                    Capsule()
                        .fill(Color(hex: 0x7A4A1E))
                        .frame(width: w * 0.08, height: h * 0.135)
                    Capsule()
                        .fill(Color(hex: 0x7A4A1E))
                        .frame(width: w * 0.08, height: h * 0.135)
                }
                .position(x: w * 0.50, y: h * 0.54)

                Capsule()
                    .fill(Color(hex: 0x7A4A1E))
                    .frame(width: w * 0.10, height: h * 0.045)
                    .position(x: w * 0.50, y: h * 0.68)

                Circle()
                    .fill(Color.white.opacity(0.88))
                    .frame(width: w * 0.10, height: w * 0.10)
                    .position(x: w * 0.92, y: h * 0.36)
            }
        }
    }
}

// MARK: - Bars & charts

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

private struct FlyoutTrendChart: View {
    let points: [HistoryPoint]
    let theme: FlyoutTheme

    var body: some View {
        GeometryReader { geo in
            let width = geo.size.width
            let height = geo.size.height
            let insetX: CGFloat = 4
            let insetY: CGFloat = 4
            let plotWidth = max(1, width - insetX * 2)
            let plotHeight = max(1, height - insetY * 2)
            let plot = SparklineGeometry.layout(
                points,
                width: Double(plotWidth),
                height: Double(plotHeight),
                nowTs: Date().timeIntervalSince1970
            )

            ZStack {
                gridLine(at: insetY + plotHeight * 0.25, width: width, insetX: insetX)
                gridLine(at: insetY + plotHeight * 0.50, width: width, insetX: insetX)
                gridLine(at: insetY + plotHeight * 0.75, width: width, insetX: insetX)

                if plot.points.count >= 2 {
                    let mapped = plot.points.map { CGPoint(x: $0.x + insetX, y: $0.y + insetY) }

                    smoothAreaPath(mapped, floorY: height - 1)
                        .fill(areaFill())

                    smoothLinePath(mapped)
                        .stroke(
                            theme.trendLine,
                            style: StrokeStyle(lineWidth: 2, lineCap: .round, lineJoin: .round)
                        )

                    if mapped.count <= 12 {
                        ForEach(Array(mapped.enumerated()), id: \.offset) { index, point in
                            if index < mapped.count - 1 {
                                Circle()
                                    .fill(theme.trendDotCore)
                                    .frame(width: 5.4, height: 5.4)
                                    .overlay(Circle().stroke(theme.trendLine, lineWidth: 1.8))
                                    .position(point)
                            }
                        }
                    }

                    if let last = mapped.last {
                        Circle()
                            .fill(theme.trendLine)
                            .frame(width: 8.4, height: 8.4)
                            .overlay(Circle().stroke(theme.trendDotCore, lineWidth: 2))
                            .shadow(color: theme.trendLine.opacity(theme.dark ? 0.25 : 0.18), radius: 3, x: 0, y: 1)
                            .position(last)
                    }
                } else {
                    Text(SparklineCopy.emptyHint)
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(theme.trendAxis)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
        }
    }

    private func gridLine(at y: CGFloat, width: CGFloat, insetX: CGFloat) -> some View {
        Path { path in
            path.move(to: CGPoint(x: insetX, y: y))
            path.addLine(to: CGPoint(x: width - insetX, y: y))
        }
        .stroke(theme.trendGrid, style: StrokeStyle(lineWidth: 0.7, dash: [3, 4]))
    }

    private func smoothLinePath(_ points: [CGPoint]) -> Path {
        var path = Path()
        guard let first = points.first else { return path }
        path.move(to: first)
        guard points.count > 1 else { return path }
        for index in 0..<(points.count - 1) {
            let p0 = points[max(index - 1, 0)]
            let p1 = points[index]
            let p2 = points[index + 1]
            let p3 = points[min(index + 2, points.count - 1)]
            let c1 = CGPoint(x: p1.x + (p2.x - p0.x) / 6, y: p1.y + (p2.y - p0.y) / 6)
            let c2 = CGPoint(x: p2.x - (p3.x - p1.x) / 6, y: p2.y - (p3.y - p1.y) / 6)
            path.addCurve(to: p2, control1: c1, control2: c2)
        }
        return path
    }

    private func smoothAreaPath(_ points: [CGPoint], floorY: CGFloat) -> Path {
        var path = smoothLinePath(points)
        guard let first = points.first, let last = points.last else { return path }
        path.addLine(to: CGPoint(x: last.x, y: floorY))
        path.addLine(to: CGPoint(x: first.x, y: floorY))
        path.closeSubpath()
        return path
    }

    private func areaFill() -> LinearGradient {
        LinearGradient(
            colors: [
                theme.trendLine.opacity(theme.dark ? 0.36 : 0.34),
                theme.trendLine.opacity(theme.dark ? 0.05 : 0.035),
            ],
            startPoint: .top,
            endPoint: .bottom
        )
    }
}

private struct FlyoutAxisLabels: View {
    let points: [HistoryPoint]
    let theme: FlyoutTheme

    var body: some View {
        let labels = FlyoutFormat.axisLabels(points)
        Group {
            if labels.isEmpty {
                Text("近 7 天")
                    .font(.system(size: 10.3, weight: .medium))
                    .foregroundStyle(theme.trendAxis)
                    .frame(maxWidth: .infinity, alignment: .leading)
            } else if labels.count == 1 {
                Text(labels[0])
                    .font(.system(size: 10.3, weight: .medium))
                    .monospacedDigit()
                    .foregroundStyle(theme.trendAxis)
                    .frame(maxWidth: .infinity, alignment: .leading)
            } else {
                HStack(spacing: 0) {
                    ForEach(Array(labels.enumerated()), id: \.offset) { index, label in
                        Text(label)
                            .font(.system(size: 10.3, weight: .medium))
                            .monospacedDigit()
                            .foregroundStyle(theme.trendAxis)
                            .lineLimit(1)
                            .fixedSize(horizontal: true, vertical: false)
                            .frame(
                                maxWidth: .infinity,
                                alignment: index == 0 ? .leading : (index == labels.count - 1 ? .trailing : .center)
                            )
                    }
                }
            }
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