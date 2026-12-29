import AppKit
import Combine
import CursorTokenCore
import SwiftUI

/// 悬浮额度条贴在屏幕哪一侧。
enum FloatingQuotaBarSide: String, Equatable {
    case left
    case right

    static func fromConfig(_ raw: String) -> FloatingQuotaBarSide {
        FloatingQuotaBarSide(rawValue: AppConfig.normalizeFloatingBarSide(raw)) ?? .right
    }
}

enum FloatingQuotaBarLayout {
    /// 方案 D「纯线无底」：窗口仅保留 16pt 贴边透明点击热区，视觉上只有 1pt 细线。
    static let width: CGFloat = 16
    static let edgeMargin: CGFloat = 8
    /// 贴边发丝线线宽：Retina 屏上为 2 个物理像素；进度窗内使用更易读的圆角胶囊条。
    static let lineWidth: CGFloat = 1
    /// 满格底线不透明度：以极淡的同色完整底线替代突出边界的刻度。
    static let trackOpacity: Double = 0.22
    /// 截至满格进度的不透明度。
    static let fillOpacity: Double = 0.92
    /// 两条平台进度线之间的间距，与简洁进度窗的行间距保持一致的节奏。
    static let barGap: CGFloat = 20

    /// 整组高度直接取简洁进度窗高度（双平台 132pt / 单平台 76pt），保证贴边条与进度窗上下对齐。
    static func stackHeight(showsDoubao: Bool) -> CGFloat {
        FloatingProgressLayout.height(showsDoubao: showsDoubao)
    }

    /// Cursor / 豆包共用同一满格长度，两条进度线进度比例可直接比较。
    static func barLength(showsDoubao: Bool) -> CGFloat {
        showsDoubao ? (stackHeight(showsDoubao: true) - barGap) / 2 : stackHeight(showsDoubao: false)
    }

    /// 贴边停靠：按两条线的总高度在可见区域内垂直居中。
    static func frame(height: CGFloat, side: FloatingQuotaBarSide, visible: NSRect) -> NSRect {
        let h = max(1, height)
        let x = side == .right ? visible.maxX - width : visible.minX
        var y = visible.midY - h / 2
        if h <= visible.height - edgeMargin * 2 {
            y = min(max(y, visible.minY + edgeMargin), visible.maxY - edgeMargin - h)
        } else {
            y = visible.minY
        }
        return NSRect(x: x, y: y, width: width, height: h)
    }
}

// MARK: - Snapshot

/// 单个平台在悬浮条与简洁进度窗中共用的进度和文案。
struct FloatingBarPlatformMetric: Equatable {
    let progress: Double
    let prefix: String?
    let value: String
    let waiting: Bool
    /// 已走完的整圈数：每走满 100% 加一圈，进度归零并切换配色继续累计。
    let lap: Int

    init(progress: Double, prefix: String?, value: String, waiting: Bool, lap: Int = 0) {
        self.progress = progress
        self.prefix = prefix
        self.value = value
        self.waiting = waiting
        self.lap = lap
    }

    var usesAlternatePalette: Bool { lap % 2 == 1 }

    var displayText: String {
        if let prefix, !prefix.isEmpty { return "\(prefix) \(value)" }
        return value
    }
}

struct FloatingBarSnapshot: Equatable {
    let showsDoubao: Bool
    let cursor: FloatingBarPlatformMetric
    let doubao: FloatingBarPlatformMetric

    var summaryText: String {
        var parts = ["Cursor \(cursor.displayText)"]
        if showsDoubao { parts.append("豆包 \(doubao.displayText)") }
        return parts.joined(separator: " · ")
    }

    @MainActor
    static func make(store: AppStore) -> FloatingBarSnapshot {
        let showsDoubao = store.config.activeDoubaoAccount != nil
        let countMetric = AppConfig.normalizeFloatingBarMetric(store.config.floatingBarMetric) == "count"

        if countMetric {
            let cursorId = (store.displayAccount?.id ?? store.config.activeAccountId).trimmingCharacters(in: .whitespaces)
            let cursorCount = CloudUsageCache.shared.todayCursorCount(accountId: cursorId)
            let cursorTarget = AppConfig.normalizeFloatingBarDailyTarget(store.config.floatingBarCursorDailyTarget)
            let cursorCycle = countCycle(count: cursorCount, target: cursorTarget)
            let cursor = FloatingBarPlatformMetric(
                progress: cursorCycle.progress,
                prefix: "今日",
                value: "\(cursorCount)/\(cursorTarget) 次",
                waiting: false,
                lap: cursorCycle.lap
            )

            let doubaoId = (store.config.activeDoubaoAccount?.id ?? store.config.activeDoubaoAccountId).trimmingCharacters(in: .whitespaces)
            let doubaoCount = CloudUsageCache.shared.todayDoubaoCount(accountId: doubaoId)
            let doubaoTarget = AppConfig.normalizeFloatingBarDailyTarget(store.config.floatingBarDoubaoDailyTarget)
            let doubaoCycle = showsDoubao ? countCycle(count: doubaoCount, target: doubaoTarget) : (progress: 0.0, lap: 0)
            let doubao = FloatingBarPlatformMetric(
                progress: doubaoCycle.progress,
                prefix: "今日",
                value: "\(doubaoCount)/\(doubaoTarget) 次",
                waiting: false,
                lap: doubaoCycle.lap
            )
            return FloatingBarSnapshot(showsDoubao: showsDoubao, cursor: cursor, doubao: doubao)
        }

        let cursor: FloatingBarPlatformMetric
        if let usage = store.displayUsage {
            if usage.isUnlimited {
                cursor = FloatingBarPlatformMetric(progress: 1, prefix: nil, value: "不限量", waiting: false)
            } else {
                cursor = FloatingBarPlatformMetric(
                    progress: max(0, min(1, usage.remainingPercent / 100)),
                    prefix: "剩余",
                    value: "\(FlyoutFormat.bigNumber(usage.remainingPercent))%",
                    waiting: false
                )
            }
        } else {
            cursor = FloatingBarPlatformMetric(progress: 0, prefix: nil, value: "等待刷新", waiting: true)
        }

        var doubao = FloatingBarPlatformMetric(progress: 0, prefix: nil, value: "等待刷新", waiting: true)
        if showsDoubao {
            let rows = store.doubaoUsage?.windows ?? []
            if let headline = FlyoutFormat.doubaoHeadlineWindow(rows) {
                if headline.unlimited {
                    doubao = FloatingBarPlatformMetric(progress: 1, prefix: nil, value: "不限量", waiting: false)
                } else {
                    let remaining = max(0, min(100, 100 - headline.usedPercent))
                    doubao = FloatingBarPlatformMetric(
                        progress: remaining / 100,
                        prefix: "剩余",
                        value: "\(FlyoutFormat.bigNumber(remaining))%",
                        waiting: false
                    )
                }
            } else if let usage = store.doubaoUsage {
                if usage.isUnlimited {
                    doubao = FloatingBarPlatformMetric(progress: 1, prefix: nil, value: "不限量", waiting: false)
                } else {
                    doubao = FloatingBarPlatformMetric(
                        progress: max(0, min(1, usage.remainingPercent / 100)),
                        prefix: "剩余",
                        value: "\(FlyoutFormat.bigNumber(usage.remainingPercent))%",
                        waiting: false
                    )
                }
            }
        }
        return FloatingBarSnapshot(showsDoubao: showsDoubao, cursor: cursor, doubao: doubao)
    }

    /// 将「今日已用次数」拆成当前这一圈的进度和已完成的圈数：
    /// 每走满目标次数即完成一圈，进度归零、换色并从头继续走。
    static func countCycle(count: Int, target: Int) -> (progress: Double, lap: Int) {
        let safeTarget = max(1, target)
        let safeCount = max(0, count)
        return (
            progress: Double(safeCount % safeTarget) / Double(safeTarget),
            lap: safeCount / safeTarget
        )
    }
}

// MARK: - View

/// 方案 D「纯线无底」：取消图标、轨道、光晕与卡片，只画当前进度对应的 1pt 彩色细线。
/// 两条平台进度线使用相同满格长度并上下排列，以低透明度同色底线标出满格范围、不画突出边界的刻度；
/// 整组高度与简洁进度窗一致并上下对齐，点击弹出与发丝线呼应的简洁进度窗。
struct FloatingQuotaBarView: View {
    @ObservedObject var store: AppStore
    let side: FloatingQuotaBarSide

    var body: some View {
        let snapshot = FloatingBarSnapshot.make(store: store)
        let showsDoubao = snapshot.showsDoubao
        let totalHeight = FloatingQuotaBarLayout.stackHeight(showsDoubao: showsDoubao)
        let barLength = FloatingQuotaBarLayout.barLength(showsDoubao: showsDoubao)

        Button {
            FloatingProgressWindowController.shared.toggle(store: store)
        } label: {
            ZStack(alignment: .top) {
                QuotaBarLine(kind: .cursor, progress: snapshot.cursor.progress, lap: snapshot.cursor.lap, side: side)
                    .frame(width: FloatingQuotaBarLayout.width, height: barLength)

                if showsDoubao {
                    QuotaBarLine(kind: .doubao, progress: snapshot.doubao.progress, lap: snapshot.doubao.lap, side: side)
                        .frame(width: FloatingQuotaBarLayout.width, height: barLength)
                        .offset(y: barLength + FloatingQuotaBarLayout.barGap)
                }
            }
            .frame(width: FloatingQuotaBarLayout.width, height: totalHeight, alignment: .top)
            .contentShape(Rectangle())
            // SwiftUI 在透明 AppKit 面板上不会把纯透明区域算进命中测试；
            // 用几乎不可见（0.1% 透明度）的整块底板撑开 16pt 点击热区，线本身仍只有 1pt。
            .background(Color.white.opacity(0.001))
        }
        .buttonStyle(.plain)
        .help(snapshot.summaryText)
        .accessibilityLabel("悬浮额度条")
        .accessibilityValue(snapshot.summaryText)
    }
}

/// 贴边条与进度窗共用的平台配色；每走满一圈在常规色与换色配色之间切换。
enum FloatingBarPalette {
    static func colors(for kind: PlatformIconKind, alternate: Bool) -> [Color] {
        switch (kind, alternate) {
        case (.cursor, false):
            return [Color(hex: 0x2C84FF), Color(hex: 0x46C4FF)]
        case (.cursor, true):
            return [Color(hex: 0x7A5CFF), Color(hex: 0xC4A5FF)]
        case (.doubao, false):
            return [Color(hex: 0xE1943E), Color(hex: 0xFFC070)]
        case (.doubao, true):
            return [Color(hex: 0x11B981), Color(hex: 0x6EE7B7)]
        }
    }
}

/// 单条发丝线：没有轨道、图标与光晕，也不画突出边界的刻度。
/// 第一圈先铺 22% 同色满格底线，再按进度填充原始色；走满整圈后整条保留上一圈颜色，再从起点叠加上当前这一圈的新颜色。
private struct QuotaBarLine: View {
    let kind: PlatformIconKind
    let progress: Double
    let lap: Int
    let side: FloatingQuotaBarSide

    private var fraction: CGFloat {
        CGFloat(max(0, min(1, progress)))
    }

    var trackColors: [Color] {
        FloatingBarPalette.colors(for: kind, alternate: false)
    }

    private var baseColors: [Color] {
        FloatingBarPalette.colors(for: kind, alternate: (max(lap, 1) - 1) % 2 == 1)
    }

    private var overlayColors: [Color] {
        FloatingBarPalette.colors(for: kind, alternate: lap % 2 == 1)
    }

    var body: some View {
        GeometryReader { geo in
            let width = geo.size.width
            let height = geo.size.height
            let lineWidth = FloatingQuotaBarLayout.lineWidth
            let fillHeight = fraction > 0
                ? max(lineWidth, height * fraction)
                : 0
            // 线条贴屏幕最边缘：右侧对齐最右像素列，左侧对齐第 0 列。
            let lineX = side == .right ? max(0, width - lineWidth) : 0
            let centerX = lineX + lineWidth / 2

            ZStack(alignment: .topLeading) {
                if lap <= 0 {
                    // 第一圈：低透明度满格底线，用来直接判断离满格还差多少。
                    RoundedRectangle(cornerRadius: lineWidth / 2, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: trackColors,
                                startPoint: .bottom,
                                endPoint: .top
                            )
                        )
                        .frame(width: lineWidth, height: height)
                        .position(x: centerX, y: height / 2)
                        .opacity(FloatingQuotaBarLayout.trackOpacity)
                } else {
                    // 已走满整圈：整条保留上一圈的完整颜色作为底。
                    RoundedRectangle(cornerRadius: lineWidth / 2, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: baseColors,
                                startPoint: .bottom,
                                endPoint: .top
                            )
                        )
                        .frame(width: lineWidth, height: height)
                        .position(x: centerX, y: height / 2)
                        .opacity(FloatingQuotaBarLayout.fillOpacity)
                }

                if fillHeight > 0 {
                    // 当前这一圈的填充：第一圈用原始色；走满后从起点叠加新颜色。
                    RoundedRectangle(cornerRadius: lineWidth / 2, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: overlayColors,
                                startPoint: .bottom,
                                endPoint: .top
                            )
                        )
                        .frame(width: lineWidth, height: fillHeight)
                        .position(x: centerX, y: height - fillHeight / 2)
                        .opacity(FloatingQuotaBarLayout.fillOpacity)
                }
            }
        }
        .animation(.easeOut(duration: 0.18), value: fraction)
        .animation(.easeInOut(duration: 0.22), value: lap)
    }
}

// MARK: - Window controller

/// 点击时在非激活窗口上也能第一时间拿到鼠标事件。
final class FloatingBarHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@MainActor
final class FloatingQuotaBarController: NSObject {
    static let shared = FloatingQuotaBarController()

    private var panel: NSPanel?
    private var cancellable: AnyCancellable?
    private var screenObserver: NSObjectProtocol?
    private weak var store: AppStore?
    private var renderedHeight: CGFloat = 0
    private var renderedSide: FloatingQuotaBarSide?
    private var renderedMode: String?
    private var renderedOpacity: Double?

    /// 当前悬浮条窗口位置，供简洁进度窗判断「点击的是进度条本身」。
    var panelFrame: NSRect? {
        guard let panel, panel.isVisible else { return nil }
        return panel.frame
    }

    func start(store: AppStore) {
        self.store = store
        cancellable = store.objectWillChange.sink { [weak self] _ in
            Task { @MainActor in
                guard let self, let store = self.store else { return }
                self.refresh(store: store)
            }
        }
        screenObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor in
                guard let self, let store = self.store else { return }
                self.refresh(store: store)
                FlyoutWindowController.shared.floatingBarLayoutDidChange()
            }
        }
        refresh(store: store)
    }

    /// 当前屏幕可用区域（主屏）。额度条固定贴主屏左/右侧。
    static func primaryVisibleFrame() -> NSRect {
        let screen = NSScreen.screens.first ?? NSScreen.main
        return screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
    }

    /// 按当前数据算出额度条应处的窗口位置，供简洁进度窗与浮窗定位使用。
    func expectedLayout(store: AppStore, side: FloatingQuotaBarSide) -> (frame: NSRect, visible: NSRect) {
        let visible = Self.primaryVisibleFrame()
        let height = FloatingQuotaBarLayout.stackHeight(showsDoubao: store.config.activeDoubaoAccount != nil)
        let frame = FloatingQuotaBarLayout.frame(height: height, side: side, visible: visible)
        return (frame, visible)
    }

    func refresh(store: AppStore) {
        self.store = store
        let enabled = store.config.floatingBarEnabled
        let shouldShow = enabled && !store.flyoutVisible
        if !enabled || store.flyoutVisible {
            FloatingProgressWindowController.shared.close()
        } else {
            FloatingProgressWindowController.shared.refresh(store: store)
        }
        guard shouldShow else {
            if panel?.isVisible == true {
                panel?.orderOut(nil)
            }
            return
        }
        let side = FloatingQuotaBarSide.fromConfig(store.config.floatingBarSide)
        let height = FloatingQuotaBarLayout.stackHeight(showsDoubao: store.config.activeDoubaoAccount != nil)
        let visible = Self.primaryVisibleFrame()
        let target = FloatingQuotaBarLayout.frame(height: height, side: side, visible: visible)
        if panel == nil {
            panel = makePanel()
        }
        guard let panel else { return }
        let opacity = AppConfig.normalizeFloatingBarOpacity(store.config.floatingBarOpacity)
        if renderedOpacity != opacity {
            renderedOpacity = opacity
            panel.alphaValue = CGFloat(opacity)
        }
        let mode = AppConfig.normalizeColorMode(store.config.colorMode)
        if renderedMode != mode {
            renderedMode = mode
            ColorModeAppearance.apply(to: panel, mode: mode)
        }
        var geometryChanged = false
        if renderedHeight != height || renderedSide != side || panel.contentView == nil {
            renderedHeight = height
            renderedSide = side
            geometryChanged = true
            panel.setFrame(target, display: true)
            let host = FloatingBarHostingView(rootView: FloatingQuotaBarView(store: store, side: side))
            host.frame = NSRect(origin: .zero, size: target.size)
            host.autoresizingMask = [.width, .height]
            panel.contentView = host
        } else if panel.frame != target {
            geometryChanged = true
            panel.setFrame(target, display: true)
        }
        if !panel.isVisible {
            panel.orderFrontRegardless()
        }
        if geometryChanged {
            FlyoutWindowController.shared.floatingBarLayoutDidChange()
        }
    }

    func applyAppearance(_ mode: String) {
        let normalized = AppConfig.normalizeColorMode(mode)
        renderedMode = normalized
        ColorModeAppearance.apply(to: panel, mode: normalized)
        FloatingProgressWindowController.shared.applyAppearance(normalized)
    }

    private func makePanel() -> NSPanel {
        let panel = NSPanel(
            contentRect: NSRect(x: 0, y: 0, width: FloatingQuotaBarLayout.width, height: 520),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.isMovable = false
        panel.isMovableByWindowBackground = false
        panel.animationBehavior = .none
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.isReleasedWhenClosed = false
        return panel
    }
}