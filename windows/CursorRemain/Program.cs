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
            MessageBox.Show("余量计已经在托盘运行。", "已在后台运行", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
    FloatingQuotaBarController? _bar;
    FloatingProgressForm? _progressPopup;
    CancellationTokenSource _cts = new();
    CancellationTokenSource? _delayCts;
    readonly SemaphoreSlim _reconcileGate = new(1, 1);
    bool _reconcileAgain;
    bool _refreshNow;
    long _refreshGeneration;
    int _switchInProgress;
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
        _sync.OpenReportRequested += OpenCloudWeb;
        _sync.OpenSettingsRequested += () => OpenSettings(false, false);
        UiChrome.ThemeChanged += OnSystemThemeChanged;
        _bar = new FloatingQuotaBarController();
        _bar.BarClicked += ToggleProgressPopupFromBar;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _sync.BeginInvoke(() =>
        {
            if (!_config.HasAnyAccount)
                OpenSettings(true, false);
            _ = LoopAsync(_cts.Token);
            _ = CollectorLoopAsync(_cts.Token);
            _ = UpdateLoopAsync(_cts.Token);
            _ = DoubaoCheckinLoopAsync(_cts.Token);
            if (Program.LaunchReport) OpenCloudWeb();
            if (Program.LaunchSettings) OpenSettings(false, false);
            RefreshFloatingBar();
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
        _menu.Items.Add(new ToolStripSeparator());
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
            _switcher.DropDownItems.Add(new ToolStripMenuItem("暂无 Gork Build 账号") { Enabled = false });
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
        var owner = _settings is { IsDisposed: false, Visible: true } s ? (IWin32Window)s : null;
        _ = SwitchCursorAccountAsync(accountId, owner);
    }

    /// <summary>
    /// 真实切换 Gork Build 登录态：关闭或避开运行中的客户端，整表写入目标账号快照，校验失败回滚；
    /// 只有成功后才把余量计里的「当前账号」切过去。
    /// </summary>
    async Task<CursorAccountSwitchResult> SwitchCursorAccountAsync(string accountId, IWin32Window? owner = null)
    {
        if (Interlocked.CompareExchange(ref _switchInProgress, 1, 0) != 0)
            return new CursorAccountSwitchResult(false, "正在切换 Gork Build 账号，请稍候。");
        try
        {
            var cfg = ConfigStore.Clone(_config);
            var target = cfg.CursorAccounts.FirstOrDefault(a => a.Id == accountId);
            if (target is null) return new CursorAccountSwitchResult(false, "账号不存在或已被删除。");
            var install = CursorAuth.ResolveTarget();
            if (install is null)
            {
                const string missing = "未找到 Gork Build 状态库，请先至少启动并登录过一次 Gork Build。";
                ShowSwitchBalloon(false, "未能切换 Gork Build", missing, owner);
                return new CursorAccountSwitchResult(false, missing);
            }
            if (CursorAuth.IsRunning(install))
            {
                var answer = owner is null
                    ? MessageBox.Show(CursorAuth.ConfirmCloseMessage, "切换 Gork Build 账号", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
                    : MessageBox.Show(owner, CursorAuth.ConfirmCloseMessage, "切换 Gork Build 账号", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                if (answer != DialogResult.OK)
                    return new CursorAccountSwitchResult(false, "已取消", cfg, Cancelled: true);
            }

            var outcome = await Task.Run(async () => await CursorSwitchService.SwitchAsync(
                target,
                cfg,
                closeIfRunning: true,
                relaunch: true,
                installs: [install],
                persist: saved =>
                {
                    var src = saved.CursorAccounts.FirstOrDefault(a => a.Id == accountId);
                    if (src is null) return;
                    ConfigStore.Update(live =>
                    {
                        // 切换前抓到的当前账号快照、以及目标账号兑换出的新快照都在这次保存里落盘。
                        foreach (var src in saved.CursorAccounts)
                        {
                            var dst = live.CursorAccounts.FirstOrDefault(a => a.Id == src.Id);
                            if (dst is null) continue;
                            dst.AuthSnapshot = src.AuthSnapshot;
                            dst.AuthSnapshotDecryptFailed = src.AuthSnapshotDecryptFailed;
                            dst.StoredAuthSnapshot = src.StoredAuthSnapshot;
                            dst.Token = src.Token;
                            dst.TokenDecryptFailed = src.TokenDecryptFailed;
                            dst.StoredToken = src.StoredToken;
                            dst.WebToken = src.WebToken;
                            if (src.Id == accountId)
                            {
                                dst.Email = src.Email;
                                dst.AuthFailed = src.AuthFailed;
                                dst.LastError = src.LastError;
                            }
                        }
                        live.SyncLegacyFields();
                    });
                }));

            var updated = ConfigStore.Update(live =>
            {
                if (!string.IsNullOrEmpty(outcome.PreviousSnapshot))
                {
                    var previous = CursorAuth.DecodeSnapshot(outcome.PreviousSnapshot);
                    if (previous is not null) CursorAuth.SyncSnapshotToConfig(live, previous, install.StateDb);
                }
                if (outcome.Ok)
                {
                    if (!string.IsNullOrEmpty(outcome.FinalSnapshot))
                    {
                        var final = CursorAuth.DecodeSnapshot(outcome.FinalSnapshot);
                        if (final is not null) CursorAuth.SyncSnapshotToConfig(live, final, install.StateDb);
                    }
                    var dst = live.CursorAccounts.FirstOrDefault(a => a.Id == accountId);
                    if (dst is not null)
                    {
                        if (live.ActiveAccountId != accountId) AccountSync.TouchActiveAccount(live);
                        live.ActiveAccountId = accountId;
                        live.SessionActiveAccountId = accountId;
                        live.SyncLegacyFields();
                    }
                }
            });

            OnUi(() =>
            {
                _config = updated;
                if (outcome.Ok)
                {
                    var display = updated.DisplayAccount;
                    _usage = display?.LastRemaining is { } remaining
                        ? new UsageSnapshot { RemainingPercent = remaining, MembershipType = display.MembershipType }
                        : null;
                    _error = null;
                    _updated = display?.UsageUpdatedAt;
                }
                ApplyConfig(updated, refresh: outcome.Ok, reconcile: false);
            });
            ShowSwitchBalloon(outcome.Ok, outcome.Ok ? "已切换到 Gork Build" : "未能切换 Gork Build", outcome.Message, owner);
            return new CursorAccountSwitchResult(outcome.Ok, outcome.Message, updated, outcome.Cancelled);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            var message = "切换失败：" + ex.Message;
            ShowSwitchBalloon(false, "未能切换 Gork Build", message, owner);
            return new CursorAccountSwitchResult(false, message);
        }
        finally { Interlocked.Exchange(ref _switchInProgress, 0); }
    }

    void ShowSwitchBalloon(bool ok, string title, string message, IWin32Window? owner)
    {
        if (owner is not null) return;
        OnUi(() =>
        {
            try { _icon.ShowBalloonTip(ok ? 3500 : 5000, title, message, ok ? ToolTipIcon.Info : ToolTipIcon.Warning); }
            catch { }
        });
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
            var hist = CloudUsageCache.RecentHistory(7, _config.DisplayAccount?.Id, maxPoints: 500);
            _flyout.Render(_usage, _error, _updated, _config, hist, UsageHistory.DailyAvgBurn(hist),
                CurrentDoubaoUsage, CurrentDoubaoError, CurrentDoubaoUpdated);
        }
        RefreshFloatingBar();
    }

    void RefreshFloatingBar()
    {
        try
        {
            var flyoutVisible = _flyout is { Visible: true, IsDisposed: false };
            _bar?.Refresh(_config, _usage, _error, CurrentDoubaoUsage, CurrentDoubaoError, flyoutVisible);
            if (!_config.FloatingBarEnabled || flyoutVisible)
            {
                _progressPopup?.Hide();
                return;
            }
            if (_progressPopup is { Visible: true, IsDisposed: false } popup)
            {
                popup.Render(_bar?.CurrentSnapshot ?? FloatingBarSnapshot.Build(_config, _usage, CurrentDoubaoUsage));
                var bounds = _bar?.CurrentBounds ?? Rectangle.Empty;
                if (!bounds.IsEmpty)
                    popup.Reposition(bounds, (_bar?.CurrentSide ?? FloatingQuotaBarSide.Right) == FloatingQuotaBarSide.Right);
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    FlyoutForm EnsureFlyout()
    {
        if (_flyout is { IsDisposed: true }) _flyout = null;
        if (_flyout is not null) return _flyout;
        var form = new FlyoutForm(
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
            OpenCloudWeb,
            ReloginDoubao);
        form.VisibleChanged += (_, _) =>
        {
            if (form.IsDisposed) return;
            if (form.Visible)
            {
                _bar?.Hide();
                _progressPopup?.Hide();
            }
            else RefreshFloatingBar();
        };
        form.FormClosed += (_, _) => RefreshFloatingBar();
        _flyout = form;
        return form;
    }

    void ShowFlyout(Point? anchor = null)
    {
        OnUi(() =>
        {
            try
            {
                var form = EnsureFlyout();
                var hist = CloudUsageCache.RecentHistory(7, _config.DisplayAccount?.Id, maxPoints: 500);
                form.Render(_usage, _error, _updated, _config, hist, UsageHistory.DailyAvgBurn(hist),
                    CurrentDoubaoUsage, CurrentDoubaoError, CurrentDoubaoUpdated);
                form.PopupNear(anchor ?? Cursor.Position);
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    FloatingProgressForm EnsureProgressPopup()
    {
        if (_progressPopup is { IsDisposed: true }) _progressPopup = null;
        if (_progressPopup is not null) return _progressPopup;
        var form = new FloatingProgressForm();
        _progressPopup = form;
        return form;
    }

    void ToggleProgressPopupFromBar(FloatingQuotaBarSide side)
    {
        OnUi(() =>
        {
            try
            {
                if (_progressPopup is { Visible: true, IsDisposed: false } open)
                {
                    open.Hide();
                    return;
                }
                var barBounds = _bar?.CurrentBounds ?? Rectangle.Empty;
                if (barBounds.IsEmpty) return;
                var form = EnsureProgressPopup();
                var snapshot = _bar?.CurrentSnapshot
                    ?? FloatingBarSnapshot.Build(_config, _usage, CurrentDoubaoUsage);
                form.Render(snapshot);
                form.ShowBeside(barBounds, side == FloatingQuotaBarSide.Right);
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        });
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        OnUi(() =>
        {
            _iconKey = null;
            _bar?.RefreshChrome();
            _progressPopup?.RefreshChrome();
            UpdateUi();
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
                var canonicalId = DoubaoClient.ResolveCanonicalAccountId(dlg.Cookie);
                _config.UpsertDoubaoAccount(dlg.Cookie, existingId: account.Id, canonicalId: canonicalId, activate: true);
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

    void OpenCloudWeb()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://remain.harker.cn/") { UseShellExecute = true }); } catch { }
    }

    void OpenDoubaoSubscription()
    {
        var url = DoubaoClient.SubscriptionUrl;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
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
                }, DoubaoNextFetchAt, () => CollectorStatusText, (accountId, owner) => SwitchCursorAccountAsync(accountId, owner),
                () => RunDoubaoCheckinAsync(manual: true));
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
            _flyout?.RefreshChrome();
            _bar?.RefreshChrome();
            _progressPopup?.RefreshChrome();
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
                if (status.Ok)
                {
                    try { await CloudSync.FetchTodayCountsAsync(captured, _cts.Token); }
                    catch (Exception ex) { CrashLog.Write(ex); }
                    OnUi(() =>
                    {
                        UpdateUi();
                        _settings?.RefreshCollectorUi();
                    });
                }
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
                else if (manual && _settings is not { IsDisposed: false, Visible: true }
                    && !status.Contains("即将重启", StringComparison.Ordinal)
                    && !status.Equals("已取消更新", StringComparison.Ordinal))
                {
                    // 托盘菜单点「检查更新…」时设置窗通常没开；Windows 11 经常不显示气泡通知，
                    // 必须弹模态对话框，用户才知道检查已经完成（以及当前版本/失败原因）。
                    var text = status.Contains("已是最新", StringComparison.Ordinal)
                        ? $"{status}\n当前版本：{AppUpdate.DisplayVersion()}"
                        : status;
                    var warning = status.StartsWith("检查更新失败", StringComparison.Ordinal)
                        || status.Contains("上次更新没有替换成功", StringComparison.Ordinal)
                        || status.Contains("不一致", StringComparison.Ordinal)
                        || status.Contains("无法启动安装", StringComparison.Ordinal);
                    MessageBox.Show(_sync, text, "检查更新", MessageBoxButtons.OK,
                        warning ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                }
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
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _cts.Cancel();
        if (_config.CloudLoggedIn)
        {
            try { Task.Run(() => CloudSync.ReleaseCollectorAsync(_config)).Wait(1500); }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        try { _delayCts?.Cancel(); } catch (ObjectDisposedException) { }
        _delayCts?.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _bar?.Dispose();
        _progressPopup?.Dispose();
        _flyout?.Dispose();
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
