import AppKit
import CursorTokenCore
import Security
import SwiftUI
import UniformTypeIdentifiers

struct SettingsRootView: View {
    @ObservedObject var store: AppStore
    @State private var addOpen = false
    @State private var accountEditorOpen = true
    @State private var showPasteCookie = false
    @State private var tab = "account"
    @State private var importing = false
    @State private var tokenText = ""
    @State private var loginProfileId = ""
    @State private var intervalText = "10"
    @State private var doubaoCheckinTimeText = AppConfig.doubaoCheckinDefaultTime
    @State private var planUsdText = "0"
    @State private var actualCnyText = "0"
    @State private var channel = ""
    @State private var cnyRateText = "7.5"
    @State private var thresholdText = "50,20,5"
    @State private var cloudEmail = ""
    @State private var cloudPassword = ""
    @State private var cloudDataPassphrase = ""
    @State private var cloudDataPassphraseConfirm = ""
    @State private var generatedDataPassphrase = ""
    @State private var verificationCode = ""
    @State private var showVerification = false
    @State private var resetCode = ""
    @State private var resetNewPassword = ""
    @State private var showPasswordReset = false
    @State private var syncStatus = ""
    @State private var showChangePassword = false
    @State private var showChangeDataPassphrase = false
    @State private var newDataPassphrase = ""
    @State private var confirmDataPassphrase = ""
    @State private var oldCloudPassword = ""
    @State private var newCloudPassword = ""
    @State private var confirmCloudPassword = ""
    @State private var deletePassword = ""
    @State private var showDeleteConfirm = false
    @State private var hint = ""
    @State private var doubaoCookieText = ""
    @State private var doubaoLoginRunning = false
    @FocusState private var tokenFocused: Bool
    @State private var fittedBody: CGFloat = 0
    @State private var testNotifyNote = ""
    var startImport: Bool = false
    var focusToken: Bool = false

    var body: some View {
        VStack(spacing: 12) {
            SettingsTabBar(selection: $tab)
            Group {
                switch tab {
                case "notify": notifyPage
                case "menu": menuPage
                case "sync": syncPage
                default: accountPage
                }
            }
        }
        .padding(SettingsMetrics.padding)
        .frame(width: SettingsMetrics.width, height: pageHeight)
        .onPreferenceChange(SettingsBodyHeightKey.self) { height in
            guard height > fittedBody + 1 else { return }
            fittedBody = height
            fitWindow()
        }
        .onAppear {
            reloadFields()
            if focusToken || store.focusToken {
                addOpen = true
                tokenFocused = true
            }
            if startImport || store.pendingCursorImport {
                addOpen = true
                store.pendingCursorImport = false
                Task { await importFrom(prefer: "cursor-app") }
            }
            fitWindow()
        }
        .onChange(of: store.settingsReloadTick) { _ in
            reloadFields()
        }
        .onChange(of: store.focusToken) { focused in
            if focused {
                addOpen = true
                tokenFocused = true
            }
        }
        .onChange(of: store.pendingCursorImport) { pending in
            if pending {
                store.pendingCursorImport = false
                Task { await importFrom(prefer: "cursor-app") }
            }
        }
        .onChange(of: store.config.activeAccountId) { _ in
            actualCnyText = formatDecimal(store.config.activeAccount?.actualCny ?? 0)
            channel = store.config.activeAccount?.channel ?? ""
        }
        .onChange(of: store.config.syncLastAt) { _ in adoptCloudSyncStatus() }
        .onChange(of: store.config.syncLastError) { _ in adoptCloudSyncStatus() }
    }

    var isTemporaryAccount: Bool {
        AccountValidity.isTemporary(store.config.activeAccount)
    }

    var modeLabel: String {
        switch store.config.trayDisplayMode {
        case "number": return "纯数字"
        case "dot": return "仅色点"
        default: return "圆环百分比"
        }
    }

    func fitWindow() {
        SettingsWindowController.shared.resizeTo(height: pageHeight)
    }

    func fieldCaption(_ title: String) -> some View {
        Text(title)
            .font(.subheadline)
            .foregroundStyle(.secondary)
    }

    func fieldWidth<V: View>(_ view: V, max: CGFloat = 360) -> some View {
        SettingsFieldBox(width: max) { view }
    }

    /// Menu + buttons: hug the longest title. A Picker/MenuPickerStyle inside
    /// ScrollView inherits the field width, leaving a trailing gutter and `>`.
    func settingsMenuPicker<Selection: Hashable>(
        selection: Binding<Selection>,
        current: String,
        options: [(Selection, String)]
    ) -> some View {
        Menu {
            ForEach(options, id: \.0) { value, title in
                Button {
                    selection.wrappedValue = value
                } label: {
                    if value == selection.wrappedValue {
                        Label(title, systemImage: "checkmark")
                    } else {
                        Text(title)
                    }
                }
            }
        } label: {
            SettingsFieldBox {
                HStack(spacing: 6) {
                    Text(current)
                        .lineLimit(1)
                    Image(systemName: "chevron.down")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(.secondary)
                }
            }
        }
        .menuIndicator(.hidden)
        .buttonStyle(.plain)
        .fixedSize(horizontal: true, vertical: false)
    }

    /// Single field + popover calendar (B / B3). Avoids the system DatePicker
    /// that expands a calendar inline inside ScrollView.
    func settingsDateTimeField(selection: Binding<Date>) -> some View {
        SettingsDateTimeField(selection: selection)
    }

    func settingsDurationField(days: Binding<Int>, hours: Binding<Int>) -> some View {
        SettingsDurationField(days: days, hours: hours)
    }

    func settingsPage<V: View>(spacing: CGFloat, @ViewBuilder content: () -> V) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: spacing) {
                    content()
                }
                .frame(maxWidth: .infinity, alignment: .topLeading)
                .fixedSize(horizontal: false, vertical: true)
                .background(
                    GeometryReader { geo in
                        Color.clear.preference(key: SettingsBodyHeightKey.self, value: geo.size.height)
                    }
                )
            }
            footer
                .padding(.top, SettingsMetrics.footerGap)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    var accountPage: some View {
        settingsPage(spacing: 10) {
            accountPageHeader
            accountTable
            doubaoCard
            if !store.accountCheckStatus.isEmpty {
                Text(store.accountCheckStatus)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            if !store.accountSwitchStatus.isEmpty {
                Text(store.accountSwitchStatus)
                    .font(.caption)
                    .foregroundStyle(store.accountSwitchIsError ? Color.red : Color.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .sheet(isPresented: $addOpen) {
            addAccountSheet
        }
    }

    var accountPageHeader: some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text("账号").font(.title3).fontWeight(.semibold)
            Text(accountSummary)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 8)
            Button("检查状态") { store.requestRefresh() }
                .controlSize(.small)
                .disabled(store.config.accounts.isEmpty || !store.accountCheckStatus.isEmpty)
            Button("云端管理") { openCloudWeb() }
                .controlSize(.small)
                .help("账号改名、默认账号、成本参数和云账号管理已迁到 remain.harker.cn")
            Button("添加账号") { addOpen = true }
                .controlSize(.small)
                .buttonStyle(.borderedProminent)
        }
    }

    func openCloudWeb() {
        if let url = URL(string: "https://remain.harker.cn/") {
            NSWorkspace.shared.open(url)
        }
    }

    var accountSummary: String {
        let total = store.config.accounts.count
        guard total > 0 else { return "还没有账号" }
        let inUse = store.config.accounts.filter { account in
            account.isDoubao ? account.id == store.config.activeDoubaoAccountId : account.id == store.config.activeAccountId
        }.count
        let stamp = store.config.accounts
            .map { StatusText.formatAccountCheckTime($0) }
            .filter { $0 != "—" }
            .max() ?? "—"
        return "\(total) 个 · \(inUse) 个使用中 · 已同步 \(stamp)"
    }

    var doubaoCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            if store.config.doubaoAccounts.isEmpty {
                HStack(spacing: 8) {
                    Text("豆包账号").font(.callout).fontWeight(.semibold)
                    InfoHint(text: "Cookie 只存本机，不参与云同步；额度概要与使用明细会同步到云端。刷新最短 5 分钟。")
                    Spacer()
                    Button("登录豆包账号") { loginDoubaoAccount(existing: nil) }
                        .controlSize(.small)
                        .buttonStyle(.borderedProminent)
                        .disabled(doubaoLoginRunning)
                }
            } else {
                doubaoAccountsPanel
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Color.primary.opacity(0.04))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .stroke(Color.primary.opacity(0.10), lineWidth: 1)
        )
    }

    var doubaoAccountsPanel: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("豆包账号").font(.headline)
                InfoHint(text: "Cookie 只存本机，不参与云同步；额度概要和明细会同步到云端。")
                Spacer()
                Button("登录新账号") { loginDoubaoAccount(existing: nil) }
                    .disabled(doubaoLoginRunning)
            }
            ForEach(store.config.doubaoAccounts, id: \.id) { account in
                HStack(spacing: 8) {
                    AccountAvatar(account: account, active: account.id == store.config.activeDoubaoAccountId)
                    Text(account.displayLabel)
                        .font(.callout)
                        .fontWeight(account.id == store.config.activeDoubaoAccountId ? .semibold : .regular)
                        .lineLimit(1)
                    if !account.membershipType.isEmpty,
                       account.membershipType.lowercased() != account.displayLabel.lowercased() {
                        Text(account.membershipType)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                    Text(StatusText.formatAccountCheckStatus(account))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    if account.id == store.config.activeDoubaoAccountId,
                       let next = store.doubaoNextRefreshAt {
                        Text("· 下次 \(shortTime(next))")
                            .font(.caption2)
                            .foregroundStyle(.tertiary)
                            .lineLimit(1)
                    }
                    Spacer(minLength: 8)
                    Button("重新登录") { loginDoubaoAccount(existing: account) }
                        .disabled(doubaoLoginRunning)
                    Button("删除") { deleteDoubaoAccount(account) }
                }
            }
            DisclosureGroup(isExpanded: $showPasteCookie) {
                VStack(alignment: .leading, spacing: 6) {
                    TextEditor(text: $doubaoCookieText)
                        .font(.system(.caption, design: .monospaced))
                        .frame(height: 54)
                        .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.3)))
                    HStack {
                        Button("用粘贴的 Cookie 更新当前豆包账号") { savePastedDoubaoCookie() }
                            .disabled(store.config.activeDoubaoAccount == nil)
                        Text("页面侧栏「设置 → 账号」可复制 Cookie。")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                .padding(.top, 4)
            } label: {
                Text("手动粘贴 Cookie")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            .buttonStyle(.plain)
        }
    }

    func shortTime(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm"
        return formatter.string(from: date)
    }

    func loginDoubaoAccount(existing: Account?) {
        guard !doubaoLoginRunning else { return }
        doubaoLoginRunning = true
        let profileId = existing?.id ?? DoubaoCredentials.randomAccountId()
        Task {
            let cookie = await DoubaoLoginController.shared.run(accountId: profileId)
            guard let cookie, !cookie.isEmpty else {
                doubaoLoginRunning = false
                return
            }
            let canonicalId = await store.resolveDoubaoCanonicalId(cookie: cookie)
            doubaoLoginRunning = false
            let message = store.saveDoubaoAccount(cookie: cookie, existingId: existing?.id, canonicalId: canonicalId)
            store.importStatus = message.isEmpty ? "已添加豆包账号" : message
        }
    }

    func savePastedDoubaoCookie() {
        let text = doubaoCookieText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        let existingId = store.config.activeDoubaoAccount?.id
        Task {
            let canonicalId = await store.resolveDoubaoCanonicalId(cookie: text)
            let message = store.saveDoubaoAccount(cookie: text, existingId: existingId, canonicalId: canonicalId)
            if message.isEmpty {
                doubaoCookieText = ""
                store.importStatus = "已更新豆包账号 Cookie"
            } else {
                store.importStatus = message
            }
        }
    }

    func deleteDoubaoAccount(_ account: Account) {
        let alert = NSAlert()
        alert.messageText = "删除豆包账号"
        alert.informativeText = "将删除本机保存的「\(account.displayLabel)」Cookie，不影响豆包网站上的账号。"
        alert.addButton(withTitle: "删除")
        alert.addButton(withTitle: "取消")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        store.removeDoubaoAccount(account.id)
    }

    var addAccountSheet: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("添加账号").font(.headline)
            HStack(spacing: 6) {
                Button("登录新账号") { loginNewAccount() }
                    .buttonStyle(.borderedProminent)
                    .disabled(importing)
                InfoHint(text: "用 Gork Build 官方 CLI 生成授权链接，在本窗口内完成登录，不跳默认浏览器；该账号也会同步成为 cursor-agent 的命令行登录账号。")
            }
            HStack(spacing: 6) {
                Text("粘贴已有 Token").font(.headline)
                InfoHint(text: "每行一个 Token；已在 Gork Build 登录时点「从 Gork Build 导入」即可。")
            }
            .padding(.top, 4)
            TextEditor(text: $tokenText)
                .font(.system(.body, design: .monospaced))
                .frame(minHeight: 88, maxHeight: 120)
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.3)))
                .focused($tokenFocused)
            HStack {
                Button("添加") { Task { await addPastedAccounts() } }
                    .disabled(importing)
                Button("从 Gork Build 导入") { Task { await importFrom(prefer: "cursor-app") } }
                    .disabled(importing)
                Spacer()
                Button("完成") { addOpen = false }
            }
            if !store.importStatus.isEmpty {
                Text(store.importStatus)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }

            Divider().padding(.vertical, 4)
            HStack(spacing: 6) {
                Text("豆包账号").font(.headline)
                InfoHint(text: "独立窗口登录后自动保存 Cookie；Cookie 只存本机，不参与云同步。")
            }
            Button("登录豆包账号") { loginDoubaoAccount(existing: nil) }
                .disabled(doubaoLoginRunning)
            TextEditor(text: $doubaoCookieText)
                .font(.system(.caption, design: .monospaced))
                .frame(minHeight: 54, maxHeight: 84)
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.3)))
            HStack(spacing: 6) {
                Button("添加豆包账号（粘贴 Cookie）") { addPastedDoubaoAccount() }
                InfoHint(text: "也可在豆包网页侧栏「设置 → 账号」里复制 Cookie。")
                Spacer()
            }
        }
        .padding(20)
        .frame(width: 440)
    }

    func addPastedDoubaoAccount() {
        let text = doubaoCookieText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        Task {
            let canonicalId = await store.resolveDoubaoCanonicalId(cookie: text)
            let message = store.saveDoubaoAccount(cookie: text, existingId: nil, canonicalId: canonicalId)
            if message.isEmpty {
                doubaoCookieText = ""
                store.importStatus = "已添加豆包账号"
            } else {
                store.importStatus = message
            }
        }
    }

    var notifyPage: some View {
        settingsPage(spacing: 16) {
            Text("刷新与通知").font(.title3.bold())

            SettingsSection("刷新") {
                SettingsRow("刷新间隔（分钟）", hint: "后台多久拉一次额度，最短 5 分钟。") {
                    fieldWidth(TextField("10", text: $intervalText).textFieldStyle(.plain), max: 96)
                }
            }

            SettingsSection("提醒") {
                SettingsRow("告警阈值", hint: "剩余额度跌破每一档时提醒一次，逗号分隔，例如 50,20,5。") {
                    fieldWidth(TextField("50,20,5", text: $thresholdText).textFieldStyle(.plain), max: 160)
                }
                SettingsRowDivider()
                SettingsRow("启用用量通知") {
                    Toggle("", isOn: notifyBinding)
                        .labelsHidden()
                        .toggleStyle(.switch)
                }
                SettingsRowDivider()
                SettingsRow(
                    "启用耗尽风险通知",
                    hint: "按本月消耗速度估算，可能在周期结束前用完时提醒。"
                ) {
                    Toggle("", isOn: exhaustBinding)
                        .labelsHidden()
                        .toggleStyle(.switch)
                }
                SettingsRowDivider()
                SettingsRow("测试通知", note: testNotifyNote) {
                    Button("发送测试通知") { sendTestNotification() }
                        .controlSize(.small)
                }
            }

            SettingsSection("豆包定时签到") {
                SettingsRow(
                    "定时自动签到",
                    hint: "每天到点在后台通过官方豆包桌面客户端打开活动页完成每日签到（+200 额度），不直接调用接口。成功或已签到后自动刷新豆包额度；配置只存本机，不参与云同步。"
                ) {
                    Toggle("", isOn: doubaoCheckinBinding)
                        .labelsHidden()
                        .toggleStyle(.switch)
                }
                SettingsRowDivider()
                SettingsRow(
                    "签到时间",
                    hint: "本地时间，24 小时制 HH:mm，默认 09:00；错过设定时间会在下次检查时补签，失败最多重试 3 次。"
                ) {
                    fieldWidth(TextField("09:00", text: $doubaoCheckinTimeText).textFieldStyle(.plain), max: 96)
                }
                SettingsRowDivider()
                SettingsRow(
                    "立即签到",
                    hint: "需要本机已安装并登录豆包桌面客户端；首次使用可能需要在「系统设置 → 隐私与安全性 → 辅助功能」中允许余量计。",
                    note: store.doubaoCheckinRunning ? "正在打开豆包客户端签到…" : DoubaoCheckinPolicy.formatStatus(store.config)
                ) {
                    Button("立即签到") { Task { await store.runDoubaoCheckin(manual: true) } }
                        .controlSize(.small)
                        .disabled(store.doubaoCheckinRunning)
                }
            }
        }
    }

    var menuPage: some View {
        settingsPage(spacing: 16) {
            Text("菜单栏与启动").font(.title3.bold())

            SettingsSection("外观") {
                SettingsRow("颜色") {
                    AppearanceSegment(selection: colorBinding)
                }
            }

            SettingsSection("菜单栏图标") {
                SettingsRow(
                    "图标样式",
                    hint: "菜单栏上直接显示当前账号的剩余额度：圆环 + 百分比、纯数字，或只用颜色区分。右侧为实际大小预览。"
                ) {
                    HStack(spacing: 10) {
                        settingsMenuPicker(
                            selection: modeBinding,
                            current: modeLabel,
                            options: [
                                ("ring", "圆环百分比"),
                                ("number", "纯数字"),
                                ("dot", "仅色点"),
                            ]
                        )
                        menubarIconPreview
                    }
                }
                SettingsRowDivider()
                SettingsRow(
                    "展示账号",
                    hint: "固定用某个账号的额度画菜单栏图标和浮窗；「跟随当前账号」则随切换变化。只影响展示，不改当前账号。"
                ) {
                    settingsMenuPicker(
                        selection: trayAccountBinding,
                        current: trayAccountLabel,
                        options: trayAccountOptions
                    )
                }
            }

            SettingsSection("悬浮额度条") {
                SettingsRow(
                    "显示悬浮额度条",
                    hint: "贴在屏幕左/右边缘的极简发丝线，Cursor 与豆包使用等长满格尺度、上下排列，整体高度与简洁进度窗一致并上下对齐，以极淡同色底线标示满格范围、不画突出边界的刻度；点击边缘透明区域弹出与发丝线呼应的简洁进度窗（窗内为更易读的圆角胶囊进度条）。"
                ) {
                    Toggle("", isOn: floatingBarBinding)
                        .labelsHidden()
                        .toggleStyle(.switch)
                }
                SettingsRowDivider()
                SettingsRow(
                    "贴边位置",
                    hint: "选择悬浮额度条贴在屏幕左侧还是右侧。"
                ) {
                    FloatingBarSideSegment(selection: floatingBarSideBinding)
                        .disabled(!store.config.floatingBarEnabled)
                        .opacity(store.config.floatingBarEnabled ? 1 : 0.55)
                }
                SettingsRowDivider()
                SettingsRow(
                    "透明度",
                    hint: "调节悬浮额度条的不透明度；数值越低越透明，20% 为最低可读值。"
                ) {
                    HStack(spacing: 8) {
                        Slider(
                            value: floatingBarOpacityBinding,
                            in: AppConfig.floatingBarOpacityRange,
                            step: 0.05
                        )
                        .frame(width: 156)
                        .labelsHidden()
                        Text("\(Int((AppConfig.normalizeFloatingBarOpacity(store.config.floatingBarOpacity) * 100).rounded()))%")
                            .font(.system(size: 12, design: .monospaced))
                            .foregroundStyle(.secondary)
                            .frame(width: 40, alignment: .trailing)
                    }
                    .disabled(!store.config.floatingBarEnabled)
                    .opacity(store.config.floatingBarEnabled ? 1 : 0.55)
                }
                SettingsRowDivider()
                SettingsRow(
                    "进度显示",
                    hint: "额度：显示各平台剩余额度；次数：像手表计步一样，进度 = 今日已用次数 ÷ 每日目标次数，每走到 100% 即保留原色为底、从起点叠加新颜色继续累计下一轮，次日零点重置。"
                ) {
                    FloatingBarMetricSegment(selection: floatingBarMetricBinding)
                        .disabled(!store.config.floatingBarEnabled)
                        .opacity(store.config.floatingBarEnabled ? 1 : 0.55)
                }
                if isFloatingBarCountMetric {
                    SettingsRowDivider()
                    SettingsRow(
                        "目标次数",
                        hint: "分别设置 Cursor 每日请求次数目标和豆包每日对话次数目标，范围 1–999。"
                    ) {
                        HStack(spacing: 6) {
                            Text("Cursor")
                                .font(.system(size: 12))
                                .foregroundStyle(.secondary)
                            fieldWidth(
                                TextField("20", value: floatingBarCursorTargetBinding, format: .number)
                                    .textFieldStyle(.plain)
                                    .multilineTextAlignment(.trailing),
                                max: 64
                            )
                            Text("次")
                                .font(.system(size: 12))
                                .foregroundStyle(.secondary)
                            Text("豆包")
                                .font(.system(size: 12))
                                .foregroundStyle(.secondary)
                                .padding(.leading, 4)
                            fieldWidth(
                                TextField("20", value: floatingBarDoubaoDailyTargetBinding, format: .number)
                                    .textFieldStyle(.plain)
                                    .multilineTextAlignment(.trailing),
                                max: 64
                            )
                            Text("次")
                                .font(.system(size: 12))
                                .foregroundStyle(.secondary)
                        }
                        .disabled(!store.config.floatingBarEnabled)
                        .opacity(store.config.floatingBarEnabled ? 1 : 0.55)
                    }
                }
            }

            SettingsSection("启动与更新") {
                SettingsRow("开机自启", note: "下次登录生效") {
                    Toggle("", isOn: autostartBinding)
                        .labelsHidden()
                        .toggleStyle(.switch)
                }
                SettingsRowDivider()
                SettingsRow("自动检查并安装更新") {
                    Toggle("", isOn: autoUpdateBinding)
                        .labelsHidden()
                        .toggleStyle(.switch)
                }
                SettingsRowDivider()
                SettingsRow(
                    "更新",
                    hint: "对照 GitHub 正式版（v*）。打包版下载替换后重启；开发运行则打开下载页。",
                    note: store.updateStatus
                ) {
                    Button("检查更新") {
                        Task { await store.checkForUpdate(manual: true) }
                    }
                    .controlSize(.small)
                    .disabled(store.updateBusy)
                }
                SettingsRowDivider()
                SettingsRow("版本") {
                    Text(AppUpdate.displayVersion())
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(.secondary)
                }
            }
        }
    }

    /// 菜单栏图标的实际大小预览：用与托盘同一套绘制，模板图跟随系统着色。
    var menubarIconPreview: some View {
        let failed = !(store.errorMessage ?? "").isEmpty
        let image = MenubarIcon.image(
            remaining: store.usage?.remainingPercent,
            error: failed,
            mode: store.config.trayDisplayMode,
            pointSize: 18
        )
        return Image(nsImage: image)
            .renderingMode(.template)
            .interpolation(.high)
            .foregroundStyle(.primary)
            .frame(width: 22, height: 22)
            .background(
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .fill(Color.primary.opacity(0.06))
            )
            .accessibilityLabel("菜单栏图标预览")
    }

    func sendTestNotification() {
        let text: String
        if let percent = store.usage?.remainingPercent {
            text = String(format: "当前剩余额度 %.0f%%，这是一条测试通知。", percent)
        } else {
            text = "这是一条测试通知。"
        }
        store.notify("额度提醒（测试）", text)
        testNotifyNote = "已发送，没收到请检查系统通知权限"
        DispatchQueue.main.asyncAfter(deadline: .now() + 6) {
            if testNotifyNote.hasPrefix("已发送") {
                testNotifyNote = ""
            }
        }
    }

    var syncPage: some View {
        settingsPage(spacing: 16) {
            Text("云同步").font(.title3.bold())

            SettingsSection("云账号") {
                if store.config.cloudLoggedIn {
                    syncLoggedInRows
                } else {
                    syncLoginRows
                }
            }

            SettingsSection("状态") {
                SettingsRow("") {
                    Text(syncStatus.isEmpty ? "—" : syncStatus)
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.trailing)
                }
                SettingsRowDivider()
                SettingsRow("明细采集") {
                    Text(store.collectorStatusText)
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.trailing)
                }
            }
        }
    }

    @ViewBuilder var syncLoggedInRows: some View {
        SettingsRow("账号") {
            Text("已登录  \(store.config.cloudEmail)")
                .font(.system(size: 12, weight: .semibold))
        }
        SettingsRowDivider()
        SettingsRow("管理", hint: "注册、找回密码、修改密码、注销账号和云端数据管理请到 remain.harker.cn 登录后操作。") {
            Button("打开管理页") { openCloudWeb() }
                .controlSize(.small)
        }
        SettingsRowDivider()
        SettingsRow("") {
            FlowRow(spacing: 8) {
                Button("立即同步") { syncNow() }
                Button("退出登录") { logoutCloud() }
            }
        }
    }

    @ViewBuilder var syncLoginRows: some View {
        SettingsRow("邮箱") {
            fieldWidth(TextField("", text: $cloudEmail), max: 200)
        }
        SettingsRowDivider()
        SettingsRow("登录密码", hint: "至少 8 位。") {
            fieldWidth(SecureField("", text: $cloudPassword), max: 200)
        }
        SettingsRowDivider()
        SettingsRow("") {
            FlowRow(spacing: 8) {
                Button("登录") { authCloud(register: false) }
                Button("打开管理页") { openCloudWeb() }
            }
        }
        SettingsRowDivider()
        SettingsRow("提示", hint: "首次使用请先在管理页注册并验证邮箱；忘记密码、改密码、注销账号也在管理页完成。") {
            EmptyView()
        }
    }

    func storageHint(for storage: String) -> String {
        storage == "envelope"
            ? "数据在本机加密后再上传，服务器只存密文。口令遗失无法恢复，请定期导出备份。两台设备需用同一种方式。"
            : "服务器保存账号、设置和用量明细；Token 和账号密码对服务器可见。两台设备需用同一种方式。"
    }

    var pageHeight: CGFloat {
        let raw = fittedBody + SettingsMetrics.padding * 2 + SettingsMetrics.footerReserve + SettingsMetrics.tabBarReserve
        let cap = (NSScreen.main?.visibleFrame.height ?? 800) - 60
        if fittedBody < 1 { return min(SettingsMetrics.width, cap) }
        return min(max(raw, SettingsMetrics.minHeight), cap)
    }

    var footer: some View {
        HStack {
            Text(store.saveError.isEmpty ? hint : store.saveError)
                .foregroundStyle(store.saveError.isEmpty ? Color.secondary : Color.red)
                .font(.caption)
            Spacer()
            Button("取消") { SettingsWindowController.shared.close() }
            Button("应用") { save(close: false) }
            Button("保存") { save(close: true) }.keyboardShortcut(.defaultAction)
        }
    }

    var accountTable: some View {
        VStack(alignment: .leading, spacing: 0) {
            if store.config.accounts.isEmpty {
                Text("还没有账号，点右上角「添加账号」开始。")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 64, alignment: .leading)
                    .padding(.horizontal, 12)
            } else {
                accountHeaderRow
                AccountRowLine()
                let rows = store.config.accounts.filter { !$0.isDoubao }
                ForEach(Array(rows.enumerated()), id: \.element.id) { pair in
                    accountRow(pair.element)
                    if pair.offset < rows.count - 1 {
                        AccountRowLine()
                    }
                }
            }
        }
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Color.primary.opacity(0.04))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .stroke(Color.primary.opacity(0.10), lineWidth: 1)
        )
        .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .accessibilityLabel("当前账号")
    }

    var accountHeaderRow: some View {
        HStack(spacing: 10) {
            Text("账号").frame(maxWidth: .infinity, alignment: .leading)
            Text("额度").frame(width: AccountTableLayout.quota, alignment: .leading)
            Text("状态").frame(width: AccountTableLayout.status, alignment: .leading)
            Text("切换").frame(width: AccountTableLayout.action, alignment: .center)
        }
        .font(.caption)
        .foregroundStyle(.secondary)
        .padding(.horizontal, AccountTableLayout.horizontalPadding)
        .frame(height: AccountTableLayout.headerHeight)
    }

    func accountRow(_ account: Account) -> some View {
        let isActive = account.isDoubao
            ? account.id == store.config.activeDoubaoAccountId
            : account.id == store.config.activeAccountId
        return HStack(spacing: 10) {
            AccountAvatar(account: account, active: isActive)
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text(account.displayLabel)
                        .font(.callout)
                        .fontWeight(isActive ? .semibold : .regular)
                        .lineLimit(1)
                    AccountChip(text: account.isDoubao ? "豆包" : StatusText.formatAccountPlan(account))
                    AccountChip(text: account.accountKind == AccountValidity.temporary ? "临时" : "长期")
                }
                Text("\(StatusText.formatAccountCheckTime(account)) 更新")
                    .font(.caption2)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            AccountQuotaCell(account: account)
                .frame(width: AccountTableLayout.quota, alignment: .leading)
            AccountStatusCell(account: account, active: isActive)
                .frame(width: AccountTableLayout.status, alignment: .leading)
            accountSwitchButton(account)
                .frame(width: AccountTableLayout.action, alignment: .center)
        }
        .padding(.horizontal, AccountTableLayout.horizontalPadding)
        .frame(height: AccountTableLayout.rowHeight)
        .background(alignment: .leading) {
            if isActive {
                Rectangle()
                    .fill(Color.accentColor.opacity(0.10))
                    .overlay(alignment: .leading) {
                        Rectangle().fill(Color.accentColor).frame(width: 3)
                    }
            }
        }
    }

    @ViewBuilder
    private func accountSwitchButton(_ account: Account) -> some View {
        let busy = !store.switchingAccountId.isEmpty
        let switching = store.switchingAccountId == account.id
        Button {
            Task { await store.switchCursorAccount(account) }
        } label: {
            if switching {
                ProgressView()
                    .controlSize(.mini)
                    .frame(width: 26, height: 16)
            } else {
                Text("切换")
                    .font(.caption)
                    .lineLimit(1)
            }
        }
        .buttonStyle(.bordered)
        .controlSize(.small)
        .disabled(busy)
        .help("让 Gork Build 客户端切换到「\(account.displayLabel)」：优先无感热切，不退出登录；必要时会重新打开 Gork Build")
        .accessibilityLabel("切换 Gork Build 到 \(account.displayLabel)")
    }

    var accountEditor: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Text("编辑").font(.callout).fontWeight(.semibold)
                Text(store.config.activeAccount?.displayLabel ?? "")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                Button("让 Gork Build 使用此账号") {
                    guard let account = store.config.activeAccount else { return }
                    Task { await store.switchCursorAccount(account) }
                }
                    .buttonStyle(.plain)
                    .font(.caption)
                    .foregroundStyle(Color.accentColor)
                    .disabled(store.config.activeAccount == nil || !store.switchingAccountId.isEmpty)
                Button("重命名") { rename() }
                    .buttonStyle(.plain)
                    .font(.caption)
                    .foregroundStyle(Color.accentColor)
                    .disabled(store.config.activeAccount == nil)
                Button("删除账号") { deleteAccount() }
                    .buttonStyle(.plain)
                    .font(.caption)
                    .foregroundStyle(Color.red)
                    .disabled(store.config.activeAccount == nil)
            }
            HStack(alignment: .top, spacing: 12) {
                VStack(alignment: .leading, spacing: 4) {
                    fieldCaption("账号类型")
                    settingsMenuPicker(
                        selection: kindBinding,
                        current: isTemporaryAccount ? "临时账号" : "长期账号",
                        options: [
                            (AccountValidity.longTerm, "长期账号"),
                            (AccountValidity.temporary, "临时账号"),
                        ]
                    )
                    .disabled(store.config.activeAccount == nil)
                }
                VStack(alignment: .leading, spacing: 4) {
                    fieldCaption("渠道")
                    settingsMenuPicker(
                        selection: $channel,
                        current: UsageEvents.channelLabel(channel),
                        options: [
                            ("", "未标"),
                            (UsageEvents.channelSelfPay, "自费"),
                            (UsageEvents.channelThirdParty, "第三方"),
                        ]
                    )
                    .disabled(store.config.activeAccount == nil)
                }
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 4) {
                        fieldCaption("实际成本（¥）")
                        InfoHint(text: "仅当前账号。短期号按买价÷天数×30；企业/团队额度不是真实支出。填了实际成本则优先于月费分摊。")
                    }
                    fieldWidth(TextField("0", text: $actualCnyText).textFieldStyle(.plain), max: 120)
                        .disabled(store.config.activeAccount == nil)
                }
            }
            if isTemporaryAccount {
                HStack(alignment: .top, spacing: 12) {
                    VStack(alignment: .leading, spacing: 4) {
                        fieldCaption("开始时间")
                        settingsDateTimeField(selection: startBinding)
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        fieldCaption("有效时间")
                        settingsDurationField(days: daysBinding, hours: hoursBinding)
                    }
                }
                HStack(spacing: 4) {
                    Text(endCaption)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    InfoHint(text: "按开始时间 + 有效期计算，优先于管理端重置日。")
                }
            }
        }
        .padding(.horizontal, AccountTableLayout.horizontalPadding)
        .padding(.vertical, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    var activeBinding: Binding<String> {
        Binding(
            get: { store.config.activeAccountId },
            set: { newId in
                persistAccountFields()
                store.switchAccount(newId)
                actualCnyText = formatDecimal(store.config.activeAccount?.actualCny ?? 0)
                channel = store.config.activeAccount?.channel ?? ""
            }
        )
    }

    var kindBinding: Binding<String> {
        Binding(
            get: { store.config.activeAccount?.accountKind ?? AccountValidity.longTerm },
            set: { setValidity(kind: $0, refresh: true) }
        )
    }

    var startBinding: Binding<Date> {
        Binding(
            get: { AccountSync.parseIso(store.config.activeAccount?.tempStartAt) ?? Date() },
            set: { setValidity(start: $0) }
        )
    }

    var daysBinding: Binding<Int> {
        Binding(
            get: { store.config.activeAccount?.tempValidDays ?? 0 },
            set: { setValidity(days: $0) }
        )
    }

    var hoursBinding: Binding<Int> {
        Binding(
            get: { store.config.activeAccount?.tempValidHours ?? 0 },
            set: { setValidity(hours: $0) }
        )
    }

    var endCaption: String {
        guard let acc = store.config.activeAccount,
              let end = AccountValidity.accountEndIso(acc)
        else { return "请设置有效时间（天和小时可组合）" }
        return "结束于 \(StatusText.formatResetDate(end, includeTime: true))"
    }

    func setValidity(kind: String? = nil, start: Date? = nil, days: Int? = nil, hours: Int? = nil, refresh: Bool = false) {
        guard let acc = store.config.activeAccount else { return }
        var c = store.config
        let newKind = kind ?? acc.accountKind
        var newStart = acc.tempStartAt
        if let start { newStart = AccountSync.nowIso(start) }
        var newDays = days ?? acc.tempValidDays
        let newHours = hours ?? acc.tempValidHours
        if AccountValidity.sanitizeKind(newKind) == AccountValidity.temporary {
            if newStart.trimmingCharacters(in: .whitespaces).isEmpty {
                newStart = AccountSync.nowIso()
            }
            if newDays == 0 && newHours == 0 { newDays = 1 }
        }
        _ = c.updateAccountValidity(acc.id, kind: newKind, startAt: newStart, days: newDays, hours: newHours)
        store.applyConfig(c, refresh: refresh)
    }

    var notifyBinding: Binding<Bool> {
        Binding(
            get: { store.config.notifyEnabled },
            set: { v in applySetting { $0.notifyEnabled = v } }
        )
    }

    var exhaustBinding: Binding<Bool> {
        Binding(
            get: { store.config.notifyExhaustionRisk },
            set: { v in applySetting { $0.notifyExhaustionRisk = v } }
        )
    }

    var doubaoCheckinBinding: Binding<Bool> {
        Binding(
            get: { store.config.doubaoCheckinEnabled },
            set: { v in applySetting { $0.doubaoCheckinEnabled = v } }
        )
    }

    var colorBinding: Binding<String> {
        Binding(
            get: { store.config.colorMode },
            set: { v in store.applyColorMode(v) }
        )
    }

    var modeBinding: Binding<String> {
        Binding(
            get: { store.config.trayDisplayMode },
            set: { v in applySetting { $0.trayDisplayMode = v } }
        )
    }

    var floatingBarBinding: Binding<Bool> {
        Binding(
            get: { store.config.floatingBarEnabled },
            set: { v in applySetting { $0.floatingBarEnabled = v } }
        )
    }

    var floatingBarSideBinding: Binding<String> {
        Binding(
            get: { store.config.floatingBarSide },
            set: { v in applySetting { $0.floatingBarSide = AppConfig.normalizeFloatingBarSide(v) } }
        )
    }

    var floatingBarOpacityBinding: Binding<Double> {
        Binding(
            get: { AppConfig.normalizeFloatingBarOpacity(store.config.floatingBarOpacity) },
            set: { v in applySetting { $0.floatingBarOpacity = AppConfig.normalizeFloatingBarOpacity(v) } }
        )
    }

    var isFloatingBarCountMetric: Bool {
        AppConfig.normalizeFloatingBarMetric(store.config.floatingBarMetric) == "count"
    }

    var floatingBarMetricBinding: Binding<String> {
        Binding(
            get: { AppConfig.normalizeFloatingBarMetric(store.config.floatingBarMetric) },
            set: { v in applySetting { $0.floatingBarMetric = AppConfig.normalizeFloatingBarMetric(v) } }
        )
    }

    var floatingBarCursorTargetBinding: Binding<Int> {
        Binding(
            get: { AppConfig.normalizeFloatingBarDailyTarget(store.config.floatingBarCursorDailyTarget) },
            set: { v in applySetting { $0.floatingBarCursorDailyTarget = AppConfig.normalizeFloatingBarDailyTarget(v) } }
        )
    }

    var floatingBarDoubaoDailyTargetBinding: Binding<Int> {
        Binding(
            get: { AppConfig.normalizeFloatingBarDailyTarget(store.config.floatingBarDoubaoDailyTarget) },
            set: { v in applySetting { $0.floatingBarDoubaoDailyTarget = AppConfig.normalizeFloatingBarDailyTarget(v) } }
        )
    }

    var trayAccountBinding: Binding<String> {
        Binding(
            get: { store.config.trayAccountId },
            set: { v in applySetting { $0.setTrayAccount(v) } }
        )
    }

    var trayAccountLabel: String {
        guard let pinned = store.config.displayAccount, !store.config.trayAccountId.isEmpty else {
            return "跟随当前账号"
        }
        return pinned.displayLabel
    }

    var trayAccountOptions: [(String, String)] {
        [("", "跟随当前账号")] + store.config.cursorAccounts.map { ($0.id, $0.displayLabel) }
    }

    var autostartBinding: Binding<Bool> {
        Binding(
            get: { store.config.autostartEnabled },
            set: { v in var c = store.config; c.autostartEnabled = v; store.applyConfig(c, refresh: false) }
        )
    }

    var autoUpdateBinding: Binding<Bool> {
        Binding(
            get: { store.config.autoUpdateEnabled },
            set: { v in var c = store.config; c.autoUpdateEnabled = v; store.applyConfig(c, refresh: false) }
        )
    }

    func exportPassphrase() -> String {
        if !store.config.syncSecret.trimmingCharacters(in: .whitespaces).isEmpty {
            return store.config.syncSecret
        }
        return cloudDataPassphrase.trimmingCharacters(in: .whitespaces)
    }

    func addPastedAccounts() async {
        if importing { return }
        let items = CursorAccountPaste.parse(tokenText)
        let tokens = items.filter { $0.kind == "token" }
        if tokens.isEmpty {
            hint = "这里只接收 Token。要登录，请点「登录新账号」。"
            return
        }
        importing = true
        defer { importing = false }
        var ok = 0
        var fail = 0
        var lastId: String?
        for item in tokens {
            do {
                var cfg = store.config
                let (acc, _) = try cfg.upsertAccount(token: item.token, activate: true)
                store.applyConfig(cfg, refresh: true)
                lastId = acc.id
                ok += 1
            } catch {
                fail += 1
            }
        }
        if let lastId {
            store.switchAccount(lastId)
        }
        tokenText = ""
        let summary = fail == 0 ? "已添加 \(ok) 个账号" : "成功 \(ok) / 失败 \(fail)"
        hint = summary
        store.importStatus = summary
    }

    func loginNewAccount() {
        if importing { return }
        if loginProfileId.isEmpty { loginProfileId = UUID().uuidString.lowercased() }
        let profileId = loginProfileId
        if CursorAgentCLI.binaryPath() != nil {
            Task { await loginWithAgentCLI(profileId: profileId) }
            return
        }
        startPasswordLogin(profileId: profileId)
    }

    /// 方法一：官方 CLI 生成授权链接，本工具的内置 WebView 完成登录。
    /// 不弹默认浏览器，也不依赖自建 PKCE 的实现细节。
    func loginWithAgentCLI(profileId: String) async {
        if importing { return }
        importing = true
        store.importStatus = "正在向 Gork Build 申请授权链接…"
        let outcome = await PasswordLoginController.shared.runAgentCLI(profileId: profileId)
        importing = false
        switch outcome {
        case let .token(token):
            let email = CursorAgentCLI.configEmail()
            LoginProfileStore.bind(email: email, token: token, profileId: profileId)
            loginProfileId = ""
            // 顺手把窗口里的网页会话也留下来：session token 会被客户端重新登录轮换，
            // 网页会话还能继续查额度与明细。
            let web = await PasswordLoginController.shared.captureWebCookie()
            _ = await storeImportedToken(token, webToken: web)
        case .cancelled:
            loginProfileId = ""
            store.importStatus = "已取消授权"
        case let .failed(message):
            loginProfileId = ""
            store.importStatus = message
        }
    }

    func startPasswordLogin(profileId: String) {
        if importing { return }
        var bytes = [UInt8](repeating: 0, count: 32)
        if SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes) != errSecSuccess {
            store.importStatus = "无法打开登录窗口"
            return
        }
        let verifier = Data(bytes).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
        let uuid = UUID().uuidString.lowercased()
        let url = CursorPasswordLogin.loginDeepURL(uuid: uuid, verifier: verifier)
        if url.isEmpty {
            store.importStatus = "无法打开登录窗口"
            return
        }
        Task { await openIsolatedLogin(url, profileId: profileId, pollUUID: uuid, pollVerifier: verifier) }
    }

    func openIsolatedLogin(_ url: String, profileId: String, pollUUID: String, pollVerifier: String) async {
        if importing { return }
        importing = true
        store.importStatus = "请在弹出的窗口里完成登录"
        let token = await PasswordLoginController.shared.run(
            email: "",
            password: "",
            profileId: profileId,
            startURL: url,
            pollUUID: pollUUID,
            pollVerifier: pollVerifier
        )
        importing = false
        guard let token, !token.isEmpty else {
            store.importStatus = "登录未完成"
            return
        }
        LoginProfileStore.bind(email: "", token: token, profileId: profileId)
        loginProfileId = ""
        _ = await storeImportedToken(token)
    }

    func storeImportedToken(_ token: String, webToken: String? = nil) async {
        if importing { return }
        importing = true
        defer { importing = false }
        // 网页登录拿到的是 type=web 会话，本身就是查额度用的凭证，直接双存。
        let web = (webToken ?? "").trimmingCharacters(in: .whitespaces)
        let resolvedWeb = web.isEmpty ? (Token.jwtType(token) == "web" ? token : "") : web
        do {
            let snap = try await store.client.fetchUsageSummary(sessionToken: token)
            var cfg = store.config
            let (acc, _) = try cfg.upsertAccount(
                token: token,
                membershipType: snap.membershipType,
                remaining: snap.remainingPercent,
                webToken: resolvedWeb.isEmpty ? nil : resolvedWeb,
                activate: true
            )
            store.applyConfig(cfg, refresh: true)
            store.switchAccount(acc.id)
            store.importStatus = "已添加账号"
        } catch {
            do {
                var cfg = store.config
                let (acc, _) = try cfg.upsertAccount(
                    token: token,
                    webToken: resolvedWeb.isEmpty ? nil : resolvedWeb,
                    activate: true
                )
                store.applyConfig(cfg, refresh: true)
                store.switchAccount(acc.id)
                store.importStatus = "已添加账号"
            } catch {
                store.importStatus = "登录成功，但没有写入账号"
            }
        }
    }

    func rename() {
        guard let acc = store.config.activeAccount else { return }
        let alert = NSAlert()
        alert.messageText = "重命名账号"
        alert.informativeText = acc.displayLabel
        let field = NSTextField(string: acc.label)
        field.frame = NSRect(x: 0, y: 0, width: 240, height: 24)
        alert.accessoryView = field
        alert.addButton(withTitle: "确定")
        alert.addButton(withTitle: "取消")
        if alert.runModal() == .alertFirstButtonReturn {
            var cfg = store.config
            _ = cfg.renameAccount(acc.id, label: field.stringValue)
            store.applyConfig(cfg, refresh: false)
        }
    }

    func deleteAccount() {
        guard let acc = store.config.activeAccount else { return }
        let alert = NSAlert()
        alert.messageText = "删除账号"
        alert.informativeText = "确定删除「\(acc.displayLabel)」？"
        alert.addButton(withTitle: "删除")
        alert.addButton(withTitle: "取消")
        if alert.runModal() == .alertFirstButtonReturn {
            var cfg = store.config
            _ = cfg.removeAccount(acc.id)
            store.applyConfig(cfg, refresh: true)
        }
    }

    var storageBinding: Binding<String> {
        Binding(
            get: { store.config.syncStorage == "envelope" ? "envelope" : "server" },
            set: { mode in
                var cfg = store.config
                let previous = cfg.syncStorage
                cfg.syncStorage = mode
                store.applyConfig(cfg, refresh: false)
                let startedActive = cfg.activeAccountId
                DispatchQueue.global(qos: .userInitiated).async {
                    var live = cfg
                    do {
                        try CloudSync.setStorage(&live, mode: mode)
                        let status = live.cloudLoggedIn ? AccountSync.reconcile(&live) : nil
                        DispatchQueue.main.async {
                            if let status {
                                applySyncedConfig(&live, startedActive: startedActive, refresh: status.changed)
                                syncStatus = status.message
                            } else {
                                store.applyConfig(live, refresh: false)
                            }
                        }
                    } catch {
                        DispatchQueue.main.async {
                            var rolled = store.config
                            rolled.syncStorage = previous
                            store.applyConfig(rolled, refresh: false)
                            syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription
                        }
                    }
                }
            }
        )
    }

    func applySetting(_ update: (inout AppConfig) -> Void) {
        var c = store.config
        let before = AccountSync.snapshotSettings(c)
        update(&c)
        AccountSync.touchChangedSettings(&c, previous: before)
        store.applyConfig(c, refresh: false)
    }

    func save(close: Bool) {
        var cfg = store.config
        let before = AccountSync.snapshotSettings(cfg)
        if let n = Int(intervalText.trimmingCharacters(in: .whitespaces)), n >= 1 {
            cfg.refreshIntervalMinutes = n
        }
        cfg.alertThresholds = ConfigStore.parseThresholds(thresholdText)
        cfg.doubaoCheckinTime = AppConfig.normalizeDoubaoCheckinTime(doubaoCheckinTimeText)
        doubaoCheckinTimeText = cfg.doubaoCheckinTime
        var added = 0
        var failed = 0
        for token in CursorAccountPaste.tokenValues(tokenText) {
            do {
                _ = try cfg.upsertAccount(token: token, activate: true)
                added += 1
            } catch {
                failed += 1
            }
        }
        if added > 0 { tokenText = "" }
        AccountSync.touchChangedSettings(&cfg, previous: before)
        store.applyConfig(cfg, refresh: true)
        let saved = StatusText.formatTokenSaveResult(ok: added, fail: failed)
        if close {
            hint = saved
            SettingsWindowController.shared.close()
        } else {
            hint = saved.isEmpty ? "已应用" : saved
        }
    }

    func reloadFields() {
        tokenText = ""
        intervalText = String(store.config.refreshIntervalMinutes)
        doubaoCheckinTimeText = AppConfig.normalizeDoubaoCheckinTime(store.config.doubaoCheckinTime)
        let membership = store.config.activeAccount?.membershipType ?? ""
        let plan = store.config.monthlyPlanUsd > 0
            ? store.config.monthlyPlanUsd
            : UsageEvents.defaultMonthlyPlanUsd(membership)
        planUsdText = formatDecimal(plan)
        actualCnyText = formatDecimal(store.config.activeAccount?.actualCny ?? 0)
        channel = store.config.activeAccount?.channel ?? ""
        cnyRateText = formatDecimal(store.config.usdCnyRate)
        thresholdText = store.config.alertThresholds.map(String.init).joined(separator: ",")
        cloudEmail = store.config.cloudEmail
        cloudPassword = ""
        syncStatus = cloudStatusLine()
    }

    func cloudStatusLine() -> String {
        let decrypt = StatusText.formatCloudDecryptNote(
            decryptError: store.config.decryptError,
            syncSecretFailed: store.config.syncSecretDecryptFailed,
            cloudAccessFailed: store.config.cloudAccessDecryptFailed
        )
        let text = StatusText.formatSyncStatus(lastAt: store.config.syncLastAt, lastError: store.config.syncLastError)
        if !decrypt.isEmpty && !text.isEmpty { return decrypt + " " + text }
        if !decrypt.isEmpty { return decrypt }
        if !text.isEmpty { return text }
        return store.config.cloudLoggedIn ? "尚未同步" : ""
    }

    /// Background reconcile updates the store after login. Keep the "登录成功" line until that result arrives.
    func adoptCloudSyncStatus() {
        guard store.config.cloudLoggedIn else {
            // 会话被服务端判定失效后界面已切回登录表单，状态行要继续显示过期原因。
            syncStatus = cloudStatusLine()
            return
        }
        let line = cloudStatusLine()
        if line == "尚未同步", syncStatus.hasPrefix("登录成功") { return }
        if !line.isEmpty { syncStatus = line }
    }

    func publishCloudSession(_ cfg: inout AppConfig, startedActive: String) {
        applySyncedConfig(&cfg, startedActive: startedActive, refresh: false)
        cloudPassword = ""
        showVerification = false
        verificationCode = ""
        cloudDataPassphrase = ""
        cloudDataPassphraseConfirm = ""
        syncStatus = "登录成功，正在同步账号和用量…"
        hint = "登录成功"
    }

    func persistAccountFields() {
        guard let acc = store.config.activeAccount else { return }
        var cfg = store.config
        if let actual = parseDecimal(actualCnyText) {
            _ = cfg.setActualCny(acc.id, actual)
        }
        _ = cfg.setChannel(acc.id, channel)
        store.applyConfig(cfg, refresh: false)
    }

    func applySyncedConfig(_ cfg: inout AppConfig, startedActive: String, refresh: Bool) {
        let kept = AccountSync.keepLiveActiveAccount(
            &cfg,
            startedActive: startedActive,
            liveActive: store.config.activeAccountId
        )
        store.applyConfig(cfg, refresh: refresh || kept)
    }

    func authCloud(register: Bool) {
        let email = cloudEmail.trimmingCharacters(in: .whitespaces)
        let password = cloudPassword.trimmingCharacters(in: .whitespaces)
        let dataPassphrase = cloudDataPassphrase.trimmingCharacters(in: .whitespaces)
        let confirmDataPassphrase = cloudDataPassphraseConfirm.trimmingCharacters(in: .whitespaces)
        if email.isEmpty || password.isEmpty {
            syncStatus = "请填写邮箱和密码"
            return
        }
        syncStatus = register ? "正在注册…" : "正在登录…"
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                let serverMode = cfg.syncStorage != "envelope"
                if register {
                    if !serverMode {
                        guard dataPassphrase.count >= AccountSync.minimumDataPassphraseLength else {
                            throw CursorAPIError("数据加密口令至少 16 位；建议使用与登录密码不同的随机短语")
                        }
                        guard dataPassphrase == confirmDataPassphrase else { throw CursorAPIError("两次输入的数据加密口令不一致") }
                    }
                    try CloudSync.register(email: email, password: password)
                    DispatchQueue.main.async {
                        showVerification = true
                        syncStatus = "验证邮件已发送。输入邮件中的 6 位验证码后验证邮箱。"
                    }
                    return
                }
                let key = serverMode ? "" : (dataPassphrase.isEmpty ? cfg.syncSecret : dataPassphrase)
                if !serverMode && key.isEmpty { throw CursorAPIError("请输入数据加密口令；旧账号可暂用原登录密码") }
                let result = try CloudSync.login(email: email, password: password)
                if result.storage == "server" || result.storage == "envelope" { cfg.syncStorage = result.storage }
                CloudSync.applySession(&cfg, email: result.email.isEmpty ? email : result.email, dataPassphrase: cfg.syncStorage == "server" ? "" : key, access: result.access, refresh: result.refresh)
                DispatchQueue.main.async {
                    publishCloudSession(&cfg, startedActive: startedActive)
                }
            } catch {
                DispatchQueue.main.async {
                    syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription
                }
            }
        }
    }

    func verifyCloudEmail() {
        let email = cloudEmail.trimmingCharacters(in: .whitespaces)
        let password = cloudPassword.trimmingCharacters(in: .whitespaces)
        let key = cloudDataPassphrase.trimmingCharacters(in: .whitespaces)
        let confirmKey = cloudDataPassphraseConfirm.trimmingCharacters(in: .whitespaces)
        let code = verificationCode.trimmingCharacters(in: .whitespaces)
        let serverMode = store.config.syncStorage != "envelope"
        if !serverMode {
            guard key.count >= AccountSync.minimumDataPassphraseLength else { syncStatus = "数据加密口令至少 16 位"; return }
            guard key == confirmKey else { syncStatus = "两次输入的数据加密口令不一致"; return }
        }
        guard !code.isEmpty else { syncStatus = "请输入验证码"; return }
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.verifyEmail(email: email, code: code)
                let result = try CloudSync.login(email: email, password: password)
                if result.storage == "server" || result.storage == "envelope" { cfg.syncStorage = result.storage }
                CloudSync.applySession(&cfg, email: result.email.isEmpty ? email : result.email, dataPassphrase: cfg.syncStorage == "server" ? "" : key, access: result.access, refresh: result.refresh)
                DispatchQueue.main.async {
                    publishCloudSession(&cfg, startedActive: startedActive)
                }
            } catch {
                DispatchQueue.main.async { syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription }
            }
        }
    }

    func generateDataPassphrase() {
        let key = AccountSync.generateDataPassphrase()
        cloudDataPassphrase = key
        cloudDataPassphraseConfirm = key
        generatedDataPassphrase = key
    }

    func resendVerificationEmail() {
        let email = cloudEmail.trimmingCharacters(in: .whitespaces)
        let password = cloudPassword.trimmingCharacters(in: .whitespaces)
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.resendVerification(email: email, password: password)
                DispatchQueue.main.async { syncStatus = "如果账号尚未验证，新的验证码已发送。" }
            } catch {
                DispatchQueue.main.async { syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription }
            }
        }
    }

    func requestPasswordReset() {
        let email = cloudEmail.trimmingCharacters(in: .whitespaces)
        guard !email.isEmpty else { syncStatus = "请先填写注册邮箱"; return }
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.requestPasswordReset(email: email)
                DispatchQueue.main.async {
                    showPasswordReset = true
                    syncStatus = "如果邮箱已验证，重置验证码已发送。"
                }
            } catch {
                DispatchQueue.main.async { syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription }
            }
        }
    }

    func confirmPasswordReset() {
        let email = cloudEmail.trimmingCharacters(in: .whitespaces)
        let code = resetCode.trimmingCharacters(in: .whitespaces)
        let password = resetNewPassword
        guard password.count >= 8 else { syncStatus = "登录密码至少 8 位"; return }
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.confirmPasswordReset(email: email, code: code, newPassword: password)
                DispatchQueue.main.async {
                    showPasswordReset = false
                    resetCode = ""
                    resetNewPassword = ""
                    syncStatus = "登录密码已重置。请重新登录；数据加密口令保持不变。"
                }
            } catch {
                DispatchQueue.main.async { syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription }
            }
        }
    }

    func changePassword() {
        let old = oldCloudPassword.trimmingCharacters(in: .whitespaces)
        let next = newCloudPassword.trimmingCharacters(in: .whitespaces)
        let confirm = confirmCloudPassword.trimmingCharacters(in: .whitespaces)
        if next.count < 8 {
            syncStatus = "密码至少 8 位"
            return
        }
        if next != confirm {
            syncStatus = "两次输入的新密码不一致"
            return
        }
        syncStatus = "正在修改密码…"
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.changePassword(&cfg, oldPassword: old, newPassword: next)
                DispatchQueue.main.async {
                    applySyncedConfig(&cfg, startedActive: startedActive, refresh: false)
                    oldCloudPassword = ""
                    newCloudPassword = ""
                    confirmCloudPassword = ""
                    showChangePassword = false
                    syncStatus = cfg.syncStorage == "envelope"
                        ? "登录密码已更新；数据加密口令未改变。请在其他设备用新登录密码登录，并输入原数据加密口令。"
                        : "登录密码已更新。其他设备请用新登录密码登录。"
                }
            } catch {
                DispatchQueue.main.async {
                    syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription
                }
            }
        }
    }

    func changeDataPassphrase() {
        let next = newDataPassphrase.trimmingCharacters(in: .whitespaces)
        let confirm = confirmDataPassphrase.trimmingCharacters(in: .whitespaces)
        guard next.count >= AccountSync.minimumDataPassphraseLength else { syncStatus = "数据加密口令至少 16 位"; return }
        guard next == confirm else { syncStatus = "两次输入的加密口令不一致"; return }
        syncStatus = "正在用新口令重封云端数据…"
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.changeDataPassphrase(&cfg, newPassphrase: next)
                DispatchQueue.main.async {
                    applySyncedConfig(&cfg, startedActive: startedActive, refresh: false)
                    newDataPassphrase = ""
                    confirmDataPassphrase = ""
                    showChangeDataPassphrase = false
                    syncStatus = "数据已用新口令重封；其他设备请退出云同步后重新登录，并输入新口令。"
                }
            } catch {
                DispatchQueue.main.async { syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription }
            }
        }
    }

    func deleteCloudAccount() {
        let password = deletePassword.trimmingCharacters(in: .whitespaces)
        if password.isEmpty {
            syncStatus = "请输入密码以确认注销"
            return
        }
        syncStatus = "正在注销…"
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                try CloudSync.deleteAccount(&cfg, password: password)
                DispatchQueue.main.async {
                    applySyncedConfig(&cfg, startedActive: startedActive, refresh: false)
                    deletePassword = ""
                    showDeleteConfirm = false
                    syncStatus = "云端账号已删除"
                }
            } catch {
                DispatchQueue.main.async {
                    syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription
                }
            }
        }
    }

    func logoutCloud() {
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            CloudSync.logout(&cfg)
            DispatchQueue.main.async {
                applySyncedConfig(&cfg, startedActive: startedActive, refresh: false)
                syncStatus = "已退出登录"
            }
        }
    }

    func syncNow() {
        syncStatus = "正在同步…"
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        DispatchQueue.global(qos: .userInitiated).async {
            let status = AccountSync.reconcile(&cfg)
            DispatchQueue.main.async {
                applySyncedConfig(&cfg, startedActive: startedActive, refresh: status.changed)
                syncStatus = status.message
                hint = status.message
            }
        }
    }

    func exportFile() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = AccountSync.filename
        panel.title = "导出加密账号包"
        var types: [UTType] = [.json]
        if let sync = UTType(filenameExtension: "sync") { types.insert(sync, at: 0) }
        panel.allowedContentTypes = types
        if panel.runModal() != .OK { return }
        guard let url = panel.url else { return }
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        do {
            let dest = try AccountSync.exportToFile(&cfg, path: url.path, passphrase: exportPassphrase())
            applySyncedConfig(&cfg, startedActive: startedActive, refresh: false)
            syncStatus = "已导出到 " + dest
        } catch {
            syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription
        }
    }

    func importFile() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.title = "导入加密账号包"
        if panel.runModal() != .OK { return }
        guard let url = panel.url else { return }
        var cfg = store.config
        let startedActive = cfg.activeAccountId
        do {
            try AccountSync.importFromFile(&cfg, path: url.path, passphrase: exportPassphrase())
            applySyncedConfig(&cfg, startedActive: startedActive, refresh: true)
            syncStatus = "已从文件合并账号"
            hint = "已导入"
        } catch {
            syncStatus = (error as? CursorAPIError)?.message ?? error.localizedDescription
        }
    }

    func importFrom(prefer: String?) async {
        importing = true
        store.importStatus = "正在导入…"
        let result = await SessionImporter.importAndValidate(
            preferBrowsers: SessionImporter.defaultPreferBrowsers(prefer),
            onlyBrowsers: SessionImporter.onlyBrowsers(for: prefer),
            skipTokens: store.config.existingTokenVariants()
        )
        await MainActor.run {
            importing = false
            store.importStatus = result.message
            if result.ok {
                var cfg = store.config
                _ = try? cfg.upsertAccount(
                    token: result.token,
                    membershipType: result.membershipType,
                    remaining: result.remainingPercent,
                    webToken: Token.jwtType(result.token) == "web" ? result.token : nil,
                    activate: true
                )
                store.applyConfig(cfg, refresh: true)
                tokenText = ""
                hint = "已导入"
            }
        }
    }

    func formatDecimal(_ value: Double) -> String {
        let f = NumberFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.minimumFractionDigits = 0
        f.maximumFractionDigits = 4
        f.numberStyle = .decimal
        return f.string(from: NSNumber(value: value)) ?? String(value)
    }

    func parseDecimal(_ text: String) -> Double? {
        let cleaned = text.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "，", with: ".")
        return Double(cleaned)
    }
}

/// 设置项说明：默认只显示一个小信息图标，点开才展示文字，避免整页堆描述。
private struct InfoHint: View {
    let text: String
    @State private var show = false

    var body: some View {
        Button { show.toggle() } label: {
            Image(systemName: "info.circle")
                .font(.system(size: 11, weight: .regular))
                .foregroundStyle(.secondary)
                .padding(2)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("说明")
        .popover(isPresented: $show, arrowEdge: .top) {
            Text(text)
                .font(.callout)
                .lineSpacing(2)
                .fixedSize(horizontal: false, vertical: true)
                .frame(width: 300, alignment: .leading)
                .padding(12)
        }
    }
}

/// 设置行：左标签固定列 + 右侧控件贴齐右边线，行高统一，上下配细线分隔。
/// 对齐 macOS 系统设置的排布，避免控件挤在左上角、右侧大片空白。
private struct SettingsRow<Content: View>: View {
    let title: String
    var hint: String?
    var note: String?
    var content: Content

    init(_ title: String, hint: String? = nil, note: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.hint = hint
        self.note = note
        self.content = content()
    }

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            if !title.isEmpty {
                HStack(spacing: 3) {
                    Text(title)
                        .font(.system(size: 13))
                        .foregroundStyle(.primary)
                    if let hint {
                        InfoHint(text: hint)
                    }
                }
                .frame(width: SettingsMetrics.labelColumn, alignment: .leading)
            }

            HStack(spacing: 8) {
                if let note, !note.isEmpty {
                    Text(note)
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.trailing)
                        .lineLimit(2)
                        .help(note)
                }
                content
            }
            .frame(maxWidth: .infinity, alignment: .trailing)
        }
        .frame(minHeight: SettingsMetrics.rowHeight)
        .accessibilityElement(children: .contain)
        .accessibilityLabel(title)
    }
}

private struct SettingsSection<Content: View>: View {
    let title: String
    var content: Content

    init(_ title: String, @ViewBuilder content: () -> Content) {
        self.title = title
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(title)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(.secondary)
            VStack(spacing: 0) { content }
        }
    }
}

private struct SettingsRowDivider: View {
    var body: some View {
        Rectangle()
            .fill(Color.primary.opacity(0.07))
            .frame(height: 1)
    }
}

/// 一行放不下就折行的按钮组（设置行右侧的操作按钮）。
private struct FlowRow: Layout {
    var spacing: CGFloat = 8

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxW = proposal.width ?? .infinity
        var x: CGFloat = 0
        var y: CGFloat = 0
        var lineH: CGFloat = 0
        for sub in subviews {
            let size = sub.sizeThatFits(.unspecified)
            if x > 0 && x + size.width > maxW {
                x = 0
                y += lineH + spacing
                lineH = 0
            }
            x += size.width + spacing
            lineH = max(lineH, size.height)
        }
        return CGSize(width: min(maxW, max(x - spacing, 0)), height: y + lineH)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x: CGFloat = 0
        var y: CGFloat = 0
        var lineH: CGFloat = 0
        for sub in subviews {
            let size = sub.sizeThatFits(.unspecified)
            if x > 0 && x + size.width > bounds.width {
                x = 0
                y += lineH + spacing
                lineH = 0
            }
            sub.place(at: CGPoint(x: bounds.minX + x, y: bounds.minY + y), proposal: ProposedViewSize(size))
            x += size.width + spacing
            lineH = max(lineH, size.height)
        }
    }
}

private struct SettingsTabBar: View {
    @Binding var selection: String

    private let items = [("account", "账户"), ("notify", "通知"), ("menu", "菜单栏"), ("sync", "同步")]

    var body: some View {
        HStack(spacing: 0) {
            ForEach(Array(items.enumerated()), id: \.element.0) { index, item in
                if index > 0 {
                    Rectangle()
                        .fill(Color.primary.opacity(0.16))
                        .frame(width: 1, height: 12)
                }
                let on = selection == item.0
                Button {
                    selection = item.0
                } label: {
                    Text(item.1)
                        .font(.system(size: 13))
                        .foregroundStyle(.primary)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 3)
                        .background(
                            RoundedRectangle(cornerRadius: 6, style: .continuous)
                                .fill(on ? Color.primary.opacity(0.12) : Color.clear)
                        )
                }
                .buttonStyle(.plain)
                .accessibilityLabel(item.1)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
        }
        .padding(3)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color.primary.opacity(0.05))
        )
        .frame(maxWidth: .infinity)
    }
}

private struct FloatingBarSideSegment: View {
    @Binding var selection: String

    private let options: [(id: String, title: String, icon: String)] = [
        ("left", "左侧", "sidebar.left"),
        ("right", "右侧", "sidebar.right"),
    ]

    var body: some View {
        HStack(spacing: 0) {
            ForEach(options, id: \.id) { option in
                let on = selection == option.id
                Button {
                    selection = option.id
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: option.icon)
                            .font(.system(size: 13))
                            .frame(width: 14, height: 14)
                        Text(option.title)
                            .font(.system(size: 13))
                    }
                    .foregroundStyle(.primary)
                    .padding(.horizontal, 12)
                    .frame(height: 26)
                    .background(
                        RoundedRectangle(cornerRadius: 6, style: .continuous)
                            .fill(on ? Color(nsColor: .controlBackgroundColor) : Color.clear)
                            .shadow(color: on ? Color.black.opacity(0.12) : Color.clear, radius: 1, y: 0.5)
                    )
                }
                .buttonStyle(.plain)
                .accessibilityLabel(option.title)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
        }
        .padding(2)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color.primary.opacity(0.06))
        )
        .accessibilityElement(children: .contain)
        .accessibilityLabel("悬浮额度条位置")
        .animation(.easeOut(duration: 0.12), value: selection)
    }
}

private struct FloatingBarMetricSegment: View {
    @Binding var selection: String

    private let options: [(id: String, title: String)] = [
        ("quota", "额度"),
        ("count", "次数"),
    ]

    var body: some View {
        HStack(spacing: 0) {
            ForEach(options, id: \.id) { option in
                let on = selection == option.id
                Button {
                    selection = option.id
                } label: {
                    Text(option.title)
                        .font(.system(size: 13))
                        .foregroundStyle(.primary)
                        .padding(.horizontal, 16)
                        .frame(height: 26)
                        .background(
                            RoundedRectangle(cornerRadius: 6, style: .continuous)
                                .fill(on ? Color(nsColor: .controlBackgroundColor) : Color.clear)
                                .shadow(color: on ? Color.black.opacity(0.12) : Color.clear, radius: 1, y: 0.5)
                        )
                }
                .buttonStyle(.plain)
                .accessibilityLabel(option.title)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
        }
        .padding(2)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color.primary.opacity(0.06))
        )
        .accessibilityElement(children: .contain)
        .accessibilityLabel("悬浮额度条进度显示")
        .animation(.easeOut(duration: 0.12), value: selection)
    }
}

private struct AppearanceSegment: View {
    @Binding var selection: String

    private let options: [(id: String, title: String, icon: String)] = [
        ("system", "跟随系统", "display"),
        ("light", "浅色", "sun.max"),
        ("dark", "深色", "moon"),
    ]

    var body: some View {
        HStack(spacing: 0) {
            ForEach(options, id: \.id) { option in
                let on = selection == option.id
                Button {
                    selection = option.id
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: option.icon)
                            .font(.system(size: 13))
                            .frame(width: 14, height: 14)
                        Text(option.title)
                            .font(.system(size: 13))
                    }
                    .foregroundStyle(.primary)
                    .padding(.horizontal, 12)
                    .frame(height: 26)
                    .background(
                        RoundedRectangle(cornerRadius: 6, style: .continuous)
                            .fill(on ? Color(nsColor: .controlBackgroundColor) : Color.clear)
                            .shadow(color: on ? Color.black.opacity(0.12) : Color.clear, radius: 1, y: 0.5)
                    )
                }
                .buttonStyle(.plain)
                .accessibilityLabel(option.title)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
        }
        .padding(2)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color.primary.opacity(0.06))
        )
        .accessibilityElement(children: .contain)
        .accessibilityLabel("颜色")
        .animation(.easeOut(duration: 0.12), value: selection)
    }
}

extension Account: Identifiable {}

/// 账号表格用固定列宽自绘：5 列不会超出 500pt 页面宽度，
/// 行数再多也不会出现横向滚动条，页面本身负责纵向滚动。
/// C1 版账号表：账号 / 额度 / 状态 / 操作 四列固定列宽自绘，
/// 选中行的编辑区插在该行下方，行数再多也不会出现横向滚动条。
private enum AccountTableLayout {
    static let rowHeight: CGFloat = 46
    static let headerHeight: CGFloat = 28
    static let horizontalPadding: CGFloat = 12
    static let quota: CGFloat = 132
    static let status: CGFloat = 64
    static let action: CGFloat = 48
}

/// 额度分档：≥70 绿、≥35 琥珀、<35 红。
private enum QuotaTone {
    static func color(_ percent: Double) -> Color {
        if percent >= 70 { return Color(red: 0.13, green: 0.77, blue: 0.37) }
        if percent >= 35 { return Color(red: 0.96, green: 0.62, blue: 0.04) }
        return Color(red: 0.94, green: 0.32, blue: 0.32)
    }
}

private struct AccountAvatar: View {
    let account: Account
    let active: Bool

    private var avatarURL: URL? {
        let raw = account.avatarURL.trimmingCharacters(in: .whitespaces)
        guard !raw.isEmpty, let url = URL(string: raw) else { return nil }
        return url
    }

    var body: some View {
        Group {
            if let avatarURL {
                RemoteAvatar(url: avatarURL) {
                    monogram
                }
            } else {
                monogram
            }
        }
        .frame(width: 24, height: 24)
    }

    private var monogram: some View {
        let text = account.isDoubao ? "豆" : String(account.displayLabel.prefix(1))
        return Text(text)
            .font(.system(size: 11, weight: .semibold))
            .foregroundStyle(active ? Color.accentColor : Color.secondary)
            .frame(width: 24, height: 24)
            .background(
                Circle().fill(active ? Color.accentColor.opacity(0.14) : Color.primary.opacity(0.06))
            )
            .clipShape(Circle())
    }
}

/// 头像网络图：内存缓存 + 每个地址只请求一次，避免每次重绘都打网络。
/// 没加载出来时显示占位（豆包用「豆」字，Cursor 用首字母）。
private struct RemoteAvatar<Placeholder: View>: View {
    let url: URL
    let placeholder: () -> Placeholder
    @State private var image: NSImage?

    var body: some View {
        ZStack {
            if let image {
                Image(nsImage: image)
                    .resizable()
                    .scaledToFill()
                    .frame(width: 24, height: 24)
                    .clipShape(Circle())
            } else {
                placeholder()
            }
        }
        .task(id: url.absoluteString) {
            image = await AvatarImageCache.shared.image(for: url)
        }
    }
}

@MainActor
private final class AvatarImageCache {
    static let shared = AvatarImageCache()
    private let cache = NSCache<NSURL, NSImage>()
    private var inflight: [NSURL: Task<NSImage?, Never>] = [:]

    func image(for url: URL) async -> NSImage? {
        let key = url as NSURL
        if let cached = cache.object(forKey: key) { return cached }
        if let running = inflight[key] { return await running.value }
        let task = Task<NSImage?, Never> {
            var request = URLRequest(url: url, timeoutInterval: 20)
            request.setValue(
                "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
                forHTTPHeaderField: "User-Agent"
            )
            guard let (data, response) = try? await URLSession.shared.data(for: request) else { return nil }
            if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) { return nil }
            guard let image = NSImage(data: data), image.size.width > 0 else { return nil }
            return image
        }
        inflight[key] = task
        let image = await task.value
        inflight[key] = nil
        if let image { cache.setObject(image, forKey: key) }
        return image
    }
}

private struct AccountChip: View {
    let text: String

    var body: some View {
        Text(text)
            .font(.system(size: 9))
            .lineLimit(1)
            .padding(.horizontal, 5)
            .padding(.vertical, 1)
            .background(RoundedRectangle(cornerRadius: 4).fill(Color.primary.opacity(0.07)))
            .foregroundStyle(.secondary)
    }
}

private struct AccountQuotaCell: View {
    let account: Account

    var body: some View {
        if let remaining = account.lastRemaining, remaining >= 0 {
            let percent = min(100, max(0, remaining))
            HStack(spacing: 6) {
                GeometryReader { geo in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.primary.opacity(0.10))
                        Capsule()
                            .fill(QuotaTone.color(percent))
                            .frame(width: max(2, geo.size.width * percent / 100))
                    }
                    .frame(height: 4)
                }
                .frame(height: 4)
                Text("\(Int(percent.rounded()))%")
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(QuotaTone.color(percent))
                    .frame(width: 30, alignment: .trailing)
                    .monospacedDigit()
            }
        } else {
            Text("—")
                .font(.caption)
                .foregroundStyle(.secondary)
        }
    }
}

private struct AccountStatusCell: View {
    let account: Account
    let active: Bool

    var body: some View {
        let failed = account.authFailed
        let tone: Color = failed ? Color.red : (active ? Color.accentColor : (account.lastError.isEmpty ? Color.secondary : Color.red))
        let text = failed ? "Token 失效" : (active ? "使用中" : (account.lastError.isEmpty ? "待用" : "异常"))
        HStack(spacing: 4) {
            Circle().fill(tone).frame(width: 5, height: 5)
            Text(text)
                .font(.caption)
                .foregroundStyle(tone)
                .lineLimit(1)
        }
    }
}

private struct AccountRowLine: View {
    var body: some View {
        Rectangle()
            .fill(Color.primary.opacity(0.08))
            .frame(height: 1)
    }
}

private enum SettingsMetrics {
    static let width: CGFloat = 540
    static let padding: CGFloat = 20
    static let footerGap: CGFloat = 12
    static let footerReserve: CGFloat = 44
    static let tabBarReserve: CGFloat = 40
    static let minHeight: CGFloat = 420
    /// 设置行左侧标签列宽度
    static let labelColumn: CGFloat = 132
    /// 设置行统一行高
    static let rowHeight: CGFloat = 34
}

private struct SettingsBodyHeightKey: PreferenceKey {
    static var defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) {
        value = max(value, nextValue())
    }
}

@MainActor
final class SettingsWindowController: NSObject, NSWindowDelegate {
    static let shared = SettingsWindowController()
    private var window: NSWindow?
    private weak var store: AppStore?

    func applyAppearance(_ mode: String) {
        ColorModeAppearance.apply(to: window, mode: mode)
    }

    func resizeTo(height: CGFloat) {
        guard let win = window else { return }
        let chrome = win.frame.height - win.contentLayoutRect.height
        var frame = win.frame
        let newH = height + chrome
        let delta = abs(newH - frame.height)
        frame.origin.y += frame.height - newH
        frame.size.height = newH
        // 主题切换会让文字量测有 1~2pt 抖动，每次都动画会看起来一直在抽动；
        // 只有真正换页/展开时才做平滑动画。
        win.setFrame(frame, display: true, animate: delta > 24)
    }

    func show(store: AppStore, focusToken: Bool, startImport: Bool) {
        self.store = store
        MenubarActivation.promoteForWindow()
        AppDelegate.ensureStatusItemVisible()
        if window == nil {
            let win = NSWindow(
                contentRect: NSRect(x: 0, y: 0, width: SettingsMetrics.width, height: SettingsMetrics.minHeight),
                styleMask: [.titled, .closable, .miniaturizable],
                backing: .buffered,
                defer: false
            )
            win.title = AppPaths.settingsTitle
            win.isReleasedWhenClosed = false
            win.delegate = self
            window = win
        }
        let wasHidden = window?.isVisible != true
        // 外观只走窗口级 NSAppearance，不再用 preferredColorScheme 二次覆盖：
        // 两套主题来源不同步时，会出现「窗口还是浅色、按钮已经变深色」的半截状态。
        if let win = window {
            ColorModeAppearance.apply(to: win, mode: store.config.colorMode)
        }
        // NSWindow always installs an empty contentView; only skip rebuild
        // when the settings hosting view is already there.
        if window?.contentView is NSHostingView<SettingsRootView> {
            if wasHidden {
                store.settingsReloadTick += 1
            }
        } else {
            window?.contentView = NSHostingView(rootView: SettingsRootView(store: store, startImport: startImport, focusToken: focusToken))
            window?.center()
        }
        window?.makeKeyAndOrderFront(nil)
        if focusToken {
            DispatchQueue.main.async {
                store.focusToken = true
            }
        }
    }

    func close() {
        dismiss()
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        dismiss()
        return false
    }

    func windowWillClose(_ notification: Notification) {
        store?.settingsVisible = false
        MenubarActivation.restoreAfterClosing(notification.object as? NSWindow)
    }

    private func dismiss() {
        window?.orderOut(nil)
        store?.settingsVisible = false
        MenubarActivation.restoreNow(excluding: window)
    }
}
