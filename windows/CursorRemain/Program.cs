using System.Runtime.InteropServices;
using CursorTokenCore;

namespace CursorRemain;

static class Program
{
    internal static bool LaunchReport;
    internal static bool LaunchSettings;

    [STAThread]
    static void Main(string[] args)
    {
        LaunchReport = args.Any(a => string.Equals(a, "--report", StringComparison.OrdinalIgnoreCase));
        LaunchSettings = args.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase));
        ApplicationConfiguration.Initialize();
        UiChrome.Install();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashLog.Write(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) CrashLog.Write(ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write(e.Exception);
            e.SetObserved();
        };

        using var mutex = new Mutex(true, @"Local\CursorRemain_SingleInstance_v2", out var created);
        if (!created)
        {
            if (LaunchReport && TrayIpc.RequestOpenReport()) return;
            if (LaunchSettings && TrayIpc.RequestOpenSettings()) return;
            MessageBox.Show("余量已经在托盘运行。", "已在后台运行", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Application.Run(new TrayContext());
    }
}

static class TrayIpc
{
    public const string HiddenTitle = "CursorRemain.HiddenSync";
    public const int WmOpenReport = 0x8001;
    public const int WmOpenSettings = 0x8002;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static bool RequestOpenReport()
    {
        var hwnd = FindWindow(null, HiddenTitle);
        return hwnd != IntPtr.Zero && PostMessage(hwnd, WmOpenReport, IntPtr.Zero, IntPtr.Zero);
    }

    public static bool RequestOpenSettings()
    {
        var hwnd = FindWindow(null, HiddenTitle);
        return hwnd != IntPtr.Zero && PostMessage(hwnd, WmOpenSettings, IntPtr.Zero, IntPtr.Zero);
    }
}

static class AppWindow
{
    static Icon? _cached;

    public static Icon? CreateIcon()
    {
        if (_cached is not null) return _cached;
        _cached = LoadFromResource() ?? LoadFromExe();
        return _cached;
    }

    /// 从随包的 app_icon.ico 里挑一个跟当前 DPI 匹配的尺寸。
    static Icon? LoadFromResource()
    {
        try
        {
            using var stream = typeof(AppWindow).Assembly.GetManifestResourceStream("CursorRemain.app_icon.ico");
            if (stream is null) return null;
            using var baseIcon = new Icon(stream);
            var size = SystemInformation.SmallIconSize;
            if (size.Width <= 0) return (Icon)baseIcon.Clone();
            return new Icon(baseIcon, size);
        }
        catch
        {
            return null;
        }
    }

    static Icon? LoadFromExe()
    {
        try
        {
            var path = Environment.ProcessPath ?? Application.ExecutablePath;
            if (string.IsNullOrEmpty(path)) return null;
            return Icon.ExtractAssociatedIcon(path);
        }
        catch
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// 把窗体图标再下发一次。首次显示时资源管理器可能只拿到占位图，重新下发后它才会用真实图标。
    /// 图标缓存在静态字段里，句柄不会被 GC 回收。
    /// </summary>
    public static void ReapplyIcon(IntPtr hwnd)
    {
        var icon = CreateIcon();
        if (icon is null || hwnd == IntPtr.Zero) return;
        const int WmSetIcon = 0x0080;
        SendMessage(hwnd, WmSetIcon, (IntPtr)1 /* ICON_SMALL */, icon.Handle);
        SendMessage(hwnd, WmSetIcon, (IntPtr)0 /* ICON_BIG */, icon.Handle);
    }
}

/// <summary>
/// 让资源管理器重建某个窗口的任务栏按钮。窗口首次显示时按钮可能先于窗体图标建好，
/// 表现为任务栏留出一个空槽、没有图标，重建一次就正常了。
/// </summary>
static class TaskbarButton
{
    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
    }

    public static void Refresh(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"));
            if (type is null) return;
            var list = (ITaskbarList)Activator.CreateInstance(type)!;
            try
            {
                list.HrInit();
                list.DeleteTab(hwnd);
                list.AddTab(hwnd);
            }
            finally
            {
                Marshal.ReleaseComObject(list);
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }
}

sealed class HiddenSyncForm : Form
{
    public HiddenSyncForm()
    {
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Size = new Size(1, 1);
        Opacity = 0;
        ShowIcon = false;
        Text = TrayIpc.HiddenTitle;
    }

    public event Action? OpenReportRequested;
    public event Action? OpenSettingsRequested;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TrayIpc.WmOpenReport)
        {
            OpenReportRequested?.Invoke();
            return;
        }
        if (m.Msg == TrayIpc.WmOpenSettings)
        {
            OpenSettingsRequested?.Invoke();
            return;
        }
        base.WndProc(ref m);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WsExToolwindow = 0x00000080;
            const int WsExNoActivate = 0x08000000;
            var cp = base.CreateParams;
            cp.ExStyle |= WsExToolwindow | WsExNoActivate;
            return cp;
        }
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!IsHandleCreated) CreateHandle();
        base.SetVisibleCore(false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }
}

sealed partial class TrayContext : ApplicationContext
{
    readonly HiddenSyncForm _sync;
    readonly NotifyIcon _icon;
    readonly ContextMenuStrip _menu;
    readonly ToolStripMenuItem _dashboardItem;
    readonly ToolStripMenuItem _switcher;
    readonly ToolStripMenuItem _doubaoItem = new("打开豆包订阅…");
    readonly CursorClient _client = new();
    AppConfig _config;
    UsageSnapshot? _usage;
    string? _error;
    string? _updated;
    SettingsForm? _settings;
    FlyoutForm? _flyout;
    ReportForm? _report;
    CompareForm? _compare;
    CancellationTokenSource _cts = new();
    CancellationTokenSource? _delayCts;
    readonly SemaphoreSlim _reconcileGate = new(1, 1);
    bool _reconcileAgain;
    bool _refreshNow;
    long _refreshGeneration;
    (int? Remaining, bool Error, string Mode, int Size)? _iconKey;
    string _lastCloudNotify = "";
    string _appliedColor = "";
    bool _appliedLight;
    bool _appliedTheme;

    public TrayContext()
    {
        _config = ConfigStore.Load();
        AppUpdater.ConfirmPending(_config);
        _menu = new ContextMenuStrip();
        _dashboardItem = new ToolStripMenuItem();
        _switcher = new ToolStripMenuItem("切换账号");
        ApplyTheme();
        if (_config.SyncEnabled)
            _ = TryReconcileAsync(save: true);
        Autostart.Apply(_config.AutostartEnabled);
        _sync = new HiddenSyncForm();
        _ = _sync.Handle;
        BuildMenu();
        _icon = new NotifyIcon
        {
            Visible = true,
            Text = AppPaths.DisplayName,
            Icon = IconRenderer.Make(null, false, _config.TrayDisplayMode),
            ContextMenuStrip = _menu,
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowFlyout(Cursor.Position);
        };
        _sync.DpiChanged += (_, _) =>
        {
            _iconKey = null;
            UpdateUi();
        };
        _sync.OpenReportRequested += OpenReport;
        _sync.OpenSettingsRequested += () => OpenSettings(false, false);
        UiChrome.ThemeChanged += OnSystemThemeChanged;
        _sync.BeginInvoke(() =>
        {
            if (!_config.HasAnyAccount)
                OpenSettings(true, false);
            Task.Run(() => UsageHistory.PruneAll());
            _ = LoopAsync(_cts.Token);
            _ = UpdateLoopAsync(_cts.Token);
            if (Program.LaunchReport) OpenReport();
            if (Program.LaunchSettings) OpenSettings(false, false);
        });
    }

    void OnUi(Action action)
    {
        if (_sync.IsDisposed) return;
        if (_sync.InvokeRequired)
        {
            try { _sync.BeginInvoke(action); } catch (ObjectDisposedException) { }
            return;
        }
        action();
    }

    void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add("显示状态", null, (_, _) => ShowFlyout(Cursor.Position));
        _menu.Items.Add("立即刷新", null, (_, _) => RequestRefresh());
        _dashboardItem.Text = UsageParser.DashboardMenuLabel(_usage);
        _dashboardItem.Click -= DashboardClick;
        _dashboardItem.Click += DashboardClick;
        _menu.Items.Add(_dashboardItem);
        _menu.Items.Add("用量报表…", null, (_, _) => OpenReport());
        _menu.Items.Add("账号对比…", null, (_, _) => OpenCompare());
        _menu.Items.Add(_switcher);
        _doubaoItem.Click -= DoubaoClick;
        _doubaoItem.Click += DoubaoClick;
        _menu.Items.Add(_doubaoItem);
        _menu.Items.Add("让 Cursor 使用此账号…", null, (_, _) => LoginToCursor());
        _menu.Items.Add("添加账号…", null, (_, _) => OpenSettings(true, false));
        _menu.Items.Add("设置…", null, (_, _) => OpenSettings(false, false));
        _menu.Items.Add("检查更新…", null, (_, _) => _ = CheckUpdateAsync(true));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => Exit());
        _menu.Opening -= MenuOpening;
        _menu.Opening += MenuOpening;
        UiChrome.StyleMenu(_menu);
        RefreshAccountMenu();
        RefreshDoubaoItem();
    }

    void DoubaoClick(object? sender, EventArgs e) => OpenDoubaoSubscription();

    /// <summary>和 macOS 一致：没有豆包账号就不占菜单一项，有的话把账号名写进标题。</summary>
    void RefreshDoubaoItem()
    {
        var acc = _config.ActiveDoubaoAccount;
        _doubaoItem.Visible = acc is not null;
        _doubaoItem.Text = acc is null ? "打开豆包订阅…" : $"打开豆包订阅（{acc.DisplayLabel}）…";
    }

    /// <summary>豆包额度下次允许拉取的时间；设置页显示「下次刷新」用。</summary>
    DateTimeOffset? DoubaoNextFetchAt()
    {
        if (_config.ActiveDoubaoAccount is not { } acc) return null;
        return _doubaoNextFetch.TryGetValue(acc.Id, out var at) ? at : null;
    }

    void DashboardClick(object? sender, EventArgs e) => OpenDashboard();

    void MenuOpening(object? sender, EventArgs e)
    {
        if (_sync.IsHandleCreated) SetForegroundWindow(_sync.Handle);
        RefreshDoubaoItem();
    }

    void RefreshAccountMenu()
    {
        if (_switcher.DropDown.Visible) return;
        _switcher.DropDownItems.Clear();
        if (_config.CursorAccounts.Count == 0)
            _switcher.DropDownItems.Add(new ToolStripMenuItem("暂无 Cursor 账号") { Enabled = false });
        else
        {
            foreach (var acc in _config.CursorAccounts)
            {
                var live = acc.Id == _config.DisplayAccount?.Id ? _usage?.RemainingPercent : null;
                var title = StatusText.FormatAccountMenuTitle(acc.DisplayLabel, live ?? acc.LastRemaining);
                var item = new ToolStripMenuItem(title) { Checked = acc.Id == _config.ActiveAccountId, Tag = acc.Id };
                item.Click += (_, _) =>
                {
                    if (item.Tag is string id && id != _config.ActiveAccountId)
                    {
                        SwitchAccount(id);
                    }
                };
                _switcher.DropDownItems.Add(item);
            }
        }
    }

    void SwitchAccount(string accountId)
    {
        if (!_config.SetActiveAccount(accountId)) return;
        // 展示账号跟着走时（没手动指定托盘账号），换当前账号就等于换展示账号，
        // 立刻用它的缓存额度铺一遍，别让圆环停在旧账号的数字上。
        var acc = _config.DisplayAccount;
        _usage = acc?.LastRemaining is { } r ? new UsageSnapshot { RemainingPercent = r, MembershipType = acc.MembershipType } : null;
        _error = null;
        _updated = acc?.UsageUpdatedAt;
        ApplyConfig(_config, refresh: true);
    }

    void RequestRefresh()
    {
        Interlocked.Increment(ref _refreshGeneration);
        _refreshNow = true;
        try { _delayCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    void UpdateUi()
    {
        OnUi(() =>
        {
            try { UpdateUiCore(); }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    void UpdateUiCore()
    {
        // 圆环、悬浮窗主卡、提示文字统一用「展示账号」的那一份实时快照（_usage 由 TrayRefresh
        // 按展示账号回填），这样托盘和弹窗不会各显示一个账号的数字。
        var error = _error is not null && !_error.StartsWith("未配置");
        var remaining = error ? (double?)null : _usage?.RemainingPercent;
        var mode = _config.TrayDisplayMode;
        var bucket = remaining is null ? (int?)null : (int)Math.Round(remaining.Value);
        var size = IconRenderer.PixelSize();
        var iconKey = (bucket, error, mode, size);
        if (_iconKey != iconKey)
        {
            _iconKey = iconKey;
            var old = _icon.Icon;
            _icon.Icon = IconRenderer.Make(remaining, error, mode, size);
            old?.Dispose();
        }
        var label = _config.DisplayAccount?.DisplayLabel ?? "";
        var tip = error ? (_error ?? "异常")
            : remaining is { } r ? (string.IsNullOrEmpty(label) ? $"{r:0}%" : $"{label} · {r:0}%")
            : AppPaths.DisplayName;
        if (tip.Length > 63) tip = tip[..63];
        _icon.Text = tip;
        _dashboardItem.Text = UsageParser.DashboardMenuLabel(_usage);
        if (!_menu.Visible) RefreshAccountMenu();
        if (_flyout is { Visible: true, IsDisposed: false })
        {
            var hist = UsageHistory.LoadRecent(7, _config.DisplayAccount?.Id, maxPoints: 500);
            _flyout.Render(_usage, _error, _updated, _config, hist, UsageHistory.DailyAvgBurn(hist),
                CurrentDoubaoUsage, CurrentDoubaoError, CurrentDoubaoUpdated);
        }
    }

    void ShowFlyout(Point? anchor = null)
    {
        OnUi(() =>
        {
            try
            {
                if (_flyout is { IsDisposed: true }) _flyout = null;
                _flyout ??= new FlyoutForm(
                    () =>
                    {
                        try { _icon.ShowBalloonTip(1, " ", " ", ToolTipIcon.None); } catch { }
                    },
                    RequestRefresh,
                    OpenDashboard,
                    () => OpenSettings(false, false),
                    () =>
                    {
                        try
                        {
                            var text = StatusText.FormatSummary(_usage, _error, _updated, _config.DisplayAccount?.DisplayLabel);
                            Clipboard.SetText(text);
                        }
                        catch { }
                    },
                    OpenReport,
                    OpenCompare,
                    ReloginDoubao);
                var hist = UsageHistory.LoadRecent(7, _config.DisplayAccount?.Id, maxPoints: 500);
                _flyout.Render(_usage, _error, _updated, _config, hist, UsageHistory.DailyAvgBurn(hist),
                    CurrentDoubaoUsage, CurrentDoubaoError, CurrentDoubaoUpdated);
                _flyout.PopupNear(anchor ?? Cursor.Position);
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    /// <summary>浮窗「登录豆包」：直接开按账号隔离的 WebView2 登录窗，成功后原地换 Cookie 并刷新。</summary>
    void ReloginDoubao()
    {
        OnUi(() =>
        {
            try
            {
                var account = _config.ActiveDoubaoAccount;
                if (account is null) { OpenSettings(false, false); return; }
                using var dlg = new DoubaoLoginForm(account.Id);
                if (dlg.ShowDialog() != DialogResult.OK || dlg.Cookie.Length == 0) return;
                _config.UpsertDoubaoAccount(dlg.Cookie, existingId: account.Id, activate: true);
                ApplyConfig(_config, refresh: true);
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    void OpenDashboard()
    {
        var url = UsageParser.DashboardUrl(_usage);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    void OpenDoubaoSubscription()
    {
        var url = DoubaoClient.SubscriptionUrl;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    async void LoginToCursor()
    {
        try
        {
            var result = await CursorLoginUi.Run(_config.ActiveAccount, _settings is { IsDisposed: false } s ? s : null);
            if (result.Message == "已取消") return;
            OnUi(() => _icon.ShowBalloonTip(
                5000,
                result.Ok ? "已写入 Cursor" : "未能写入 Cursor",
                result.Message,
                result.Ok ? ToolTipIcon.Info : ToolTipIcon.Warning));
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    void OpenCompare()
    {
        OnUi(() =>
        {
            try
            {
                _flyout?.Hide();
                if (_compare is { IsDisposed: false })
                {
                    _compare.Reload();
                    _compare.Show();
                    _compare.Activate();
                    return;
                }
                _compare = new CompareForm(_client, () => new CompareForm.CompareState(
                    _config.CursorAccounts.ToList(),
                    _config.ActiveAccountId,
                    _config.MonthlyPlanUsd,
                    _config.UsdCnyRate,
                    (id, membership, start, end) =>
                    {
                        var authoritativeIds = _config.Accounts.Select(a => a.Id).ToList();
                        _config = ConfigStore.Update(live =>
                        {
                            live.ApplySnapshot(id, membershipType: membership, billingCycleStart: start, billingCycleEnd: end);
                        }, liveAccountIds: authoritativeIds);
                    }));
                _compare.FormClosed += (_, _) => _compare = null;
                _compare.Show();
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    void OpenReport()
    {
        OnUi(() =>
        {
            try
            {
                _flyout?.Hide();
                if (_report is { IsDisposed: false })
                {
                    _report.Show();
                    _report.Activate();
                    _report.RequestSync();
                    return;
                }
                _report = new ReportForm(_client, () =>
                {
                    // 报表跟着悬浮窗主卡走（就是展示账号），否则卡片上是 A 的数字、报表拉的是 B 的账单。
                    var usage = _usage;
                    var owner = _config.DisplayAccount;
                    var membership = usage?.MembershipType ?? owner?.MembershipType;
                    // 账号下拉要列全部 Cursor 账号：报表默认合并所有账号，再按需单选。
                    var accounts = _config.CursorAccounts
                        .Select(acc => new ReportForm.ReportAccount(
                            acc.Id,
                            acc.DisplayLabel,
                            acc.Id == owner?.Id ? (owner?.Token ?? _config.SessionToken) : acc.Token))
                        .ToList();
                    return new ReportForm.ReportState(
                        owner?.Token ?? _config.SessionToken,
                        owner?.Id ?? "",
                        usage,
                        usage?.IsTeamAccount == true,
                        _config.SpendSettings(usage?.MembershipType),
                        owner?.ReportStartDate ?? "",
                        owner?.ReportEndDate ?? "",
                        ReportAllocationWindow.FromAccount(owner, usage),
                        owner?.DisplayLabel ?? "",
                        usage?.IsXSubscription == true || UsageParser.IsXMembership(membership),
                        owner?.LastRemaining,
                        accounts);
                }, (id, start, end) =>
                {
                    var authoritativeIds = _config.Accounts.Select(a => a.Id).ToList();
                    _config = ConfigStore.Update(live => live.SetReportRange(id, start, end), liveAccountIds: authoritativeIds);
                });
                _report.FormClosed += (_, _) => _report = null;
                _report.Show();
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    public void OpenSettings(bool focusToken, bool startImport)
    {
        OnUi(() =>
        {
            try
            {
                _flyout?.Hide();
                if (_settings is { IsDisposed: false })
                {
                    _settings.Show();
                    _settings.Activate();
                    if (focusToken) _settings.FocusToken();
                    if (startImport) _settings.StartImport();
                    return;
                }
                _settings = new SettingsForm(_config, (cfg, reconcile) => ApplyConfig(cfg, true, reconcile), async prefer =>
                {
                    return await SessionImporter.ImportAndValidate(_client, SessionImporter.DefaultPreferBrowsers(), SessionImporter.OnlyBrowsers(prefer), _config.ExistingTokenVariants());
                }, startImport, CheckUpdateAsync, RequestRefresh, (title, body) =>
                {
                    OnUi(() =>
                    {
                        try { _icon.ShowBalloonTip(4000, title, body, ToolTipIcon.Info); } catch { }
                    });
                }, DoubaoNextFetchAt);
                _settings.FormClosed += (_, _) => _settings = null;
                _settings.Show();
                if (focusToken) _settings.FocusToken();
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    void OnSystemThemeChanged() => OnUi(ApplyTheme);

    void ApplyTheme()
    {
        var mode = _config.ColorMode is "light" or "dark" ? _config.ColorMode : "system";
        UiChrome.SetColorMode(mode);
        var light = UiChrome.UseLightTheme();
        if (_appliedTheme && _appliedColor == mode && _appliedLight == light) return;
        _appliedTheme = true;
        _appliedColor = mode;
        _appliedLight = light;
        NativeTheme.PreferAppDarkMode();
        void Paint()
        {
            UiChrome.StyleMenu(_menu);
            if (_settings is { IsDisposed: false }) _settings.RefreshChrome();
            if (_report is { IsDisposed: false }) UiChrome.Apply(_report);
            if (_compare is { IsDisposed: false }) _compare.RefreshTheme();
            _flyout?.RefreshChrome();
        }
        if (_sync is { IsDisposed: false, InvokeRequired: true }) OnUi(Paint);
        else Paint();
    }

    public void ApplyConfig(AppConfig cfg, bool refresh, bool reconcile = true)
    {
        var prevAuto = _config.AutostartEnabled;
        _config = cfg;
        ApplyTheme();
        if (prevAuto != cfg.AutostartEnabled) Autostart.Apply(cfg.AutostartEnabled);
        if (refresh) RequestRefresh();
        UpdateUi();
        if (_report is { IsDisposed: false }) _report.RequestSync();
        if (_compare is { IsDisposed: false }) _compare.Reload();
        if (reconcile)
        {
            _ = PersistAndSyncAsync(cfg);
            return;
        }
        try { ConfigStore.Save(cfg); }
        catch (Exception)
        {
            _icon.ShowBalloonTip(4000, "保存失败", "无法写入配置（文件忙碌或加密失败），请稍后再试。", ToolTipIcon.Warning);
        }
    }

    async Task PersistAndSyncAsync(AppConfig cfg)
    {
        try { await Task.Run(() => ConfigStore.Save(cfg)); }
        catch (Exception)
        {
            OnUi(() => _icon.ShowBalloonTip(4000, "保存失败", "无法写入配置（文件忙碌或加密失败），请稍后再试。", ToolTipIcon.Warning));
            return;
        }
        await TryReconcileAsync(save: true);
    }

    async Task TryReconcileAsync(bool save)
    {
        if (!_config.SyncEnabled) return;
        if (!await _reconcileGate.WaitAsync(0))
        {
            _reconcileAgain = true;
            return;
        }
        try
        {
            do
            {
                _reconcileAgain = false;
                var captured = _config;
                var startedActive = captured.ActiveAccountId;
                var prevAccountsFingerprint = string.Join("|", captured.Accounts.Select(a => $"{a.Id}:{a.Token}:{a.Label}"));
                var status = await Task.Run(() => CloudSync.Reconcile(captured));
                if ((status.Ok || status.Changed) && !ReferenceEquals(captured, _config))
                {
                    if (AccountSync.AdoptReconciled(_config, captured)) _reconcileAgain = true;
                    AccountSync.KeepLiveActiveAccount(_config, startedActive, _config.SessionActiveAccountId);
                }
                if (save || status.Changed || status.Ok || status.AuthExpired)
                {
                    try { await Task.Run(() => ConfigStore.Save(_config)); }
                    catch (Exception ex) { CrashLog.Write(ex); }
                }
                if (status.AuthExpired)
                {
                    // captured may no longer be the live instance; make sure the live config drops the dead session too.
                    if (_config.CloudLoggedIn) CloudSync.ClearSession(_config);
                    _config.SyncLastError = status.Message;
                    OnUi(() => _settings?.RefreshCloudUi());
                }
                NotifyCloudSync(status);
                var curAccountsFingerprint = string.Join("|", _config.Accounts.Select(a => $"{a.Id}:{a.Token}:{a.Label}"));
                if (status.Changed && prevAccountsFingerprint != curAccountsFingerprint)
                {
                    RequestRefresh();
                }
            } while (_reconcileAgain && _config.SyncEnabled);
        }
        catch (Exception ex) { CrashLog.Write(ex); }
        finally { _reconcileGate.Release(); }
    }

    async Task UpdateLoopAsync(CancellationToken ct)
    {
        try { await Task.Delay(AppUpdate.StartupDelay, ct); }
        catch (OperationCanceledException) { return; }
        await CheckUpdateAsync(false);
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(AppUpdate.AutoCheckInterval, ct); }
            catch (OperationCanceledException) { return; }
            await CheckUpdateAsync(false);
        }
    }

    async Task<string> CheckUpdateAsync(bool manual)
    {
        try
        {
            var status = await AppUpdater.RunAsync(
                _config,
                manual,
                manual ? ConfirmUpdate : null,
                Exit,
                onProgress: progress =>
                {
                    OnUi(() => _settings?.SetUpdateStatus(progress));
                },
                ct: _cts.Token);
            try { _config = ConfigStore.Load(); }
            catch (Exception ex) { CrashLog.Write(ex); }
            OnUi(() =>
            {
                _settings?.SetUpdateStatus(status);
                if (!manual && status.Contains("发现新版本", StringComparison.Ordinal))
                    _icon.ShowBalloonTip(5000, "自动更新", status, ToolTipIcon.Info);
                else if (manual && status.StartsWith("检查更新失败", StringComparison.Ordinal))
                    _icon.ShowBalloonTip(5000, "检查更新", status, ToolTipIcon.Warning);
                else if (manual && status.Contains("已是最新", StringComparison.Ordinal))
                    // 从托盘菜单点「检查更新…」时设置窗通常没开，没有这句就完全没有反馈。
                    _icon.ShowBalloonTip(4000, "检查更新", "已是最新版本", ToolTipIcon.Info);
            });
            return status;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return "检查更新失败：" + ex.Message;
        }
    }

    bool ConfirmUpdate(string message)
    {
        bool Ask() =>
            MessageBox.Show(
                message + "。安装后会自动重启。",
                "安装更新",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information) == DialogResult.OK;
        if (_sync.IsDisposed) return Ask();
        if (_sync.InvokeRequired)
        {
            var ok = false;
            try { _sync.Invoke(() => ok = Ask()); } catch (ObjectDisposedException) { return false; }
            return ok;
        }
        return Ask();
    }

    void Exit()
    {
        UiChrome.ThemeChanged -= OnSystemThemeChanged;
        UiChrome.StopThemeWatch();
        _cts.Cancel();
        try { _delayCts?.Cancel(); } catch (ObjectDisposedException) { }
        _delayCts?.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _flyout?.Dispose();
        _report?.Dispose();
        _compare?.Dispose();
        _settings?.Dispose();
        _sync.Dispose();
        Application.Exit();
    }

    void NotifyCloudSync(SyncStatus status)
    {
        var body = StatusText.FormatCloudSyncNotify(status.Ok, status.Message);
        if (body.Length == 0)
        {
            _lastCloudNotify = "";
            return;
        }
        if (body == _lastCloudNotify) return;
        _lastCloudNotify = body;
        OnUi(() => _icon.ShowBalloonTip(5000, "云同步失败", body, ToolTipIcon.Warning));
    }

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("psapi.dll")]
    static extern int EmptyWorkingSet(IntPtr hwProc);

    public void TrimProcessMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, false);
            GC.WaitForPendingFinalizers();
            EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
        }
        catch { }
    }
}

static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "CursorRemain";
    const string LegacyValueName = "CursorTokenTray";
    static string StartupDir => Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    public static void Apply(bool enabled)
    {
        foreach (var name in new[] { "CursorRemain", "CursorTokenTray" })
        {
            foreach (var ext in new[] { ".lnk", ".vbs", ".cmd" })
            {
                try { File.Delete(Path.Combine(StartupDir, name + ext)); } catch { }
            }
        }

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return;
            try { key.DeleteValue(LegacyValueName, false); } catch { }
            if (!enabled)
            {
                try { key.DeleteValue(ValueName, false); } catch { }
                return;
            }
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            key.SetValue(ValueName, "\"" + exe.Replace("\"", "") + "\"");
        }
        catch { }
    }
}
