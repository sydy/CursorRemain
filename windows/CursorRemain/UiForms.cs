using System.Globalization;
using CursorTokenCore;

namespace CursorRemain;

sealed class SettingsForm : Form
{
    // 豆包卡片上唯一的说明句：只留「只在本地、不同步、拉取间隔」这三点，当前账号由状态与账号行体现。
    const string DoubaoHintText = "Cookie 只存本机，不参与云同步；额度概要与使用明细会同步到云端 · 拉取间隔最短 5 分钟";

    readonly TableLayoutPanel _root = new()
    {
        ColumnCount = 1,
        Dock = DockStyle.Fill,
        Padding = Padding.Empty,
    };
    readonly FlatTabHost _tabs = new();
    readonly TextBox _token = new()
    {
        Multiline = true,
        Height = 88,
        MinimumSize = new Size(0, 88),
        ScrollBars = ScrollBars.None,
    };
    readonly TextBox _interval = new() { Width = 80 };
    readonly TextBox _planUsd = new() { Width = 80 };
    readonly TextBox _actualCny = new() { Width = 220 };
    readonly ComboBox _channel = new FlatCombo { Width = 220 };
    readonly TextBox _cnyRate = new() { Width = 80 };
    readonly HintDot _spendInfo = UiChrome.Hint(
        "月费填 0 则按套餐预填。",
        "月费填 0 则按套餐预填：Plus $8 / Premium $30 / Super $100 / Ultra $200，旧套餐 Pro $20 / Pro+ $60。年付请填折合月费。实际成本在「账户」里按账号填写。");
    readonly TextBox _thresholds = new() { Width = 180 };
    readonly CheckBox _notify = new FlatCheck { Text = "", Margin = Padding.Empty };
    readonly CheckBox _exhaust = new FlatCheck { Text = "", Margin = Padding.Empty };
    readonly ComboBox _mode = new FlatCombo { Width = 200 };
    readonly AppearanceSegment _appearance = new();
    readonly CheckBox _floatingBarEnabled = new FlatCheck { Text = "", Margin = Padding.Empty };
    readonly FloatingBarSideSegment _floatingBarSide = new();
    readonly FloatingBarOpacitySlider _floatingBarOpacity = new();
    readonly FloatingBarMetricSegment _floatingBarMetric = new();
    readonly FlatUnitField _floatingBarCursorTarget = new()
    {
        Unit = "次",
        Minimum = AppConfig.FloatingBarMinDailyTarget,
        Maximum = AppConfig.FloatingBarMaxDailyTarget,
    };
    readonly FlatUnitField _floatingBarDoubaoTarget = new()
    {
        Unit = "次",
        Minimum = AppConfig.FloatingBarMinDailyTarget,
        Maximum = AppConfig.FloatingBarMaxDailyTarget,
    };
    readonly Panel _floatingBarTargetRow;
    readonly HintDot _floatingBarSideInfo = UiChrome.Hint(
        "贴在屏幕左侧或右侧，进度线等长，整体与进度窗上下对齐。",
        "选择贴边位置。Cursor 与豆包两条发丝线使用等长满格尺度、上下排列，整体高度与简洁进度窗一致并上下对齐；以低透明度同色底线标示满格范围，不画突出边界的刻度，点击边缘透明区域弹出简洁进度窗（窗内为更易读的圆角胶囊进度条）。");
    readonly HintDot _floatingBarOpacityInfo = UiChrome.Hint(
        "越低越透明，最低 20%。",
        "调节悬浮额度条的不透明度；数值越低越透明，20% 为最低可读值。");
    readonly HintDot _floatingBarMetricInfo = UiChrome.Hint(
        "默认额度，可切换为今日次数。",
        "额度：发丝线按剩余额度比例显示。次数：发丝线按今日已用次数 ÷ 每日目标次数显示，类似手表计步，每走到 100% 即换色并从头继续累计下一轮。");
    readonly HintDot _floatingBarTargetInfo = UiChrome.Hint(
        "按平台分别统计，次日零点重置。",
        "Cursor 发丝线统计今日 Cursor 请求次数，豆包发丝线统计今日豆包对话次数；目标范围 1–999 次，次日零点自动重置。");
    readonly CheckBox _auto = new FlatCheck { Text = "", Margin = new Padding(10, 0, 0, 0) };
    readonly CheckBox _autoUpdate = new FlatCheck { Text = "", Margin = Padding.Empty };
    readonly Label _autostartNote = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = Padding.Empty, Text = "下次登录生效" };
    readonly TrayIconPreview _trayPreview = new();
    readonly Button _notifyTest = ActionButton("发送测试通知");
    readonly Label _notifyTestStatus = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 0, 8, 0) };
    readonly CheckBox _doubaoCheckin = new FlatCheck { Text = "", Margin = Padding.Empty };
    readonly TextBox _doubaoCheckinTime = new() { Width = 64, MaxLength = 5, PlaceholderText = "09:00" };
    readonly Label _doubaoCheckinStatus = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 0, 8, 0) };
    readonly Button _doubaoCheckinNow = ActionButton("立即签到");
    readonly HintDot _doubaoCheckinInfo = UiChrome.Hint(
        "每天定时打开豆包客户端活动页完成签到。",
        "每天在设定时间通过官方豆包桌面客户端打开「免费用豆包工作」活动页完成每日签到；已签到不会重复点击，错过时间会在下次可用时补签，失败最多重试 3 次。");
    readonly HintDot _doubaoCheckinTimeInfo = UiChrome.Hint(
        "24 小时制 HH:mm，默认 09:00。",
        "本地时间 24 小时制 HH:mm，例如 09:00 或 21:30；错过设定时间会在客户端可用时补签。");
    readonly HintDot _doubaoCheckinNowInfo = UiChrome.Hint(
        "需要本机已安装并登录豆包桌面客户端。",
        "手动执行一次签到：通过官方豆包桌面客户端打开活动页，仅点击每日签到卡片；不会直接调用网页接口，避免触发风控影响当天额度。");
    readonly HintDot _intervalInfo = UiChrome.Hint("最短 5 分钟。", "后台多久拉一次额度，最短 5 分钟。");
    readonly HintDot _thresholdInfo = UiChrome.Hint("逗号分隔，例如 50,20,5。", "剩余额度跌破每一档时提醒一次，逗号分隔，例如 50,20,5。");
    readonly HintDot _exhaustInfo = UiChrome.Hint("按本月消耗速度估算。", "按本月消耗速度估算，可能在周期结束前用完时提醒。");
    readonly Label _updateVersion = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 4, 0, 4) };
    readonly Label _updateStatus = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = Padding.Empty };
    readonly HintDot _updateInfo = UiChrome.Hint(
        "对照 GitHub 正式版（v*）自动更新。",
        "对照 GitHub 正式版（v*）。打包版会下载替换后重启；本机有 .NET 8 Desktop Runtime 时下不含运行时的轻量包。开发运行则打开下载页。");
    readonly Button _checkUpdate = WithMargin(ActionButton("检查更新"), new Padding(10, 0, 0, 0));
    readonly ComboBox _syncStorage = new FlatCombo { Width = 220 };
    readonly TextBox _cloudEmail = new() { Width = 220 };
    readonly TextBox _cloudPassword = new() { Width = 220, UseSystemPasswordChar = true };
    readonly TextBox _cloudDataPassphrase = new() { Width = 220, UseSystemPasswordChar = true };
    readonly TextBox _cloudDataPassphraseConfirm = new() { Width = 220, UseSystemPasswordChar = true };
    readonly Label _cloudAccount = new() { AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
    // 状态从「分组小标题 + 单独一行」改成正经的一行（标签在左、值贴右），
    // 跟上面「账号 / 操作」同一套行节奏，左边不再是空的。
    readonly Label _syncStatus = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = Padding.Empty };
    readonly Label _collectorStatus = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = Padding.Empty };
    readonly Func<string>? _collectorStatusText;
    readonly HintDot _syncInfo = UiChrome.Hint(
        "默认同步方式是服务器保存明细。",
        "「服务器保存明细」把账号、设置和用量存在同步服务器上，登录密码重置后数据仍在；Token 和账号密码对服务器可见。「本机加密信封」沿用原来的端到端加密，需要至少 16 位数据加密口令，服务器只存密文。两台设备要用同一种方式。");
    readonly FlowLayoutPanel _cloudAuth = new() { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
    readonly FlowLayoutPanel _cloudActions = new() { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
    readonly Panel _cloudAuthRow;
    readonly Panel _cloudActionsRow;
    readonly Control _cloudActionsDivider = DividerRow();
    readonly Control _syncStatusDivider = DividerRow();
    readonly Panel _syncStorageRow;
    readonly Panel _cloudAccountRow;
    readonly Panel _cloudEmailRow;
    readonly Panel _cloudPasswordRow;
    readonly Panel _cloudDataPassphraseRow;
    readonly Panel _cloudDataPassphraseConfirmRow;
    readonly Button _cloudLogin = ActionButton("登录", UiButtonKind.Primary);
    readonly Button _cloudRegister = ActionButton("注册");
    readonly Button _cloudVerify = ActionButton("验证邮箱");
    readonly Button _cloudResendVerify = ActionButton("重发验证码");
    readonly Button _cloudForgot = ActionButton("忘记密码");
    readonly Button _cloudGenerateKey = ActionButton("生成强口令");
    readonly Button _cloudLogout = ActionButton("退出登录");
    readonly Button _cloudChangePassword = ActionButton("修改密码");
    readonly Button _cloudChangeDataKey = ActionButton("更改数据加密口令");
    readonly Button _cloudDelete = ActionButton("注销账号", UiButtonKind.Danger);
    readonly Button _syncNow = ActionButton("立即同步", UiButtonKind.Primary);
    readonly Button _syncExport = ActionButton("导出…");
    readonly Button _syncImport = ActionButton("导入…");
    readonly AccountsCard _accountCard = new();
    readonly AccountHeaderRow _accountHeader;
    readonly AccountEditorPanel _accountEditor;
    readonly DoubaoCard _doubaoCard;
    readonly Panel _kindRow;
    readonly Panel _channelRow;
    readonly Panel _actualCnyRow;
    readonly Label _accountHeading = UiChrome.Heading("账号", first: true);
    readonly Label _accountMeta = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = Padding.Empty };
    readonly Label _doubaoState = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = Padding.Empty };
    /// 豆包额度下次允许拉取的时间（与 macOS 的「下次刷新」对齐）。
    readonly Func<DateTimeOffset?>? _doubaoNextFetch;
    readonly ComboBox _kind = new FlatCombo { Width = 220 };
    readonly FlatDatePicker _startAt = new FlatDatePicker()
    {
        CustomFormat = "yyyy-MM-dd HH:mm",
        Width = 180,
        MinDate = new DateTime(2000, 1, 1),
        MaxDate = new DateTime(2100, 1, 1),
    };
    readonly FlatUnitField _days = new FlatUnitField { Unit = "天", Minimum = 0, Maximum = AccountValidity.MaxDays };
    readonly FlatUnitField _hours = new FlatUnitField { Unit = "小时", Minimum = 0, Maximum = AccountValidity.MaxHours };
    readonly Label _endAt = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 4, 0, 4) };
    readonly Panel _endAtRow;
    readonly Panel _startRow;
    readonly Panel _durationRow;
    readonly Button _addToggle = ActionButton("添加账号", UiButtonKind.Primary);
    readonly Button _accountCheck = ActionButton("检查状态");
    readonly Button _loginNew = ActionButton("登录新账号", UiButtonKind.Primary);
    readonly Label _doubaoHint = new()
    {
        AutoSize = true,
        ForeColor = Color.DimGray,
        Margin = new Padding(0, 2, 0, 4),
        Text = DoubaoHintText,
    };
    readonly Button _doubaoAdd = ActionButton("登录豆包账号", UiButtonKind.Primary);
    readonly Button _doubaoPaste = ActionButton("粘贴 Cookie");
    readonly Button _doubaoRelogin = ActionButton("重新登录");
    readonly Button _doubaoDelete = ActionButton("删除豆包账号", UiButtonKind.Danger);
    readonly Label _loginNote = new()
    {
        AutoSize = true,
        ForeColor = Color.DimGray,
        Margin = new Padding(0, 2, 0, 8),
        Text = "在这个账号单独的窗口里登录，完成后自动保存，不会影响其他账号。",
    };
    readonly Label _tokenCaption = new() { AutoSize = true, Text = "粘贴已有 Token", Margin = new Padding(0, 8, 0, 2) };
    readonly Panel _addPanel = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Visible = true,
        MinimumSize = Size.Empty,
        Margin = Padding.Empty,
        Padding = new Padding(4, 0, 4, 4),
    };
    readonly Label _pageStatus = new() { AutoSize = true, Visible = false, Margin = new Padding(0, 4, 0, 4) };
    FieldFrame _tokenFrame = null!;
    string _loginProfileId = "";
    Form? _addDialog;
    readonly Panel _footer = new()
    {
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
    };
    readonly Label _status = new() { AutoSize = true, Visible = false, Margin = new Padding(0, 4, 0, 4) };
    readonly HintDot _tokenInfo = UiChrome.Hint(
        "每行一个 Token。",
        "每行一个 Token；已在 Gork Build 登录时点「从 Gork Build 导入」即可。");
    readonly Button _cloudMore = ActionButton("更多");
    readonly Button _cloudOpenWeb = ActionButton("打开管理页");
    readonly Button _accountManage = ActionButton("云端管理");
    readonly ComboBox _trayAccount = new FlatCombo { Width = 220 };
    AppConfig _cfg;
    readonly Action<AppConfig, bool> _onSaved;
    readonly Func<string?, Task<ImportResult>> _import;
    readonly Func<bool, Task<string>> _checkUpdateAction;
    readonly Action _requestRefresh;

    readonly Action<string, string> _testNotify;
    readonly Func<string, IWin32Window?, Task<CursorAccountSwitchResult>>? _switchAccount;
    readonly Func<Task<string>>? _checkinNow;

    bool _importing;
    bool _loading;
    bool _fitting;
    bool _switchingRow;

    public SettingsForm(AppConfig cfg, Action<AppConfig, bool> onSaved, Func<string?, Task<ImportResult>> import, bool startImport, Func<bool, Task<string>> checkUpdate, Action requestRefresh, Action<string, string> testNotify, Func<DateTimeOffset?>? doubaoNextFetch = null, Func<string>? collectorStatusText = null, Func<string, IWin32Window?, Task<CursorAccountSwitchResult>>? switchAccount = null, Func<Task<string>>? checkinNow = null)
    {
        _cfg = cfg; _onSaved = onSaved; _import = import; _checkUpdateAction = checkUpdate; _requestRefresh = requestRefresh; _testNotify = testNotify; _doubaoNextFetch = doubaoNextFetch; _collectorStatusText = collectorStatusText; _switchAccount = switchAccount; _checkinNow = checkinNow;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = AppPaths.SettingsTitle;
        var icon = AppWindow.CreateIcon();
        if (icon is not null) Icon = icon;
        ClientSize = new Size(SettingsLayout.WindowsDesignWidth, SettingsLayout.MinHeight);
        MinimumSize = new Size(SettingsLayout.WindowsMinWidth, SettingsLayout.MinHeight);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        var cur = ActionButton("从 Gork Build 导入");
        var add = ActionButton("添加");
        _kind.Items.AddRange(["长期账号", "临时账号"]);
        _mode.SelectedValueChanged += (_, _) => RefreshTrayPreview();
        _notifyTest.Click += (_, _) => SendTestNotification();
        _doubaoCheckin.CheckedChanged += (_, _) =>
        {
            UpdateDoubaoCheckinControls();
            if (_loading) return;
            _cfg.DoubaoCheckinEnabled = _doubaoCheckin.Checked;
            NotifySaved(reconcile: false);
        };
        _doubaoCheckinTime.Leave += (_, _) =>
        {
            if (_loading) return;
            var normalized = AppConfig.NormalizeDoubaoCheckinTime(_doubaoCheckinTime.Text);
            _doubaoCheckinTime.Text = normalized;
            if (_cfg.DoubaoCheckinTime == normalized) return;
            _cfg.DoubaoCheckinTime = normalized;
            NotifySaved(reconcile: false);
        };
        _doubaoCheckinNow.Click += async (_, _) =>
        {
            if (_checkinNow is null || !_doubaoCheckinNow.Enabled) return;
            _doubaoCheckinNow.Enabled = false;
            SetDoubaoCheckinStatus("正在打开豆包客户端签到…");
            try
            {
                await _checkinNow();
                if (!IsDisposed) SetDoubaoCheckinStatus(DoubaoCheckinPolicy.FormatStatus(_cfg));
            }
            finally
            {
                if (!IsDisposed) _doubaoCheckinNow.Enabled = true;
            }
        };
        _endAtRow = FollowRow(_endAt);
        _startRow = FieldRow("开始时间", _startAt, FormTone.FieldWidthFill, side: false);
        _durationRow = FieldRow("有效时间", DurationFields(), FormTone.FieldWidthFill, side: false);
        _channel.Items.AddRange(["未标", "自费", "第三方"]);
        _mode.Items.AddRange(["圆环百分比", "纯数字", "仅色点"]);
        _syncStorage.Items.AddRange(["服务器保存明细", "本机加密信封"]);
        _syncStorage.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            var mode = _syncStorage.SelectedIndex == 1 ? "envelope" : "server";
            var previous = _cfg.SyncStorage;
            _cfg.SyncStorage = mode;
            UpdateSyncModeVisibility();
            _ = ApplyStorageAsync(mode, previous);
        };
        _syncStorageRow = FieldRow("同步方式", _syncStorage, FormTone.FieldWidthCombo, _syncInfo);
        _cloudEmailRow = FieldRow("邮箱", _cloudEmail);
        _cloudPasswordRow = FieldRow("登录密码", _cloudPassword);
        _cloudDataPassphraseRow = FieldRow("数据加密口令", _cloudDataPassphrase);
        _cloudDataPassphraseConfirmRow = FieldRow("确认加密口令", _cloudDataPassphraseConfirm);
        _cloudOpenWeb.Click += (_, _) => OpenCloudWeb();
        _accountManage.Click += (_, _) => OpenCloudWeb();
        _cloudAuth.Controls.AddRange([_cloudLogin]);
        _cloudActions.Controls.AddRange([_syncNow, _cloudLogout]);
        _cloudAuthRow = FieldRow("", _cloudAuth);
        _cloudActionsRow = FieldRow("操作", _cloudActions);
        _cloudAccountRow = FieldRow("账号", _cloudAccount);
        _floatingBarTargetRow = FieldRow("目标次数", FloatingBarTargetFields(), FormTone.FieldMaxWidth, _floatingBarTargetInfo);
        _tokenFrame = UiChrome.Frame(_token, 90);
        _tokenFrame.Padding = new Padding(8, 6, 8, 6);
        _tokenFrame.MinimumSize = new Size(0, 88);
        _tokenFrame.Margin = new Padding(0, 2, 0, SettingsLayout.StackGap);
        _loginNew.Click += (_, _) => LoginNewAccount();
        _doubaoAdd.Click += (_, _) => LoginDoubao(null);
        _doubaoPaste.Click += (_, _) => PasteDoubaoCookie(null);
        _doubaoRelogin.Click += (_, _) => ReloginDoubao();
        _doubaoDelete.Click += (_, _) => DeleteDoubaoAccount();
        var addStack = MakeStack(
            FollowRow(_loginNew),
            _loginNote,
            FollowRow(ImportRow(_tokenCaption, _tokenInfo)),
            _tokenFrame,
            FollowRow(ImportRow(add, cur)),
            FollowRow(_status));
        addStack.Dock = DockStyle.Fill;
        _addPanel.Controls.Add(addStack);
        _addToggle.Click += (_, _) => ShowAddAccount();
        _kindRow = FieldRow("账号类型", _kind, FormTone.FieldWidthFill, side: false);
        _channelRow = FieldRow("渠道", _channel, FormTone.FieldWidthFill, side: false);
        _actualCnyRow = FieldRow("实际成本（¥）", _actualCny, FormTone.FieldWidthFill,
            UiChrome.Hint("仅当前账号；短期号按 买价 ÷ 天数 × 30 折算。",
                "仅当前账号；短期号按 买价 ÷ 天数 × 30 折算，填了实际成本后按它分摊。"),
            side: false);
        _accountEditor = new AccountEditorPanel(_kindRow, _channelRow, _actualCnyRow, _startRow, _durationRow, _endAtRow);
        _accountEditor.RenameClicked += (_, _) => RenameSelected();
        _accountEditor.DeleteClicked += (_, _) => DeleteSelected();
        _accountEditor.ReloginClicked += (_, _) =>
        {
            // 豆包走自己的 Cookie 登录；Gork Build 账号（token 失效时才有这个入口）重新拿网页会话。
            var selected = _selectedId.Length == 0 ? null : _cfg.Accounts.FirstOrDefault(a => a.Id == _selectedId);
            if (selected is { IsDoubao: true }) ReloginDoubao();
            else ReloginCursorAccount();
        };
        _accountHeading.Margin = Padding.Empty;
        _accountMeta.Margin = new Padding(10, 5, 0, 0);
        _accountHeader = new AccountHeaderRow(_accountHeading, _accountMeta, _accountCheck, _accountManage, _addToggle);
        _doubaoCard = new DoubaoCard(UiChrome.Heading("豆包账号"), _doubaoState, _doubaoHint,
            Flow(_doubaoAdd, _doubaoPaste, _doubaoRelogin, _doubaoDelete));
        _tabs.AddPage(SettingsLayout.AccountTab, MakeTab(
            _accountHeader,
            _accountCard,
            FollowRow(_pageStatus),
            _doubaoCard));
        _tabs.AddPage(SettingsLayout.NotifyTab, MakeTab(
            UiChrome.Heading("刷新与通知", first: true),
            SectionCaption("刷新"),
            FieldRow("刷新间隔（分钟）", _interval, FormTone.FieldWidthShort, _intervalInfo),
            SectionCaption("提醒"),
            FieldRow("告警阈值", _thresholds, FormTone.FieldWidthMedium, _thresholdInfo),
            DividerRow(),
            FieldRow("启用用量通知", _notify),
            DividerRow(),
            FieldRow("启用耗尽风险通知", _exhaust, FormTone.FieldMaxWidth, _exhaustInfo),
            DividerRow(),
            FieldRow("测试通知", ImportRow(_notifyTestStatus, _notifyTest)),
            SectionCaption("豆包定时签到"),
            FieldRow("定时自动签到", _doubaoCheckin, FormTone.FieldMaxWidth, _doubaoCheckinInfo),
            DividerRow(),
            FieldRow("签到时间", _doubaoCheckinTime, FormTone.FieldWidthShort, _doubaoCheckinTimeInfo),
            DividerRow(),
            FieldRow("立即签到", ImportRow(_doubaoCheckinStatus, _doubaoCheckinNow), FormTone.FieldMaxWidth, _doubaoCheckinNowInfo)));
        _tabs.AddPage(SettingsLayout.TrayTab, MakeTab(
            UiChrome.Heading("托盘与启动", first: true),
            SectionCaption("外观"),
            FieldRow("颜色", _appearance, AppearanceSegment.DesignWidth),
            SectionCaption("悬浮额度条"),
            FieldRow("显示悬浮额度条", _floatingBarEnabled),
            FieldRow("贴边位置", _floatingBarSide, FloatingBarSideSegment.DesignWidth, _floatingBarSideInfo),
            FieldRow("透明度", _floatingBarOpacity, FloatingBarOpacitySlider.DesignWidth, _floatingBarOpacityInfo),
            FieldRow("进度显示", _floatingBarMetric, FloatingBarMetricSegment.DesignWidth, _floatingBarMetricInfo),
            _floatingBarTargetRow,
            SectionCaption("菜单栏图标"),
            FieldRow("图标样式", ImportRow(_mode, _trayPreview), FormTone.FieldWidthCombo + 40),
            FieldRow("展示账号", _trayAccount, FormTone.FieldWidthCombo + 40,
                UiChrome.Hint("固定用某个账号的额度画菜单栏图标和浮窗；「跟随当前账号」则随切换变化。只影响展示，不改当前账号。",
                    "固定用某个账号的额度画菜单栏图标和浮窗；「跟随当前账号」则随切换变化。只影响展示，不改当前账号。")),
            SectionCaption("启动与更新"),
            FieldRow("开机自启", ImportRow(_autostartNote, _auto)),
            DividerRow(),
            FieldRow("自动检查并安装更新", _autoUpdate),
            DividerRow(),
            FieldRow("更新", ImportRow(_updateStatus, _checkUpdate), FormTone.FieldMaxWidth, _updateInfo),
            DividerRow(),
            FieldRow("版本", _updateVersion)));
        _tabs.AddPage(SettingsLayout.SyncTab, MakeTab(
            UiChrome.Heading("云同步", first: true),
            SectionCaption("云账号"),
            _cloudAccountRow,
            _cloudEmailRow,
            _cloudPasswordRow,
            _cloudAuthRow,
            _cloudActionsDivider,
            _cloudActionsRow,
            FieldRow("管理", _cloudOpenWeb, FormTone.FieldWidthCombo,
                UiChrome.Hint("注册、找回密码、修改密码、注销账号和云端数据管理请到 remain.harker.cn 登录后操作。",
                    "注册、找回密码、修改密码、注销账号和云端数据管理请到 remain.harker.cn 登录后操作。")),
            _syncStatusDivider,
            FieldRow("状态", _syncStatus),
            FieldRow("明细采集", _collectorStatus)));
        var cancel = ActionButton("取消");
        var apply = ActionButton("应用");
        var save = ActionButton("保存", UiButtonKind.Primary);
        var actions = Flow(save, apply, cancel);
        actions.FlowDirection = FlowDirection.RightToLeft;
        actions.WrapContents = false;
        actions.Dock = DockStyle.Fill;
        actions.Margin = Padding.Empty;
        actions.AccessibleName = "窗口操作";
        _footer.Controls.Add(actions);
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _root.RowCount = 2;
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.Controls.Add(_tabs, 0, 0);
        _root.Controls.Add(_footer, 0, 1);
        Controls.Add(_root);
        LoadFrom(_cfg);
        _appearance.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _cfg.ColorMode = _appearance.Value;
            NotifySaved();
        };
        _floatingBarEnabled.CheckedChanged += (_, _) =>
        {
            UpdateFloatingBarControls();
            if (_loading) return;
            _cfg.FloatingBarEnabled = _floatingBarEnabled.Checked;
            NotifySaved();
        };
        _floatingBarSide.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _cfg.FloatingBarSide = AppConfig.NormalizeFloatingBarSide(_floatingBarSide.Value);
            NotifySaved();
        };
        _floatingBarOpacity.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _cfg.FloatingBarOpacity = AppConfig.NormalizeFloatingBarOpacity(_floatingBarOpacity.Value);
            NotifySaved();
        };
        _floatingBarMetric.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _cfg.FloatingBarMetric = AppConfig.NormalizeFloatingBarMetric(_floatingBarMetric.Value);
            UpdateFloatingBarControls();
            NotifySaved();
        };
        _floatingBarCursorTarget.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _cfg.FloatingBarCursorDailyTarget = AppConfig.NormalizeFloatingBarDailyTarget((int)_floatingBarCursorTarget.Value);
            NotifySaved();
        };
        _floatingBarDoubaoTarget.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _cfg.FloatingBarDoubaoDailyTarget = AppConfig.NormalizeFloatingBarDailyTarget((int)_floatingBarDoubaoTarget.Value);
            NotifySaved();
        };
        _accountCheck.Click += (_, _) =>
        {
            if (_cfg.CursorAccounts.Count == 0) return;
            _pageStatus.Text = "正在检查账号状态…";
            _accountCheck.Enabled = false;
            _requestRefresh();
        };
        _kind.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            if (_kind.SelectedIndex == 1 && _days.Value == 0 && _hours.Value == 0) _days.Value = 1;
            ReadKindInto(_cfg.ActiveAccount);
            UpdateTempVisibility();
            UpdateEndLabel();
            NotifySaved();
        };
        _startAt.ValueChanged += (_, _) => OnValidityEdited();
        _days.ValueChanged += (_, _) => OnValidityEdited();
        _hours.ValueChanged += (_, _) => OnValidityEdited();
        add.Click += async (_, _) => await AddPastedAccounts();
        cur.Click += async (_, _) => await DoImport("cursor-app");
        cancel.Click += (_, _) => Close();
        apply.Click += (_, _) => Persist(false);
        save.Click += (_, _) => { Persist(true); Close(); };
        _trayAccount.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            var idx = _trayAccount.SelectedIndex;
            var id = idx > 0 && idx - 1 < _cfg.CursorAccounts.Count ? _cfg.CursorAccounts[idx - 1].Id : "";
            if (!_cfg.SetTrayAccount(id)) return;
            RefreshTrayPreview();
            NotifySaved(reconcile: false);
        };
        _cloudLogin.Click += async (_, _) => await DoCloudAuth(register: false);
        _cloudRegister.Click += async (_, _) => await DoCloudAuth(register: true);
        _cloudVerify.Click += async (_, _) => await DoVerifyEmail();
        _cloudResendVerify.Click += async (_, _) => await DoResendVerification();
        _cloudForgot.Click += async (_, _) => await DoPasswordReset();
        _cloudGenerateKey.Click += (_, _) => GenerateDataPassphrase();
        _cloudLogout.Click += async (_, _) => await DoCloudLogout();
        _cloudChangePassword.Click += async (_, _) => await DoChangePassword();
        _cloudChangeDataKey.Click += async (_, _) => await DoChangeDataPassphrase();
        _cloudDelete.Click += async (_, _) => await DoDeleteAccount();
        _syncNow.Click += async (_, _) => await DoSync();
        _syncExport.Click += (_, _) => DoExport();
        _syncImport.Click += (_, _) => DoImportFile();
        _checkUpdate.Click += async (_, _) => await DoCheckUpdate();
        _token.TextChanged += (_, _) =>
        {
            var lines = Math.Max(1, _token.GetLineFromCharIndex(Math.Max(0, _token.TextLength - 1)) + 1);
            _token.ScrollBars = lines > 4 ? ScrollBars.Vertical : ScrollBars.None;
        };
        _status.TextChanged += (_, _) => _status.Visible = _status.Text.Length > 0;
        _pageStatus.TextChanged += (_, _) => _pageStatus.Visible = _pageStatus.Text.Length > 0;
        ResumeLayout(false);
        UiChrome.Apply(this);
        if (startImport)
        {
            BeginInvoke(() =>
            {
                _ = DoImport("cursor-app");
                ShowAddAccount();
            });
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyAccountMetrics();
        SizeButtons();
        PadFooter();
        FitOnce();
        // 首次 FitOnce 跑在账号行、编辑区还没量稳的时候，正文高度偏小；
        // 等消息队列空一次再按真实内容补一遍高度。这一遍只许长不许缩：
        // 缩会让页脚那三个按钮被压出客户区（上一版就是不涨反缩，底部被切掉半截）。
        BeginInvoke(() =>
        {
            if (!IsDisposed) FitOnce(onlyGrow: true);
        });
    }

    bool _taskbarRelisted;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // 首次显示时资源管理器经常抢在窗体图标生效之前就把任务栏按钮建好：那一格要么是空的，
        // 要么只画成一个占位灰块，用户得再点一次才正常。等第一次布局/消息处理完再下发一遍图标，
        // 并让资源管理器重建一次按钮（DeleteTab+AddTab），第一次打开就是正常图标。
        if (_taskbarRelisted) return;
        _taskbarRelisted = true;
        var retry = new System.Windows.Forms.Timer { Interval = 300 };
        retry.Tick += (_, _) =>
        {
            retry.Stop();
            retry.Dispose();
            if (IsDisposed) return;
            AppWindow.ReapplyIcon(Handle);
            TaskbarButton.Refresh(Handle);
        };
        retry.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() =>
        {
            UiChrome.Apply(this);
            ApplyAccountMetrics();
            SizeButtons();
            PadFooter();
            FitOnce();
        });
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_fitting) return;
        WrapText();
        StretchContent();
    }

    void SizeButtons()
    {
        foreach (var btn in EnumerateButtons(this))
            UiChrome.SizeToText(btn, DeviceDpi);
    }

    void PadFooter()
    {
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        var left = UiLayout.ScalePx(SettingsLayout.NavWidth + SettingsLayout.PagePadding, dpi);
        var pad = UiLayout.ScalePx(SettingsLayout.PagePadding, dpi);
        _footer.Padding = new Padding(left, UiLayout.ScalePx(10, dpi), pad, UiLayout.ScalePx(12, dpi));
    }

    static IEnumerable<Button> EnumerateButtons(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is Button btn) yield return btn;
            foreach (var inner in EnumerateButtons(child))
                yield return inner;
        }
    }

    int ContentInnerWidth()
    {
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        return Math.Max(80, ClientSize.Width
            - UiLayout.ScalePx(SettingsLayout.NavWidth, dpi)
            - UiLayout.ScalePx(SettingsLayout.PagePadding * 2, dpi));
    }

    void StretchContent()
    {
        var inner = ContentInnerWidth();
        foreach (var page in _tabs.Pages)
            StretchRows(page, inner);
    }

    void FitOnce(bool onlyGrow = false)
    {
        if (_fitting) return;
        _fitting = true;
        NativeTheme.SetRedraw(this, false);
        try
        {
            _startRow.Visible = false;
            _durationRow.Visible = false;
            _endAtRow.Visible = false;
            _endAt.Visible = false;
            PadFooter();
            var work = Screen.FromControl(this).WorkingArea;
            // 尺寸是算出来的：设计尺寸先居中显示，随后几轮 Fit 才把宽度和高度定下来。
            // 如果这一轮之前窗口还在“自动居中”的位置，就跟着新尺寸重新居中；
            // 用户自己拖过窗口（位置已经不是居中位置）之后就不再动它。
            var keepCentered = IsCenteredIn(work);
            var dpi = DeviceDpi;
            var margin = UiLayout.ScalePx(48, dpi);
            var box = UiLayout.FitWindow(
                SettingsLayout.WindowsDesignWidth,
                SettingsLayout.MinHeight,
                SettingsLayout.WindowsMinWidth,
                SettingsLayout.MinHeight,
                dpi,
                work.Width,
                work.Height);
            var width = Math.Min(box.Item1, Math.Max(1, work.Width - margin));
            var floor = Math.Min(box.Item2, Math.Max(1, work.Height - margin));
            MinimumSize = new Size(Math.Min(width, UiLayout.ScalePx(SettingsLayout.WindowsMinWidth, dpi)), floor);
            ClientSize = new Size(width, floor);
            _tabs.FitNav(dpi);
            _tabs.PreparePages();
            WrapText();
            var inner = ContentInnerWidth();
            foreach (var page in _tabs.Pages)
            {
                foreach (Control child in page.Controls)
                {
                    child.MinimumSize = new Size(inner, 0);
                    child.Width = inner;
                    CollapseHiddenRows(child);
                    StretchRows(child, Math.Max(80, inner));
                    FitFieldRows(child, dpi);
                    child.PerformLayout();
                }
            }
            var bottomCtrl = _pageStatus.Visible ? (Control)_pageStatus : _doubaoCard;
            var bodyH = MapBottom(bottomCtrl.Parent ?? bottomCtrl, _tabs.Pages[0]);
            var extra = UiLayout.ScalePx(SettingsLayout.FitExtra, dpi);
            var cap = Math.Max(1, work.Height - margin);
            var height = Math.Min(cap, Math.Max(floor, bodyH + extra));
            if (onlyGrow) height = Math.Max(height, ClientSize.Height);
            ClientSize = new Size(width, height);
            // 页脚是根表格最后一行；高度按“正文 + FitExtra”估算时偶尔差几十像素，
            // 页脚就被挤出客户区（截图里 取消/应用/保存 只露出半截）。这里按页脚实测高度补足。
            var footH = Math.Max(_footer.Height, _footer.PreferredSize.Height);
            var needH = Math.Min(cap, bodyH + footH + UiLayout.ScalePx(4, dpi));
            if (footH > 0 && ClientSize.Height < needH)
                ClientSize = new Size(width, needH);
            MinimumSize = new Size(Math.Min(width, UiLayout.ScalePx(SettingsLayout.WindowsMinWidth, dpi)), Math.Min(ClientSize.Height, floor));
            // 高 DPI 下窗口连边框往往比工作区还高，Windows 又按整屏居中，页脚（保存/应用/取消）
            // 会落到任务栏后面——压回工作区并把位置夹进去。
            if (keepCentered) CenterIn(work);
            ClampToWorkArea(work, margin);
            UpdateTempVisibility();
            foreach (var page in _tabs.Pages)
                page.AutoScrollPosition = Point.Empty;
            WrapText();
            StretchContent();
            foreach (var page in _tabs.Pages)
                FitFieldRows(page, dpi);
        }
        finally
        {
            NativeTheme.SetRedraw(this, true);
            _fitting = false;
        }
    }

    static Point CenteredIn(Rectangle work, Size size) => new(
        work.Left + Math.Max(0, (work.Width - size.Width) / 2),
        work.Top + Math.Max(0, (work.Height - size.Height) / 2));

    bool IsCenteredIn(Rectangle work)
    {
        var want = CenteredIn(work, Size);
        return Math.Abs(Left - want.X) <= 2 && Math.Abs(Top - want.Y) <= 2;
    }

    void CenterIn(Rectangle work) => Location = CenteredIn(work, Size);

    void ClampToWorkArea(Rectangle work, int margin)
    {
        var frameH = Math.Max(0, Size.Height - ClientSize.Height);
        var maxH = Math.Max(UiLayout.ScalePx(SettingsLayout.MinHeight, DeviceDpi), work.Height - margin);
        if (Size.Height > maxH)
            ClientSize = new Size(ClientSize.Width, Math.Max(1, maxH - frameH));
        var w = Size.Width;
        var h = Size.Height;
        var x = Math.Min(Math.Max(Left, work.Left), Math.Max(work.Left, work.Right - w));
        var y = Math.Min(Math.Max(Top, work.Top), Math.Max(work.Top, work.Bottom - h));
        if (x != Left || y != Top) Location = new Point(x, y);
    }

    void ShowAddAccount()
    {
        if (_addDialog is { IsDisposed: false, Visible: true })
        {
            _addDialog.Activate();
            _token.Focus();
            return;
        }
        if (_addDialog is null || _addDialog.IsDisposed)
            _addDialog = BuildAddDialog();
        LayoutAddDialog();
        foreach (var btn in EnumerateButtons(_addDialog))
            UiChrome.SizeToText(btn, DeviceDpi);
        UiChrome.Apply(_addDialog);
        LayoutAddDialog();
        CenterOverSettings(_addDialog);
        _addDialog.Show(this);
        _addDialog.Activate();
        _token.Focus();
    }

    Form BuildAddDialog()
    {
        var dlg = new Form
        {
            Text = "添加账号",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.Manual,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoScaleDimensions = new SizeF(96F, 96F),
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            Padding = new Padding(16),
        };
        var icon = AppWindow.CreateIcon();
        if (icon is not null) dlg.Icon = icon;
        _addPanel.Parent = dlg;
        _addPanel.Dock = DockStyle.Fill;
        _addPanel.Visible = true;
        dlg.FormClosed += (_, _) => _addPanel.Parent = null;
        UiChrome.Apply(dlg);
        return dlg;
    }

    void LayoutAddDialog()
    {
        if (_addDialog is null || _addDialog.IsDisposed) return;
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        var inner = UiLayout.ScalePx(SettingsLayout.AddDialogWidth, dpi);
        var pad = UiLayout.ScalePx(16, dpi);
        _addPanel.Width = inner;
        _tokenFrame.Width = inner;
        _tokenFrame.Height = UiLayout.ScalePx(90, dpi);
        _loginNote.MaximumSize = new Size(inner, 0);
        _tokenFrame.MinimumSize = new Size(0, UiLayout.ScalePx(88, dpi));
        StretchRows(_addPanel, inner);
        FitFieldRows(_addPanel, dpi);
        _status.MaximumSize = new Size(inner, 0);
        _addPanel.PerformLayout();
        // 说明图标已经贴到「粘贴已有 Token」标签旁，不再多出一行；高度按整个堆栈算。
        var stack = _addPanel.Controls.Count > 0 ? _addPanel.Controls[0] : _status;
        var bodyH = Math.Max(UiLayout.ScalePx(200, dpi), MapBottom(stack, _addPanel) + pad);
        _addDialog.ClientSize = new Size(inner + pad * 2, bodyH + pad);
    }

    void CenterOverSettings(Form dlg)
    {
        dlg.StartPosition = FormStartPosition.Manual;
        if (!dlg.IsHandleCreated)
            dlg.CreateControl();
        var x = Left + (Width - dlg.Width) / 2;
        var y = Top + (Height - dlg.Height) / 2;
        var work = Screen.FromControl(this).WorkingArea;
        x = dlg.Width >= work.Width ? work.Left : Math.Max(work.Left, Math.Min(x, work.Right - dlg.Width));
        y = dlg.Height >= work.Height ? work.Top : Math.Max(work.Top, Math.Min(y, work.Bottom - dlg.Height));
        dlg.Location = new Point(x, y);
    }

    IWin32Window AddOwner() => _addDialog is { Visible: true } ? _addDialog : this;

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_addDialog is { IsDisposed: false })
            _addDialog.Close();
        base.OnFormClosed(e);
    }

    static void FitFieldRows(Control root, int dpi)
    {
        if (root is FieldRowPanel row)
            row.Fit(dpi);
        foreach (Control child in root.Controls)
            FitFieldRows(child, dpi);
    }

    static void CollapseHiddenRows(Control root)
    {
        // 只收拾「非 AutoSize」的表格：AutoSize 的 TableLayoutPanel 本来就会忽略隐藏单元格，
        // 再去把行钉成 Absolute 0 反而没人恢复——账号编辑区第二行就是这么永久塌陷的。
        if (root is TableLayoutPanel tlp && !tlp.AutoSize)
        {
            for (var i = 0; i < tlp.RowCount; i++)
            {
                var cell = tlp.GetControlFromPosition(0, i);
                if (cell is { Visible: false })
                    tlp.RowStyles[i] = new RowStyle(SizeType.Absolute, 0);
                else if (cell is { Visible: true })
                    tlp.RowStyles[i] = new RowStyle(SizeType.AutoSize);
            }
        }
        foreach (Control child in root.Controls)
            CollapseHiddenRows(child);
    }

    static bool HoldsSpin(Control control)
    {
        if (control is NumericUpDown or FlatUnitField) return true;
        foreach (Control child in control.Controls)
            if (HoldsSpin(child)) return true;
        return false;
    }

    static void StretchRows(Control root, int width)
    {
        foreach (Control child in root.Controls)
        {
            if (child is Button or CheckBox)
            {
                StretchRows(child, width);
                continue;
            }
            if (root is FieldRowPanel row && row.FieldWidth > 0 && child == row.Field)
            {
                var cap = row.ScaledFieldWidth(row.DeviceDpi > 0 ? row.DeviceDpi : 96);
                StretchRows(child, Math.Min(width, cap));
                continue;
            }
            if (child is FieldFrame)
            {
                if (root is not FieldRowPanel && !HoldsSpin(child))
                    child.Width = width;
                StretchRows(child, Math.Max(80, Math.Max(8, child.ClientSize.Width)));
                continue;
            }
            if (child is AccountsCard or AccountEditorPanel or DoubaoCard)
            {
                // 这三块自己按内部网格排版；继续往下按同一宽度刷子控件，只会让字段行
                // 先被拉宽再缩回，白跑一轮昂贵的重排（切换账号时的主要卡顿来源）。
                child.Width = width;
                continue;
            }
            if (child is Panel or FlowLayoutPanel or TableLayoutPanel)
                child.Width = width;
            StretchRows(child, Math.Max(80, width - child.Padding.Horizontal));
        }
    }

    static int MapBottom(Control control, Control ancestor)
    {
        var y = control.Bottom + control.Margin.Bottom;
        for (var p = control.Parent; p != null && p != ancestor; p = p.Parent)
            y += p.Top + p.Padding.Bottom;
        return y;
    }

    void WrapText()
    {
        var inner = Math.Max(200, ContentInnerWidth());
        var addInner = _addDialog is { Visible: true }
            ? Math.Max(200, _addPanel.ClientSize.Width > 8 ? _addPanel.ClientSize.Width : inner)
            : inner;
        foreach (var label in new[] { _pageStatus, _syncStatus, _endAt })
            label.MaximumSize = new Size(inner, 0);
        _status.MaximumSize = new Size(addInner, 0);
    }

    void RenameActive()
    {
        if (_cfg.ActiveAccount is null) return;
        using var prompt = new Form
        {
            Text = "重命名",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimizeBox = false,
            MaximizeBox = false,
            Padding = new Padding(16),
        };
        var field = new TextBox { Text = _cfg.ActiveAccount.Label, Width = 320, MinimumSize = new Size(260, 0) };
        var ok = ActionButton("确定", UiButtonKind.Primary);
        ok.DialogResult = DialogResult.OK;
        var cancelR = ActionButton("取消");
        cancelR.DialogResult = DialogResult.Cancel;
        var box = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
        };
        box.Controls.Add(field);
        box.Controls.Add(Flow(ok, cancelR));
        prompt.Controls.Add(box);
        prompt.AcceptButton = ok;
        prompt.CancelButton = cancelR;
        UiChrome.Apply(prompt);
        if (prompt.ShowDialog(this) != DialogResult.OK) return;
        _cfg.RenameAccount(_cfg.ActiveAccount.Id, field.Text);
        LoadFrom(_cfg); NotifySaved();
    }

    static FlowLayoutPanel MakeStack(params Control[] children)
    {
        var stack = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Dock = DockStyle.Top,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        foreach (var child in children)
        {
            child.Dock = DockStyle.None;
            child.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            stack.Controls.Add(child);
        }
        return stack;
    }

    static Panel MakeTab(params Control[] children)
    {
        var page = new Panel
        {
            AutoScroll = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0),
        };
        page.HandleCreated += (_, _) => NativeTheme.DarkTree(page.Handle);
        var body = MakeStack(children);
        body.Padding = new Padding(SettingsLayout.PagePadding, 16, SettingsLayout.PagePadding, 12);
        void FitBody()
        {
            // 用窗体宽度推内容宽度做下界：页面在被 AutoScale/Dock 挤压的中间态里
            // 会短暂变得很窄，若按 page.ClientSize 计算，整页会被“棘轮”式锁死在窄列。
            var fdpi = page.DeviceDpi > 0 ? page.DeviceDpi : 96;
            var form = page.FindForm();
            var floor = form == null ? 0 : Math.Max(80, form.ClientSize.Width
                - UiLayout.ScalePx(SettingsLayout.NavWidth, fdpi)
                - UiLayout.ScalePx(SettingsLayout.PagePadding * 2, fdpi)) + body.Padding.Horizontal;
            // 页面出现纵向滚动条时 ClientSize 已扣掉滚动条宽度，按窗体推算的下界也要同步扣除，
            // 否则右侧字段会伸到滚动条下面被裁掉一半。
            if (page.VerticalScroll.Visible) floor = Math.Max(80, floor - SystemInformation.VerticalScrollBarWidth);
            var w = Math.Max(floor, page.ClientSize.Width);
            body.Width = w;
            var inner = Math.Max(80, w - body.Padding.Horizontal);
            var dpi = page.DeviceDpi > 0 ? page.DeviceDpi : 96;
            foreach (Control child in body.Controls)
            {
                // 纵向 AutoSize 栈按“子控件首选宽度”收敛；自绘卡片没有首选宽度，
                // 用最小宽度钉住内容区宽度，避免整页被压成窄列。
                child.MinimumSize = new Size(inner, 0);
                child.Width = inner;
                if (child is FieldRowPanel row)
                    row.Fit(dpi);
            }
        }
        page.SizeChanged += (_, _) => FitBody();
        page.HandleCreated += (_, _) => FitBody();
        page.Controls.Add(body);
        return page;
    }

    FlowLayoutPanel DurationFields()
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = Padding.Empty,
        };
        var days = UiChrome.Frame(_days);
        var hours = UiChrome.Frame(_hours);
        days.Dock = DockStyle.None;
        hours.Dock = DockStyle.None;
        days.Width = FormTone.FieldWidthDuration;
        hours.Width = FormTone.FieldWidthDuration;
        days.Margin = new Padding(0, 0, FormTone.FieldDurationGap, 0);
        hours.Margin = Padding.Empty;
        row.Controls.Add(days);
        row.Controls.Add(hours);
        return row;
    }

    static Button ActionButton(string text, UiButtonKind kind = UiButtonKind.Secondary)
        => UiChrome.Button(text, kind);

    /// <summary>静态字段初始化用：设置边距后原样返回，省掉一个初始化块。</summary>
    static T WithMargin<T>(T control, Padding margin) where T : Control
    {
        control.Margin = margin;
        return control;
    }

    static FlowLayoutPanel Flow(params Control[] items)
    {
        var p = new RowFlow
        {
            AutoSize = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 4, 0, 4),
        };
        foreach (var c in items) p.Controls.Add(c);
        return p;
    }

    static FlowLayoutPanel ImportRow(params Control[] items)
    {
        var p = Flow(items);
        p.WrapContents = false;
        p.Margin = Padding.Empty;
        return p;
    }

    static Panel FollowRow(Control content)
    {
        content.Margin = new Padding(0, 2, 0, 2);
        var row = new FieldRowPanel("", content);
        row.AutoSize = true;
        row.Margin = new Padding(0, 2, 0, 4);
        return row;
    }

    static Panel FieldRow(string label, Control field, int width = FormTone.FieldMaxWidth, Control? trail = null, bool side = true)
    {
        field.Margin = Padding.Empty;
        // 勾选框、按钮组这类「按内容撑高」的控件不能强加输入框那套 28pt 行高：
        // 高度一旦被抬到整行高，LayoutSide 还按首选高度算居中位置，控件就会顶着行底往下溢，
        // 看上去就是「没垂直居中」。只有文本/下拉/日期这些输入类控件才需要撑到最小高度。
        var compact = field is CheckBox || field is RadioButton || field is Button
            || field is FlowLayoutPanel || field is Label;
        field.MinimumSize = compact ? Size.Empty : new Size(0, FormTone.FieldHeight);
        field.MaximumSize = Size.Empty;
        FieldRowPanel row;
        if ((field is TextBox box && !box.Multiline) || field is ComboBox or FlatDatePicker or NumericUpDown)
        {
            var framed = UiChrome.Frame(field);
            framed.Dock = DockStyle.None;
            framed.Margin = Padding.Empty;
            row = new FieldRowPanel(label, framed, width, side);
        }
        else
        {
            field.Dock = DockStyle.None;
            row = new FieldRowPanel(label, field, width, side);
        }
        // 说明图标贴在标签后面，和 macOS 端一样，不单独占一行。
        if (trail is not null) row.SetCaptionTrail(trail);
        return row;
    }

    /// <summary>分组小标题（和 macOS 设置页的「刷新 / 成本估算 / 提醒」一致）。</summary>
    static Label SectionCaption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Color.DimGray,
        Font = UiChrome.UiFont(8.5f, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 4),
    };

    /// <summary>设置行之间的细分隔线。</summary>
    static Control DividerRow() => new HairlineRow();

    static TableLayoutPanel PathRow(TextBox path, Button browse)
    {
        var row = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        path.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        row.Controls.Add(path, 0, 0);
        browse.Margin = new Padding(8, 0, 0, 0);
        row.Controls.Add(browse, 1, 0);
        return row;
    }

    public void RefreshChrome()
    {
        UiChrome.Apply(this);
        if (_addDialog is { IsDisposed: false })
            UiChrome.Apply(_addDialog);
    }

    /// <summary>云同步会话被服务端判定失效后，让设置页立即从「已登录」切回登录表单。</summary>
    public void RefreshCloudUi()
    {
        if (IsDisposed || _loading) return;
        LoadFrom(_cfg);
    }

    public void RefreshCollectorUi()
    {
        if (IsDisposed) return;
        _collectorStatus.Text = _collectorStatusText?.Invoke() ?? "";
    }

    public void FocusToken()
    {
        _tabs.SelectedIndex = 0;
        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            ShowAddAccount();
            _token.SelectAll();
        });
    }

    public void StartImport()
    {
        _tabs.SelectedIndex = 0;
        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            _ = DoImport("cursor-app");
            ShowAddAccount();
        });
    }

    public void FinishAccountCheck(bool done)
    {
        if (IsDisposed) return;
        _loading = true;
        try { FillAccountRows(); }
        finally { _loading = false; }
        if (!done) return;
        if (_pageStatus.Text == "正在检查账号状态…") _pageStatus.Text = "";
        UpdateAccountButtons();
    }

    /// <summary>删除豆包账号的目标：优先列表选中的豆包行，其次当前豆包账号。</summary>
    Account? DoubaoTarget()
    {
        var byRow = _selectedId.Length == 0
            ? null
            : _cfg.Accounts.FirstOrDefault(a => a.Id == _selectedId && a.IsDoubao);
        return byRow ?? _cfg.ActiveDoubaoAccount;
    }

    string _selectedId = "";
    bool _expanded = true;

    Account? DisplaySelection()
    {
        if (_selectedId.Length > 0)
        {
            var hit = _cfg.Accounts.FirstOrDefault(a => a.Id == _selectedId);
            if (hit is not null) return hit;
        }
        return _cfg.ActiveAccount ?? _cfg.ActiveDoubaoAccount;
    }

    /// <summary>点了行里的「设为托盘」：手动指定展示账号（托盘圆环 + 悬浮窗主卡）；再点一次回到「跟随当前账号」。</summary>
    void MarkTraySource(Account acc)
    {
        if (acc.IsDoubao) return;
        var next = _cfg.TrayAccountId.Length > 0 && acc.Id == _cfg.TrayAccountId ? "" : acc.Id;
        if (!_cfg.SetTrayAccount(next)) return;
        _pageStatus.Text = next.Length == 0
            ? "已恢复跟随当前账号（托盘图标与悬浮窗）"
            : $"托盘图标与悬浮窗改为展示「{acc.DisplayLabel}」";
        FillAccountRows();
        NotifySaved();
        // 立刻重新拉一遍，新展示账号的额度与套餐信息不用等下一轮定时刷新。
        _requestRefresh();
    }

    void SelectAccountRow(Account acc)
    {
        if (acc.Id == _selectedId && _expanded) return;
        _selectedId = acc.Id;
        _expanded = true;
        ActivateAccount(acc);
        FillAccountRows();
        ScrollEditorIntoView();
    }

    /// <summary>展开/切换账号后把编辑区滚进视野，避免下半截被推出可视区还得手动滚一下。</summary>
    void ScrollEditorIntoView()
    {
        BeginInvoke(() =>
        {
            if (IsDisposed || !_expanded || _accountEditor.Parent is null) return;
            Control? scrollable = _accountEditor.Parent;
            var offset = 0;
            while (scrollable is not null && !(scrollable is ScrollableControl { AutoScroll: true }))
            {
                offset += scrollable.Top;
                scrollable = scrollable.Parent;
            }
            if (scrollable is not ScrollableControl host) return;
            var dpi = host.DeviceDpi > 0 ? host.DeviceDpi : 96;
            var top = offset + _accountEditor.Top;
            var view = host.ClientSize.Height;
            var current = -host.AutoScrollPosition.Y;
            var margin = UiLayout.ScalePx(10, dpi);
            // 编辑区比可视区还高时没有“完全可见”的选项，对齐顶部更合适（先看到标题和字段）。
            if (_accountEditor.Height + margin * 2 > view)
            {
                if (top - margin > current || top + _accountEditor.Height > current + view)
                    host.AutoScrollPosition = new Point(0, Math.Max(0, top - margin));
                return;
            }
            if (top + _accountEditor.Height + margin > current + view)
                host.AutoScrollPosition = new Point(0, Math.Max(0, top + _accountEditor.Height + margin - view));
            else if (top - margin < current)
                host.AutoScrollPosition = new Point(0, Math.Max(0, top - margin));
        });
    }

    void ToggleAccountRow(Account acc)
    {
        if (acc.Id != _selectedId)
        {
            _selectedId = acc.Id;
            _expanded = true;
            if (acc.IsCursor && acc.Id != _cfg.ActiveAccountId && _switchAccount is not null)
                _ = SwitchCursorFromRow(acc);
            else
                ActivateAccount(acc);
        }
        else
        {
            _expanded = !_expanded;
        }
        FillAccountRows();
        if (_expanded) ScrollEditorIntoView();
    }

    /// <summary>账号行点击 = 真实切换 Gork Build 登录态；只有切换成功才更新余量计当前账号。</summary>
    async Task SwitchCursorFromRow(Account acc)
    {
        if (_switchAccount is null || _switchingRow || _importing) return;
        _switchingRow = true;
        try
        {
            _pageStatus.Text = $"正在切换 Gork Build 到「{acc.DisplayLabel}」…";
            var result = await _switchAccount(acc.Id, this);
            if (IsDisposed) return;
            if (result.Config is not null)
            {
                _cfg = result.Config;
                LoadFrom(_cfg);
            }
            else
            {
                FillAccountRows();
            }
            if (!IsDisposed && !string.IsNullOrEmpty(result.Message))
                _pageStatus.Text = result.Message;
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _pageStatus.Text = "切换失败：" + ex.Message;
        }
        finally { _switchingRow = false; }
    }

    /// <summary>行点击 = 选中并切换「当前账号」，和原来的表格选中行为一致；豆包仍只切换展示账号。</summary>
    void ActivateAccount(Account acc)
    {
        if (acc.IsDoubao)
        {
            if (acc.Id == _cfg.ActiveDoubaoAccountId) return;
            _cfg.SetActiveDoubaoAccount(acc.Id);
            UpdateDoubaoTargetUi();
            NotifySaved();
            return;
        }
        if (acc.Id == _cfg.ActiveAccountId) return;
        ReadKindInto(_cfg.ActiveAccount);
        ReadActualCnyInto(_cfg.ActiveAccount);
        ReadChannelInto(_cfg.ActiveAccount);
        _cfg.SetActiveAccount(acc.Id);
        NotifySaved();
        WriteKindFrom(_cfg.ActiveAccount);
        WriteActualCnyFrom(_cfg.ActiveAccount);
        WriteChannelFrom(_cfg.ActiveAccount);
    }

    void RenameSelected() => RenameActive();

    void DeleteSelected()
    {
        var acc = _selectedId.Length == 0
            ? null
            : _cfg.Accounts.FirstOrDefault(a => a.Id == _selectedId);
        if (acc is null)
        {
            MessageBox.Show(this, "请先在列表里选中要删除的账号。", "删除账号");
            return;
        }
        if (acc.IsDoubao)
        {
            DeleteDoubaoAccount();
            return;
        }
        if (MessageBox.Show($"确定删除「{acc.DisplayLabel}」？", "删除账号", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        if (!_cfg.RemoveAccount(acc.Id, AccountProvider.Cursor))
        {
            MessageBox.Show(this, "删除失败：目标不是 Gork Build 账号，未做任何修改。", "删除账号");
            return;
        }
        var name = acc.DisplayLabel;
        _selectedId = "";
        LoadFrom(_cfg);
        _pageStatus.Text = $"已删除账号「{name}」";
        NotifySaved();
    }

    /// <summary>Gork Build 账号 token 失效后的重新登录：优先把新的网页会话写回这个账号，额度与明细立刻恢复。</summary>
    void ReloginCursorAccount()
    {
        var acc = _selectedId.Length == 0 ? null : _cfg.Accounts.FirstOrDefault(a => a.Id == _selectedId);
        if (acc is null || !acc.IsCursor)
        {
            MessageBox.Show(this, "请先在列表里选中要重新登录的 Gork Build 账号。", "重新登录");
            return;
        }
        LoginCursorAccount(acc.Id, acc.DisplayLabel);
    }

    void LoginCursorAccount(string targetId, string label)
    {
        if (_importing) return;
        var uuid = Guid.NewGuid().ToString("D");
        var verifier = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var url = CursorPasswordLogin.LoginDeepUrl(uuid, verifier);
        if (url.Length == 0)
        {
            _status.Text = "无法打开登录窗口";
            return;
        }
        if (string.IsNullOrWhiteSpace(_loginProfileId)) _loginProfileId = Guid.NewGuid().ToString("D");
        _status.Text = $"在弹窗里登录「{label}」，完成后会自动更新这个账号";
        _ = OpenIsolatedLogin(url, uuid, verifier, targetId);
    }

    void ReloginDoubao()
    {
        var acc = DoubaoTarget();
        if (acc is null)
        {
            MessageBox.Show(this, "还没有豆包账号，请先登录。", "豆包账号");
            return;
        }
        LoginDoubao(acc.Id);
    }

    void DeleteDoubaoAccount()
    {
        var acc = DoubaoTarget();
        if (acc is null || !acc.IsDoubao)
        {
            MessageBox.Show(this, "列表里没有可删除的豆包账号。请先选中要删除的豆包行。", "删除豆包账号");
            return;
        }
        var name = string.IsNullOrWhiteSpace(acc.Label) ? "豆包账号（登录已失效）" : acc.DisplayLabel;
        var confirm = string.Join(Environment.NewLine,
            $"确定删除豆包账号「{name}」？",
            "",
            $"账号：{acc.Id}",
            "删除后本机保存的 Cookie 一并清除，之后仍可用「登录豆包账号」重新添加。");
        if (MessageBox.Show(this, confirm, "删除豆包账号", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        if (!_cfg.RemoveAccount(acc.Id, AccountProvider.Doubao))
        {
            MessageBox.Show(this, "删除失败：目标不是豆包账号，未做任何修改。", "删除豆包账号");
            return;
        }
        if (_selectedId == acc.Id) _selectedId = "";
        LoadFrom(_cfg);
        _pageStatus.Text = $"已删除豆包账号「{name}」";
        NotifySaved();
    }

    void UpdateDoubaoTargetUi()
    {
        var acc = _cfg.ActiveDoubaoAccount;
        var stale = acc is not null && (string.IsNullOrWhiteSpace(acc.Token) || !string.IsNullOrEmpty(acc.LastError));
        _doubaoState.Text = acc is null ? "未登录" : stale ? "登录已失效" : "已连接";
        _doubaoState.ForeColor = acc is null
            ? UiChrome.SecondaryText()
            : stale ? UiChrome.ColorOf(UiChrome.Tone.Danger) : UiChrome.GoodText();
        // 只有一句固定说明；当前用哪个豆包账号由上面的「已连接」和账号行体现，不再重复。
        var next = acc is null ? null : _doubaoNextFetch?.Invoke();
        _doubaoHint.Text = next is { } at
            ? DoubaoHintText + " · 下次 " + at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)
            : DoubaoHintText;
        _doubaoDelete.Enabled = _cfg.DoubaoAccounts.Count > 0;
    }

    void UpdateAccountMeta()
    {
        var total = _cfg.Accounts.Count;
        var active = (_cfg.ActiveAccount is null ? 0 : 1) + (_cfg.ActiveDoubaoAccount is null ? 0 : 1);
        var latest = _cfg.Accounts
            .Select(a => (a.UpdatedAt ?? "").Trim())
            .Where(s => s.Length > 0)
            .DefaultIfEmpty("")
            .Max(StringComparer.Ordinal) ?? "";
        var sync = latest.Length == 0 ? "尚未检查" : "已同步 " + AccountSync.FormatLocal(latest, "MM-dd HH:mm");
        _accountMeta.Text = $"{total} 个 · {active} 个使用中 · {sync}";
    }

    void UpdateAccountButtons()
    {
        var hasAccount = _cfg.ActiveAccount is not null;
        _accountCheck.Enabled = _cfg.CursorAccounts.Count > 0;
        _kind.Enabled = hasAccount;
        _channel.Enabled = hasAccount;
        _actualCny.Enabled = hasAccount;
        _startAt.Enabled = hasAccount;
        _days.Enabled = hasAccount;
        _hours.Enabled = hasAccount;
        // 没有豆包账号时，粘贴/重登/删除都是空操作，别让它们看起来可点。
        var hasDoubao = _cfg.DoubaoAccounts.Count > 0;
        _doubaoPaste.Enabled = hasDoubao;
        _doubaoRelogin.Enabled = hasDoubao;
        _doubaoDelete.Enabled = hasDoubao;
    }

    void ApplyAccountMetrics()
    {
        var inner = ContentInnerWidth();
        _accountCard.MinimumSize = new Size(inner, 0);
        _doubaoCard.MinimumSize = new Size(inner, 0);
        _accountEditor.PerformLayout();
        _accountCard.PerformLayout();
        _accountCard.Invalidate();
    }

    AccountRowModel RowModel(Account a, Account? selected)
    {
        var active = a.IsDoubao ? a.Id == _cfg.ActiveDoubaoAccountId : a.Id == _cfg.ActiveAccountId;
        var failed = !string.IsNullOrEmpty(a.LastError);
        var (status, tone) = a.AuthFailed
            ? ("Token 失效", RowTone.Danger)
            : active ? ("使用中", RowTone.Accent) : failed ? ("异常", RowTone.Danger) : ("待用", RowTone.Muted);
        var kind = a.IsDoubao ? "豆包" : a.IsTemporary ? "临时" : "长期";
        var percent = a.LastRemaining is { } remaining
            ? (int?)Math.Clamp((int)Math.Round(remaining), 0, 100)
            : null;
        var plan = a.IsDoubao ? "" : StatusText.FormatAccountPlan(a);
        if (plan == "—") plan = "";
        var stamp = StatusText.FormatAccountCheckTime(a);
        var tray = !a.IsDoubao && _cfg.TrayAccountId.Length > 0 && a.Id == _cfg.TrayAccountId;
        return new AccountRowModel(a, plan, stamp, kind, percent, active,
            a.Id == selected?.Id, a.Id == selected?.Id && _expanded, tray, status, tone);
    }

    string _rowSignature = "";

    void FillAccountRows()
    {
        // 整轮刷新（换账号、展开/收起、回填状态）期间挂起布局与重绘，结束后一次性重排，
        // 避免逐行/逐控件先以过渡位置、过渡宽度绘制一帧再归位，切换时出现错位框与闪烁卡顿。
        _accountCard.SuspendLayout();
        _accountEditor.SuspendLayout();
        try
        {
            // 刷新时保留用户选中的行，避免视线和选中行被「当前 Gork Build 账号」抢走。
            if (_selectedId.Length > 0 && !_cfg.Accounts.Any(a => a.Id == _selectedId))
                _selectedId = "";
            var rows = _cfg.Accounts
                .Where(a => !a.IsDoubao)
                .Concat(_cfg.DoubaoAccounts)
                .Select(a => RowModel(a, null))
                .ToList();
            // 账号列表只读展示：改名、默认账号、成本和删除都在 remain.harker.cn 操作。
            var signature = string.Join("|", rows.Select(r =>
                $"{r.Account.Id}:{r.Percent}:{r.Selected}:{r.Expanded}:{r.Tray}:{r.StatusText}"));
            if (signature != _rowSignature || _accountCard.RowCount == 0)
            {
                _rowSignature = signature;
                _accountCard.SetContent(rows, null);
            }
            UpdateAccountMeta();
            UpdateAccountButtons();
        }
        finally
        {
            _accountEditor.ResumeLayout(true);
            _accountCard.ResumeLayout(true);
        }
    }

    void LoadFrom(AppConfig cfg)
    {
        _loading = true;
        try
        {
            _cfg = cfg;
            FillAccountRows();
            UpdateDoubaoTargetUi();
            _token.Text = "";
            _token.PlaceholderText = "每行一个 Token";
            _interval.Text = cfg.RefreshIntervalMinutes.ToString();
            var membership = cfg.ActiveAccount?.MembershipType ?? "";
            var plan = cfg.MonthlyPlanUsd > 0 ? cfg.MonthlyPlanUsd : UsageEvents.DefaultMonthlyPlanUsd(membership);
            _planUsd.Text = plan.ToString("0.##", CultureInfo.InvariantCulture);
            WriteActualCnyFrom(cfg.ActiveAccount);
            WriteChannelFrom(cfg.ActiveAccount);
            _cnyRate.Text = cfg.UsdCnyRate.ToString("0.##", CultureInfo.InvariantCulture);
            _thresholds.Text = string.Join(",", cfg.AlertThresholds);
            _notify.Checked = cfg.NotifyEnabled;
            _exhaust.Checked = cfg.NotifyExhaustionRisk;
            _mode.SelectedIndex = cfg.TrayDisplayMode switch { "number" => 1, "dot" => 2, _ => 0 };
            _trayAccount.Items.Clear();
            _trayAccount.Items.Add("跟随当前账号");
            foreach (var acc in cfg.CursorAccounts) _trayAccount.Items.Add(acc.DisplayLabel);
            var trayIdx = cfg.CursorAccounts.FindIndex(a => a.Id == cfg.TrayAccountId);
            _trayAccount.SelectedIndex = trayIdx >= 0 ? trayIdx + 1 : 0;
            _appearance.Value = cfg.ColorMode;
            _floatingBarEnabled.Checked = cfg.FloatingBarEnabled;
            _floatingBarSide.Value = AppConfig.NormalizeFloatingBarSide(cfg.FloatingBarSide);
            _floatingBarOpacity.Value = AppConfig.NormalizeFloatingBarOpacity(cfg.FloatingBarOpacity);
            _floatingBarMetric.Value = AppConfig.NormalizeFloatingBarMetric(cfg.FloatingBarMetric);
            _floatingBarCursorTarget.Value = AppConfig.NormalizeFloatingBarDailyTarget(cfg.FloatingBarCursorDailyTarget);
            _floatingBarDoubaoTarget.Value = AppConfig.NormalizeFloatingBarDailyTarget(cfg.FloatingBarDoubaoDailyTarget);
            UpdateFloatingBarControls();
            _doubaoCheckin.Checked = cfg.DoubaoCheckinEnabled;
            _doubaoCheckinTime.Text = AppConfig.NormalizeDoubaoCheckinTime(cfg.DoubaoCheckinTime);
            SetDoubaoCheckinStatus(DoubaoCheckinPolicy.FormatStatus(cfg));
            UpdateDoubaoCheckinControls();
            _auto.Checked = cfg.AutostartEnabled;
            _autoUpdate.Checked = cfg.AutoUpdateEnabled;
            _updateVersion.Text = AppUpdate.DisplayVersion();
            RefreshTrayPreview();
            if (string.IsNullOrWhiteSpace(_updateStatus.Text))
                _updateStatus.Text = string.IsNullOrWhiteSpace(cfg.UpdateLastError)
                    ? (string.IsNullOrWhiteSpace(cfg.UpdateLastCheckAt) ? "" : "上次检查 " + AccountSync.FormatLocal(cfg.UpdateLastCheckAt))
                    : cfg.UpdateLastError;
            _syncStorage.SelectedIndex = cfg.SyncStorage == "envelope" ? 1 : 0;
            _cloudEmail.Text = cfg.CloudEmail;
            _cloudPassword.Text = "";
            _cloudDataPassphrase.Text = "";
            _cloudDataPassphraseConfirm.Text = "";
            _cloudPassword.PlaceholderText = "至少 8 位";
            _cloudDataPassphrase.PlaceholderText = cfg.SyncSecret.Length >= AccountSync.MinimumDataPassphraseLength
                ? "本机已保存；其他设备需输入"
                : "至少 16 位随机短语";
            _cloudAccount.Text = cfg.CloudLoggedIn ? "已登录 " + cfg.CloudEmail : "未登录";
            _cloudAccount.ForeColor = cfg.CloudLoggedIn
                ? UiChrome.ColorOf(UiChrome.Tone.Text)
                : UiChrome.ColorOf(UiChrome.Tone.Secondary);
            var oldCloudFont = _cloudAccount.Font;
            _cloudAccount.Font = UiChrome.UiFont(cfg.CloudLoggedIn ? 10f : 9f, cfg.CloudLoggedIn ? FontStyle.Bold : FontStyle.Regular);
            UiChrome.DisposeOwnedFont(oldCloudFont);
            _cloudEmail.Enabled = !cfg.CloudLoggedIn;
            _cloudPassword.Enabled = !cfg.CloudLoggedIn;
            _cloudDataPassphrase.Enabled = !cfg.CloudLoggedIn;
            _cloudEmailRow.Visible = !cfg.CloudLoggedIn;
            _cloudPasswordRow.Visible = !cfg.CloudLoggedIn;
            UpdateSyncModeVisibility();
            _cloudAuth.Visible = !cfg.CloudLoggedIn;
            _cloudAuthRow.Visible = !cfg.CloudLoggedIn;
            _cloudActionsRow.Visible = cfg.CloudLoggedIn;
            _cloudActionsDivider.Visible = cfg.CloudLoggedIn;
            _cloudLogout.Visible = cfg.CloudLoggedIn;
            _syncNow.Visible = cfg.CloudLoggedIn;
            _syncStatus.Text = SyncStatusText(cfg);
            _collectorStatus.Text = _collectorStatusText?.Invoke() ?? "";
            WriteKindFrom(cfg.ActiveAccount);
            UpdateAccountButtons();
        }
        finally { _loading = false; }
    }

    /// <summary>菜单栏图标预览：和托盘同一套绘制，用展示账号最近一次的额度。</summary>
    void RefreshTrayPreview()
    {
        var acc = _cfg.DisplayAccount;
        var error = acc is not null && !string.IsNullOrEmpty(acc.LastError);
        var mode = _mode.SelectedIndex switch { 1 => "number", 2 => "dot", _ => "ring" };
        _trayPreview.Show(acc?.LastRemaining, error, mode);
    }

    void SendTestNotification()
    {
        var acc = _cfg.DisplayAccount;
        var body = acc?.LastRemaining is { } r
            ? $"当前剩余额度 {r:0}%，这是一条测试通知。"
            : "这是一条测试通知。";
        _testNotify("额度提醒（测试）", body);
        _notifyTestStatus.Text = "已发送，没收到请检查系统通知权限";
        var timer = new System.Windows.Forms.Timer { Interval = 6000 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!IsDisposed) _notifyTestStatus.Text = "";
        };
        timer.Start();
    }

    void UpdateSyncModeVisibility()
    {
        var envelope = _cfg.SyncStorage == "envelope";
        var loggedOut = !_cfg.CloudLoggedIn;
        _cloudDataPassphraseRow.Visible = loggedOut && envelope;
        _cloudDataPassphraseConfirmRow.Visible = loggedOut && envelope;
        _cloudGenerateKey.Visible = loggedOut && envelope;
    }

    public void SetDoubaoCheckinStatus(string text)
    {
        if (IsDisposed) return;
        _doubaoCheckinStatus.Text = text ?? "";
        _doubaoCheckinStatus.Parent?.PerformLayout();
    }

    void UpdateDoubaoCheckinControls()
    {
        var enabled = _doubaoCheckin.Checked;
        _doubaoCheckinTime.Enabled = enabled;
        _doubaoCheckinTime.ForeColor = enabled ? UiChrome.ColorOf(UiChrome.Tone.Text) : UiChrome.ColorOf(UiChrome.Tone.Secondary);
    }

    void UpdateFloatingBarControls()
    {
        var enabled = _floatingBarEnabled.Checked;
        var countMode = AppConfig.NormalizeFloatingBarMetric(_floatingBarMetric.Value) == "count";
        _floatingBarSide.Enabled = enabled;
        _floatingBarOpacity.Enabled = enabled;
        _floatingBarMetric.Enabled = enabled;
        _floatingBarCursorTarget.Enabled = enabled;
        _floatingBarDoubaoTarget.Enabled = enabled;
        _floatingBarTargetRow.Visible = countMode;
    }

    FlowLayoutPanel FloatingBarTargetFields()
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty,
        };
        var cursorFrame = UiChrome.Frame(_floatingBarCursorTarget);
        cursorFrame.Dock = DockStyle.None;
        cursorFrame.Width = FormTone.FieldWidthDuration;
        cursorFrame.Margin = Padding.Empty;
        var doubaoFrame = UiChrome.Frame(_floatingBarDoubaoTarget);
        doubaoFrame.Dock = DockStyle.None;
        doubaoFrame.Width = FormTone.FieldWidthDuration;
        doubaoFrame.Margin = Padding.Empty;
        row.Controls.Add(new Label
        {
            Text = "Cursor",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 7, 6, 0),
        });
        row.Controls.Add(cursorFrame);
        row.Controls.Add(new Label
        {
            Text = "豆包",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(12, 7, 6, 0),
        });
        row.Controls.Add(doubaoFrame);
        return row;
    }

    async Task ApplyStorageAsync(string mode, string previous)
    {
        try
        {
            await CloudSync.SetStorageAsync(_cfg, mode);
            if (_cfg.CloudLoggedIn)
            {
                var status = await Task.Run(() => CloudSync.Reconcile(_cfg));
                if (!IsDisposed) _syncStatus.Text = status.Message;
            }
            NotifySaved();
            if (!IsDisposed) LoadFrom(_cfg);
        }
        catch (Exception ex)
        {
            _cfg.SyncStorage = previous;
            if (!IsDisposed)
            {
                LoadFrom(_cfg);
                _syncStatus.Text = ex.Message;
            }
        }
    }

    void OnValidityEdited()
    {
        if (_loading) return;
        ReadKindInto(_cfg.ActiveAccount);
        UpdateEndLabel();
    }

    void ReadActualCnyInto(Account? acc)
    {
        if (acc is null) return;
        if (TryParseDecimal(_actualCny.Text, out var actualCny))
            _cfg.SetActualCny(acc.Id, actualCny);
    }

    void WriteActualCnyFrom(Account? acc)
    {
        var value = acc?.ActualCny ?? _cfg.ActualCny;
        _actualCny.Text = value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    void ReadChannelInto(Account? acc)
    {
        if (acc is null) return;
        var value = _channel.SelectedIndex switch { 1 => UsageEvents.ChannelSelfPay, 2 => UsageEvents.ChannelThirdParty, _ => "" };
        _cfg.SetChannel(acc.Id, value);
    }

    void WriteChannelFrom(Account? acc)
    {
        var prev = _loading;
        _loading = true;
        try
        {
            _channel.Enabled = acc is not null;
            _channel.SelectedIndex = UsageEvents.SanitizeChannel(acc?.Channel) switch
            {
                UsageEvents.ChannelSelfPay => 1,
                UsageEvents.ChannelThirdParty => 2,
                _ => 0,
            };
        }
        finally { _loading = prev; }
    }

    void ReadKindInto(Account? acc)
    {
        if (acc is null) return;
        var kind = _kind.SelectedIndex == 1 ? AccountValidity.Temporary : AccountValidity.LongTerm;
        var start = new DateTimeOffset(DateTime.SpecifyKind(_startAt.Value, DateTimeKind.Local)).ToUniversalTime();
        _cfg.UpdateAccountValidity(acc.Id, kind, AccountSync.NowIso(start), (int)_days.Value, (int)_hours.Value);
    }

    void WriteKindFrom(Account? acc)
    {
        var prev = _loading;
        _loading = true;
        try
        {
            var enabled = acc is not null;
            _kind.Enabled = enabled;
            _startAt.Enabled = enabled;
            _days.Enabled = enabled;
            _hours.Enabled = enabled;
            if (acc is null)
            {
                _kind.SelectedIndex = 0;
                _days.Value = 0;
                _hours.Value = 0;
                _startAt.Value = DateTime.Now;
            }
            else
            {
                _kind.SelectedIndex = AccountValidity.IsTemporary(acc) ? 1 : 0;
                var start = AccountSync.ParseIso(acc.TempStartAt)?.ToLocalTime().DateTime ?? DateTime.Now;
                if (start < _startAt.MinDate) start = _startAt.MinDate;
                if (start > _startAt.MaxDate) start = _startAt.MaxDate;
                _startAt.Value = start;
                _days.Value = acc.TempValidDays;
                _hours.Value = acc.TempValidHours;
            }
            UpdateTempVisibility();
            UpdateEndLabel();
        }
        finally { _loading = prev; }
    }

    void UpdateTempVisibility()
    {
        var show = _kind.SelectedIndex == 1;
        _startRow.Visible = show;
        _durationRow.Visible = show;
        _endAt.Visible = show;
        _accountEditor.SetTemporary(show);
        if (IsHandleCreated)
            BeginInvoke(WrapText);
    }

    void UpdateEndLabel()
    {
        if (_kind.SelectedIndex != 1)
        {
            _endAt.Text = "";
            return;
        }
        var start = new DateTimeOffset(DateTime.SpecifyKind(_startAt.Value, DateTimeKind.Local)).ToUniversalTime();
        var end = AccountValidity.ComputeEndIso(AccountSync.NowIso(start), (int)_days.Value, (int)_hours.Value);
        _endAt.Text = string.IsNullOrEmpty(end)
            ? "请设置有效时间（天和小时可组合）"
            : "结束时间  " + StatusText.FormatResetDate(end, includeTime: true) + "（按开始时间计算，覆盖管理端重置日）";
    }

    static string SyncStatusText(AppConfig cfg)
    {
        var decrypt = StatusText.FormatCloudDecryptNote(cfg.DecryptError, cfg.SyncSecretDecryptFailed, cfg.CloudAccessDecryptFailed);
        var text = StatusText.FormatSyncStatus(cfg.SyncLastAt, cfg.SyncLastError);
        if (decrypt.Length > 0 && text.Length > 0) return decrypt + " " + text;
        if (decrypt.Length > 0) return decrypt;
        if (text.Length > 0) return text;
        return cfg.CloudLoggedIn ? "尚未同步" : "";
    }

    static void OpenCloudWeb()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://remain.harker.cn/") { UseShellExecute = true });
        }
        catch { }
    }

    void LoginDoubao(string? existingId)
    {
        if (_importing) return;
        _importing = true;
        try
        {
            using var dlg = new DoubaoLoginForm(existingId);
            if (dlg.ShowDialog(AddOwner()) != DialogResult.OK || dlg.Cookie.Length == 0)
            {
                if (!IsDisposed) _status.Text = "豆包登录未完成";
                return;
            }
            SaveDoubaoCookie(dlg.Cookie, existingId);
        }
        finally { _importing = false; }
    }

    void PasteDoubaoCookie(string? existingId)
    {
        if (!PromptText("粘贴豆包 Cookie", "粘贴完整 Cookie（需含 sessionid 或 uid_tt）", out var raw)) return;
        var cookie = DoubaoCredentials.Normalize(raw);
        if (cookie.Length == 0) { _status.Text = "Cookie 为空"; return; }
        if (!DoubaoCredentials.LooksLoggedIn(cookie))
        {
            MessageBox.Show(this, "这段 Cookie 里没有有效登录态，请重新复制完整 Cookie。", "豆包 Cookie", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SaveDoubaoCookie(cookie, existingId);
    }

    void SaveDoubaoCookie(string cookie, string? existingId)
    {
        try
        {
            var canonicalId = DoubaoClient.ResolveCanonicalAccountId(cookie);
            var (acc, _) = _cfg.UpsertDoubaoAccount(cookie, existingId: existingId, canonicalId: canonicalId, activate: true);
            _cfg.SetActiveDoubaoAccount(acc.Id);
            NotifySaved();
            Persist(false);
            LoadFrom(_cfg);
            if (!IsDisposed) _status.Text = "已添加豆包账号，稍后自动刷新额度";
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _status.Text = "豆包账号未写入：" + ex.Message;
        }
    }

    void LoginNewAccount()
    {
        if (_importing) return;
        var uuid = Guid.NewGuid().ToString("D");
        var verifier = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var url = CursorPasswordLogin.LoginDeepUrl(uuid, verifier);
        if (url.Length == 0)
        {
            _status.Text = "无法打开登录窗口";
            return;
        }
        if (string.IsNullOrWhiteSpace(_loginProfileId)) _loginProfileId = Guid.NewGuid().ToString("D");
        _status.Text = "请在弹出的窗口里完成登录";
        _ = OpenIsolatedLogin(url, uuid, verifier);
    }

    async Task OpenIsolatedLogin(string url, string uuid, string verifier, string? targetId = null)
    {
        if (_importing) return;
        _importing = true;
        try
        {
            using var dlg = new PasswordLoginForm("", "", _loginProfileId, url, uuid, verifier);
            if (dlg.ShowDialog(AddOwner()) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.Token))
            {
                if (!IsDisposed) _status.Text = "登录未完成";
                return;
            }
            var profileId = _loginProfileId;
            _loginProfileId = "";
            LoginProfileStore.Bind("", dlg.Token, profileId);
            _importing = false;
            await StoreImportedToken(dlg.Token, targetId);
        }
        finally { _importing = false; }
    }

    async Task StoreImportedToken(string token, string? targetId = null)
    {
        if (_importing) return;
        _importing = true;
        try
        {
            // 网页登录拿到的是 type=web 会话：它只用来查额度和明细，不能顶掉写回客户端的 session token。
            var web = Token.JwtType(token) == "web" ? token : null;
            if (!string.IsNullOrEmpty(targetId))
            {
                var target = _cfg.Accounts.FirstOrDefault(a => a.Id == targetId && a.IsCursor);
                var tokenAccountId = Token.SafeAccountId(token);
                if (target is not null && tokenAccountId.Length > 0 && tokenAccountId != target.Id)
                {
                    var keep = MessageBox.Show(this,
                        $"登录的是另一个账号（{tokenAccountId}），不是「{target.DisplayLabel}」。\r\n\r\n要把它作为新账号添加吗？",
                        "重新登录", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (keep != DialogResult.Yes)
                    {
                        if (!IsDisposed) _status.Text = "已取消，账号没变";
                        return;
                    }
                    target = null;
                }
                if (target is not null)
                {
                    if (web is not null)
                    {
                        _cfg.SetWebToken(target.Id, web);
                        try
                        {
                            var fresh = await new CursorClient().FetchUsageSummary(web);
                            _cfg.ApplySnapshot(target.Id, fresh.MembershipType, fresh.RemainingPercent, "",
                                AccountSync.NowIso(), authFailed: false);
                        }
                        catch
                        {
                            // 拉不到也先把会话留下，下一轮定时刷新再试。
                        }
                        NotifySaved();
                        Persist(false);
                        if (!IsDisposed)
                        {
                            FillAccountRows();
                            _status.Text = $"已更新「{target.DisplayLabel}」的登录，额度与明细即可恢复";
                        }
                        return;
                    }
                    _cfg.UpsertAccount(token, activate: false);
                    NotifySaved();
                    Persist(false);
                    if (!IsDisposed)
                    {
                        FillAccountRows();
                        _status.Text = $"已更新「{target.DisplayLabel}」的 Token";
                    }
                    return;
                }
            }
            try
            {
                var snap = await new CursorClient().FetchUsageSummary(token);
                var (acc, _) = _cfg.UpsertAccount(token, membershipType: snap.MembershipType, remaining: snap.RemainingPercent, webToken: web, activate: true);
                _cfg.SetActiveAccount(acc.Id);
            }
            catch
            {
                var (acc, _) = _cfg.UpsertAccount(token, webToken: web, activate: true);
                _cfg.SetActiveAccount(acc.Id);
            }
            NotifySaved();
            Persist(false);
            if (!IsDisposed) _status.Text = "已添加账号";
        }
        catch
        {
            if (!IsDisposed) _status.Text = "登录成功，但没有写入账号";
        }
        finally { _importing = false; }
    }

    Task AddPastedAccounts()
    {
        if (_importing) return Task.CompletedTask;
        var items = CursorAccountPaste.Parse(_token.Text);
        var tokens = items.Where(item => item.Kind == "token").ToList();
        if (tokens.Count == 0)
        {
            _status.Text = "这里只接收 Token。要登录，请点「登录新账号」。";
            return Task.CompletedTask;
        }
        _importing = true;
        var ok = 0;
        var fail = 0;
        string? lastId = null;
        try
        {
            foreach (var item in tokens)
            {
                try
                {
                    var (acc, _) = _cfg.UpsertAccount(item.Token, activate: true);
                    lastId = acc.Id;
                    ok++;
                    NotifySaved();
                }
                catch { fail++; }
            }
            if (lastId is not null) _cfg.SetActiveAccount(lastId);
            _token.Text = "";
            Persist(false);
            if (!IsDisposed)
                _status.Text = fail == 0 ? $"已添加 {ok} 个账号" : $"成功 {ok} / 失败 {fail}";
        }
        finally { _importing = false; }
        return Task.CompletedTask;
    }

    async Task DoImport(string? prefer)
    {
        if (_importing) return;
        _importing = true;
        _status.Text = "正在导入…";
        try
        {
            var once = await _import(prefer);
            _status.Text = once.Message;
            if (!once.Ok) return;
            ApplyImport(once);
        }
        finally { _importing = false; }
    }

    void ApplyImport(ImportResult result)
    {
        _status.Text = result.Message;
        var (acc, _) = _cfg.UpsertAccount(
            result.Token,
            membershipType: result.MembershipType,
            remaining: result.RemainingPercent,
            webToken: Token.JwtType(result.Token) == "web" ? result.Token : null,
            activate: true);
        if (!string.IsNullOrEmpty(result.AuthSnapshot))
        {
            var snapshot = CursorAuth.DecodeSnapshot(result.AuthSnapshot);
            if (snapshot is not null)
            {
                acc.AuthSnapshot = CursorAuth.EncodeSnapshot(snapshot);
                acc.AuthSnapshotDecryptFailed = false;
                acc.StoredAuthSnapshot = "";
            }
        }
        if (!string.IsNullOrWhiteSpace(result.Email) && string.IsNullOrWhiteSpace(acc.Email))
            acc.Email = result.Email;
        _token.Text = "";
        Persist(false);
    }

    void CopyRuntimeFromDisk()
    {
        try
        {
            var live = ConfigStore.Load();
            foreach (var acc in _cfg.Accounts)
            {
                var src = live.Accounts.FirstOrDefault(a => a.Id == acc.Id);
                if (src is null) continue;
                acc.AlertNotifiedLevels = [.. src.AlertNotifiedLevels];
                acc.AuthErrorNotified = src.AuthErrorNotified;
                acc.ExhaustionNotified = src.ExhaustionNotified;
                acc.LowQuotaNotified = src.LowQuotaNotified;
                acc.LastRemaining = src.LastRemaining;
                acc.LastError = src.LastError;
                acc.UpdatedAt = src.UpdatedAt;
                if (string.IsNullOrEmpty(acc.MembershipType)) acc.MembershipType = src.MembershipType;
            }
            _cfg.LowQuotaNotified = live.LowQuotaNotified;
            _cfg.AuthErrorNotified = live.AuthErrorNotified;
            _cfg.AlertNotifiedLevels = [.. live.AlertNotifiedLevels];
            _cfg.ExhaustionNotified = live.ExhaustionNotified;
            _cfg.UpdateLastCheckAt = live.UpdateLastCheckAt;
            _cfg.UpdateLastError = live.UpdateLastError;
            _cfg.UpdateInstalledSha = live.UpdateInstalledSha;
            _cfg.UpdateInstalledAssetId = live.UpdateInstalledAssetId;
        }
        catch { }
    }

    public void SetUpdateStatus(string status)
    {
        if (IsDisposed) return;
        _updateStatus.Text = string.IsNullOrWhiteSpace(status) ? _updateStatus.Text : status;
    }

    async Task DoCheckUpdate()
    {
        if (_checkUpdate.Enabled == false) return;
        Persist(false);
        _checkUpdate.Enabled = false;
        _updateStatus.Text = "正在检查更新…";
        try
        {
            var status = await _checkUpdateAction(true);
            if (!IsDisposed) _updateStatus.Text = status;
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _updateStatus.Text = "检查更新失败：" + ex.Message;
        }
        finally
        {
            if (!IsDisposed) _checkUpdate.Enabled = true;
        }
    }

    void NotifySaved(bool reconcile = true)
    {
        CopyRuntimeFromDisk();
        _onSaved(_cfg, reconcile);
    }

    void Persist(bool _)
    {
        CopyRuntimeFromDisk();
        var beforeSettings = AccountSync.SnapshotSettings(_cfg);
        if (int.TryParse(_interval.Text, out var n) && n >= 1) _cfg.RefreshIntervalMinutes = n;
        _cfg.AlertThresholds = ConfigStore.ParseThresholds(_thresholds.Text);
        _cfg.NotifyEnabled = _notify.Checked;
        _cfg.NotifyExhaustionRisk = _exhaust.Checked;
        _cfg.ColorMode = _appearance.Value;
        _cfg.FloatingBarEnabled = _floatingBarEnabled.Checked;
        _cfg.FloatingBarSide = AppConfig.NormalizeFloatingBarSide(_floatingBarSide.Value);
        _cfg.FloatingBarOpacity = AppConfig.NormalizeFloatingBarOpacity(_floatingBarOpacity.Value);
        _cfg.FloatingBarMetric = AppConfig.NormalizeFloatingBarMetric(_floatingBarMetric.Value);
        _cfg.FloatingBarCursorDailyTarget = AppConfig.NormalizeFloatingBarDailyTarget((int)_floatingBarCursorTarget.Value);
        _cfg.FloatingBarDoubaoDailyTarget = AppConfig.NormalizeFloatingBarDailyTarget((int)_floatingBarDoubaoTarget.Value);
        _cfg.DoubaoCheckinEnabled = _doubaoCheckin.Checked;
        _cfg.DoubaoCheckinTime = AppConfig.NormalizeDoubaoCheckinTime(_doubaoCheckinTime.Text);
        _cfg.TrayDisplayMode = _mode.SelectedIndex switch { 1 => "number", 2 => "dot", _ => "ring" };
        var trayIdx = _trayAccount.SelectedIndex;
        _cfg.SetTrayAccount(trayIdx > 0 && trayIdx - 1 < _cfg.CursorAccounts.Count ? _cfg.CursorAccounts[trayIdx - 1].Id : "");
        _cfg.AutostartEnabled = _auto.Checked;
        _cfg.AutoUpdateEnabled = _autoUpdate.Checked;
        var added = 0;
        var failed = 0;
        foreach (var token in CursorAccountPaste.TokenValues(_token.Text))
        {
            try { _cfg.UpsertAccount(token, activate: true); added++; }
            catch { failed++; }
        }
        AccountSync.TouchChangedSettings(_cfg, beforeSettings);
        _onSaved(_cfg, true);
        LoadFrom(_cfg);
        var saved = StatusText.FormatTokenSaveResult(added, failed);
        if (saved.Length > 0) _status.Text = saved;
    }

    string ExportPassphrase()
    {
        if (!string.IsNullOrWhiteSpace(_cfg.SyncSecret)) return _cfg.SyncSecret;
        if (!string.IsNullOrWhiteSpace(_cloudDataPassphrase.Text)) return _cloudDataPassphrase.Text.Trim();
        return "";
    }

    async Task DoCloudAuth(bool register)
    {
        var email = _cloudEmail.Text.Trim();
        var password = _cloudPassword.Text.Trim();
        var dataPassphrase = _cloudDataPassphrase.Text.Trim();
        var confirmDataPassphrase = _cloudDataPassphraseConfirm.Text.Trim();
        if (email.Length == 0 || password.Length == 0)
        {
            _syncStatus.Text = "请填写邮箱和密码";
            return;
        }
        _cloudLogin.Enabled = false;
        _cloudRegister.Enabled = false;
        _syncStatus.Text = register ? "正在注册…" : "正在登录…";
        try
        {
            var serverMode = _cfg.SyncStorage != "envelope";
            if (register)
            {
                if (!serverMode)
                {
                    if (dataPassphrase.Length < AccountSync.MinimumDataPassphraseLength)
                        throw new CursorApiException("数据加密口令至少 16 位；建议使用与登录密码不同的随机短语");
                    if (dataPassphrase != confirmDataPassphrase)
                        throw new CursorApiException("两次输入的数据加密口令不一致");
                }
                await CloudSync.RegisterAsync(email, password);
                _syncStatus.Text = "验证邮件已发送。点「验证邮箱」并输入邮件中的 6 位验证码";
                return;
            }
            if (!serverMode)
            {
                if (dataPassphrase.Length == 0) dataPassphrase = _cfg.SyncSecret;
                if (dataPassphrase.Length == 0)
                    throw new CursorApiException("请输入数据加密口令；旧账号可暂用原登录密码");
            }
            var result = await CloudSync.LoginAsync(email, password);
            if (result.Storage is "server" or "envelope") _cfg.SyncStorage = result.Storage;
            var key = _cfg.SyncStorage == "server" ? "" : dataPassphrase;
            CloudSync.ApplySession(_cfg, result.Email.Length > 0 ? result.Email : email, key, result.Access, result.Refresh);
            if (!IsDisposed)
            {
                LoadFrom(_cfg);
                _syncStatus.Text = "登录成功，正在同步账号和用量…";
            }
            NotifySaved(reconcile: false);
            var status = await Task.Run(() => CloudSync.Reconcile(_cfg));
            if (IsDisposed) return;
            _syncStatus.Text = status.Message;
            NotifySaved(reconcile: false);
            LoadFrom(_cfg);
            _syncStatus.Text = status.Message;
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
        finally
        {
            if (!IsDisposed)
            {
                _cloudLogin.Enabled = true;
                _cloudRegister.Enabled = true;
            }
        }
    }

    async Task DoVerifyEmail()
    {
        var email = _cloudEmail.Text.Trim();
        var password = _cloudPassword.Text.Trim();
        var dataPassphrase = _cloudDataPassphrase.Text.Trim();
        var confirmDataPassphrase = _cloudDataPassphraseConfirm.Text.Trim();
        if (email.Length == 0 || password.Length == 0) { _syncStatus.Text = "请先填写注册邮箱和登录密码"; return; }
        var serverMode = _cfg.SyncStorage != "envelope";
        if (!serverMode)
        {
            if (dataPassphrase.Length < AccountSync.MinimumDataPassphraseLength) { _syncStatus.Text = "请先填写至少 16 位的数据加密口令"; return; }
            if (dataPassphrase != confirmDataPassphrase) { _syncStatus.Text = "两次输入的数据加密口令不一致"; return; }
        }
        if (!PromptText("验证邮箱", "输入邮件中的 6 位验证码", out var code)) return;
        try
        {
            await CloudSync.VerifyEmailAsync(email, code);
            var result = await CloudSync.LoginAsync(email, password);
            if (result.Storage is "server" or "envelope") _cfg.SyncStorage = result.Storage;
            CloudSync.ApplySession(_cfg, result.Email.Length > 0 ? result.Email : email, _cfg.SyncStorage == "server" ? "" : dataPassphrase, result.Access, result.Refresh);
            if (!IsDisposed)
            {
                LoadFrom(_cfg);
                _syncStatus.Text = "登录成功，正在同步账号和用量…";
            }
            NotifySaved(reconcile: false);
            var status = await Task.Run(() => CloudSync.Reconcile(_cfg));
            if (IsDisposed) return;
            _syncStatus.Text = status.Message;
            NotifySaved(reconcile: false);
            LoadFrom(_cfg);
            _syncStatus.Text = status.Message;
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    async Task DoResendVerification()
    {
        var email = _cloudEmail.Text.Trim();
        var password = _cloudPassword.Text.Trim();
        if (email.Length == 0 || password.Length == 0) { _syncStatus.Text = "请填写注册邮箱和登录密码"; return; }
        try
        {
            await CloudSync.ResendVerificationAsync(email, password);
            _syncStatus.Text = "如果账号尚未验证，新的验证码已发送。";
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    void GenerateDataPassphrase()
    {
        var key = AccountSync.GenerateDataPassphrase();
        _cloudDataPassphrase.Text = key;
        _cloudDataPassphraseConfirm.Text = key;
        MessageBox.Show(this,
            $"请将此数据加密口令复制并保存到密码管理器。其他设备登录和恢复云端数据都需要它。\r\n\r\n{key}",
            "已生成随机数据加密口令", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    async Task DoPasswordReset()
    {
        var email = _cloudEmail.Text.Trim();
        if (email.Length == 0) { _syncStatus.Text = "请先填写注册邮箱"; return; }
        try
        {
            await CloudSync.RequestPasswordResetAsync(email);
            if (!PromptText("重置登录密码", "输入邮件中的 6 位验证码", out var code)) return;
            if (!PromptPasswordPair("重置登录密码", "新登录密码（至少 8 位）", "确认新密码", out var next)) return;
            await CloudSync.ConfirmPasswordResetAsync(email, code, next);
            _syncStatus.Text = "登录密码已重置。请重新登录；数据加密口令保持不变。";
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    static bool PromptText(string title, string label, out string value)
    {
        value = "";
        using var dlg = PromptDialog(title);
        var box = new TextBox { Width = 260 };
        var ok = ActionButton("确定", UiButtonKind.Primary); ok.DialogResult = DialogResult.OK;
        var cancel = ActionButton("取消"); cancel.DialogResult = DialogResult.Cancel;
        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(FieldRow(label, box)); root.Controls.Add(Flow(ok, cancel));
        dlg.Controls.Add(root); dlg.AcceptButton = ok; dlg.CancelButton = cancel; UiChrome.Apply(dlg);
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        value = box.Text.Trim(); return value.Length > 0;
    }

    static bool PromptPasswordPair(string title, string label, string confirmLabel, out string value)
    {
        value = "";
        using var dlg = PromptDialog(title);
        var first = new TextBox { Width = 260, UseSystemPasswordChar = true };
        var second = new TextBox { Width = 260, UseSystemPasswordChar = true };
        var ok = ActionButton("确定", UiButtonKind.Primary); ok.DialogResult = DialogResult.OK;
        var cancel = ActionButton("取消"); cancel.DialogResult = DialogResult.Cancel;
        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(FieldRow(label, first)); root.Controls.Add(FieldRow(confirmLabel, second)); root.Controls.Add(Flow(ok, cancel));
        dlg.Controls.Add(root); dlg.AcceptButton = ok; dlg.CancelButton = cancel; UiChrome.Apply(dlg);
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        if (first.Text.Trim() != second.Text.Trim()) { MessageBox.Show("两次输入的口令不一致", title); return false; }
        value = first.Text.Trim(); return value.Length > 0;
    }

    async Task DoChangePassword()
    {
        if (!PromptPasswords("修改云同步密码", "当前密码", "新密码", "确认新密码", out var oldPass, out var newPass))
            return;
        _syncStatus.Text = "正在修改密码…";
        try
        {
            await CloudSync.ChangePasswordAsync(_cfg, oldPass, newPass);
            NotifySaved();
            LoadFrom(_cfg);
            _syncStatus.Text = _cfg.SyncStorage == "envelope"
                ? "登录密码已更新；数据加密口令未改变。请在其他设备用新登录密码登录，并输入原数据加密口令。"
                : "登录密码已更新。其他设备请用新登录密码登录。";
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    async Task DoChangeDataPassphrase()
    {
        if (!PromptPasswordPair("更改数据加密口令", "新加密口令", "确认新口令", out var next)) return;
        if (next.Length < AccountSync.MinimumDataPassphraseLength) { _syncStatus.Text = "数据加密口令至少 16 位"; return; }
        try
        {
            await CloudSync.ChangeDataPassphraseAsync(_cfg, next);
            NotifySaved();
            LoadFrom(_cfg);
            _syncStatus.Text = "数据已用新口令重封；其他设备请退出云同步后重新登录，并输入新口令。";
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    async Task DoDeleteAccount()
    {
        if (MessageBox.Show(
                this,
                "将删除云端账号和加密数据，本机账号不受影响。忘记密码也不能恢复云端数据。确定注销？",
                "注销云同步账号",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        if (!PromptPassword("确认注销", "请输入登录密码", out var password))
            return;
        _syncStatus.Text = "正在注销…";
        try
        {
            await CloudSync.DeleteAccountAsync(_cfg, password);
            NotifySaved();
            LoadFrom(_cfg);
            _syncStatus.Text = "云端账号已删除";
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    static bool PromptPassword(string title, string label, out string password)
    {
        password = "";
        using var dlg = PromptDialog(title);
        var box = new TextBox { Width = 260, UseSystemPasswordChar = true };
        var ok = ActionButton("确定", UiButtonKind.Primary);
        ok.DialogResult = DialogResult.OK;
        var cancel = ActionButton("取消");
        cancel.DialogResult = DialogResult.Cancel;
        var actions = Flow(ok, cancel);
        actions.FlowDirection = FlowDirection.RightToLeft;
        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(FieldRow(label, box));
        root.Controls.Add(actions);
        dlg.Controls.Add(root);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        UiChrome.Apply(dlg);
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        password = box.Text.Trim();
        return password.Length > 0;
    }

    static bool PromptPasswords(string title, string oldLabel, string newLabel, string confirmLabel, out string oldPass, out string newPass)
    {
        oldPass = "";
        newPass = "";
        using var dlg = PromptDialog(title);
        var oldBox = new TextBox { Width = 260, UseSystemPasswordChar = true };
        var newBox = new TextBox { Width = 260, UseSystemPasswordChar = true };
        var confirmBox = new TextBox { Width = 260, UseSystemPasswordChar = true };
        var ok = ActionButton("确定", UiButtonKind.Primary);
        ok.DialogResult = DialogResult.OK;
        var cancel = ActionButton("取消");
        cancel.DialogResult = DialogResult.Cancel;
        var actions = Flow(ok, cancel);
        actions.FlowDirection = FlowDirection.RightToLeft;
        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(FieldRow(oldLabel, oldBox));
        root.Controls.Add(FieldRow(newLabel, newBox));
        root.Controls.Add(FieldRow(confirmLabel, confirmBox));
        root.Controls.Add(actions);
        dlg.Controls.Add(root);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        UiChrome.Apply(dlg);
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        oldPass = oldBox.Text.Trim();
        newPass = newBox.Text.Trim();
        if (newPass.Length < 8)
        {
            MessageBox.Show("密码至少 8 位", title);
            return false;
        }
        if (newPass != confirmBox.Text.Trim())
        {
            MessageBox.Show("两次输入的新密码不一致", title);
            return false;
        }
        return oldPass.Length > 0;
    }

    async Task DoCloudLogout()
    {
        await CloudSync.LogoutAsync(_cfg);
        _syncStatus.Text = "已退出登录";
        NotifySaved();
        LoadFrom(_cfg);
    }

    async Task DoSync()
    {
        _syncStatus.Text = "正在同步账号和用量…";
        var status = await Task.Run(() => CloudSync.Reconcile(_cfg));
        _syncStatus.Text = status.Message;
        _status.Text = status.Message;
        NotifySaved();
        LoadFrom(_cfg);
    }

    void DoExport()
    {
        var secret = ExportPassphrase();
        using var dlg = new SaveFileDialog
        {
            Filter = "同步文件|*.sync|JSON|*.json",
            FileName = AccountSync.Filename,
            Title = "导出加密账号包",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var dest = AccountSync.ExportToFile(_cfg, dlg.FileName, secret);
            _syncStatus.Text = "已导出到 " + dest;
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    void DoImportFile()
    {
        var secret = ExportPassphrase();
        using var dlg = new OpenFileDialog
        {
            Filter = "同步文件|*.sync;*.json|所有文件|*.*",
            Title = "导入加密账号包",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            AccountSync.ImportFromFile(_cfg, dlg.FileName, secret);
            _syncStatus.Text = "已从文件合并账号";
            NotifySaved();
            LoadFrom(_cfg);
        }
        catch (Exception ex) { _syncStatus.Text = ex.Message; }
    }

    static Form PromptDialog(string title) => new()
    {
        Text = title,
        FormBorderStyle = FormBorderStyle.FixedDialog,
        StartPosition = FormStartPosition.CenterParent,
        AutoScaleMode = AutoScaleMode.Dpi,
        AutoScaleDimensions = new SizeF(96F, 96F),
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MaximizeBox = false,
        MinimizeBox = false,
        Padding = new Padding(16),
        MinimumSize = new Size(400, 0),
    };

    static bool TryParseDecimal(string text, out double value)
    {
        var cleaned = (text ?? "").Trim().Replace("，", ".");
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }



}
