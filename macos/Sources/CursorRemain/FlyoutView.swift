import AppKit
import Combine
import CursorTokenCore
import SwiftUI

/// 3A 亮色 Bento 弹窗的尺寸与高度计算。
/// 视图内部每个区块都使用固定高度，窗口控制器据此同步 NSPanel 尺寸。
enum FlyoutLayout {
    static let width: CGFloat = 448
    static let cornerRadius: CGFloat = 22
    static let padding: CGFloat = 18
    static let headerHeight: CGFloat = 34
    static let headerGap: CGFloat = 12
    static let cardGap: CGFloat = 12
    static let cardRadius: CGFloat = 16
    static let cardPadding: CGFloat = 14
    static let cardHeaderHeight: CGFloat = 24
    static let cardHeaderGap: CGFloat = 10
    static let cardSectionGap: CGFloat = 10
    static let cursorHeroHeight: CGFloat = 72
    static let cursorFactsHeight: CGFloat = 30
    static let cursorTrendHeight: CGFloat = 70
    static let cursorErrorHeight: CGFloat = 48
    static let doubaoDetailRowHeight: CGFloat = 30
    static let doubaoDetailGap: CGFloat = 6
    static let doubaoBodyMinHeight: CGFloat = 66
    static let doubaoErrorHeight: CGFloat = 48
    static let toolbarHeight: CGFloat = 32
    static let toolbarGap: CGFloat = 12

    static let size = CGSize(width: width, height: 380)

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
        if others == 0 { return doubaoBodyMinHeight }
        return max(
            doubaoBodyMinHeight,
            CGFloat(others) * doubaoDetailRowHeight + CGFloat(others - 1) * doubaoDetailGap
        )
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
            return ("calendar", "重置 \(StatusText.formatResetDate(reset))")
        }
        guard let end = usage.billingCycleEnd else { return nil }
        return (
            "calendar",
            "\(StatusText.cycleEndLabel(usage)) \(StatusText.formatResetDate(end, includeTime: usage.billingCycleEndOverridden))"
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
}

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
        VStack(spacing: 0) {
            header
            cursorCard
                .padding(.top, FlyoutLayout.headerGap)
            if showsDoubao {
                doubaoCard
                    .padding(.top, FlyoutLayout.cardGap)
            }
            toolBar
                .padding(.top, FlyoutLayout.toolbarGap)
        }
        .padding(FlyoutLayout.padding)
        .frame(width: FlyoutLayout.width, height: contentHeight, alignment: .top)
        .background(FlyoutPanelBackground(dark: dark))
        .clipShape(RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cornerRadius, style: .continuous)
                .strokeBorder(Color.primary.opacity(dark ? 0.12 : 0.08), lineWidth: 0.6)
        )
    }

    // MARK: - 顶部标题

    private var header: some View {
        HStack(spacing: 9) {
            FlyoutBrandMark(dark: dark)
            VStack(alignment: .leading, spacing: 1) {
                Text("余量看板")
                    .font(.system(size: 15, weight: .semibold))
                Text("多平台额度总览")
                    .font(.system(size: 10))
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            HStack(spacing: 4) {
                Image(systemName: "clock")
                    .font(.system(size: 9.5, weight: .medium))
                Text(headerUpdatedText)
                    .font(.system(size: 10, weight: .medium))
                    .monospacedDigit()
            }
            .foregroundStyle(.secondary)
        }
        .frame(height: FlyoutLayout.headerHeight)
    }

    private var headerUpdatedText: String {
        if let clock = FlyoutFormat.clock(store.updatedAt) {
            return "\(clock) 更新"
        }
        return "等待更新"
    }

    // MARK: - 配色

    private var cursorAccent: Color {
        dark ? Color(red: 0.48, green: 0.70, blue: 1.0) : Color(red: 0.09, green: 0.42, blue: 0.94)
    }

    private var cursorBorder: Color {
        dark ? Color(red: 0.28, green: 0.48, blue: 0.84).opacity(0.52) : Color(red: 0.67, green: 0.81, blue: 0.97).opacity(0.9)
    }

    private var cursorCardBackground: LinearGradient {
        let colors: [Color] = dark
            ? [Color(red: 0.105, green: 0.145, blue: 0.215), Color(red: 0.085, green: 0.115, blue: 0.17)]
            : [Color(red: 0.955, green: 0.975, blue: 1.0), Color(red: 0.915, green: 0.947, blue: 0.985)]
        return LinearGradient(colors: colors, startPoint: .topLeading, endPoint: .bottomTrailing)
    }

    private var cursorBadgeGradient: LinearGradient {
        LinearGradient(
            colors: [Color(red: 0.15, green: 0.46, blue: 0.98), Color(red: 0.20, green: 0.68, blue: 0.86)],
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }

    private var cursorBarColors: [Color] {
        [Color(red: 0.14, green: 0.45, blue: 0.96), Color(red: 0.24, green: 0.74, blue: 0.67)]
    }

    private var doubaoAccent: Color {
        dark ? Color(red: 1.0, green: 0.74, blue: 0.36) : Color(red: 0.72, green: 0.43, blue: 0.02)
    }

    private var doubaoBorder: Color {
        dark ? Color(red: 0.62, green: 0.44, blue: 0.16).opacity(0.55) : Color(red: 0.91, green: 0.76, blue: 0.49).opacity(0.95)
    }

    private var doubaoCardBackground: LinearGradient {
        let colors: [Color] = dark
            ? [Color(red: 0.165, green: 0.135, blue: 0.085), Color(red: 0.12, green: 0.10, blue: 0.065)]
            : [Color(red: 1.0, green: 0.972, blue: 0.895), Color(red: 1.0, green: 0.945, blue: 0.84)]
        return LinearGradient(colors: colors, startPoint: .topLeading, endPoint: .bottomTrailing)
    }

    private var doubaoBadgeGradient: LinearGradient {
        LinearGradient(
            colors: [Color(red: 0.98, green: 0.72, blue: 0.23), Color(red: 0.90, green: 0.53, blue: 0.10)],
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }

    private var doubaoBarColors: [Color] {
        [Color(red: 0.98, green: 0.72, blue: 0.26), Color(red: 0.89, green: 0.52, blue: 0.10)]
    }

    private func tileFill(_ tint: Color? = nil) -> Color {
        if dark {
            return Color.white.opacity(0.065)
        }
        return Color.white.opacity(tint == nil ? 0.56 : 0.50)
    }

    // MARK: - Cursor 卡片

    private var cursorCard: some View {
        VStack(alignment: .leading, spacing: 0) {
            cursorHeader
            if cursorReady, let usage = store.displayUsage {
                cursorHero(usage)
                    .padding(.top, FlyoutLayout.cardHeaderGap)
                if cursorFactCount > 0 {
                    cursorFacts(usage)
                        .padding(.top, FlyoutLayout.cardSectionGap)
                }
                cursorTrend(usage)
                    .padding(.top, FlyoutLayout.cardSectionGap)
            } else {
                cursorErrorBody
                    .padding(.top, FlyoutLayout.cardHeaderGap)
            }
        }
        .padding(FlyoutLayout.cardPadding)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .frame(height: cursorCardHeight, alignment: .top)
        .background(cursorCardBackground, in: RoundedRectangle(cornerRadius: FlyoutLayout.cardRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cardRadius, style: .continuous)
                .strokeBorder(cursorBorder, lineWidth: 1)
        )
    }

    private var cursorHeader: some View {
        HStack(spacing: 7) {
            ZStack {
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(cursorBadgeGradient)
                Image(systemName: "cursorarrow")
                    .font(.system(size: 11, weight: .bold))
                    .foregroundStyle(.white)
            }
            .frame(width: 24, height: 24)

            Text("Cursor")
                .font(.system(size: 13.5, weight: .semibold))
                .foregroundStyle(.primary)

            if let pill = cursorPlanPill {
                Text(pill)
                    .font(.system(size: 9.5, weight: .medium))
                    .foregroundStyle(cursorAccent)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 7)
                    .frame(height: 19)
                    .background(cursorAccent.opacity(dark ? 0.20 : 0.10), in: Capsule())
                    .overlay(Capsule().strokeBorder(cursorAccent.opacity(dark ? 0.34 : 0.16), lineWidth: 0.5))
            }

            Spacer(minLength: 4)

            if cursorReady {
                Button {
                    store.openDashboard()
                } label: {
                    Image(systemName: "arrow.up.right")
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundStyle(cursorAccent)
                        .frame(width: 22, height: 22)
                        .background(cursorAccent.opacity(dark ? 0.18 : 0.09), in: Circle())
                }
                .buttonStyle(.plain)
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
            items.append(CursorMetric(id: "first-party", title: "First-party", percent: auto, color: Color(red: 0.12, green: 0.62, blue: 0.57)))
        }
        if let api = usage.apiPercentUsed {
            items.append(CursorMetric(id: "api", title: "API", percent: api, color: Color(red: 0.46, green: 0.55, blue: 0.69)))
        }
        if let grok = usage.grokBotPercentUsed {
            items.append(CursorMetric(id: "grok", title: "Grok Bot", percent: grok, color: Color(red: 0.39, green: 0.43, blue: 0.90)))
        }
        return items
    }

    private func cursorHero(_ usage: UsageSnapshot) -> some View {
        HStack(alignment: .center, spacing: 10) {
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .firstTextBaseline, spacing: 1) {
                    if usage.isUnlimited {
                        Text("不限量")
                            .font(.system(size: 30, weight: .bold, design: .rounded))
                            .foregroundStyle(.primary)
                    } else {
                        Text(FlyoutFormat.bigNumber(usage.remainingPercent))
                            .font(.system(size: 36, weight: .bold, design: .rounded))
                            .monospacedDigit()
                            .foregroundStyle(.primary)
                            .lineLimit(1)
                            .minimumScaleFactor(0.62)
                        Text("%")
                            .font(.system(size: 15, weight: .semibold, design: .rounded))
                            .foregroundStyle(.secondary)
                    }
                }
                .frame(height: 44, alignment: .leading)

                Text(usage.isXSubscription ? "本周剩余" : "本期剩余")
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(.secondary)
                    .padding(.top, 1)

                FlyoutBar(
                    fraction: usage.isUnlimited ? 1 : usage.remainingPercent / 100,
                    colors: cursorBarColors,
                    height: 6
                )
                .padding(.top, 7)
            }
            .frame(width: 132, alignment: .leading)

            Spacer(minLength: 0)

            if !cursorMetrics.isEmpty {
                HStack(spacing: 6) {
                    ForEach(cursorMetrics) { metric in
                        cursorMetricTile(metric)
                    }
                }
            }
        }
        .frame(height: FlyoutLayout.cursorHeroHeight, alignment: .center)
    }

    private func cursorMetricTile(_ metric: CursorMetric) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 4) {
                Circle()
                    .fill(metric.color)
                    .frame(width: 5, height: 5)
                Text(metric.title)
                    .font(.system(size: 9, weight: .medium))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.72)
            }
            HStack(alignment: .firstTextBaseline, spacing: 3) {
                Text(FlyoutFormat.percent(metric.percent))
                    .font(.system(size: 15, weight: .semibold, design: .rounded))
                    .monospacedDigit()
                    .lineLimit(1)
                    .minimumScaleFactor(0.75)
                Text("已用")
                    .font(.system(size: 8))
                    .foregroundStyle(.tertiary)
            }
            FlyoutBar(fraction: metric.percent / 100, colors: [metric.color, metric.color], height: 3)
        }
        .padding(.horizontal, 7)
        .padding(.vertical, 6)
        .frame(maxWidth: .infinity, minHeight: 50, alignment: .leading)
        .background(tileFill(), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .strokeBorder(cursorBorder.opacity(dark ? 0.55 : 0.6), lineWidth: 0.6)
        )
    }

    private func cursorFacts(_ usage: UsageSnapshot) -> some View {
        HStack(spacing: 8) {
            if let primary = FlyoutFormat.cursorPrimaryFact(usage) {
                cursorFactTile(icon: primary.icon, text: primary.text)
            }
            if let reset = FlyoutFormat.cursorResetFact(usage) {
                cursorFactTile(icon: reset.icon, text: reset.text)
            }
        }
        .frame(height: FlyoutLayout.cursorFactsHeight)
    }

    private func cursorFactTile(icon: String, text: String) -> some View {
        HStack(spacing: 5) {
            Image(systemName: icon)
                .font(.system(size: 10, weight: .medium))
                .foregroundStyle(cursorAccent)
                .frame(width: 14)
            Text(text)
                .font(.system(size: 10.5, weight: .medium))
                .monospacedDigit()
                .foregroundStyle(.primary)
                .lineLimit(1)
                .minimumScaleFactor(0.78)
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 9)
        .frame(maxWidth: .infinity, minHeight: FlyoutLayout.cursorFactsHeight)
        .background(tileFill(), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .strokeBorder(cursorBorder.opacity(dark ? 0.5 : 0.45), lineWidth: 0.6)
        )
    }

    private func cursorTrend(_ usage: UsageSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 5) {
                Image(systemName: "chart.line.uptrend.xyaxis")
                    .font(.system(size: 9.5, weight: .medium))
                    .foregroundStyle(.secondary)
                Text("近 7 天趋势")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)
                Spacer(minLength: 6)
                estimatePill(usage)
            }
            .frame(height: 18)

            FlyoutTrendChart(points: store.historyPoints)
                .frame(height: 36)
                .padding(.top, 4)

            HStack(spacing: 6) {
                Text(trendText)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                Spacer(minLength: 4)
                Text(trendRangeText)
                    .lineLimit(1)
            }
            .font(.system(size: 8.5, weight: .medium))
            .foregroundStyle(.tertiary)
            .monospacedDigit()
            .frame(height: 10)
            .padding(.top, 2)
        }
        .frame(height: FlyoutLayout.cursorTrendHeight, alignment: .top)
    }

    private func estimatePill(_ usage: UsageSnapshot) -> some View {
        let text = StatusText.formatEstimateCaption(usage)
        let tone = estimateToneColor(text)
        return Text(text)
            .font(.system(size: 9, weight: .medium))
            .foregroundStyle(tone)
            .lineLimit(1)
            .padding(.horizontal, 6)
            .frame(height: 16)
            .background(tone.opacity(dark ? 0.18 : 0.11), in: Capsule())
    }

    private func estimateToneColor(_ text: String) -> Color {
        if text.contains("撑到") || text.contains("可撑过") {
            return Color(red: 0.13, green: 0.64, blue: 0.40)
        }
        if text.contains("耗尽") || text.contains("紧张") {
            return Color(red: 0.88, green: 0.25, blue: 0.20)
        }
        return Color(nsColor: .secondaryLabelColor)
    }

    private var cursorErrorBody: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(StatusText.formatFlyoutError(store.displayError ?? store.errorMessage))
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
                .lineLimit(2)
            Button(UsageParser.dashboardLinkLabel(store.displayUsage)) {
                store.openDashboard()
            }
            .buttonStyle(.plain)
            .font(.system(size: 10, weight: .medium))
            .foregroundStyle(cursorAccent)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .frame(height: FlyoutLayout.cursorErrorHeight, alignment: .topLeading)
    }

    private var trendText: String {
        let points = store.historyPoints
        return SparklineGeometry.trendSummary(
            points: points,
            dailyAvg: store.dailyAvgBurn,
            current: store.displayUsage?.remainingPercent ?? points.last?.remaining,
            nowTs: Date().timeIntervalSince1970
        )
    }

    private var trendRangeText: String {
        let points = store.historyPoints
        guard let first = points.first?.ts, let last = points.last?.ts, last > first else {
            return "近 7 天"
        }
        return "\(FlyoutFormat.shortDay(first))–\(FlyoutFormat.shortDay(last))"
    }

    // MARK: - 豆包卡片

    private var doubaoCard: some View {
        VStack(alignment: .leading, spacing: 0) {
            doubaoHeader
            doubaoBody
                .padding(.top, FlyoutLayout.cardHeaderGap)
        }
        .padding(FlyoutLayout.cardPadding)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .frame(height: doubaoCardHeight, alignment: .top)
        .background(doubaoCardBackground, in: RoundedRectangle(cornerRadius: FlyoutLayout.cardRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FlyoutLayout.cardRadius, style: .continuous)
                .strokeBorder(doubaoBorder, lineWidth: 1)
        )
    }

    private var doubaoHeader: some View {
        HStack(spacing: 7) {
            ZStack {
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(doubaoBadgeGradient)
                Image(systemName: "sparkles")
                    .font(.system(size: 11, weight: .bold))
                    .foregroundStyle(.white)
            }
            .frame(width: 24, height: 24)

            Text("豆包")
                .font(.system(size: 13.5, weight: .semibold))
                .foregroundStyle(.primary)

            if let membership = store.config.activeDoubaoAccount?.membershipType, !membership.isEmpty {
                Text(membership)
                    .font(.system(size: 9.5, weight: .medium))
                    .foregroundStyle(doubaoAccent)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .padding(.horizontal, 7)
                    .frame(height: 19)
                    .background(doubaoAccent.opacity(dark ? 0.20 : 0.10), in: Capsule())
                    .overlay(Capsule().strokeBorder(doubaoAccent.opacity(dark ? 0.34 : 0.16), lineWidth: 0.5))
            }

            Spacer(minLength: 4)

            if store.doubaoError != nil {
                Button(store.doubaoLoginBusy ? "正在登录…" : "重新登录") {
                    FlyoutWindowController.shared.close()
                    store.reloginActiveDoubao()
                }
                .buttonStyle(.plain)
                .font(.system(size: 10, weight: .medium))
                .foregroundStyle(doubaoAccent)
                .padding(.horizontal, 8)
                .frame(height: 22)
                .background(doubaoAccent.opacity(dark ? 0.18 : 0.10), in: Capsule())
                .disabled(store.doubaoLoginBusy)
            } else if let label = store.config.activeDoubaoAccount?.displayLabel, !label.isEmpty {
                Text(label)
                    .font(.system(size: 10))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
        }
        .frame(height: FlyoutLayout.cardHeaderHeight)
    }

    @ViewBuilder
    private var doubaoBody: some View {
        if let error = store.doubaoError {
            Text(error)
                .font(.system(size: 10.5))
                .foregroundStyle(.red)
                .lineLimit(3)
                .frame(maxWidth: .infinity, alignment: .leading)
                .frame(height: FlyoutLayout.doubaoErrorHeight, alignment: .topLeading)
        } else if let headline = doubaoHeadlineWindow {
            HStack(alignment: .center, spacing: 10) {
                doubaoHeadlineBlock(headline)
                doubaoDetailArea(headline)
            }
            .frame(height: FlyoutLayout.doubaoBodyHeight(rowCount: doubaoRows.count, hasError: false))
        } else {
            HStack(alignment: .center, spacing: 10) {
                VStack(alignment: .leading, spacing: 0) {
                    Text("—")
                        .font(.system(size: 36, weight: .bold, design: .rounded))
                        .foregroundStyle(.secondary)
                        .frame(height: 44, alignment: .leading)
                    Text("剩余额度")
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(.secondary)
                        .padding(.top, 1)
                    FlyoutBar(fraction: 0, colors: doubaoBarColors, height: 6)
                        .padding(.top, 7)
                }
                .frame(width: 132, alignment: .leading)

                Spacer(minLength: 0)

                Text("等待刷新…")
                    .font(.system(size: 10.5))
                    .foregroundStyle(.secondary)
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

    private func doubaoHeadlineBlock(_ window: UsageWindow) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        return VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .firstTextBaseline, spacing: 1) {
                if window.unlimited {
                    Text("不限量")
                        .font(.system(size: 28, weight: .bold, design: .rounded))
                        .foregroundStyle(.primary)
                } else {
                    Text(FlyoutFormat.bigNumber(remaining))
                        .font(.system(size: 36, weight: .bold, design: .rounded))
                        .monospacedDigit()
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                        .minimumScaleFactor(0.62)
                    Text("%")
                        .font(.system(size: 15, weight: .semibold, design: .rounded))
                        .foregroundStyle(.secondary)
                }
            }
            .frame(height: 44, alignment: .leading)

            Text("剩余额度")
                .font(.system(size: 10, weight: .medium))
                .foregroundStyle(.secondary)
                .padding(.top, 1)

            FlyoutBar(fraction: remaining / 100, colors: doubaoBarColors, height: 6)
                .padding(.top, 7)
        }
        .frame(width: 132, alignment: .leading)
    }

    @ViewBuilder
    private func doubaoDetailArea(_ headline: UsageWindow) -> some View {
        let others = doubaoRows.filter { $0.key != headline.key }
        if others.isEmpty {
            doubaoDetailTile(headline)
        } else if others.count == 1, let only = others.first {
            doubaoDetailTile(only)
        } else {
            VStack(spacing: FlyoutLayout.doubaoDetailGap) {
                ForEach(others, id: \.key) { window in
                    doubaoDetailRow(window)
                }
            }
        }
    }

    private func doubaoDetailTile(_ window: UsageWindow) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        return VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 5) {
                Text(doubaoWindowLabel(window))
                    .font(.system(size: 9.5, weight: .medium))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.72)
                Spacer(minLength: 4)
                let caption = doubaoWindowCaption(window)
                if !caption.isEmpty {
                    Text(caption)
                        .font(.system(size: 8.5))
                        .foregroundStyle(.tertiary)
                        .lineLimit(1)
                }
            }

            HStack(alignment: .firstTextBaseline, spacing: 4) {
                Text(doubaoUsedText(window))
                    .font(.system(size: 10.5, weight: .semibold))
                    .monospacedDigit()
                if !window.unlimited {
                    Text("·")
                        .foregroundStyle(.tertiary)
                    Text("剩 \(FlyoutFormat.percent(remaining, showLessThanOne: window.lessThanOnePercent))")
                        .font(.system(size: 10.5, weight: .semibold))
                        .monospacedDigit()
                        .foregroundStyle(doubaoAccent)
                }
                Spacer(minLength: 0)
            }

            FlyoutBar(fraction: remaining / 100, colors: doubaoBarColors, height: 4)
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 7)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .background(tileFill(Color(red: 0.97, green: 0.75, blue: 0.30)), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(doubaoBorder.opacity(dark ? 0.55 : 0.55), lineWidth: 0.6)
        )
    }

    private func doubaoDetailRow(_ window: UsageWindow) -> some View {
        let remaining = window.unlimited ? 100 : max(0, min(100, 100 - window.usedPercent))
        return VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 5) {
                Circle()
                    .fill(doubaoAccent)
                    .frame(width: 5, height: 5)
                Text(doubaoWindowLabel(window))
                    .font(.system(size: 9.5, weight: .medium))
                    .foregroundStyle(.primary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.78)
                let caption = doubaoWindowCaption(window)
                if !caption.isEmpty {
                    Text(caption)
                        .font(.system(size: 8.5))
                        .foregroundStyle(.tertiary)
                        .lineLimit(1)
                }
                Spacer(minLength: 4)
                Text(doubaoRemainingText(window))
                    .font(.system(size: 10, weight: .semibold))
                    .monospacedDigit()
                    .foregroundStyle(doubaoAccent)
                    .lineLimit(1)
            }
            FlyoutBar(fraction: remaining / 100, colors: doubaoBarColors, height: 3)
        }
        .frame(height: FlyoutLayout.doubaoDetailRowHeight, alignment: .center)
    }

    private func doubaoWindowLabel(_ window: UsageWindow) -> String {
        guard let count = window.count, count > 1 else { return window.label }
        return "\(window.label)（\(count) 项）"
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
        let text = UsageParser.doubaoResetText(window)
        return text.isEmpty ? "开始使用后计时" : text
    }

    private func doubaoExpiryCaption(_ iso: String) -> String {
        guard let date = AccountSync.parseIso(iso) else { return "" }
        let formatter = DateFormatter()
        let sameYear = Calendar.current.component(.year, from: date) == Calendar.current.component(.year, from: Date())
        formatter.dateFormat = sameYear ? "M-d" : "yyyy-M-d"
        return "· \(formatter.string(from: date)) 到期"
    }

    // MARK: - 底部操作

    private var toolBar: some View {
        HStack(spacing: 8) {
            toolButton("复制", "doc.on.doc") { store.copySummary() }
            toolButton("刷新", "arrow.clockwise") { store.requestRefresh() }
            toolButton("明细", "list.bullet.rectangle") {
                FlyoutWindowController.shared.close()
                store.openCloudWeb()
            }
            toolButton(StatusText.flyoutSettingsTitle(store.errorMessage), "gearshape") {
                FlyoutWindowController.shared.close()
                store.openSettings(focusToken: false)
            }
        }
        .frame(height: FlyoutLayout.toolbarHeight)
    }

    private func toolButton(_ title: String, _ systemImage: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 4) {
                Image(systemName: systemImage)
                    .font(.system(size: 10, weight: .medium))
                Text(title)
                    .font(.system(size: 10.5, weight: .medium))
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .foregroundStyle(.secondary)
            .frame(maxWidth: .infinity)
            .frame(height: 30)
            .background(tileFill(), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .strokeBorder(Color.primary.opacity(dark ? 0.05 : 0.06), lineWidth: 0.5)
            )
        }
        .buttonStyle(.plain)
        .help(title)
    }
}

private struct CursorMetric: Identifiable {
    let id: String
    let title: String
    let percent: Double
    let color: Color
}

private struct FlyoutPanelBackground: View {
    let dark: Bool

    var body: some View {
        ZStack {
            if dark {
                Color(red: 0.078, green: 0.092, blue: 0.118)
            } else {
                LinearGradient(
                    colors: [
                        Color(red: 0.988, green: 0.992, blue: 0.998),
                        Color(red: 0.943, green: 0.962, blue: 0.982),
                    ],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
            }
            RadialGradient(
                colors: [Color(red: 0.30, green: 0.60, blue: 0.98).opacity(dark ? 0.20 : 0.10), .clear],
                center: .topLeading,
                startRadius: 0,
                endRadius: 310
            )
            RadialGradient(
                colors: [Color(red: 1.0, green: 0.72, blue: 0.25).opacity(dark ? 0.12 : 0.08), .clear],
                center: .bottomTrailing,
                startRadius: 0,
                endRadius: 280
            )
        }
    }
}

private struct FlyoutBrandMark: View {
    let dark: Bool

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .fill(Color.white.opacity(dark ? 0.08 : 0.72))
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .strokeBorder(Color.primary.opacity(dark ? 0.10 : 0.07), lineWidth: 0.6)
                )
            VStack(spacing: 2) {
                HStack(spacing: 2) {
                    RoundedRectangle(cornerRadius: 2, style: .continuous)
                        .fill(Color(red: 0.15, green: 0.47, blue: 0.98))
                        .frame(width: 7, height: 7)
                    RoundedRectangle(cornerRadius: 2, style: .continuous)
                        .fill(Color(red: 0.20, green: 0.70, blue: 0.67))
                        .frame(width: 7, height: 7)
                }
                HStack(spacing: 2) {
                    RoundedRectangle(cornerRadius: 2, style: .continuous)
                        .fill(Color(red: 0.95, green: 0.67, blue: 0.20))
                        .frame(width: 7, height: 7)
                    RoundedRectangle(cornerRadius: 2, style: .continuous)
                        .fill(Color(red: 0.55, green: 0.62, blue: 1.0))
                        .frame(width: 7, height: 7)
                }
            }
        }
        .frame(width: 28, height: 28)
    }
}

private struct FlyoutBar: View {
    let fraction: Double
    let colors: [Color]
    let height: CGFloat
    @Environment(\.colorScheme) private var colorScheme

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(Color.primary.opacity(colorScheme == .dark ? 0.14 : 0.10))
                Capsule()
                    .fill(LinearGradient(colors: colors, startPoint: .leading, endPoint: .trailing))
                    .frame(width: geo.size.width * min(1, max(0, fraction)))
            }
        }
        .frame(height: height)
    }
}

private struct FlyoutTrendChart: View {
    let points: [HistoryPoint]
    @Environment(\.colorScheme) private var colorScheme

    private var lineColor: Color {
        colorScheme == .dark
            ? Color(red: 0.31, green: 0.84, blue: 0.61)
            : Color(red: 0.16, green: 0.64, blue: 0.43)
    }

    var body: some View {
        GeometryReader { geo in
            let width = geo.size.width
            let height = geo.size.height
            let plot = SparklineGeometry.layout(
                points,
                width: Double(width),
                height: Double(height),
                nowTs: Date().timeIntervalSince1970
            )

            ZStack {
                gridLine(at: height * 0.28, width: width)
                gridLine(at: height * 0.72, width: width)

                if plot.points.count >= 2 {
                    let mapped = plot.points.map { CGPoint(x: $0.x, y: $0.y) }
                    smoothPath(mapped)
                        .fill(areaFill())
                    smoothPath(mapped)
                        .stroke(
                            lineColor,
                            style: StrokeStyle(lineWidth: 1.5, lineCap: .round, lineJoin: .round)
                        )
                    if let last = mapped.last {
                        ZStack {
                            Circle().fill(lineColor).frame(width: 6, height: 6)
                            Circle().stroke(Color.white.opacity(colorScheme == .dark ? 0.75 : 0.95), lineWidth: 1.2)
                                .frame(width: 6, height: 6)
                        }
                        .position(last)
                    }
                } else {
                    Text(SparklineCopy.emptyHint)
                        .font(.system(size: 9))
                        .foregroundStyle(.secondary)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
        }
    }

    private func gridLine(at y: CGFloat, width: CGFloat) -> some View {
        Path { path in
            path.move(to: CGPoint(x: 0, y: y))
            path.addLine(to: CGPoint(x: width, y: y))
        }
        .stroke(Color.primary.opacity(colorScheme == .dark ? 0.08 : 0.07), style: StrokeStyle(lineWidth: 0.5, dash: [3, 3]))
    }

    private func smoothPath(_ points: [CGPoint]) -> Path {
        var path = Path()
        guard let first = points.first else { return path }
        path.move(to: first)
        guard points.count > 1 else { return path }
        for i in 0..<(points.count - 1) {
            let p0 = points[max(i - 1, 0)]
            let p1 = points[i]
            let p2 = points[i + 1]
            let p3 = points[min(i + 2, points.count - 1)]
            let c1 = CGPoint(x: p1.x + (p2.x - p0.x) / 6, y: p1.y + (p2.y - p0.y) / 6)
            let c2 = CGPoint(x: p2.x - (p3.x - p1.x) / 6, y: p2.y - (p3.y - p1.y) / 6)
            path.addCurve(to: p2, control1: c1, control2: c2)
        }
        return path
    }

    private func areaFill() -> LinearGradient {
        LinearGradient(
            colors: [lineColor.opacity(colorScheme == .dark ? 0.34 : 0.28), lineColor.opacity(0.02)],
            startPoint: .top,
            endPoint: .bottom
        )
    }
}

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