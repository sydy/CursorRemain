import AppKit
import CursorTokenCore
import SwiftUI
import UniformTypeIdentifiers

@MainActor
final class ReportStore: ObservableObject {
    struct AccountChoice: Identifiable, Hashable {
        let id: String
        let label: String
    }

    let app: AppStore
    @Published var teamScope = false
    /// 空 = 全部账号。报表默认把所有 Gork Build 账号合起来看，也可以只挑一个。
    @Published var accountFilter = ""
    @Published var accountChoices: [AccountChoice] = []
    /// 事件的 id → 账号名：合并模式下明细要标出这条属于哪个账号。
    @Published var eventLabels: [String: String] = [:]
    /// 明细「账号」列只在有多个账号可区分时显示（与 Windows 一致）。
    var showAccountColumn: Bool { accountChoices.count > 1 }
    @Published var kind = ""
    @Published var category = ""
    @Published var model = ""
    @Published var cloud = ""
    @Published var chartHourly = false
    @Published var hiddenChartModels: Set<String> = []
    /// 明细分页（与 Windows 一致）：默认每页 50 条，0 表示「全部」。
    @Published var pageSize = 50
    @Published var pageIndex = 0
    static let pageSizes = [50, 100, 200, 500, 0]
    @Published var status = ""
    @Published var syncing = false
    @Published var events: [UsageEvent] = []
    @Published var modelNames: [String] = []
    @Published var startEnabled = false
    @Published var endEnabled = false
    @Published var startDate = Date()
    @Published var endDate = Date()
    private var loadedAccountId = ""

    init(app: AppStore) {
        self.app = app
        loadedAccountId = app.config.activeAccountId
        let acc = app.config.activeAccount
        let start = UsageEvents.sanitizeReportDate(acc?.reportStartDate)
        let end = UsageEvents.sanitizeReportDate(acc?.reportEndDate)
        startEnabled = !start.isEmpty
        endEnabled = !end.isEmpty
        if let value = UsageEvents.reportDateValue(start) { startDate = value }
        if let value = UsageEvents.reportDateValue(end) { endDate = value }
        loadCache()
    }

    var isTeam: Bool { app.usage?.isTeamAccount == true }

    var isWeeklyPlan: Bool {
        if app.usage?.isXSubscription == true { return true }
        let membership = app.usage?.membershipType ?? app.config.activeAccount?.membershipType
        return UsageParser.isXMembership(membership)
    }

    var filter: UsageReportFilter {
        let rawStart = startEnabled ? UsageEvents.reportDateString(from: startDate) : ""
        let rawEnd = endEnabled ? UsageEvents.reportDateString(from: endDate) : ""
        let normalized = UsageEvents.normalizeReportRange(rawStart, rawEnd)
        return UsageReportFilter(
            kind: kind,
            category: category,
            model: model,
            headless: cloud == "local" ? false : cloud == "cloud" ? true : nil,
            owningUser: "",
            startDate: normalized.start,
            endDate: normalized.end
        )
    }

    func persistDates() {
        let accountId = app.config.activeAccountId
        guard !accountId.isEmpty else { return }
        let rawStart = startEnabled ? UsageEvents.reportDateString(from: startDate) : ""
        let rawEnd = endEnabled ? UsageEvents.reportDateString(from: endDate) : ""
        let normalized = UsageEvents.normalizeReportRange(rawStart, rawEnd)
        if normalized.swapped {
            if let value = UsageEvents.reportDateValue(normalized.start) { startDate = value }
            if let value = UsageEvents.reportDateValue(normalized.end) { endDate = value }
        }
        app.persistReportRange(
            accountId: accountId,
            start: normalized.start,
            end: normalized.end
        )
        pageIndex = 0
    }

    var report: UsageReport {
        UsageEvents.buildReport(events, filter: filter, spend: spend, allocation: allocation)
    }

    var spend: CnySpendSettings {
        app.config.spendSettings(membership: app.usage?.membershipType)
    }

    var allocation: ReportAllocationWindow {
        ReportAllocationWindow.from(account: app.config.activeAccount, usage: app.usage)
    }

    var chartSeries: UsageChartSeries {
        UsageEvents.buildChart(report.events, hourly: chartHourly, hiddenModels: hiddenChartModels)
    }

    func toggleChartModel(_ name: String) {
        if hiddenChartModels.contains(name) {
            hiddenChartModels.remove(name)
        } else {
            hiddenChartModels.insert(name)
        }
    }

    var pageCount: Int {
        let total = report.events.count
        guard total > 0 else { return 1 }
        let span = pageSize > 0 ? pageSize : total
        return (total + span - 1) / span
    }

    var safePageIndex: Int { min(max(0, pageIndex), pageCount - 1) }

    var pageInfoText: String {
        let total = report.events.count
        return "第 \(safePageIndex + 1) / \(pageCount) 页 · 共 \(ReportStore.countText(total)) 条"
    }

    /// 明细表只渲染当前页，几千条时不用把整表塞给 Table。
    var pagedEvents: [UsageEvent] {
        let rows = report.events
        guard !rows.isEmpty else { return [] }
        let span = pageSize > 0 ? pageSize : rows.count
        let start = safePageIndex * span
        guard start < rows.count else { return [] }
        return Array(rows[start..<min(start + span, rows.count)])
    }

    func goPage(_ index: Int) {
        pageIndex = min(max(index, 0), pageCount - 1)
    }

    private static let countFormatter: NumberFormatter = {
        let formatter = NumberFormatter()
        formatter.numberStyle = .decimal
        return formatter
    }()

    static func countText(_ value: Int) -> String {
        countFormatter.string(from: NSNumber(value: value)) ?? "\(value)"
    }

    func loadCache() {
        accountChoices = app.config.cursorAccounts.map { AccountChoice(id: $0.id, label: $0.displayLabel) }
        if !accountFilter.isEmpty && !accountChoices.contains(where: { $0.id == accountFilter }) {
            accountFilter = ""
        }
        let targets = selectedAccounts
        var merged: [UsageEvent] = []
        var labels: [String: String] = [:]
        for account in targets {
            let events = UsageEvents.load(accountId: account.id, teamScope: teamScope, directory: app.settingsDirectory)
            for ev in events where labels[ev.id] == nil {
                labels[ev.id] = account.displayLabel
            }
            merged.append(contentsOf: events)
        }
        events = merged
        eventLabels = labels
        refreshModelNames()
        pageIndex = 0
    }

    /// 当前要展示/同步的账号：全部，或下拉里挑的那一个。
    var selectedAccounts: [Account] {
        let all = app.config.cursorAccounts
        return accountFilter.isEmpty ? all : all.filter { $0.id == accountFilter }
    }

    var accountScopeLabel: String {
        if accountFilter.isEmpty { return "全部账号" }
        return app.config.cursorAccounts.first { $0.id == accountFilter }?.displayLabel ?? ""
    }

    func reloadForCurrentAccount() {
        let accountId = app.config.activeAccountId
        if accountId != loadedAccountId {
            resetFilters()
            loadedAccountId = accountId
        }
        let acc = app.config.activeAccount
        let start = UsageEvents.sanitizeReportDate(acc?.reportStartDate)
        let end = UsageEvents.sanitizeReportDate(acc?.reportEndDate)
        startEnabled = !start.isEmpty
        endEnabled = !end.isEmpty
        if let value = UsageEvents.reportDateValue(start) { startDate = value }
        if let value = UsageEvents.reportDateValue(end) { endDate = value }
        loadCache()
    }

    func resetFilters() {
        kind = ""
        category = ""
        model = ""
        cloud = ""
        teamScope = false
        hiddenChartModels = []
    }

    func sync(forceDoubao: Bool = false) async {
        if syncing { return }
        if isWeeklyPlan {
            status = ""
            await app.refreshDoubaoUsageNow(force: forceDoubao)
            return
        }
        let targets = selectedAccounts
        let tokens = targets.map { account in
            (account.id == app.config.activeAccountId ? (app.config.activeAccount?.token ?? app.config.sessionToken) : account.token)
        }
        if targets.isEmpty || tokens.allSatisfy({ $0.trimmingCharacters(in: .whitespaces).isEmpty }) {
            loadCache()
            await app.refreshDoubaoUsageNow(force: forceDoubao)
            status = StatusText.formatReportSyncResult(count: events.count, fetched: 0, stamp: "", hasToken: false)
            return
        }
        syncing = true
        loadCache()
        status = StatusText.formatReportCacheStatus(count: events.count, accountLabel: accountScopeLabel)
        defer { syncing = false }
        var fetched = 0
        var totalAvailable = 0
        var truncated = false
        var note = ""
        var firstError: String?
        for (index, account) in targets.enumerated() {
            let token = tokens[index]
            if token.trimmingCharacters(in: .whitespaces).isEmpty { continue }
            do {
                let result = try await UsageEvents.sync(
                    client: app.client,
                    token: token,
                    accountId: account.id,
                    usage: account.id == app.config.activeAccountId ? app.usage : nil,
                    teamScope: teamScope,
                    directory: app.settingsDirectory,
                    onPage: { page in
                        Task { @MainActor in
                            self.status = StatusText.formatReportSyncProgress(page)
                        }
                    }
                )
                fetched += result.fetched
                totalAvailable += result.totalAvailable
                truncated = truncated || result.truncated
                if note.isEmpty { note = result.note }
            } catch let err as CursorAPIError {
                firstError = firstError ?? err.message
            } catch {
                firstError = firstError ?? error.localizedDescription
            }
        }
        loadCache()
        if let firstError, fetched == 0 {
            await app.refreshDoubaoUsageNow(force: forceDoubao)
            status = StatusText.formatReportSyncError(firstError)
            return
        }
        let stamp: String = {
            let f = DateFormatter()
            f.locale = Locale(identifier: "en_US_POSIX")
            f.timeZone = .current
            f.dateFormat = "HH:mm:ss"
            return f.string(from: Date())
        }()
        await app.refreshDoubaoUsageNow(force: forceDoubao)
        status = StatusText.formatReportSyncResult(
            count: events.count,
            fetched: fetched,
            stamp: stamp,
            truncated: truncated,
            totalAvailable: totalAvailable,
            note: note
        )
    }

    func exportCSV() {
        let rows = report.events
        guard !rows.isEmpty else {
            status = StatusText.formatExportEmpty()
            return
        }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.nameFieldStringValue = StatusText.formatExportFilename(
            "cursor-usage",
            label: accountScopeLabel
        )
        panel.canCreateDirectories = true
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let mapper: ((UsageEvent) -> String)? = accountFilter.isEmpty && accountChoices.count > 1
                ? { ev in self.eventLabels[ev.id] ?? "" }
                : nil
            try UsageEvents.toCSV(rows, spend: spend, allocationBase: events, allocation: allocation, accountLabel: mapper).write(to: url, atomically: true, encoding: .utf8)
            status = "已导出 \(url.path)"
        } catch {
            status = "导出失败：\(error.localizedDescription)"
        }
    }

    func refreshModelNames() {
        let names = Array(Set(events.map(\.model).filter { !$0.isEmpty })).sorted()
        modelNames = names
        if !model.isEmpty && !names.contains(model) {
            model = ""
        }
    }
}

struct ReportRootView: View {
    @ObservedObject var store: ReportStore

    var body: some View {
        Group {
            if store.isWeeklyPlan {
                weeklyPlan
            } else {
                eventReport
            }
        }
        .padding(16)
        .frame(minWidth: 980, minHeight: 620)
        .onChange(of: store.teamScope) { _ in
            Task { await store.sync() }
        }
        .onChange(of: store.accountFilter) { _ in
            store.loadCache()
            Task { await store.sync() }
        }
        .onChange(of: store.app.config.activeAccountId) { _ in
            store.reloadForCurrentAccount()
            Task { await store.sync() }
        }
        .onChange(of: store.startEnabled) { _ in store.persistDates() }
        .onChange(of: store.endEnabled) { _ in store.persistDates() }
        .onChange(of: store.startDate) { _ in store.persistDates() }
        .onChange(of: store.endDate) { _ in store.persistDates() }
        .onChange(of: store.kind) { _ in store.pageIndex = 0 }
        .onChange(of: store.category) { _ in store.pageIndex = 0 }
        .onChange(of: store.model) { _ in store.pageIndex = 0 }
        .onChange(of: store.cloud) { _ in store.pageIndex = 0 }
        .onChange(of: store.pageSize) { _ in store.pageIndex = 0 }
    }

    var weeklyPlan: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("每周用量")
                .font(.title3.weight(.semibold))
            Text(StatusText.formatXReportBody(store.app.usage, lastRemaining: store.app.config.activeAccount?.lastRemaining))
                .font(.body)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    var eventReport: some View {
        VStack(alignment: .leading, spacing: 10) {
            filters
            Text(store.status)
                .font(.caption)
                .foregroundStyle(.secondary)
            ViewThatFits(in: .horizontal) {
                HStack(alignment: .lastTextBaseline, spacing: 28) {
                    kpiStrip
                    mixBlock
                }
                VStack(alignment: .leading, spacing: 6) {
                    kpiStrip
                    mixBlock
                }
            }
            UsageChartView(
                series: store.chartSeries,
                hiddenModels: store.hiddenChartModels,
                hourly: store.chartHourly,
                onHourlyChange: { store.chartHourly = $0 },
                onToggleModel: { store.toggleChartModel($0) }
            )
            .frame(minHeight: 140, idealHeight: 240, maxHeight: 280)
            .layoutPriority(-1)
            models
            details
        }
    }

    var filters: some View {
        ChipFlowLayout(hSpacing: 10, vSpacing: 8) {
            Toggle("开始日期", isOn: $store.startEnabled)
            DatePicker("", selection: $store.startDate, displayedComponents: .date)
                .labelsHidden()
                .disabled(!store.startEnabled)
                .environment(\.timeZone, TimeZone.current)
            Toggle("结束日期", isOn: $store.endEnabled)
            DatePicker("", selection: $store.endDate, displayedComponents: .date)
                .labelsHidden()
                .disabled(!store.endEnabled)
                .environment(\.timeZone, TimeZone.current)
            if store.isTeam {
                Picker("范围", selection: $store.teamScope) {
                    Text("仅自己").tag(false)
                    Text("全员").tag(true)
                }
                .frame(width: 140)
            }
            if store.accountChoices.count > 1 {
                Picker("账号", selection: $store.accountFilter) {
                    Text("全部账号").tag("")
                    ForEach(store.accountChoices) { choice in
                        Text(choice.label).tag(choice.id)
                    }
                }
                .frame(minWidth: 160)
            }
            Picker("类型", selection: $store.kind) {
                Text("全部类型").tag("")
                Text("套餐内").tag(UsageEvents.kindIncluded)
                Text("免费").tag(UsageEvents.kindFree)
                Text("按需").tag(UsageEvents.kindOnDemand)
            }
            .frame(width: 140)
            Picker("额度", selection: $store.category) {
                Text("全部额度").tag("")
                Text("First-party").tag(UsageEvents.categoryFirstParty)
                Text("API").tag(UsageEvents.categoryAPI)
                Text("Grok Bot").tag(UsageEvents.categoryGrokBot)
            }
            .frame(width: 150)
            Picker("模型", selection: $store.model) {
                Text("全部模型").tag("")
                ForEach(store.modelNames, id: \.self) { name in
                    Text(name).tag(name)
                }
            }
            .frame(minWidth: 180)
            Picker("来源", selection: $store.cloud) {
                Text("全部来源").tag("")
                Text("本机").tag("local")
                Text("云端 Agent").tag("cloud")
            }
            .frame(width: 150)
            HStack(spacing: 10) {
                Button("同步") { Task { await store.sync() } }
                    .disabled(store.syncing)
                    .frame(minWidth: 84)
                Button("导出 CSV") { store.exportCSV() }
                    .disabled(store.report.events.isEmpty)
                    .frame(minWidth: 84)
            }
        }
    }

    var kpiStrip: some View {
        let report = store.report
        let discount = UsageEvents.formatDiscount(cny: report.totalCny, cents: report.totalCents, rate: report.usdCnyRate)
        return HStack(alignment: .top, spacing: 32) {
            kpiCell("请求", "\(report.eventCount)")
            kpiCell("Token", UsageParser.formatTokenCount(Double(report.totalTokens)))
            if report.hasCost { kpiCell("费用", UsageParser.formatUSDCents(report.totalCents)) }
            if discount != "—" { kpiCell("折扣", discount) }
            let perMillion = StatusText.formatReportPerMillionKpi(totalCny: report.totalCny, totalTokens: report.totalTokens)
            if !perMillion.isEmpty { kpiCell("每百万Token", perMillion) }
            if let usage = store.app.usage, usage.showsAmount {
                kpiCell("企业额度（展示）", UsageParser.formatSpendRange(used: usage.usedCents, limit: usage.limitCents))
            }
        }
    }

    var mixBlock: some View {
        Text(mixText)
            .font(.caption)
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
    }

    func kpiCell(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            Text(value).font(.title3.weight(.semibold))
        }
    }

    var mixText: String {
        let report = store.report
        var mix = "套餐内 \(report.includedCount) · 免费 \(report.freeCount) · 按需 \(report.onDemandCount)"
        mix += "    First-party \(report.firstPartyCount) · API \(report.apiCount) · Grok Bot \(report.grokBotCount)"
        if report.headlessCount > 0 { mix += " · 云端 \(report.headlessCount)" }
        mix += StatusText.formatReportSpendKpi(
            totalCny: report.totalCny,
            planCny: report.planCny,
            onDemandCny: report.onDemandCny,
            usdCnyRate: report.usdCnyRate,
            usesActual: report.usesActualCny,
            windowPlanCny: report.windowPlanCny
        )
        return mix
    }

    var models: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("按模型").font(.caption).foregroundStyle(.secondary)
            Table(store.report.models) {
                TableColumn("模型") { row in Text(row.name) }
                TableColumn("Token") { row in Text(UsageParser.formatTokenCount(Double(row.tokens))).frame(maxWidth: .infinity, alignment: .trailing) }
                TableColumn("费用") { row in Text(row.cents > 0 ? UsageParser.formatUSDCents(row.cents) : "—").frame(maxWidth: .infinity, alignment: .trailing) }
                TableColumn("实付") { row in Text(row.cny > 0 ? UsageEvents.formatCNY(row.cny) : "—").frame(maxWidth: .infinity, alignment: .trailing) }
                TableColumn("折扣") { row in
                    Text(UsageEvents.formatDiscount(cny: row.cny, cents: row.cents, rate: store.report.usdCnyRate))
                        .frame(maxWidth: .infinity, alignment: .trailing)
                }
                TableColumn("次数") { row in Text(String(row.count)).frame(maxWidth: .infinity, alignment: .trailing) }
                TableColumn("云端") { row in Text(row.headlessCount > 0 ? String(row.headlessCount) : "—").frame(maxWidth: .infinity, alignment: .trailing) }
            }
            .frame(minHeight: 220, maxHeight: 520)
        }
        .padding(.top, 8)
    }

    var details: some View {
        VStack(alignment: .leading, spacing: 4) {
            let empty = StatusText.formatReportFilterEmpty(store.events.count)
            Text(store.events.isEmpty || !store.report.events.isEmpty || empty.isEmpty ? "明细" : "明细 · \(empty)")
                .font(.caption)
                .foregroundStyle(.secondary)
            // 只有一个账号时不必占一列（Windows 也是这么处理的）；条件列要 macOS 14.4，
            // 这里用两套 Table 分支，部署目标仍是 13。
            if store.showAccountColumn {
                Table(store.pagedEvents) {
                    TableColumn("日期 (本地时间)") { ev in Text(UsageEvents.formatTime(ev.timestampMs)) }
                    TableColumn("账号") { ev in Text(store.eventLabels[ev.id] ?? "") }
                    TableColumn("用户") { ev in Text(ev.userEmail) }
                    TableColumn("类型") { ev in Text(UsageEvents.kindLabel(ev.kind)) }
                    TableColumn("模型") { ev in Text(ev.model) }
                    TableColumn("Token") { ev in Text(UsageParser.formatTokenCount(Double(ev.tokens))).frame(maxWidth: .infinity, alignment: .trailing) }
                    TableColumn("费用") { ev in Text(UsageEvents.formatCost(ev)).frame(maxWidth: .infinity, alignment: .trailing) }
                    TableColumn("实付") { ev in Text(UsageEvents.formatEventCny(ev)).frame(maxWidth: .infinity, alignment: .trailing) }
                    TableColumn("云端") { ev in Text(ev.isHeadless ? "是" : "否") }
                }
            } else {
                Table(store.pagedEvents) {
                    TableColumn("日期 (本地时间)") { ev in Text(UsageEvents.formatTime(ev.timestampMs)) }
                    TableColumn("用户") { ev in Text(ev.userEmail) }
                    TableColumn("类型") { ev in Text(UsageEvents.kindLabel(ev.kind)) }
                    TableColumn("模型") { ev in Text(ev.model) }
                    TableColumn("Token") { ev in Text(UsageParser.formatTokenCount(Double(ev.tokens))).frame(maxWidth: .infinity, alignment: .trailing) }
                    TableColumn("费用") { ev in Text(UsageEvents.formatCost(ev)).frame(maxWidth: .infinity, alignment: .trailing) }
                    TableColumn("实付") { ev in Text(UsageEvents.formatEventCny(ev)).frame(maxWidth: .infinity, alignment: .trailing) }
                    TableColumn("云端") { ev in Text(ev.isHeadless ? "是" : "否") }
                }
            }
            pager
        }
    }

    var pager: some View {
        HStack(spacing: 10) {
            Spacer(minLength: 0)
            Text("每页")
                .font(.caption)
                .foregroundStyle(.secondary)
            Picker("每页", selection: $store.pageSize) {
                ForEach(ReportStore.pageSizes, id: \.self) { size in
                    Text(size > 0 ? "\(size)" : "全部").tag(size)
                }
            }
            .labelsHidden()
            .pickerStyle(.menu)
            .frame(width: 78)
            Text(store.pageInfoText)
                .font(.caption)
                .foregroundStyle(.secondary)
                .monospacedDigit()
            Button("上一页") { store.goPage(store.safePageIndex - 1) }
                .disabled(store.safePageIndex <= 0)
            Button("下一页") { store.goPage(store.safePageIndex + 1) }
                .disabled(store.safePageIndex >= store.pageCount - 1)
        }
        .padding(.top, 2)
    }
}

extension DailyUsageRow: Identifiable {
    public var id: String { date }
}

extension ModelUsageRow: Identifiable {
    public var id: String { name }
}

extension UsageEvent: Identifiable {}

@MainActor
final class ReportWindowController: NSObject, NSWindowDelegate {
    static let shared = ReportWindowController()
    private var window: NSWindow?
    private var store: ReportStore?

    func show(app: AppStore) {
        FlyoutWindowController.shared.close()
        MenubarActivation.promoteForWindow()
        AppDelegate.ensureStatusItemVisible()
        if window == nil {
            let win = NSWindow(
                contentRect: NSRect(x: 0, y: 0, width: 1020, height: 680),
                styleMask: [.titled, .closable, .miniaturizable, .resizable],
                backing: .buffered,
                defer: false
            )
            win.title = "用量报表"
            win.minSize = NSSize(width: 940, height: 580)
            win.isReleasedWhenClosed = false
            win.delegate = self
            ColorModeAppearance.apply(to: win, mode: app.config.colorMode)
            window = win
        }
        if store == nil {
            let reportStore = ReportStore(app: app)
            store = reportStore
            window?.contentView = NSHostingView(rootView: ReportRootView(store: reportStore))
            if let screen = NSScreen.main {
                window?.setFrame(screen.visibleFrame, display: true)
            } else {
                window?.center()
            }
        } else {
            store?.reloadForCurrentAccount()
        }
        window?.makeKeyAndOrderFront(nil)
        Task { await store?.sync() }
    }

    func applyAppearance(_ mode: String) {
        ColorModeAppearance.apply(to: window, mode: mode)
    }

    func reloadIfVisible() {
        guard window?.isVisible == true else { return }
        store?.reloadForCurrentAccount()
        Task { await store?.sync() }
    }

    func close() {
        dismiss()
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        dismiss()
        return false
    }

    func windowWillClose(_ notification: Notification) {
        MenubarActivation.restoreAfterClosing(notification.object as? NSWindow)
    }

    private func dismiss() {
        window?.orderOut(nil)
        MenubarActivation.restoreNow(excluding: window)
    }
}
