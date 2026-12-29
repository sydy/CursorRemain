import AppKit
import CursorTokenCore
import SwiftUI

enum FloatingProgressLayout {
    static let width: CGFloat = 304
    static let paddingX: CGFloat = 22
    static let paddingY: CGFloat = 20
    static let headerHeight: CGFloat = 20
    static let headerGap: CGFloat = 8
    static let barHeight: CGFloat = 8
    static let rowGap: CGFloat = 20
    static let cornerRadius: CGFloat = 18
    static let gapFromBar: CGFloat = 14
    static let screenMargin: CGFloat = 8

    static func height(showsDoubao: Bool) -> CGFloat {
        let rowHeight = headerHeight + headerGap + barHeight
        return paddingY * 2 + rowHeight * (showsDoubao ? 2 : 1) + (showsDoubao ? rowGap : 0)
    }
}

/// 点击贴边发丝线后弹出的简洁进度窗：只保留 Cursor / 豆包两行，
/// 使用与悬浮条同色的圆角胶囊进度条与等长满格尺度，以低透明度同色轨道表示满格范围、不画突出边界的刻度。
struct FloatingProgressView: View {
    @ObservedObject var store: AppStore
    @Environment(\.colorScheme) private var colorScheme

    private var theme: FlyoutTheme { FlyoutTheme(dark: colorScheme == .dark) }

    var body: some View {
        let snapshot = FloatingBarSnapshot.make(store: store)
        VStack(alignment: .leading, spacing: 0) {
            metricRow(
                name: "Cursor",
                metric: snapshot.cursor,
                kind: .cursor
            )
            if snapshot.showsDoubao {
                Spacer(minLength: 0)
                    .frame(height: FloatingProgressLayout.rowGap)
                metricRow(
                    name: "豆包",
                    metric: snapshot.doubao,
                    kind: .doubao
                )
            }
        }
        .padding(.horizontal, FloatingProgressLayout.paddingX)
        .frame(
            width: FloatingProgressLayout.width,
            height: FloatingProgressLayout.height(showsDoubao: snapshot.showsDoubao),
            alignment: .leading
        )
        .background {
            FlyoutPanelBackground(theme: theme)
        }
        .clipShape(RoundedRectangle(cornerRadius: FloatingProgressLayout.cornerRadius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: FloatingProgressLayout.cornerRadius, style: .continuous)
                .strokeBorder(theme.panelOuterBorder, lineWidth: 1)
        )
    }

    private func metricRow(name: String, metric: FloatingBarPlatformMetric, kind: PlatformIconKind) -> some View {
        VStack(alignment: .leading, spacing: FloatingProgressLayout.headerGap) {
            HStack(alignment: .firstTextBaseline, spacing: 8) {
                Text(name)
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(theme.headerTitle)
                Spacer(minLength: 0)
                HStack(alignment: .firstTextBaseline, spacing: 4) {
                    if let prefix = metric.prefix, !prefix.isEmpty {
                        Text(prefix)
                            .font(.system(size: 11, weight: .medium))
                            .foregroundStyle(theme.headerSubtitle)
                    }
                    Text(metric.value)
                        .font(.system(size: 13, weight: .semibold))
                        .monospacedDigit()
                        .foregroundStyle(metric.waiting ? theme.headerSubtitle : theme.headerTitle)
                }
            }
            .frame(height: FloatingProgressLayout.headerHeight)

            FloatingProgressBar(kind: kind, progress: metric.progress, lap: metric.lap)
                .frame(height: FloatingProgressLayout.barHeight)
        }
    }
}

/// 弹窗内的圆角胶囊进度条：不画突出边界的刻度。
/// 第一圈先铺 22% 同色满格轨道，再按进度填充原始色；走满整圈后整条保留上一圈颜色，再从起点叠加上当前这一圈的新颜色。
struct FloatingProgressBar: View {
    let kind: PlatformIconKind
    let progress: Double
    let lap: Int

    private var fraction: CGFloat {
        CGFloat(max(0, min(1, progress)))
    }

    private var trackColors: [Color] {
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
            let width = max(geo.size.width, 1)
            let barHeight = max(geo.size.height, 1)
            let fillWidth = fraction > 0 ? max(barHeight, width * fraction) : 0

            ZStack(alignment: .leading) {
                if lap <= 0 {
                    // 第一圈：低透明度满格轨道，既能看出总尺度又不抢眼。
                    RoundedRectangle(cornerRadius: barHeight / 2, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: trackColors,
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                        )
                        .frame(width: width, height: barHeight)
                        .position(x: width / 2, y: barHeight / 2)
                        .opacity(FloatingQuotaBarLayout.trackOpacity)
                } else {
                    // 已走满整圈：整条保留上一圈的完整颜色作为底。
                    RoundedRectangle(cornerRadius: barHeight / 2, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: baseColors,
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                        )
                        .frame(width: width, height: barHeight)
                        .position(x: width / 2, y: barHeight / 2)
                        .opacity(FloatingQuotaBarLayout.fillOpacity)
                }

                if fillWidth > 0 {
                    // 当前这一圈的填充：第一圈用原始色；走满后从起点叠加新颜色。
                    RoundedRectangle(cornerRadius: barHeight / 2, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: overlayColors,
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                        )
                        .frame(width: fillWidth, height: barHeight)
                        .position(x: fillWidth / 2, y: barHeight / 2)
                        .opacity(FloatingQuotaBarLayout.fillOpacity)
                }
            }
        }
        .animation(.easeOut(duration: 0.18), value: fraction)
        .animation(.easeInOut(duration: 0.22), value: lap)
    }
}

@MainActor
final class FloatingProgressWindowController: NSObject {
    static let shared = FloatingProgressWindowController()

    private var panel: NSPanel?
    private var globalMouseMonitor: Any?
    private var localMouseMonitor: Any?
    private var keyMonitor: Any?
    private var resignObserver: NSObjectProtocol?

    var isVisible: Bool { panel?.isVisible == true }

    func toggle(store: AppStore) {
        if isVisible { close() } else { show(store: store) }
    }

    func show(store: AppStore) {
        let side = FloatingQuotaBarSide.fromConfig(store.config.floatingBarSide)
        let showsDoubao = store.config.activeDoubaoAccount != nil
        let size = NSSize(
            width: FloatingProgressLayout.width,
            height: FloatingProgressLayout.height(showsDoubao: showsDoubao)
        )
        if panel == nil { panel = makePanel() }
        guard let panel else { return }
        ColorModeAppearance.apply(to: panel, mode: store.config.colorMode)
        panel.setContentSize(size)
        let host = NSHostingView(rootView: FloatingProgressView(store: store))
        host.frame = NSRect(origin: .zero, size: size)
        host.autoresizingMask = [.width, .height]
        panel.contentView = host
        position(panel: panel, store: store, side: side)
        panel.makeKeyAndOrderFront(nil)
        installMonitors()
    }

    func refresh(store: AppStore) {
        guard let panel, panel.isVisible else { return }
        let side = FloatingQuotaBarSide.fromConfig(store.config.floatingBarSide)
        let showsDoubao = store.config.activeDoubaoAccount != nil
        let size = NSSize(
            width: FloatingProgressLayout.width,
            height: FloatingProgressLayout.height(showsDoubao: showsDoubao)
        )
        if panel.frame.size != size {
            panel.setContentSize(size)
            panel.contentView?.frame = NSRect(origin: .zero, size: size)
        }
        ColorModeAppearance.apply(to: panel, mode: store.config.colorMode)
        position(panel: panel, store: store, side: side)
    }

    func applyAppearance(_ mode: String) {
        ColorModeAppearance.apply(to: panel, mode: mode)
    }

    func close() {
        panel?.orderOut(nil)
        removeMonitors()
    }

    private func position(panel: NSPanel, store: AppStore, side: FloatingQuotaBarSide) {
        let layout = FloatingQuotaBarController.shared.expectedLayout(store: store, side: side)
        let size = panel.frame.size
        let visible = layout.visible
        let gap = FloatingProgressLayout.gapFromBar
        let margin = FloatingProgressLayout.screenMargin
        var x = side == .right ? layout.frame.minX - gap - size.width : layout.frame.maxX + gap
        x = min(max(x, visible.minX + margin), max(visible.minX + margin, visible.maxX - margin - size.width))
        var y = layout.frame.midY - size.height / 2
        y = min(max(y, visible.minY + margin), max(visible.minY + margin, visible.maxY - margin - size.height))
        panel.setFrame(NSRect(x: x, y: y, width: size.width, height: size.height), display: true)
    }

    private func installMonitors() {
        removeMonitors()
        let handler: (NSEvent) -> Void = { [weak self] _ in
            Task { @MainActor in
                self?.closeIfClickOutside()
            }
        }
        globalMouseMonitor = NSEvent.addGlobalMonitorForEvents(
            matching: [.leftMouseDown, .rightMouseDown],
            handler: handler
        )
        localMouseMonitor = NSEvent.addLocalMonitorForEvents(
            matching: [.leftMouseDown, .rightMouseDown]
        ) { [weak self] event in
            Task { @MainActor in
                self?.closeIfClickOutside()
            }
            return event
        }
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            if event.keyCode == 53 {
                Task { @MainActor in self?.close() }
                return nil
            }
            return event
        }
        resignObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didResignActiveNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor in self?.close() }
        }
    }

    private func closeIfClickOutside() {
        guard let panel, panel.isVisible else { return }
        let location = NSEvent.mouseLocation
        if panel.frame.contains(location) { return }
        if FloatingQuotaBarController.shared.panelFrame?.contains(location) == true { return }
        close()
    }

    private func removeMonitors() {
        if let globalMouseMonitor { NSEvent.removeMonitor(globalMouseMonitor) }
        globalMouseMonitor = nil
        if let localMouseMonitor { NSEvent.removeMonitor(localMouseMonitor) }
        localMouseMonitor = nil
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
        if let resignObserver { NotificationCenter.default.removeObserver(resignObserver) }
        resignObserver = nil
    }

    private func makePanel() -> NSPanel {
        let panel = NSPanel(
            contentRect: NSRect(x: 0, y: 0, width: FloatingProgressLayout.width, height: 132),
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
        panel.isMovable = false
        panel.isMovableByWindowBackground = false
        panel.animationBehavior = .none
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.isReleasedWhenClosed = false
        return panel
    }
}
