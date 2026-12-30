using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using CursorTokenCore;

namespace CursorRemain;

/// <summary>
/// 3A「余量计 Remain」托盘悬浮窗（Windows）。布局、配色、字号与 macOS FlyoutView.swift 对齐：
/// 头部 + Cursor 额度卡（大数字 / 指标格 / 事实条 / 近 7 天趋势）+ 豆包额度卡 + 底部工具栏。
/// </summary>
sealed class FlyoutForm : Form
{
    // 「云白极简」1x 设计尺寸，与 macOS FlyoutLayout 保持一致。
    const float W = 420f;
    const float Pad = 16f;
    const float CornerRadius = 26f;
    const float HeaderH = 36f;
    const float HeaderGap = 10f;
    const float CardGap = 10f;
    const float CardRadius = 20f;
    const float CardPad = 14f;
    const float CardHeaderH = 28f;
    const float CardHeaderGap = 10f;
    const float DoubaoHeaderGap = 8f;
    const float CardSectionGap = 10f;
    const float CursorTrendGap = 12f;
    const float CursorHeroH = 62f;
    const float CursorFactsH = 36f;
    const float CursorTrendH = 95f;
    const float CursorErrorH = 44f;
    const float DoubaoDetailRowH = 20f;
    const float DoubaoDetailGap = 4f;
    const float DoubaoDetailPad = 5f;
    const float DoubaoBodyMinH = 82f;
    const float DoubaoErrorH = 44f;
    const float ToolbarH = 36f;
    const float ToolbarGap = 8f;
    const float ToolbarIconPx = 13f;
    const float ToolbarLabelPx = 11f;
    const float ToolbarContentGap = 5f;
    static readonly Color[] CursorBarColors = [Color.FromArgb(0x60, 0xA5, 0xFA), Color.FromArgb(0x22, 0xD3, 0xEE)];
    static readonly Color[] DoubaoBarColors = [Color.FromArgb(0xF2, 0xC4, 0x7D), Color.FromArgb(0xD7, 0x9B, 0x52)];

    readonly record struct HitTarget(string Id, Rectangle Rect);

    readonly Action _dismissBalloon, _refresh, _web, _settings, _copy, _cloud, _doubaoLogin;
    readonly System.Windows.Forms.Timer _activateTimer = new() { Interval = 220 };
    readonly System.Windows.Forms.Timer _holdTimer = new() { Interval = 180 };
    readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 160 };
    readonly List<HitTarget> _hits = [];
    readonly Dictionary<(int Key, FontStyle Style), Font> _fonts = [];

    UsageSnapshot? _usage;
    string? _error;
    string? _updated;
    string? _accountLabel;
    string? _accountMembership;
    List<HistoryPoint> _history = [];
    double? _dailyAvg;
    string? _hover;
    bool _holdOpen;
    UsageWindow[] _doubaoWindows = [];
    string? _doubaoError;
    string? _doubaoUpdated;
    string? _doubaoLabel;
    string? _doubaoMembership;
    bool _showsDoubao;
    string _trendStyle = "bars";
    float _s = 1f;
    FlyoutShadowWindow? _shadow;

    FlyoutTheme Theme => new(!UiChrome.UseLightTheme());
    bool CursorReady => _usage is not null;

    protected override bool ShowWithoutActivation => true;

    public FlyoutForm(Action dismissBalloon, Action refresh, Action web, Action settings, Action copy, Action cloud, Action doubaoLogin)
    {
        _dismissBalloon = dismissBalloon;
        _doubaoLogin = doubaoLogin;
        _refresh = refresh;
        _web = web;
        _settings = settings;
        _copy = copy;
        _cloud = cloud;
        _trendStyle = LoadTrendStyle();
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.PanelBase;

        _activateTimer.Tick += (_, _) =>
        {
            _activateTimer.Stop();
            if (IsDisposed || !Visible) { _holdOpen = false; return; }
            Activate();
            if (IsHandleCreated) SetForegroundWindow(Handle);
            _holdTimer.Stop();
            _holdTimer.Start();
        };
        _holdTimer.Tick += (_, _) => { _holdOpen = false; _holdTimer.Stop(); };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!_holdOpen && !ContainsFocus) Hide();
        };
        Deactivate += (_, _) =>
        {
            if (_holdOpen) return;
            _hideTimer.Stop();
            _hideTimer.Start();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            _holdOpen = false;
            _activateTimer.Stop();
            _holdTimer.Stop();
            _hideTimer.Stop();
            Hide();
        };
        MouseMove += (_, e) =>
        {
            var id = HitAt(e.Location);
            Cursor = id is null ? Cursors.Default : Cursors.Hand;
            if (id == _hover) return;
            _hover = id;
            Invalidate();
        };
        MouseLeave += (_, _) =>
        {
            if (_hover is null) return;
            _hover = null;
            Cursor = Cursors.Default;
            Invalidate();
        };
        MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            switch (HitAt(e.Location))
            {
                case "copy": _copy(); break;
                case "refresh": _refresh(); break;
                case "cloud": _cloud(); break;
                case "settings": _settings(); break;
                case "doubaologin": _doubaoLogin(); break;
                case "web": _web(); break;
                case "trend-bars": SetTrendStyle("bars"); break;
                case "trend-line": SetTrendStyle("line"); break;
            }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int WsExToolwindow = 0x00000080;
            var cp = base.CreateParams;
            cp.ExStyle |= WsExToolwindow;
            return cp;
        }
    }

    public void Render(UsageSnapshot? usage, string? error, string? updated, AppConfig cfg, List<HistoryPoint>? history = null,
        double? dailyAvg = null, UsageSnapshot? doubaoUsage = null, string? doubaoError = null, string? doubaoUpdated = null)
    {
        _usage = usage;
        _error = error;
        _updated = updated;
        _accountLabel = cfg.DisplayAccount?.DisplayLabel;
        _accountMembership = cfg.DisplayAccount?.MembershipType;
        if (history is not null) _history = history;
        _dailyAvg = dailyAvg;
        var doubao = cfg.ActiveDoubaoAccount;
        _showsDoubao = doubao is not null;
        _doubaoWindows = doubaoUsage?.Windows.ToArray() ?? [];
        _doubaoError = _showsDoubao ? doubaoError : null;
        _doubaoUpdated = doubaoUpdated;
        _doubaoLabel = doubao?.DisplayLabel;
        _doubaoMembership = doubao?.MembershipType;
        BackColor = Theme.PanelBase;
        if (IsHandleCreated) ApplyScaledSize();
        Invalidate();
    }

    public void PopupNear(Point anchor)
    {
        try { _dismissBalloon(); } catch { }
        _hideTimer.Stop();
        _holdOpen = true;
        _holdTimer.Stop();
        _activateTimer.Stop();
        if (!IsHandleCreated) CreateHandle();
        ApplyScaledSize();
        var screen = Screen.FromPoint(anchor).WorkingArea;
        var (x, y) = UiLayout.FitPopup(screen.Left, screen.Top, screen.Right, screen.Bottom, Width, Height, anchor.X, anchor.Y);
        Location = new Point(x, y);
        if (!Visible)
        {
            SyncShadow();
            Show();
        }
        else
        {
            SyncShadow();
            BringToFront();
        }
        _activateTimer.Start();
    }

    public void PopupBesideBar(Rectangle barBounds, bool barOnRight)
    {
        try { _dismissBalloon(); } catch { }
        _hideTimer.Stop();
        _holdOpen = true;
        _holdTimer.Stop();
        _activateTimer.Stop();
        if (!IsHandleCreated) CreateHandle();
        ApplyScaledSize();
        var screen = Screen.FromRectangle(barBounds).WorkingArea;
        var s = UiLayout.DpiScale(DeviceDpi);
        var margin = (int)Math.Round(8f * s);
        var x = barOnRight ? screen.Right - Width - margin : screen.Left + margin;
        var minY = screen.Top + margin;
        var maxY = Math.Max(minY, screen.Bottom - Height - margin);
        var y = Math.Clamp(barBounds.Top, minY, maxY);
        Location = new Point(x, y);
        if (!Visible)
        {
            SyncShadow();
            Show();
        }
        else
        {
            SyncShadow();
            BringToFront();
        }
        _activateTimer.Start();
    }

    void SyncShadow()
    {
        if (IsDisposed || !IsHandleCreated) return;
        _shadow ??= new FlyoutShadowWindow();
        _shadow.Sync(this, Theme.Dark);
    }

    public void PopupNearTray() => PopupNear(Cursor.Position);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyScaledSize();
        TryRoundCorners();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyScaledSize();
        if (Visible) SyncShadow();
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyRoundedRegion();
        if (Visible) SyncShadow();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (Visible) SyncShadow();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) SyncShadow();
        else _shadow?.Hide();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var t = Theme;
        e.Graphics.Clear(t.PanelBase);
    }

    // ---------- 尺寸 ----------

    float CursorCardHeight()
    {
        if (!CursorReady) return CardPad * 2 + CardHeaderH + CardHeaderGap + CursorErrorH;
        var inner = CardHeaderH + CardHeaderGap + CursorHeroH + CursorTrendGap + CursorTrendH;
        var facts = CursorReady ? BuildCursorFacts() : [];
        if (facts.Count > 0) inner += CardSectionGap + CursorFactsH;
        return CardPad * 2 + inner;
    }

    float DoubaoBodyHeight(int rowCount)
    {
        if (!string.IsNullOrWhiteSpace(_doubaoError)) return DoubaoErrorH;
        var others = Math.Max(0, rowCount - 1);
        if (others <= 1) return DoubaoBodyMinH;
        return Math.Max(DoubaoBodyMinH, others * DoubaoDetailRowH + (others - 1) * DoubaoDetailGap + DoubaoDetailPad * 2);
    }

    float DoubaoCardHeight()
    {
        var body = DoubaoBodyHeight(_doubaoWindows.Length);
        return CardPad * 2 + CardHeaderH + DoubaoHeaderGap + body;
    }

    float ComputeHeight()
    {
        // 2 * Pad 已包含顶部与底部内边距，这里不能再追加 Pad，否则工具栏下方会多出一截空白。
        var h = 2 * Pad + HeaderH + HeaderGap + CursorCardHeight();
        if (_showsDoubao) h += CardGap + DoubaoCardHeight();
        h += CardGap + ToolbarH;
        return h;
    }

    // ---------- 悬浮额度条共用几何 / 进度口径（与 macOS FloatingQuotaBar 对齐） ----------

    internal static bool HasCursorFacts(UsageSnapshot usage) =>
        usage.ShowsAmount
        || (usage.IsXSubscription && usage.PrepaidRemainingCents is not null)
        || usage.TotalTokens is > 0
        || (usage.IsXSubscription
            ? !string.IsNullOrWhiteSpace(usage.UsageResetAt)
            : !string.IsNullOrWhiteSpace(usage.BillingCycleEnd));

    internal static float CursorCardDesignHeight(UsageSnapshot? usage)
    {
        if (usage is null) return CardPad * 2 + CardHeaderH + CardHeaderGap + CursorErrorH;
        var inner = CardHeaderH + CardHeaderGap + CursorHeroH + CursorTrendGap + CursorTrendH;
        if (HasCursorFacts(usage)) inner += CardSectionGap + CursorFactsH;
        return CardPad * 2 + inner;
    }

    internal static float DoubaoCardDesignHeight(int rowCount, bool hasError)
    {
        var body = hasError
            ? DoubaoErrorH
            : Math.Max(DoubaoBodyMinH, Math.Max(0, rowCount - 1) <= 1
                ? DoubaoBodyMinH
                : Math.Max(0, rowCount - 1) * DoubaoDetailRowH + (Math.Max(0, rowCount - 1) - 1) * DoubaoDetailGap + DoubaoDetailPad * 2);
        return CardPad * 2 + CardHeaderH + DoubaoHeaderGap + body;
    }

    internal static float DesignHeight(UsageSnapshot? usage, bool showsDoubao, UsageSnapshot? doubaoUsage, string? doubaoError)
    {
        var h = 2 * Pad + HeaderH + HeaderGap + CursorCardDesignHeight(usage);
        if (showsDoubao)
            h += CardGap + DoubaoCardDesignHeight(doubaoUsage?.Windows.Count ?? 0, !string.IsNullOrWhiteSpace(doubaoError));
        h += CardGap + ToolbarH;
        return h;
    }

    internal static double CursorProgress(UsageSnapshot? usage)
    {
        if (usage is null) return 0;
        if (usage.IsUnlimited) return 1;
        return Math.Clamp(usage.RemainingPercent / 100.0, 0, 1);
    }

    internal static UsageWindow? PickDoubaoHeadline(IReadOnlyList<UsageWindow> windows)
    {
        foreach (var key in new[] { "1m", "package", "7d", "5h" })
        {
            foreach (var window in windows)
                if (window.Key == key) return window;
        }
        return windows.Count > 0 ? windows[0] : null;
    }

    internal static double DoubaoProgress(UsageSnapshot? usage)
    {
        if (PickDoubaoHeadline(usage?.Windows ?? []) is { } headline)
        {
            if (headline.Unlimited) return 1;
            return Math.Clamp((100 - headline.UsedPercent) / 100.0, 0, 1);
        }
        if (usage is null) return 0;
        if (usage.IsUnlimited) return 1;
        return Math.Clamp(usage.RemainingPercent / 100.0, 0, 1);
    }

    void ApplyScaledSize()
    {
        _s = UiLayout.DpiScale(DeviceDpi);
        var w = Math.Max(1, (int)Math.Round(W * _s));
        var h = Math.Max(1, (int)Math.Round(ComputeHeight() * _s));
        ClientSize = new Size(w, h);
        ApplyRoundedRegion();
    }

    void ApplyRoundedRegion()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        var radius = (int)Math.Round(CornerRadius * UiLayout.DpiScale(DeviceDpi));
        var d = Math.Max(1, radius * 2);
        var hrgn = CreateRoundRectRgn(0, 0, Width + 1, Height + 1, d, d);
        if (hrgn == IntPtr.Zero) return;
        var region = Region.FromHrgn(hrgn);
        DeleteObject(hrgn);
        var old = Region;
        Region = region;
        old?.Dispose();
    }

    void TryRoundCorners()
    {
        try
        {
            const int DwmwaWindowCornerPreference = 33;
            const int DwmwcpDoNotRound = 1;
            var pref = DwmwcpDoNotRound;
            _ = DwmSetWindowAttribute(Handle, DwmwaWindowCornerPreference, ref pref, sizeof(int));
        }
        catch { }
    }

    // ---------- 位置与命中 ----------

    void AddHit(string id, RectangleF designRect)
    {
        var r = SR(designRect);
        _hits.Add(new(id, Rectangle.Round(r)));
    }

    string? HitAt(Point pt)
    {
        var p = new PointF(pt.X / Math.Max(0.001f, _s), pt.Y / Math.Max(0.001f, _s));
        for (var i = _hits.Count - 1; i >= 0; i--)
        {
            var r = _hits[i].Rect;
            var design = new RectangleF(r.X / _s, r.Y / _s, r.Width / _s, r.Height / _s);
            if (design.Contains(p)) return _hits[i].Id;
        }
        return null;
    }

    public void RefreshChrome()
    {
        BackColor = Theme.PanelBase;
        if (Visible) SyncShadow();
        Invalidate();
    }

    // ---------- 绘图基础设施 ----------

    RectangleF SR(RectangleF r) => new(r.X * _s, r.Y * _s, r.Width * _s, r.Height * _s);
    PointF SP(float x, float y) => new(x * _s, y * _s);
    float S(float v) => v * _s;

    Font GetFont(float px, FontStyle style)
    {
        var key = ((int)Math.Round(px * 10), style);
        if (_fonts.TryGetValue(key, out var cached)) return cached;
        Font? font = null;
        foreach (var name in new[] { "Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI" })
        {
            try
            {
                font = new Font(name, Math.Max(5f, px * 0.75f), style, GraphicsUnit.Point);
                break;
            }
            catch (ArgumentException) { }
        }
        font ??= new Font(FontFamily.GenericSansSerif, Math.Max(5f, px * 0.75f), style, GraphicsUnit.Point);
        _fonts[key] = font;
        return font;
    }

    Font? IconFont(float px)
    {
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            try
            {
                using var family = new FontFamily(name);
                return new Font(family, Math.Max(5f, px * 0.75f), FontStyle.Regular, GraphicsUnit.Point);
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    float TextWidth(Graphics g, string? text, float px, FontStyle style = FontStyle.Regular)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        using var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap };
        return g.MeasureString(text, GetFont(px, style), int.MaxValue, sf).Width / _s;
    }

    void DrawText(Graphics g, string? text, float px, FontStyle style, Color color, RectangleF dRect,
        StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool wrap = false, bool ellipsis = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var brush = new SolidBrush(color);
        StringFormat sf;
        if (wrap)
        {
            sf = new StringFormat
            {
                Alignment = h,
                LineAlignment = v,
                Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None,
                FormatFlags = StringFormatFlags.LineLimit,
            };
        }
        else
        {
            sf = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = h,
                LineAlignment = v,
                Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None,
                FormatFlags = StringFormatFlags.NoWrap,
            };
        }
        using (sf) g.DrawString(text, GetFont(px, style), brush, SR(dRect), sf);
    }

    static GraphicsPath RoundRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(1f, radius * 2);
        if (d > rect.Width) d = rect.Width;
        if (d > rect.Height) d = rect.Height;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    void FillRound(Graphics g, RectangleF dRect, float dRadius, Color color)
    {
        using var path = RoundRect(SR(dRect), Math.Max(1f, S(dRadius)));
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    void FillGrad(Graphics g, RectangleF dRect, float dRadius, Color a, Color b, LinearGradientMode mode = LinearGradientMode.ForwardDiagonal)
    {
        var rect = SR(dRect);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        using var path = RoundRect(rect, Math.Max(1f, S(dRadius)));
        using var brush = new LinearGradientBrush(rect, a, b, mode) { WrapMode = WrapMode.TileFlipXY };
        g.FillPath(brush, path);
    }

    void StrokeRoundInside(Graphics g, RectangleF dRect, float dRadius, Color color, float width = 0.8f)
    {
        var w = Math.Max(1f, S(width));
        var r = SR(dRect);
        r.Inflate(-w / 2f, -w / 2f);
        using var path = RoundRect(r, Math.Max(1f, S(dRadius) - w / 2f));
        using var pen = new Pen(color, w);
        g.DrawPath(pen, path);
    }

    void RadialGlow(Graphics g, float cx, float cy, float rx, float ry, Color center, Color edge)
    {
        var rect = SR(new RectangleF(cx - rx, cy - ry, rx * 2, ry * 2));
        if (rect.Width <= 1 || rect.Height <= 1) return;
        using var path = new GraphicsPath();
        path.AddEllipse(rect);
        using var brush = new PathGradientBrush(path)
        {
            CenterColor = center,
            CenterPoint = SP(cx, cy),
            SurroundColors = Enumerable.Repeat(edge, path.PointCount).ToArray(),
        };
        g.FillPath(brush, path);
    }

    void ClipRoundSave(Graphics g, RectangleF dRect, float dRadius, out GraphicsState state)
    {
        state = g.Save();
        using var path = RoundRect(SR(dRect), Math.Max(1f, S(dRadius)));
        g.SetClip(path, CombineMode.Intersect);
    }

    void DrawSparkle(Graphics g, float cx, float cy, float radius, Color color)
    {
        var r = S(radius);
        var x = S(cx);
        var y = S(cy);
        var c = r * 0.26f;
        using var path = new GraphicsPath();
        path.AddBezier(x, y - r, x + c, y - c, x + c, y - c, x + r, y);
        path.AddBezier(x + r, y, x + c, y + c, x + c, y + c, x, y + r);
        path.AddBezier(x, y + r, x - c, y + c, x - c, y + c, x - r, y);
        path.AddBezier(x - r, y, x - c, y - c, x - c, y - c, x, y - r);
        path.CloseFigure();
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    void DrawRotatedStreak(Graphics g, float cx, float cy, float width, float height, float angle, float radius, Color[] colors, float[] positions)
    {
        var state = g.Save();
        g.TranslateTransform(S(cx), S(cy));
        g.RotateTransform(angle);
        var rect = new RectangleF(-S(width) / 2f, -S(height) / 2f, S(width), S(height));
        if (rect.Width > 0 && rect.Height > 0)
        {
            using var path = RoundRect(rect, Math.Max(1f, S(radius)));
            using var brush = new LinearGradientBrush(rect, colors[0], colors[^1], LinearGradientMode.Horizontal);
            if (colors.Length > 2)
            {
                var blend = new ColorBlend(colors.Length)
                {
                    Colors = colors,
                    Positions = positions.Length == colors.Length
                        ? positions
                        : Enumerable.Range(0, colors.Length).Select(i => i / (float)(colors.Length - 1)).ToArray(),
                };
                brush.InterpolationColors = blend;
            }
            g.FillPath(brush, path);
        }
        g.Restore(state);
    }

    void DrawBar(Graphics g, RectangleF dRect, double fraction, Color[] colors, Color track, float dHeight)
    {
        var bar = new RectangleF(dRect.X, dRect.Y, dRect.Width, dHeight);
        FillRound(g, bar, dHeight / 2f, track);
        var w = (float)(dRect.Width * Math.Clamp(fraction, 0, 1));
        if (w < 0.5f) return;
        w = Math.Max(w, dHeight);
        if (w > dRect.Width) w = dRect.Width;
        var fill = new RectangleF(bar.X, bar.Y, w, dHeight);
        var r = SR(fill);
        using var path = RoundRect(r, S(dHeight / 2f));
        using var brush = new LinearGradientBrush(r, colors[0], colors[^1], LinearGradientMode.Horizontal);
        if (colors.Length > 2)
        {
            brush.InterpolationColors = new ColorBlend
            {
                Colors = colors,
                Positions = Enumerable.Range(0, colors.Length).Select(i => i / (float)(colors.Length - 1)).ToArray(),
            };
        }
        g.FillPath(brush, path);
    }

    void DrawSoftShadow(Graphics g, RectangleF dRect, float radius, Color shadow, float spread = 8f, float offsetY = 4f)
    {
        if (shadow.A <= 0) return;
        // 以 16 层低透明度圆角矩形叠加模拟 SwiftUI 高斯阴影：亮色每层约 1/255，
// 峰值透明度约 6%，向外逐层衰减，避免 8 层高 alpha 叠加产生的厚重硬边与分层感。
        const int layers = 16;
        const double peakScale = 0.55;
        var alpha = Math.Clamp((int)Math.Round(shadow.A * peakScale / layers), 1, 255);
        for (var i = layers; i >= 1; i--)
        {
            var grow = spread * i / layers;
            var r = new RectangleF(dRect.X - grow, dRect.Y - grow + offsetY, dRect.Width + grow * 2, dRect.Height + grow * 2);
            FillRound(g, r, radius + grow, Color.FromArgb(alpha, shadow.R, shadow.G, shadow.B));
        }
    }

    void DrawPanelBackdrop(Graphics g, FlyoutTheme th)
    {
        var full = new RectangleF(0, 0, W, ComputeHeight());
        var state = g.Save();
        using (var clip = RoundRect(SR(full), S(CornerRadius))) g.SetClip(clip, CombineMode.Intersect);
        using (var baseBrush = new SolidBrush(th.PanelBase)) g.FillRectangle(baseBrush, SR(full));
        RadialGlow(g, 54, 42, 250, 150, th.PanelGlowBlue, FlyoutTheme.ClearColor);
        RadialGlow(g, full.Right - 16, full.Bottom - 84, 236, 158, th.PanelGlowGold, FlyoutTheme.ClearColor);
        g.Restore(state);
        StrokeRoundInside(g, full, CornerRadius, th.PanelOuterBorder, 1f);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        _hits.Clear();
        var th = Theme;
        _s = UiLayout.DpiScale(DeviceDpi);
        DrawPanelBackdrop(g, th);

        var x = Pad;
        var w = W - Pad * 2;
        var y = Pad;
        DrawHeader(g, th, new RectangleF(x, y, w, HeaderH));
        y += HeaderH + HeaderGap;
        var cursorH = CursorCardHeight();
        DrawCursorCard(g, th, new RectangleF(x, y, w, cursorH));
        y += cursorH;

        if (_showsDoubao)
        {
            y += CardGap;
            var doubaoH = DoubaoCardHeight();
            DrawDoubaoCard(g, th, new RectangleF(x, y, w, doubaoH));
            y += doubaoH;
        }
        y += CardGap;
        DrawToolbar(g, th, new RectangleF(x, y, w, ToolbarH));
    }

    // ---------- 头部 ----------

    void DrawHeader(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var hx = rect.X + 2f;
        var hw = rect.Width - 4f;
        var mark = new RectangleF(hx, rect.Y + (rect.Height - 26) / 2f, 26, 26);
        DrawBrandMark(g, th, mark);
        var titleX = hx + 26 + 9;
        DrawText(g, "余量计 Remain", 16.6f, FontStyle.Bold, th.HeaderTitle, new RectangleF(titleX, rect.Y - 1.5f, 200, 22), StringAlignment.Near, StringAlignment.Center);
        DrawText(g, "多平台额度总览", 9.9f, FontStyle.Regular, th.HeaderSubtitle, new RectangleF(titleX + 0.5f, rect.Y + 20.5f, 200, 12), StringAlignment.Near, StringAlignment.Center);

        var clock = ShortClock(_updated);
        var updatedText = clock.Length > 0 ? $"{clock} 更新" : "等待更新";
        var tw = TextWidth(g, updatedText, 10.2f, FontStyle.Regular);
        var pillW = 9 + 12 + 5 + tw + 9;
        var pill = new RectangleF(hx + hw - pillW, rect.Y + (rect.Height - 26) / 2f, pillW, 26);
        FillRound(g, pill, 13, th.HeaderClockBg);
        if (th.HeaderClockBorder.A > 0) StrokeRoundInside(g, pill, 13, th.HeaderClockBorder, 0.8f);
        DrawClockIcon(g, th, new RectangleF(pill.X + 9, pill.Y + (26 - 12) / 2f, 12, 12));
        DrawText(g, updatedText, 10.2f, FontStyle.Regular, th.HeaderClock,
            new RectangleF(pill.X + 9 + 12 + 5, pill.Y, tw + 2, 26), StringAlignment.Near, StringAlignment.Center, ellipsis: false);
    }

    void DrawBrandMark(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        FillRound(g, new RectangleF(rect.X, rect.Y + 1.2f, rect.Width, rect.Height), 9, Color.FromArgb(th.Dark ? 16 : 10, 47, 94, 68));
        FillRound(g, rect, 9, th.BrandBg);
        var cx = rect.X + rect.Width / 2f;
        var cy = rect.Y + rect.Height / 2f;
        var u = rect.Width / 26f;
        var dist = 4.45f * u;
        var petalR = 2.35f * u;
        using var brush = new SolidBrush(th.BrandFg);
        for (var i = 0; i < 6; i++)
        {
            var angle = (-90 + i * 60) * MathF.PI / 180f;
            var px = cx + dist * MathF.Cos(angle);
            var py = cy + dist * MathF.Sin(angle);
            g.FillEllipse(brush, S(px - petalR), S(py - petalR), S(petalR * 2), S(petalR * 2));
        }
        var holeR = 2.1f * u;
        using var hole = new SolidBrush(th.BrandHole);
        g.FillEllipse(hole, S(cx - holeR), S(cy - holeR), S(holeR * 2), S(holeR * 2));
    }

    void DrawClockIcon(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var cx = rect.X + rect.Width / 2f;
        var cy = rect.Y + rect.Height / 2f;
        var color = WithAlpha(th.HeaderClock, 0.82);
        using var pen = new Pen(color, Math.Max(1f, S(1.1f))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawEllipse(pen, S(cx - 4.8f), S(cy - 4.8f), S(9.6f), S(9.6f));
        g.DrawLine(pen, SP(cx, cy - 2.8f), SP(cx, cy));
        g.DrawLine(pen, SP(cx, cy), SP(cx + 2.2f, cy + 1.3f));
    }

    // ---------- Gork Build 卡片 ----------

    void DrawCursorCard(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        DrawSoftShadow(g, rect, CardRadius, th.CursorCardShadow, 7f, 3f);
        var state = g.Save();
        using (var clip = RoundRect(SR(rect), S(CardRadius))) g.SetClip(clip, CombineMode.Intersect);
        using (var bg = new SolidBrush(th.CursorCardBg)) g.FillRectangle(bg, SR(rect));
        RadialGlow(g, rect.X, rect.Y, 250, 150, th.CursorCardGlow, FlyoutTheme.ClearColor);
        g.Restore(state);
        StrokeRoundInside(g, rect, CardRadius, th.CursorBorder, 1f);

        var x = rect.X + CardPad;
        var w = rect.Width - CardPad * 2;
        var y = rect.Y + CardPad;
        DrawCursorHeader(g, th, new RectangleF(x, y, w, CardHeaderH));
        y += CardHeaderH + CardHeaderGap;
        if (_usage is { } usage)
        {
            DrawCursorHero(g, th, new RectangleF(x, y, w, CursorHeroH), usage);
            y += CursorHeroH;
            var facts = BuildCursorFacts();
            if (facts.Count > 0)
            {
                y += CardSectionGap;
                DrawCursorFacts(g, th, new RectangleF(x, y, w, CursorFactsH), facts);
                y += CursorFactsH;
            }
            y += CursorTrendGap;
            DrawCursorTrend(g, th, new RectangleF(x, y, w, CursorTrendH), usage);
        }
        else
        {
            DrawCursorErrorBody(g, th, new RectangleF(x, y, w, CursorErrorH));
        }
    }

    void DrawCursorHeader(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var iconRect = new RectangleF(rect.X, rect.Y + (rect.Height - 26) / 2f, 26, 26);
        FlyoutArtwork.Draw(g, FlyoutArtwork.CursorAppIcon, SR(iconRect));
        var titleX = rect.X + 26 + 8;
        DrawText(g, "Gork Build", 16f, FontStyle.Bold, th.CursorHeaderTitle, new RectangleF(titleX, rect.Y, 110, rect.Height), StringAlignment.Near, StringAlignment.Center);

        var rawPlan = _usage?.MembershipType;
        if (string.IsNullOrWhiteSpace(rawPlan)) rawPlan = _accountMembership;
        var plan = string.IsNullOrWhiteSpace(rawPlan) ? "" : UsageParser.FormatMembershipType(rawPlan);
        var accountLabel = _accountLabel?.Trim() ?? "";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(plan)) parts.Add(plan);
        if (!string.IsNullOrWhiteSpace(accountLabel)
            && !accountLabel.Equals(plan, StringComparison.OrdinalIgnoreCase)
            && !accountLabel.Equals(rawPlan?.Trim(), StringComparison.OrdinalIgnoreCase))
            parts.Add(accountLabel);
        var pillText = string.Join(" · ", parts);
        var pillX = titleX + TextWidth(g, "Gork Build", 16f, FontStyle.Bold) + 8;
        if (!string.IsNullOrWhiteSpace(pillText))
        {
            var maxW = Math.Max(0, rect.Right - (CursorReady ? 26 : 0) - 8 - pillX);
            if (maxW > 22)
            {
                var pillW = Math.Min(maxW, TextWidth(g, pillText, 10f, FontStyle.Bold) + 16);
                var pill = new RectangleF(pillX, rect.Y + (rect.Height - 22) / 2f, pillW, 22);
                FillRound(g, pill, 11f, th.CursorPillBg);
                if (th.CursorPillBorder.A > 0) StrokeRoundInside(g, pill, 11f, th.CursorPillBorder, 0.8f);
                DrawText(g, pillText, 10f, FontStyle.Bold, th.CursorPillText, new RectangleF(pill.X + 8, pill.Y, pill.Width - 16, pill.Height), StringAlignment.Center, StringAlignment.Center, ellipsis: true);
            }
        }

        if (!CursorReady) return;
        var btn = new RectangleF(rect.Right - 26, rect.Y + (rect.Height - 26) / 2f, 26, 26);
        FillRound(g, btn, 13f, th.CursorIconButtonBg);
        if (th.CursorIconButtonBorder.A > 0) StrokeRoundInside(g, btn, 13f, th.CursorIconButtonBorder, 0.8f);
        DrawArrowUpRight(g, th.CursorIconButtonFg, btn);
        AddHit("web", new RectangleF(btn.X - 4, btn.Y - 4, btn.Width + 8, btn.Height + 8));
    }

    void DrawArrowUpRight(Graphics g, Color color, RectangleF rect)
    {
        var cx = rect.X + rect.Width / 2f;
        var cy = rect.Y + rect.Height / 2f;
        using var pen = new Pen(color, Math.Max(1f, S(1.7f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, SP(cx - 4, cy + 4), SP(cx + 4, cy - 4));
        g.DrawLine(pen, SP(cx - 1.5f, cy - 4), SP(cx + 4, cy - 4));
        g.DrawLine(pen, SP(cx + 4, cy - 4), SP(cx + 4, cy + 1.5f));
    }

    void DrawCursorHero(Graphics g, FlyoutTheme th, RectangleF rect, UsageSnapshot usage)
    {
        const float leftW = 122f;
        var left = new RectangleF(rect.X, rect.Y, leftW, rect.Height);
        if (usage.IsUnlimited)
        {
            DrawText(g, "不限量", 24f, FontStyle.Bold, th.CursorNumber, new RectangleF(left.X, left.Y - 1, leftW, 38), StringAlignment.Near, StringAlignment.Center);
        }
        else
        {
            var big = BigNumber(usage.RemainingPercent);
            var bigW = TextWidth(g, big, 38f, FontStyle.Bold);
            DrawText(g, big, 38f, FontStyle.Bold, th.CursorNumber, new RectangleF(left.X, left.Y - 1, leftW, 38), StringAlignment.Near, StringAlignment.Center);
            DrawText(g, "%", 16.5f, FontStyle.Bold, th.CursorLabel, new RectangleF(left.X + bigW + 1.5f, left.Y + 6, 30, 28), StringAlignment.Near, StringAlignment.Center);
        }
        var caption = usage.IsXSubscription ? "本周剩余" : "本期剩余";
        DrawText(g, caption, 10.7f, FontStyle.Regular, th.CursorLabel, new RectangleF(left.X, left.Y + 36, leftW, 13), StringAlignment.Near, StringAlignment.Center);
        var fraction = usage.IsUnlimited ? 1 : usage.RemainingPercent / 100.0;
        DrawBar(g, new RectangleF(left.X, left.Y + 56, 110f, 6), fraction, CursorBarColors, th.CursorTrack, 3f);

        var metrics = new List<(string Title, double Used, Color Color, string Glyph)>();
        if (!usage.IsXSubscription)
        {
            if (usage.AutoPercentUsed is { } auto)
                metrics.Add(("First-party", auto, Color.FromArgb(0x3B, 0x82, 0xF6), "cube"));
            if (usage.ApiPercentUsed is { } api)
                metrics.Add(("API", api, Color.FromArgb(0x0E, 0xA5, 0xE9), "cloud"));
            if (usage.GrokBotPercentUsed is { } grok)
                metrics.Add(("Grok Bot", grok, Color.FromArgb(0x63, 0x66, 0xF1), "sparkles"));
        }
        if (metrics.Count == 0) return;

        var rightX = rect.X + leftW + 8;
        var rightW = rect.Right - rightX;
        if (rightW <= 20) return;
        var gap = 6f;
        var tileW = (rightW - gap * (metrics.Count - 1)) / metrics.Count;
        for (var i = 0; i < metrics.Count; i++)
        {
            var tile = new RectangleF(rightX + i * (tileW + gap), rect.Y, tileW, rect.Height);
            DrawMetricTile(g, th, tile, metrics[i].Title, metrics[i].Used, metrics[i].Color, metrics[i].Glyph, metrics.Count);
        }
    }

    void DrawMetricTile(Graphics g, FlyoutTheme th, RectangleF rect, string title, double usedPercent, Color accent, string glyph, int count)
    {
        FillRound(g, rect, 12f, th.CursorMetricBg);
        if (th.CursorMetricBorder.A > 0) StrokeRoundInside(g, rect, 12f, th.CursorMetricBorder, 0.8f);
        var compact = count >= 3;
        var padH = compact ? 6f : 8f;
        var top = rect.Y + 6.5f;
        var iconSize = compact ? 10f : 11f;
        var iconRect = new RectangleF(rect.X + padH, top + (11.5f - iconSize) / 2f, iconSize, iconSize);
        DrawMetricGlyph(g, glyph, iconRect, accent);
        var titlePx = compact ? 8.6f : 10.3f;
        DrawText(g, title, titlePx, FontStyle.Bold, th.CursorMetricTitle,
            new RectangleF(iconRect.Right + 3, top - 1, rect.Right - padH - iconRect.Right - 3, 13), StringAlignment.Near, StringAlignment.Center, ellipsis: true);
        var valuePx = compact ? 16f : 19f;
        DrawText(g, Percent(usedPercent, false), valuePx, FontStyle.Bold, th.CursorMetricValue,
            new RectangleF(rect.X + padH, top + 13.5f, rect.Width - padH * 2, 18), StringAlignment.Near, StringAlignment.Center);
        var subPx = compact ? 8.4f : 9.1f;
        DrawText(g, "已使用", subPx, FontStyle.Regular, th.CursorMetricSub,
            new RectangleF(rect.X + padH, top + 34f, rect.Width - padH * 2, 11), StringAlignment.Near, StringAlignment.Center);
    }

    void DrawMetricGlyph(Graphics g, string glyph, RectangleF rect, Color color)
    {
        switch (glyph)
        {
            case "cube":
                DrawCubeGlyph(g, color, rect);
                break;
            case "cloud":
                DrawCloudGlyph(g, color, rect);
                break;
            default:
                DrawSparkle(g, rect.X + rect.Width * 0.38f, rect.Y + rect.Height * 0.40f, rect.Width * 0.42f, color);
                DrawSparkle(g, rect.X + rect.Width * 0.78f, rect.Y + rect.Height * 0.22f, rect.Width * 0.19f, color);
                break;
        }
    }

    void DrawCubeGlyph(Graphics g, Color color, RectangleF r)
    {
        var cx = r.X + r.Width / 2f;
        var cy = r.Y + r.Height / 2f;
        var hw = r.Width * 0.42f;
        var hh = r.Height * 0.46f;
        using var pen = new Pen(color, Math.Max(1f, S(1.1f))) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        var top = SP(cx, cy - hh);
        var left = SP(cx - hw, cy - hh * 0.45f);
        var right = SP(cx + hw, cy - hh * 0.45f);
        var mid = SP(cx, cy + hh * 0.05f);
        var bottom = SP(cx, cy + hh);
        var bl = SP(cx - hw, cy + hh * 0.48f);
        var br = SP(cx + hw, cy + hh * 0.48f);
        g.DrawLines(pen, [top, left, bl, bottom, br, right, top]);
        g.DrawLine(pen, left, mid);
        g.DrawLine(pen, right, mid);
        g.DrawLine(pen, mid, bottom);
    }

    void DrawCloudGlyph(Graphics g, Color color, RectangleF r)
    {
        var x = r.X; var y = r.Y; var w = r.Width; var h = r.Height;
        using var pen = new Pen(color, Math.Max(1f, S(1.15f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var path = new GraphicsPath();
        path.AddBezier(SP(x + w * 0.25f, y + h * 0.78f), SP(x + w * 0.06f, y + h * 0.78f), SP(x + w * 0.06f, y + h * 0.52f), SP(x + w * 0.22f, y + h * 0.50f));
        path.AddBezier(SP(x + w * 0.22f, y + h * 0.50f), SP(x + w * 0.26f, y + h * 0.20f), SP(x + w * 0.62f, y + h * 0.16f), SP(x + w * 0.66f, y + h * 0.40f));
        path.AddBezier(SP(x + w * 0.66f, y + h * 0.40f), SP(x + w * 0.90f, y + h * 0.38f), SP(x + w * 0.96f, y + h * 0.78f), SP(x + w * 0.76f, y + h * 0.78f));
        path.AddLine(SP(x + w * 0.25f, y + h * 0.78f), SP(x + w * 0.76f, y + h * 0.78f));
        g.DrawPath(pen, path);
    }

    List<(string Icon, string Text)> BuildCursorFacts()
    {
        var facts = new List<(string, string)>();
        if (_usage is not { } u) return facts;
        if (u.ShowsAmount)
            facts.Add(("card", UsageParser.FormatSpendRange(u.UsedCents, u.LimitCents)));
        else if (u.IsXSubscription && u.PrepaidRemainingCents is { } prepaid)
            facts.Add(("card", "预付 " + UsageParser.FormatUsdCents(prepaid)));
        else if (u.TotalTokens is > 0)
            facts.Add(("number", "Token " + UsageParser.FormatTokenCount(u.TotalTokens)));

        if (u.IsXSubscription)
        {
            if (!string.IsNullOrWhiteSpace(u.UsageResetAt))
            {
                var precise = PreciseLocalDateTime(u.UsageResetAt) ?? StatusText.FormatResetDate(u.UsageResetAt, true);
                facts.Add(("calendar", "重置 " + precise));
            }
        }
        else if (!string.IsNullOrWhiteSpace(u.BillingCycleEnd))
        {
            var end = u.BillingCycleEnd;
            var precise = PreciseLocalDateTime(end) ?? StatusText.FormatResetDate(end, true);
            facts.Add(("calendar", StatusText.CycleEndLabel(u) + " " + precise));
        }
        return facts;
    }

    void DrawCursorFacts(Graphics g, FlyoutTheme th, RectangleF rect, List<(string Icon, string Text)> facts)
    {
        var n = Math.Min(2, facts.Count);
        if (n == 0) return;
        var gap = 8f;
        var tileW = n == 2 ? (rect.Width - gap) / 2f : rect.Width;
        for (var i = 0; i < n; i++)
        {
            var tile = new RectangleF(rect.X + i * (tileW + gap), rect.Y, tileW, rect.Height);
            FillRound(g, tile, 11f, th.CursorFactBg);
            if (th.CursorFactBorder.A > 0) StrokeRoundInside(g, tile, 11f, th.CursorFactBorder, 0.8f);
            var iconRect = new RectangleF(tile.X + 9, tile.Y + (tile.Height - 13) / 2f, 13, 13);
            DrawFactIcon(g, th, facts[i].Icon, iconRect);
            DrawFactText(g, th, facts[i].Text, new RectangleF(iconRect.Right + 6, tile.Y, tile.Right - iconRect.Right - 6 - 8, tile.Height));
        }
    }

    void DrawFactText(Graphics g, FlyoutTheme th, string text, RectangleF rect)
    {
        var split = text.IndexOf(' ');
        if (split <= 0)
        {
            DrawText(g, text, 10.9f, FontStyle.Bold, th.CursorFactText, rect, StringAlignment.Near, StringAlignment.Center, ellipsis: true);
            return;
        }
        var label = text[..split];
        var value = text[(split + 1)..];
        var labelW = TextWidth(g, label, 10.5f, FontStyle.Regular);
        DrawText(g, label, 10.5f, FontStyle.Regular, th.CursorFactLabel, new RectangleF(rect.X, rect.Y, labelW + 1, rect.Height), StringAlignment.Near, StringAlignment.Center, ellipsis: false);
        DrawText(g, value, 10.9f, FontStyle.Bold, th.CursorFactText, new RectangleF(rect.X + labelW + 4, rect.Y, Math.Max(0, rect.Right - rect.X - labelW - 4), rect.Height), StringAlignment.Near, StringAlignment.Center, ellipsis: true);
    }

    void DrawFactIcon(Graphics g, FlyoutTheme th, string icon, RectangleF rect)
    {
        var color = th.CursorFactIconColor;
        using var pen = new Pen(color, Math.Max(1f, S(1.05f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var x = rect.X; var y = rect.Y; var w = rect.Width; var h = rect.Height;
        if (icon == "calendar")
        {
            var body = new RectangleF(x + w * 0.08f, y + h * 0.18f, w * 0.84f, h * 0.74f);
            using var path = RoundRect(SR(body), S(1.6f));
            g.DrawPath(pen, path);
            g.DrawLine(pen, SP(x + w * 0.10f, y + h * 0.38f), SP(x + w * 0.90f, y + h * 0.38f));
            g.DrawLine(pen, SP(x + w * 0.28f, y + h * 0.06f), SP(x + w * 0.28f, y + h * 0.28f));
            g.DrawLine(pen, SP(x + w * 0.72f, y + h * 0.06f), SP(x + w * 0.72f, y + h * 0.28f));
        }
        else if (icon == "number")
        {
            var cx = rect.X + rect.Width / 2f;
            var cy = rect.Y + rect.Height / 2f;
            var r = Math.Min(rect.Width, rect.Height) * 0.46f;
            g.DrawEllipse(pen, S(cx - r), S(cy - r), S(r * 2), S(r * 2));
            var s = r * 0.56f;
            g.DrawLine(pen, SP(cx - s, cy - s * 0.95f), SP(cx, cy - s * 0.05f));
            g.DrawLine(pen, SP(cx + s, cy - s * 0.95f), SP(cx, cy - s * 0.05f));
            g.DrawLine(pen, SP(cx, cy - s * 0.05f), SP(cx, cy + s));
            g.DrawLine(pen, SP(cx - s * 0.8f, cy + s * 0.15f), SP(cx + s * 0.8f, cy + s * 0.15f));
            g.DrawLine(pen, SP(cx - s * 0.8f, cy + s * 0.58f), SP(cx + s * 0.8f, cy + s * 0.58f));
        }
        else
        {
            var card = new RectangleF(x + w * 0.05f, y + h * 0.16f, w * 0.90f, h * 0.68f);
            using var path = RoundRect(SR(card), S(1.8f));
            g.DrawPath(pen, path);
            g.DrawLine(pen, SP(card.X, y + h * 0.38f), SP(card.Right, y + h * 0.38f));
            g.DrawLine(pen, SP(x + w * 0.22f, y + h * 0.62f), SP(x + w * 0.44f, y + h * 0.62f));
        }
    }

    void DrawCursorErrorBody(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        FillRound(g, rect, 12, th.CursorErrorBg);
        if (th.CursorErrorBorder.A > 0) StrokeRoundInside(g, rect, 12, th.CursorErrorBorder, 0.8f);
        var text = StatusText.FormatFlyoutError(_error);
        DrawText(g, text, 11.4f, FontStyle.Regular, th.CursorErrorText,
            new RectangleF(rect.X + 12, rect.Y + 5, rect.Width - 24, 17), StringAlignment.Near, StringAlignment.Center);
        var link = UsageParser.DashboardLinkLabel(_usage);
        DrawText(g, link, 11.2f, FontStyle.Bold, th.CursorAccent,
            new RectangleF(rect.X + 12, rect.Y + 21, rect.Width - 24, 17), StringAlignment.Near, StringAlignment.Center);
        AddHit("web", new RectangleF(rect.X + 8, rect.Y + 2, rect.Width - 16, rect.Height - 4));
    }

    // ---------- 近 7 天消耗 ----------

    void DrawCursorTrend(Graphics g, FlyoutTheme th, RectangleF rect, UsageSnapshot usage)
    {
        const float headerH = 24f;
        var iconRect = new RectangleF(rect.X, rect.Y + 1, 22, 22);
        FillRound(g, iconRect, 7f, th.CursorTrendIconBg);
        DrawTrendStyleGlyph(g, th, new RectangleF(iconRect.X + 5, iconRect.Y + 5, 12, 12), _trendStyle == "line", th.CursorTrendIconFg);
        DrawText(g, "近 7 天消耗", 12.5f, FontStyle.Bold, th.CursorTrendTitle,
            new RectangleF(rect.X + 29, rect.Y, 120, headerH), StringAlignment.Near, StringAlignment.Center);

        var switchRect = new RectangleF(rect.Right - 46, rect.Y, 46, headerH);
        DrawTrendSwitch(g, th, switchRect);

        var estimate = StatusText.FormatEstimateCaption(usage);
        if (!string.IsNullOrWhiteSpace(estimate))
        {
            var style = EstimateStyle(estimate);
            var (bg, fg, dot) = style switch
            {
                "good" => (th.PillGoodBg, th.PillGoodText, th.PillGoodDot),
                "bad" => (th.PillBadBg, th.PillBadText, th.PillBadDot),
                _ => (th.PillNeutralBg, th.PillNeutralText, th.PillNeutralDot),
            };
            var titleRight = rect.X + 29 + TextWidth(g, "近 7 天消耗", 12.5f, FontStyle.Bold);
            var avail = switchRect.X - 8 - titleRight - 8;
            if (avail > 30)
            {
                var tw = TextWidth(g, estimate, 9.9f, FontStyle.Bold);
                var pillW = Math.Min(avail, tw + 24);
                var pill = new RectangleF(switchRect.X - 8 - pillW, rect.Y + (headerH - 22) / 2f, pillW, 22);
                FillRound(g, pill, 11f, bg);
                using var dotBrush = new SolidBrush(dot);
                g.FillEllipse(dotBrush, S(pill.X + 8), S(pill.Y + (22 - 5) / 2f), S(5), S(5));
                DrawText(g, estimate, 9.9f, FontStyle.Bold, fg, new RectangleF(pill.X + 16, pill.Y, pill.Width - 22, pill.Height), StringAlignment.Near, StringAlignment.Center, ellipsis: true);
            }
        }

        var chart = new RectangleF(rect.X, rect.Y + 28, rect.Width, rect.Height - 28);
        if (_trendStyle == "line") DrawTrendLineChart(g, th, chart, usage);
        else DrawTrendBarChart(g, th, chart);
    }

    static string EstimateStyle(string text)
    {
        if (text.Contains("撑到") || text.Contains("可撑过")) return "good";
        if (text.Contains("耗尽") || text.Contains("紧张")) return "bad";
        return "neutral";
    }

    void DrawTrendSwitch(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        FillRound(g, rect, rect.Height / 2f, th.ToggleBg);
        if (th.ToggleBorder.A > 0) StrokeRoundInside(g, rect, rect.Height / 2f, th.ToggleBorder, 0.7f);
        var segW = (rect.Width - 4 - 2) / 2f;
        var bars = new RectangleF(rect.X + 2, rect.Y + 2, segW, rect.Height - 4);
        var line = new RectangleF(bars.Right + 2, rect.Y + 2, segW, rect.Height - 4);
        var active = _trendStyle == "line" ? line : bars;
        FillRound(g, new RectangleF(active.X, active.Y + 1, active.Width, active.Height), active.Height / 2f, th.ToggleShadow);
        FillRound(g, active, active.Height / 2f, th.ToggleOnBg);
        DrawTrendStyleGlyph(g, th, new RectangleF(bars.X + (bars.Width - 12) / 2f, bars.Y + (bars.Height - 10) / 2f, 12, 10), false, _trendStyle == "bars" ? th.ToggleOnFg : th.ToggleFg);
        DrawTrendStyleGlyph(g, th, new RectangleF(line.X + (line.Width - 12) / 2f, line.Y + (line.Height - 10) / 2f, 12, 10), true, _trendStyle == "line" ? th.ToggleOnFg : th.ToggleFg);
        AddHit("trend-bars", new RectangleF(rect.X, rect.Y, rect.Width / 2f, rect.Height));
        AddHit("trend-line", new RectangleF(rect.X + rect.Width / 2f, rect.Y, rect.Width / 2f, rect.Height));
    }

    void DrawTrendStyleGlyph(Graphics g, FlyoutTheme th, RectangleF rect, bool line, Color color)
    {
        if (line)
        {
            using var pen = new Pen(color, Math.Max(1f, S(1.25f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            var pts = new[]
            {
                SP(rect.X + rect.Width * 0.10f, rect.Y + rect.Height * 0.68f),
                SP(rect.X + rect.Width * 0.38f, rect.Y + rect.Height * 0.36f),
                SP(rect.X + rect.Width * 0.60f, rect.Y + rect.Height * 0.56f),
                SP(rect.X + rect.Width * 0.92f, rect.Y + rect.Height * 0.22f),
            };
            g.DrawLines(pen, pts);
        }
        else
        {
            using var brush = new SolidBrush(color);
            var gap = rect.Width * 0.12f;
            var bw = rect.Width * 0.20f;
            var heights = new[] { 0.46f, 0.78f, 0.60f, 0.96f };
            for (var i = 0; i < 4; i++)
            {
                var bh = rect.Height * heights[i];
                var bx = rect.X + i * (bw + gap);
                using var path = RoundRect(SR(new RectangleF(bx, rect.Y + rect.Height - bh, bw, bh)), Math.Max(1f, S(1f)));
                g.FillPath(brush, path);
            }
        }
    }

    sealed record TrendBar(int Index, double Ts, double Used, string Label, bool IsToday);

    List<TrendBar> BuildTrendBars()
    {
        var today = DateTime.Today;
        var start = today.AddDays(-6);
        var days = Enumerable.Range(0, 7).Select(i => start.AddDays(i)).ToList();
        var daySet = days.Select(d => d.Date).ToHashSet();
        var consumed = new Dictionary<DateTime, double>();
        var sorted = _history.OrderBy(p => p.Ts).ToList();
        if (sorted.Count >= 2)
        {
            for (var i = 1; i < sorted.Count; i++)
            {
                var drop = sorted[i - 1].Remaining - sorted[i].Remaining;
                if (drop <= 0.02) continue;
                var local = DateTimeOffset.FromUnixTimeSeconds((long)sorted[i].Ts).LocalDateTime.Date;
                if (!daySet.Contains(local)) continue;
                consumed[local] = consumed.GetValueOrDefault(local) + drop;
            }
        }
        var bars = new List<TrendBar>(7);
        for (var i = 0; i < 7; i++)
        {
            var day = days[i];
            var ts = new DateTimeOffset(day).ToUnixTimeSeconds();
            bars.Add(new TrendBar(i, ts, Math.Clamp(consumed.GetValueOrDefault(day), 0, 100), $"{day.Month}/{day.Day}", day == today));
        }
        return bars;
    }

    static string BarValueText(double value)
    {
        if (value < 0.05) return "0";
        return Percent(value, false);
    }

    static Color WithAlpha(Color color, double alpha) =>
        Color.FromArgb((int)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B);

    void DrawNoTrendPill(Graphics g, FlyoutTheme th, RectangleF rect, bool hasData, float topSectionHeight)
    {
        var text = hasData ? "近 7 天暂无消耗" : "刷新几次后显示每日消耗";
        var tw = TextWidth(g, text, 10f, FontStyle.Bold);
        var pillW = Math.Min(rect.Width - 20, tw + 16);
        var centerY = rect.Y + topSectionHeight / 2f;
        var pill = new RectangleF(rect.X + (rect.Width - pillW) / 2f, centerY - 11, pillW, 22);
        FillRound(g, pill, 11, WithAlpha(th.CursorFactBg, th.CursorFactBg.A / 255.0 * 0.9));
        DrawText(g, text, 10f, FontStyle.Bold, th.TrendAxis, new RectangleF(pill.X + 4, pill.Y, pill.Width - 8, pill.Height), StringAlignment.Center, StringAlignment.Center);
    }

    void DrawTrendDayLabels(Graphics g, FlyoutTheme th, RectangleF rect, List<TrendBar> bars)
    {
        var colW = rect.Width / 7f;
        const float labelY = 55f;
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var cx = rect.X + (i + 0.5f) * colW;
            DrawText(g, b.Label, 9.3f, b.IsToday ? FontStyle.Bold : FontStyle.Regular,
                b.IsToday ? th.ChartDateToday : th.ChartDate,
                new RectangleF(cx - colW / 2f, rect.Y + labelY, colW, 12), StringAlignment.Center, StringAlignment.Center);
        }
    }

    void DrawTrendBarChart(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var bars = BuildTrendBars();
        var hasData = _history.Count >= 2;
        var maxUsed = bars.Count > 0 ? bars.Max(b => b.Used) : 0;
        var hasUsage = hasData && maxUsed > 0.05;
        const float sectionH = 50f;
        const float barH = 34f;
        const float barW = 14f;
        var colW = rect.Width / 7f;
        const float labelH = 12f;
        var barY = rect.Y + labelH + 4f;
        var barBottom = barY + barH;
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var cx = rect.X + (i + 0.5f) * colW;
            if (hasUsage)
            {
                DrawText(g, BarValueText(b.Used), 9f, b.IsToday ? FontStyle.Bold : FontStyle.Regular,
                    b.IsToday ? th.ChartValToday : th.ChartVal,
                    new RectangleF(cx - colW / 2f, rect.Y, colW, labelH), StringAlignment.Center, StringAlignment.Center, ellipsis: false);
            }
            var track = new RectangleF(cx - barW / 2f, barY, barW, barH);
            FillRound(g, track, barW / 2f, th.ChartTrack);
            if (hasUsage && b.Used > 0.02)
            {
                var h = Math.Max(4f, (float)(barH * Math.Clamp(b.Used / maxUsed, 0, 1)));
                var fill = new RectangleF(cx - barW / 2f, barBottom - h, barW, h);
                var r = SR(fill);
                using var path = RoundRect(r, Math.Min(S(barW / 2f), S(h) / 2f));
                using var brush = new LinearGradientBrush(r, th.ChartFillTop, th.ChartFillBottom, LinearGradientMode.Vertical);
                g.FillPath(brush, path);
            }
        }
        if (!hasUsage) DrawNoTrendPill(g, th, rect, hasData, sectionH);
        DrawTrendDayLabels(g, th, rect, bars);
    }

    void DrawTrendLineChart(Graphics g, FlyoutTheme th, RectangleF rect, UsageSnapshot usage)
    {
        var bars = BuildTrendBars();
        var hasData = _history.Count >= 2;
        var maxUsed = bars.Count > 0 ? bars.Max(b => b.Used) : 0;
        var hasUsage = hasData && maxUsed > 0.05;
        const float sectionH = 50f;
        const float topPad = 14f;
        const float bottomPad = 1f;
        const float usable = sectionH - topPad - bottomPad;
        var baseline = rect.Y + sectionH - bottomPad;
        var scaleMax = Math.Max(0.05, maxUsed);
        var step = rect.Width / 7f;

        if (hasUsage)
        {
            using (var grid = new Pen(th.TrendGrid, Math.Max(1f, S(0.6f))) { DashPattern = [2.5f, 3f] })
            {
                foreach (var frac in new[] { 0.33, 0.68 })
                {
                    var gy = S(rect.Y + topPad + usable * (float)frac);
                    g.DrawLine(grid, S(rect.X + step * 0.5f), gy, S(rect.Right - step * 0.5f), gy);
                }
            }

            var points = new List<PointF>(bars.Count);
            var localY = new List<float>(bars.Count);
            for (var i = 0; i < bars.Count; i++)
            {
                var frac = Math.Clamp(bars[i].Used / scaleMax, 0, 1);
                var ly = topPad + usable * (1 - (float)frac);
                localY.Add(ly);
                points.Add(SP(rect.X + (i + 0.5f) * step, rect.Y + ly));
            }

            var bottom = S(baseline);
            using (var area = new GraphicsPath())
            {
                area.AddLine(points[0].X, bottom, points[0].X, points[0].Y);
                for (var i = 1; i < points.Count; i++) area.AddLine(points[i - 1], points[i]);
                area.AddLine(points[^1].X, points[^1].Y, points[^1].X, bottom);
                area.CloseFigure();
                var areaRect = SR(new RectangleF(rect.X, rect.Y + topPad, rect.Width, usable));
                using var fill = new LinearGradientBrush(areaRect,
                    WithAlpha(th.TrendLine, th.Dark ? 0.26 : 0.18),
                    WithAlpha(th.TrendLine, 0.02), LinearGradientMode.Vertical);
                g.FillPath(fill, area);
            }

            using (var linePen = new Pen(th.TrendLine, Math.Max(1.4f, S(2.2f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(linePen, points.ToArray());

            using var outer = new SolidBrush(th.TrendDotCore);
            using var inner = new SolidBrush(th.TrendLine);
            for (var i = 0; i < bars.Count; i++)
            {
                var b = bars[i];
                var outerD = b.IsToday ? 6.4f : 5.2f;
                var innerD = b.IsToday ? 4.2f : 3.2f;
                var pt = points[i];
                g.FillEllipse(outer, pt.X - S(outerD / 2f), pt.Y - S(outerD / 2f), S(outerD), S(outerD));
                g.FillEllipse(inner, pt.X - S(innerD / 2f), pt.Y - S(innerD / 2f), S(innerD), S(innerD));
            }

            var colW = rect.Width / 7f;
            for (var i = 0; i < bars.Count; i++)
            {
                var b = bars[i];
                var cx = rect.X + (i + 0.5f) * colW;
                var centerY = rect.Y + Math.Max(6f, localY[i] - 10f);
                DrawText(g, BarValueText(b.Used), 9f, b.IsToday ? FontStyle.Bold : FontStyle.Regular,
                    b.IsToday ? th.ChartValToday : th.ChartVal,
                    new RectangleF(cx - 15, centerY - 5, 30, 10), StringAlignment.Center, StringAlignment.Center);
            }
        }
        else
        {
            DrawNoTrendPill(g, th, rect, hasData, sectionH);
        }
        DrawTrendDayLabels(g, th, rect, bars);
    }

    // ---------- 豆包卡片 ----------

    void DrawDoubaoCard(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        DrawSoftShadow(g, rect, CardRadius, th.DoubaoCardShadow, 7f, 3f);
        var state = g.Save();
        using (var clip = RoundRect(SR(rect), S(CardRadius))) g.SetClip(clip, CombineMode.Intersect);
        using (var bg = new SolidBrush(th.DoubaoCardBg)) g.FillRectangle(bg, SR(rect));
        RadialGlow(g, rect.Right, rect.Y, 236, 148, th.DoubaoCardGlow, FlyoutTheme.ClearColor);
        var swirlRect = new RectangleF(rect.Right - 194, rect.Bottom - 82, 216, 108);
        FlyoutArtwork.Draw(g, FlyoutArtwork.Swirl, SR(swirlRect), th.DoubaoSwirlOpacity);
        g.Restore(state);
        StrokeRoundInside(g, rect, CardRadius, th.DoubaoBorder, 1f);

        var x = rect.X + CardPad;
        var w = rect.Width - CardPad * 2;
        var y = rect.Y + CardPad;
        DrawDoubaoHeader(g, th, new RectangleF(x, y, w, CardHeaderH));
        y += CardHeaderH + DoubaoHeaderGap;
        var bodyH = DoubaoBodyHeight(_doubaoWindows.Length);
        var body = new RectangleF(x, y, w, bodyH);
        if (!string.IsNullOrWhiteSpace(_doubaoError))
        {
            FillRound(g, body, 12, th.DoubaoErrorBg);
            StrokeRoundInside(g, body, 12, th.DoubaoErrorBorder, 0.8f);
            var iconRect = new RectangleF(body.X + 12, body.Y + (body.Height - 15) / 2f, 15, 15);
            DrawWarnIcon(g, th, iconRect);
            var textX = iconRect.Right + 8;
            DrawText(g, _doubaoError, 11.4f, FontStyle.Regular, th.DoubaoErrorText,
                new RectangleF(textX, body.Y + 5, Math.Max(0, body.Right - textX - 10), body.Height - 10),
                StringAlignment.Near, StringAlignment.Center, wrap: true, ellipsis: true);
        }
        else if (_doubaoWindows.Length == 0)
        {
            DrawDoubaoEmptyBody(g, th, body);
        }
        else
        {
            DrawDoubaoDataBody(g, th, body);
        }
    }

    void DrawDoubaoHeader(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var iconRect = new RectangleF(rect.X, rect.Y + (rect.Height - 26) / 2f, 26, 26);
        FlyoutArtwork.Draw(g, FlyoutArtwork.DoubaoAppIcon, SR(iconRect));
        var titleX = rect.X + 26 + 8;
        DrawText(g, "豆包", 16f, FontStyle.Bold, th.DoubaoTitle, new RectangleF(titleX, rect.Y, 50, rect.Height), StringAlignment.Near, StringAlignment.Center);

        var membership = _doubaoMembership?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(membership))
        {
            var pillX = titleX + TextWidth(g, "豆包", 16f, FontStyle.Bold) + 8;
            var pillW = TextWidth(g, membership, 10f, FontStyle.Bold) + 16;
            if (pillX + pillW < rect.Right - 76)
            {
                var pill = new RectangleF(pillX, rect.Y + (rect.Height - 22) / 2f, pillW, 22);
                FillRound(g, pill, 11f, th.DoubaoPillBg);
                if (th.DoubaoPillBorder.A > 0) StrokeRoundInside(g, pill, 11f, th.DoubaoPillBorder, 0.8f);
                DrawText(g, membership, 10f, FontStyle.Bold, th.DoubaoPillText, new RectangleF(pill.X + 8, pill.Y, pill.Width - 16, pill.Height), StringAlignment.Center, StringAlignment.Center, ellipsis: true);
            }
        }

        if (!string.IsNullOrWhiteSpace(_doubaoError))
        {
            const string label = "重新登录";
            var tw = TextWidth(g, label, 10.2f, FontStyle.Bold);
            var pw = 10 + 11 + 4 + tw + 10;
            var btn = new RectangleF(rect.Right - pw, rect.Y + (rect.Height - 26) / 2f, pw, 26);
            FillRound(g, btn, 13f, th.DoubaoReloginBg);
            if (_hover == "doubaologin") FillRound(g, btn, 13f, WithAlpha(th.DoubaoAccent, th.Dark ? 0.20 : 0.10));
            if (th.DoubaoReloginBorder.A > 0) StrokeRoundInside(g, btn, 13f, th.DoubaoReloginBorder, 0.8f);
            DrawLoginIcon(g, th.DoubaoReloginText, new RectangleF(btn.X + 10, btn.Y + (btn.Height - 11) / 2f, 11, 11));
            DrawText(g, label, 10.2f, FontStyle.Bold, th.DoubaoReloginText,
                new RectangleF(btn.X + 10 + 11 + 4, btn.Y, tw + 2, btn.Height), StringAlignment.Near, StringAlignment.Center, ellipsis: false);
            AddHit("doubaologin", new RectangleF(btn.X - 3, btn.Y - 4, btn.Width + 6, btn.Height + 8));
        }
        else if (!string.IsNullOrWhiteSpace(_doubaoLabel))
        {
            DrawText(g, _doubaoLabel, 10.5f, FontStyle.Regular, th.DoubaoAccount,
                new RectangleF(rect.X + 110, rect.Y, rect.Width - 110, rect.Height), StringAlignment.Far, StringAlignment.Center, ellipsis: true);
        }
    }

    void DrawLoginIcon(Graphics g, Color color, RectangleF rect)
    {
        var x = rect.X; var y = rect.Y; var w = rect.Width; var h = rect.Height;
        using var pen = new Pen(color, Math.Max(1f, S(1.15f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, SP(x + w * 0.22f, y + h * 0.50f), SP(x + w * 0.86f, y + h * 0.50f));
        g.DrawLines(pen, [SP(x + w * 0.62f, y + h * 0.26f), SP(x + w * 0.86f, y + h * 0.50f), SP(x + w * 0.62f, y + h * 0.74f)]);
        using var path = new GraphicsPath();
        path.AddArc(SR(new RectangleF(x + w * 0.08f, y + h * 0.14f, w * 0.58f, h * 0.72f)), 40, 280);
        g.DrawPath(pen, path);
    }

    void DrawWarnIcon(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var cx = rect.X + rect.Width / 2f;
        var cy = rect.Y + rect.Height / 2f;
        var color = th.DoubaoErrorIcon;
        using var pen = new Pen(color, Math.Max(1f, S(1.35f))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawEllipse(pen, S(cx - 6.8f), S(cy - 6.8f), S(13.6f), S(13.6f));
        g.DrawLine(pen, SP(cx, cy - 3.2f), SP(cx, cy + 0.6f));
        using var dot = new SolidBrush(color);
        g.FillEllipse(dot, S(cx - 0.9f), S(cy + 2.3f), S(1.8f), S(1.8f));
    }

    UsageWindow? PickDoubaoHeadline()
    {
        foreach (var key in new[] { "1m", "package", "7d", "5h" })
        {
            foreach (var window in _doubaoWindows)
                if (window.Key == key) return window;
        }
        return _doubaoWindows.Length > 0 ? _doubaoWindows[0] : null;
    }

    void DrawDoubaoEmptyBody(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        const float leftW = 124f;
        DrawText(g, "—", 34f, FontStyle.Bold, th.DoubaoLabel, new RectangleF(rect.X, rect.Y, leftW, 41), StringAlignment.Near, StringAlignment.Center);
        var mascot = new RectangleF(rect.X + leftW - 42, rect.Y + 1, 42, 42);
        FlyoutArtwork.Draw(g, FlyoutArtwork.Mascot, SR(mascot), 1f);
        DrawText(g, "剩余额度", 11.3f, FontStyle.Regular, th.DoubaoLabel, new RectangleF(rect.X, rect.Y + 40, leftW, 14), StringAlignment.Near, StringAlignment.Center);
        DrawBar(g, new RectangleF(rect.X, rect.Y + 59, leftW, 6), 0, DoubaoBarColors, th.DoubaoBarTrack, 3f);

        var rightX = rect.X + leftW + 8;
        var tile = new RectangleF(rightX, rect.Y, Math.Max(0, rect.Right - rightX), rect.Height);
        FillRound(g, tile, 11, th.DoubaoDetailBg);
        if (th.DoubaoDetailBorder.A > 0) StrokeRoundInside(g, tile, 11, th.DoubaoDetailBorder, 0.8f);
        DrawText(g, "等待刷新…", 10.5f, FontStyle.Regular, th.DoubaoDetailCaption, new RectangleF(tile.X + 10, tile.Y, tile.Width - 20, tile.Height), StringAlignment.Center, StringAlignment.Center);
    }

    void DrawDoubaoDataBody(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        const float leftW = 124f;
        var headline = PickDoubaoHeadline();
        if (headline is null) { DrawDoubaoEmptyBody(g, th, rect); return; }
        var others = _doubaoWindows.Where(w => !ReferenceEquals(w, headline)).ToArray();
        if (others.Length == _doubaoWindows.Length)
            others = _doubaoWindows.Where(w => w.Key != headline.Key).ToArray();

        var unlimited = headline.Unlimited;
        var remaining = unlimited ? 100 : Math.Clamp(100 - headline.UsedPercent, 0, 100);

        var numberRect = new RectangleF(rect.X, rect.Y - 1, leftW - 44, 41);
        if (unlimited)
        {
            DrawText(g, "不限量", 23f, FontStyle.Bold, th.DoubaoNumber, new RectangleF(rect.X, rect.Y + 2, leftW - 42, 38), StringAlignment.Near, StringAlignment.Center);
        }
        else
        {
            var big = BigNumber(remaining);
            var bigW = TextWidth(g, big, 36f, FontStyle.Bold);
            DrawText(g, big, 36f, FontStyle.Bold, th.DoubaoNumber, new RectangleF(numberRect.X, numberRect.Y, numberRect.Width, numberRect.Height), StringAlignment.Near, StringAlignment.Center);
            DrawText(g, "%", 16f, FontStyle.Bold, th.DoubaoLabel, new RectangleF(numberRect.X + bigW + 1.5f, rect.Y + 8, 26, 28), StringAlignment.Near, StringAlignment.Center);
        }
        var mascot = new RectangleF(rect.X + leftW - 42, rect.Y + 2.5f, 42, 42);
        FlyoutArtwork.Draw(g, FlyoutArtwork.Mascot, SR(mascot), 1f);
        DrawText(g, "剩余额度", 11.3f, FontStyle.Regular, th.DoubaoLabel, new RectangleF(rect.X, rect.Y + 40, leftW, 14), StringAlignment.Near, StringAlignment.Center);
        DrawBar(g, new RectangleF(rect.X, rect.Y + 59, leftW, 6), remaining / 100.0, DoubaoBarColors, th.DoubaoBarTrack, 3f);

        var rightX = rect.X + leftW + 8;
        var rightW = Math.Max(0, rect.Right - rightX);
        var right = new RectangleF(rightX, rect.Y, rightW, rect.Height);
        if (others.Length <= 1)
            DrawDoubaoDetailTile(g, th, right, others.Length == 1 ? others[0] : headline);
        else
            DrawDoubaoDetailRows(g, th, right, others);
    }

    void DrawDoubaoDetailTile(Graphics g, FlyoutTheme th, RectangleF rect, UsageWindow window)
    {
        FillRound(g, rect, 11, th.DoubaoDetailBg);
        if (th.DoubaoDetailBorder.A > 0) StrokeRoundInside(g, rect, 11, th.DoubaoDetailBorder, 0.8f);

        var px = rect.X + 9;
        var py = rect.Y + 7;
        var cw = Math.Max(0, rect.Width - 18);
        DrawText(g, DoubaoWindowLabel(window), 11.2f, FontStyle.Bold, th.DoubaoDetailLabel,
            new RectangleF(px, py, cw, 15), StringAlignment.Near, StringAlignment.Center);
        var caption = DoubaoWindowCaption(window);
        if (!string.IsNullOrWhiteSpace(caption))
        {
            var capW = Math.Min(cw * 0.5f, TextWidth(g, caption, 9f, FontStyle.Regular));
            DrawText(g, caption, 9f, FontStyle.Regular, th.DoubaoDetailCaption,
                new RectangleF(rect.Right - 9 - capW, py, capW, 13), StringAlignment.Far, StringAlignment.Center);
        }
        var valueY = py + 15;
        if (window.Unlimited)
        {
            DrawText(g, "不限量", 20.5f, FontStyle.Bold, th.DoubaoDetailValue,
                new RectangleF(px, valueY, cw, 25), StringAlignment.Near, StringAlignment.Center);
        }
        else
        {
            var remaining = Math.Clamp(100 - window.UsedPercent, 0, 100);
            var val = BigNumber(remaining) + "%";
            DrawText(g, val, 20.5f, FontStyle.Bold, th.DoubaoDetailValue,
                new RectangleF(px, valueY, cw, 25), StringAlignment.Near, StringAlignment.Center);
            var valW = TextWidth(g, val, 20.5f, FontStyle.Bold);
            DrawText(g, "剩余", 10f, FontStyle.Regular, th.DoubaoDetailCaption,
                new RectangleF(px + valW + 2, valueY + 5, 40, 17), StringAlignment.Near, StringAlignment.Center);
            var used = UsedText(window);
            if (!string.IsNullOrWhiteSpace(used))
                DrawText(g, used, 9.5f, FontStyle.Regular, th.DoubaoDetailSub,
                    new RectangleF(px + cw - 90, valueY + 5, 90, 17), StringAlignment.Far, StringAlignment.Center);
        }
        var frac = window.Unlimited ? 1 : Math.Clamp(100 - window.UsedPercent, 0, 100) / 100.0;
        DrawBar(g, new RectangleF(px, rect.Bottom - 7 - 5, cw, 5), frac, DoubaoBarColors, th.DoubaoBarTrack, 5f);
    }

    void DrawDoubaoDetailRows(Graphics g, FlyoutTheme th, RectangleF rect, UsageWindow[] rows)
    {
        FillRound(g, rect, 11, th.DoubaoDetailBg);
        if (th.DoubaoDetailBorder.A > 0) StrokeRoundInside(g, rect, 11, th.DoubaoDetailBorder, 0.8f);

        var px = rect.X + 9;
        var innerW = Math.Max(0, rect.Width - 18);
        var contentH = rows.Length * DoubaoDetailRowH + Math.Max(0, rows.Length - 1) * DoubaoDetailGap;
        var y = rect.Y + Math.Max(DoubaoDetailPad, (rect.Height - contentH) / 2f);
        foreach (var window in rows.Take(4))
        {
            var row = new RectangleF(px, y, innerW, DoubaoDetailRowH);
            using var dot = new SolidBrush(th.DoubaoAccent);
            g.FillEllipse(dot, S(row.X), S(row.Y + 5), S(4), S(4));
            var label = DoubaoRowLabel(window);
            var labelW = Math.Min(innerW * 0.5f, TextWidth(g, label, 10f, FontStyle.Bold));
            DrawText(g, label, 10f, FontStyle.Bold, th.DoubaoDetailLabel,
                new RectangleF(row.X + 8, row.Y, labelW + 2, 14), StringAlignment.Near, StringAlignment.Center, ellipsis: true);
            var caption = DoubaoRowCaption(window);
            var captionX = row.X + 8 + labelW + 3;
            var remText = RemainingText(window);
            var remW = Math.Min(58, TextWidth(g, remText, 10f, FontStyle.Bold) + 2);
            DrawText(g, caption, 8.8f, FontStyle.Regular, th.DoubaoDetailCaption,
                new RectangleF(captionX, row.Y, Math.Max(0, row.Right - remW - captionX - 2), 14), StringAlignment.Near, StringAlignment.Center, ellipsis: true);
            DrawText(g, remText, 10f, FontStyle.Bold, th.DoubaoDetailValue,
                new RectangleF(row.Right - remW, row.Y, remW, 14), StringAlignment.Far, StringAlignment.Center);
            var frac = window.Unlimited ? 1 : Math.Clamp(100 - window.UsedPercent, 0, 100) / 100.0;
            DrawBar(g, new RectangleF(row.X, row.Y + 15.5f, innerW, 3.5f), frac, DoubaoBarColors, th.DoubaoBarTrack, 3.5f);
            y += DoubaoDetailRowH + DoubaoDetailGap;
        }
    }

    // ---------- 底部工具栏 ----------

    void DrawToolbar(Graphics g, FlyoutTheme th, RectangleF rect)
    {
        var items = new List<(string Id, string Icon, string Label)>
        {
            ("copy", "\uE8C8", "复制"),
            ("refresh", "\uE72C", "刷新"),
            ("cloud", "\uE8A5", "明细"),
            ("settings", "\uE713", StatusText.FlyoutSettingsTitle(_error)),
        };
        var bw = (rect.Width - ToolbarGap * (items.Count - 1)) / items.Count;
        using var iconFont = IconFont(ToolbarIconPx);
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var btn = new RectangleF(rect.X + i * (bw + ToolbarGap), rect.Y, bw, rect.Height);
            FillRound(g, btn, 12f, th.ToolbarBg);
            if (_hover == it.Id) FillRound(g, btn, 12f, th.ToolbarHoverBg);
            if (th.ToolbarBorder.A > 0) StrokeRoundInside(g, btn, 12f, th.ToolbarBorder, 0.8f);

            var label = it.Label;
            if (string.IsNullOrWhiteSpace(label)) label = "设置";
            var labelW = TextWidth(g, label, ToolbarLabelPx, FontStyle.Bold);
            var iconW = iconFont is not null ? ToolbarIconPx : 0f;
            var totalW = iconW + (iconFont is not null ? ToolbarContentGap : 0f) + labelW;
            if (totalW > btn.Width - 8) totalW = btn.Width - 8;
            var startX = btn.X + Math.Max(3, (btn.Width - totalW) / 2f);
            if (iconFont is not null)
            {
                using var brush = new SolidBrush(th.ToolbarIcon);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                var iconRect = new RectangleF(startX - 1, btn.Y, iconW + 2, btn.Height);
                g.DrawString(it.Icon, iconFont, brush, SR(iconRect), sf);
                startX += iconW + ToolbarContentGap;
            }
            DrawText(g, label, ToolbarLabelPx, FontStyle.Bold, th.ToolbarText,
                new RectangleF(startX, btn.Y, Math.Max(0, btn.Right - 4 - startX), btn.Height), StringAlignment.Near, StringAlignment.Center, ellipsis: true);
            AddHit(it.Id, btn);
        }
    }

    // ---------- 豆包文案 ----------

    static string DoubaoWindowCaption(UsageWindow window)
    {
        var precise = PreciseLocalDateTime(window.ResetAt);
        if (window.IsCurrentPeriod)
        {
            if (precise.Length > 0) return precise + " 重置";
            var text = UsageParser.DoubaoResetText(window);
            if (text.StartsWith("· ", StringComparison.Ordinal)) text = text[2..];
            return text.Length == 0 ? "开始使用后计时" : text;
        }
        if (window.Key == "incentive" && precise.Length > 0) return precise + " 到期";
        return "";
    }

    static string DoubaoRowCaption(UsageWindow window)
    {
        var precise = PreciseLocalDateTime(window.ResetAt);
        if (precise.Length > 0)
        {
            if (window.IsCurrentPeriod) return precise + " 重置";
            if (window.Key == "incentive") return precise;
            return precise;
        }
        return DoubaoWindowCaption(window);
    }

    static string DoubaoWindowLabel(UsageWindow window)
    {
        if (window.Count is > 1) return $"{window.Label}（{window.Count.Value} 项）";
        return window.Label;
    }

    static string DoubaoRowLabel(UsageWindow window)
    {
        if (window.Count is > 1)
        {
            var shortLabel = window.Label.Replace("额度", "");
            return $"{shortLabel}（{window.Count.Value} 项）";
        }
        return window.Label;
    }

    static string RemainingText(UsageWindow window)
    {
        if (window.Unlimited) return "不限量";
        if (window.Exhausted) return "已用完";
        var remaining = Math.Clamp(100 - window.UsedPercent, 0, 100);
        return "剩 " + Percent(remaining, window.LessThanOnePercent);
    }

    static string UsedText(UsageWindow window)
    {
        if (window.Unlimited) return "不限量";
        return "已用 " + Percent(window.UsedPercent, window.LessThanOnePercent);
    }

    static string PreciseLocalDateTime(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "";
        var parsed = AccountSync.ParseIso(iso);
        if (parsed is null) return "";
        var local = parsed.Value.ToLocalTime();
        return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    static string BigNumber(double value)
    {
        var rounded = Math.Round(Math.Clamp(value, 0, 100), 1);
        if (Math.Abs(rounded - Math.Round(rounded)) < 0.0001)
            return ((int)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
        return rounded.ToString("0.#", CultureInfo.InvariantCulture);
    }

    static string Percent(double value, bool lessThanOne)
    {
        var clamped = Math.Clamp(value, 0, 100);
        if (lessThanOne && clamped > 0 && clamped < 1) return "<1%";
        var rounded = Math.Round(clamped, 1);
        var text = Math.Abs(rounded - Math.Round(rounded)) < 0.0001
            ? ((int)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture)
            : rounded.ToString("0.#", CultureInfo.InvariantCulture);
        return text + "%";
    }

    static string ShortClock(string? iso)
    {
        var local = AccountSync.ParseIso(iso)?.ToLocalTime();
        return local is null ? "" : local.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    // ---------- 趋势样式持久化 ----------

    static string TrendStylePath()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CursorRemain");
            return Path.Combine(dir, "flyout_chart_style.txt");
        }
        catch
        {
            return "";
        }
    }

    static string LoadTrendStyle()
    {
        try
        {
            var path = TrendStylePath();
            if (path.Length > 0 && File.Exists(path))
            {
                var text = File.ReadAllText(path).Trim();
                if (text == "line") return "line";
            }
        }
        catch { }
        return "bars";
    }

    void SaveTrendStyle()
    {
        try
        {
            var path = TrendStylePath();
            if (path.Length == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, _trendStyle);
        }
        catch { }
    }

    void SetTrendStyle(string style)
    {
        if (_trendStyle == style) return;
        _trendStyle = style;
        SaveTrendStyle();
        Invalidate();
    }

    // ---------- Win32 ----------

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _activateTimer.Dispose();
            _holdTimer.Dispose();
            _hideTimer.Dispose();
            _shadow?.Dispose();
            _shadow = null;
            foreach (var font in _fonts.Values) font.Dispose();
            _fonts.Clear();
        }
        base.Dispose(disposing);
    }
}
