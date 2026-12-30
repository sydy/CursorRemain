using System.Runtime.InteropServices;
using CursorTokenCore;

namespace CursorRemain;

enum FloatingQuotaBarSide
{
    Left,
    Right,
}

/// <summary>
/// 方案 D「纯线无底」的 Windows 尺寸与停靠规则，与 macOS FloatingQuotaBarLayout 对齐：
/// 窗口宽度 16pt、仅作贴边透明点击热区；视觉上 Cursor / 豆包各一条 1pt 发丝线，
/// 以低透明度同色底线表示满格范围，不画突出边界的刻度；两条线总高度与简洁进度窗一致并上下对齐。
/// </summary>
static class FloatingQuotaBarLayout
{
    public const float Width = 16f;
    public const float EdgeMargin = 8f;
    /// <summary>贴边发丝线线宽：逻辑像素 1pt（225% 缩放下为 2 个物理像素）；进度窗内使用更易读的圆角胶囊条。</summary>
    public const float LineWidth = 1f;
    /// <summary>满格底线不透明度：只保留极淡的完整范围，不额外突出任何边界。</summary>
    public const float TrackOpacity = 0.22f;
    /// <summary>截至满格进度的不透明度。</summary>
    public const float FillOpacity = 0.92f;
    /// <summary>两条平台进度线之间的间距，与进度窗行间距保持一致的节奏。</summary>
    public const float BarGap = 20f;

    /// <summary>整组高度直接取简洁进度窗高度（双平台 132pt / 单平台 76pt），保证贴边条与进度窗上下对齐。</summary>
    public static float StackHeight(bool showsDoubao) => FloatingProgressLayout.Height(showsDoubao);

    /// <summary>Cursor / 豆包共用同一满格长度，两条进度线进度比例可直接比较。</summary>
    public static float BarLength(bool showsDoubao) =>
        showsDoubao ? (StackHeight(true) - BarGap) / 2f : StackHeight(false);

    public static Rectangle Frame(Rectangle workArea, int pixelHeight, FloatingQuotaBarSide side, float scale)
    {
        var width = Math.Max(1, (int)Math.Round(Width * scale));
        var height = Math.Max(1, pixelHeight);
        var margin = (int)Math.Round(EdgeMargin * scale);
        var x = side == FloatingQuotaBarSide.Right ? workArea.Right - width : workArea.Left;
        int y;
        if (height <= workArea.Height - margin * 2)
        {
            y = workArea.Top + (workArea.Height - height) / 2;
            y = Math.Clamp(y, workArea.Top + margin, Math.Max(workArea.Top + margin, workArea.Bottom - margin - height));
        }
        else
        {
            y = workArea.Top;
        }
        return new Rectangle(x, y, width, height);
    }
}

/// <summary>单个平台在悬浮条与简洁进度窗中共用的进度和文案。</summary>
readonly record struct FloatingBarPlatformMetric(double Progress, string? Prefix, string Value, bool Waiting, int Lap = 0)
{
    /// <summary>已走完的整圈数：每走满 100% 加一圈，进度归零并切换配色继续累计。</summary>
    public bool UsesAlternatePalette => Lap % 2 == 1;
    public string DisplayText => string.IsNullOrEmpty(Prefix) ? Value : $"{Prefix} {Value}";
}

/// <summary>贴边条与进度窗共用的平台配色；每走满一圈在常规色与换色配色之间切换。</summary>
static class FloatingBarPalette
{
    /// <summary>返回 (顶部/右侧亮色, 底部/左侧深色)。</summary>
    public static (Color Top, Color Bottom) Colors(bool isDoubao, bool alternate)
    {
        if (isDoubao)
        {
            return alternate
                ? (Color.FromArgb(0x6E, 0xE7, 0xB7), Color.FromArgb(0x11, 0xB9, 0x81))
                : (Color.FromArgb(0xFF, 0xC0, 0x70), Color.FromArgb(0xE1, 0x94, 0x3E));
        }
        return alternate
            ? (Color.FromArgb(0xC4, 0xA5, 0xFF), Color.FromArgb(0x7A, 0x5C, 0xFF))
            : (Color.FromArgb(0x46, 0xC4, 0xFF), Color.FromArgb(0x2C, 0x84, 0xFF));
    }
}

/// <summary>悬浮条与简洁进度窗共用的数据口径，与 macOS FloatingBarSnapshot 保持一致。</summary>
sealed record FloatingBarSnapshot(
    bool ShowsDoubao,
    FloatingBarPlatformMetric Cursor,
    FloatingBarPlatformMetric Doubao)
{
    public string SummaryText
    {
        get
        {
            var parts = new List<string> { "Cursor " + Cursor.DisplayText };
            if (ShowsDoubao) parts.Add("豆包 " + Doubao.DisplayText);
            return string.Join(" · ", parts);
        }
    }

    public static FloatingBarSnapshot Build(AppConfig cfg, UsageSnapshot? usage, UsageSnapshot? doubaoUsage)
    {
        var showsDoubao = cfg.ActiveDoubaoAccount is not null;
        if (AppConfig.NormalizeFloatingBarMetric(cfg.FloatingBarMetric) == "count")
        {
            var cursorId = cfg.DisplayAccount?.Id ?? cfg.ActiveAccountId;
            var cursorCount = CloudUsageCache.TodayCursorCount(cursorId);
            var cursorTarget = AppConfig.NormalizeFloatingBarDailyTarget(cfg.FloatingBarCursorDailyTarget);
            var cursorCycle = CountCycle(cursorCount, cursorTarget);
            var cursor = new FloatingBarPlatformMetric(
                cursorCycle.Progress,
                "今日",
                $"{cursorCount}/{cursorTarget} 次",
                false,
                cursorCycle.Lap);

            var doubaoId = cfg.ActiveDoubaoAccount?.Id ?? cfg.ActiveDoubaoAccountId;
            var doubaoCount = CloudUsageCache.TodayDoubaoCount(doubaoId);
            var doubaoTarget = AppConfig.NormalizeFloatingBarDailyTarget(cfg.FloatingBarDoubaoDailyTarget);
            var doubaoCycle = showsDoubao ? CountCycle(doubaoCount, doubaoTarget) : (Progress: 0.0, Lap: 0);
            var doubao = new FloatingBarPlatformMetric(
                doubaoCycle.Progress,
                "今日",
                $"{doubaoCount}/{doubaoTarget} 次",
                false,
                doubaoCycle.Lap);
            return new FloatingBarSnapshot(showsDoubao, cursor, doubao);
        }

        var cursorMetric = new FloatingBarPlatformMetric(0, null, "等待刷新", true);
        if (usage is not null)
        {
            if (usage.IsUnlimited)
                cursorMetric = new FloatingBarPlatformMetric(1, null, "不限量", false);
            else
                cursorMetric = new FloatingBarPlatformMetric(
                    Math.Clamp(usage.RemainingPercent / 100.0, 0.0, 1.0),
                    "剩余",
                    BigNumber(usage.RemainingPercent) + "%",
                    false);
        }

        var doubaoMetric = new FloatingBarPlatformMetric(0, null, "等待刷新", true);
        if (showsDoubao)
        {
            if (FlyoutForm.PickDoubaoHeadline(doubaoUsage?.Windows ?? []) is { } headline)
            {
                if (headline.Unlimited)
                    doubaoMetric = new FloatingBarPlatformMetric(1, null, "不限量", false);
                else
                {
                    var remaining = Math.Clamp(100 - headline.UsedPercent, 0, 100);
                    doubaoMetric = new FloatingBarPlatformMetric(
                        remaining / 100.0,
                        "剩余",
                        BigNumber(remaining) + "%",
                        false);
                }
            }
            else if (doubaoUsage is not null)
            {
                if (doubaoUsage.IsUnlimited)
                    doubaoMetric = new FloatingBarPlatformMetric(1, null, "不限量", false);
                else
                    doubaoMetric = new FloatingBarPlatformMetric(
                        Math.Clamp(doubaoUsage.RemainingPercent / 100.0, 0.0, 1.0),
                        "剩余",
                        BigNumber(doubaoUsage.RemainingPercent) + "%",
                        false);
            }
        }
        return new FloatingBarSnapshot(showsDoubao, cursorMetric, doubaoMetric);
    }

    /// <summary>将今日已用次数拆成当前这一圈的进度和已完成的圈数：走满目标次数即归零、换色并继续下一圈。</summary>
    public static (double Progress, int Lap) CountCycle(int count, int target)
    {
        var safeTarget = Math.Max(1, target);
        var safeCount = Math.Max(0, count);
        return ((double)(safeCount % safeTarget) / safeTarget, safeCount / safeTarget);
    }

    static string BigNumber(double value)
    {
        var rounded = Math.Round(Math.Clamp(value, 0, 100), 1);
        if (Math.Abs(rounded - Math.Round(rounded)) < 0.0001)
            return ((int)Math.Round(rounded)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return rounded.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    }
}

readonly record struct FloatingBarVisualState(
    float TotalHeight,
    float CursorHeight,
    float DoubaoTop,
    float DoubaoHeight,
    bool ShowsDoubao,
    double CursorProgress,
    double DoubaoProgress,
    int CursorLap = 0,
    int DoubaoLap = 0);

/// <summary>
/// 方案 D「纯线无底」窗口：逐像素透明，无图标、无轨道、无光晕，只画 1pt 发丝线。
/// 每条线先铺一条 22% 不透明度的同色满格底线，再按当前进度叠加以渐变色填充；不画会突出边界的刻度。
/// Cursor 与豆包两条线等长且整体高度与简洁进度窗一致，与进度窗上下对齐。
/// 透明热区始终可点击，点击弹出与发丝线呼应的简洁进度窗。
/// </summary>
sealed class FloatingQuotaBarForm : Form
{
    const int WsPopup = unchecked((int)0x80000000);
    const int WsExLayered = 0x00080000;
    const int WsExToolwindow = 0x00000080;
    const int WsExNoactivate = 0x08000000;
    const int SwpNoSize = 0x0001;
    const int SwpNoMove = 0x0002;
    const int SwpNoActivate = 0x0010;
    static readonly IntPtr HwndTopmost = new(-1);

    FloatingBarVisualState _state;
    FloatingQuotaBarSide _side = FloatingQuotaBarSide.Right;
    double _opacity = 1.0;
    Bitmap? _bitmap;
    string _renderKey = "";
    Rectangle _appliedBounds;

    public event Action? BarClicked;

    public FloatingQuotaBarSide Side => _side;
    public Rectangle AppliedBounds => _appliedBounds;

    protected override bool ShowWithoutActivation => true;

    public FloatingQuotaBarForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        TabStop = false;
        Cursor = Cursors.Hand;
        AccessibleName = "悬浮额度条";
        AccessibleDescription = "点击弹出简洁进度窗";
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style = WsPopup;
            cp.ExStyle |= WsExLayered | WsExToolwindow | WsExNoactivate;
            return cp;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    public void ApplyState(FloatingBarVisualState state, FloatingQuotaBarSide side, double opacity)
    {
        _state = state;
        _side = side;
        _opacity = AppConfig.NormalizeFloatingBarOpacity(opacity);
        if (!IsHandleCreated) CreateHandle();
        UpdateSurface(forceRender: false);
    }

    public void ResetRenderCache()
    {
        _renderKey = "";
        if (IsHandleCreated && !_appliedBounds.IsEmpty)
            UpdateSurface(forceRender: true);
    }

    public void HideBar()
    {
        if (IsDisposed) return;
        if (Visible) Hide();
    }

    void UpdateSurface(bool forceRender)
    {
        if (IsDisposed || !IsHandleCreated) return;
        var scale = UiLayout.DpiScale(DeviceDpi);
        var work = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromHandle(Handle).WorkingArea;
        var pixelHeight = Math.Max(1, (int)Math.Round(Math.Max(1f, _state.TotalHeight) * scale));
        var bounds = FloatingQuotaBarLayout.Frame(work, pixelHeight, _side, scale);
        var key = $"{bounds.Width}x{bounds.Height}@{scale:0.###}:{_side}:{_state.ShowsDoubao}:"
            + $"{_state.TotalHeight:0.##}:{_state.CursorHeight:0.##}:{_state.DoubaoTop:0.##}:{_state.DoubaoHeight:0.##}:"
            + $"{_state.CursorProgress:0.####}:{_state.DoubaoProgress:0.####}:"
            + $"{_state.CursorLap}:{_state.DoubaoLap}";
        if (forceRender || key != _renderKey || _bitmap is null)
        {
            _bitmap?.Dispose();
            _bitmap = RenderBitmap(bounds.Width, bounds.Height, scale);
            _renderKey = key;
        }
        _appliedBounds = bounds;
        Bounds = bounds;
        if (!Visible) Show();
        ApplyLayered(bounds);
        try { SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate); }
        catch { }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left) BarClicked?.Invoke();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _renderKey = "";
        if (Visible) UpdateSurface(forceRender: true);
    }

    Bitmap RenderBitmap(int width, int height, float scale)
    {
        var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        // UpdateLayeredWindow 的逐像素 alpha=0 区域会让鼠标穿透；铺一层 alpha=1/255 的几乎不可见底板，
        // 让整条 16pt 宽的贴边透明热区都可点击（视觉上仍只有最边上一条 1pt 进度线及低透明度满格底线）。
        g.Clear(Color.FromArgb(1, 0, 0, 0));
        // 方案 D：纯线无底，不做抗锯齿柔化，确保 1px 细线锐利、无光晕。
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;

        var barLength = FloatingQuotaBarLayout.BarLength(_state.ShowsDoubao);
        DrawLine(g, width, scale, 0f, barLength, _state.CursorProgress, isDoubao: false, lap: _state.CursorLap);
        if (_state.ShowsDoubao)
        {
            DrawLine(g, width, scale, _state.DoubaoTop, _state.DoubaoHeight, _state.DoubaoProgress, isDoubao: true, lap: _state.DoubaoLap);
        }
        return bmp;
    }

    void DrawLine(Graphics g, int windowWidth, float scale, float top, float height, double progress, bool isDoubao, int lap)
    {
        if (height <= 0f) return;
        // 1pt 发丝线：高 DPI 下按 scale 换算并至少保底 1 个物理像素，对齐整数像素避免发虚。
        // 线条贴屏幕最边缘：右侧贴最右一列像素，左侧贴第 0 列；窗口其余宽度只作透明点击热区。
        var lineWidth = Math.Max(1, (int)Math.Round(FloatingQuotaBarLayout.LineWidth * scale));
        var lineX = _side == FloatingQuotaBarSide.Right ? Math.Max(0, windowWidth - lineWidth) : 0;
        var fullTop = (int)Math.Round(top * scale);
        var fullHeight = Math.Max(1, (int)Math.Round(height * scale));

        var trackAlpha = (int)Math.Round(255 * FloatingQuotaBarLayout.TrackOpacity);
        var fillAlpha = (int)Math.Round(255 * FloatingQuotaBarLayout.FillOpacity);
        var trackRect = new Rectangle(lineX, fullTop, lineWidth, fullHeight);
        var fraction = (float)Math.Clamp(progress, 0, 1);

        void FillVertical(Rectangle rect, Color topColor, Color bottomColor, int alpha)
        {
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                rect,
                Color.FromArgb(alpha, topColor),
                Color.FromArgb(alpha, bottomColor),
                System.Drawing.Drawing2D.LinearGradientMode.Vertical);
            g.FillRectangle(brush, rect);
        }

        if (lap <= 0)
        {
            // 第一圈：先铺极淡满格底线，再按当前进度叠加以原始平台色。
            var (topColor, bottomColor) = FloatingBarPalette.Colors(isDoubao, false);
            FillVertical(trackRect, topColor, bottomColor, trackAlpha);
            if (fraction > 0f)
            {
                var fillHeight = Math.Min(fullHeight, Math.Max(lineWidth, (int)Math.Round(fullHeight * fraction)));
                FillVertical(new Rectangle(lineX, fullTop + fullHeight - fillHeight, lineWidth, fillHeight), topColor, bottomColor, fillAlpha);
            }
            return;
        }

        // 已走满整圈：整条保留上一圈的完整颜色，再从起点把当前这一圈的新颜色叠加在上面。
        var (baseTop, baseBottom) = FloatingBarPalette.Colors(isDoubao, (lap - 1) % 2 == 1);
        FillVertical(trackRect, baseTop, baseBottom, fillAlpha);
        if (fraction <= 0f) return;
        var (overlayTop, overlayBottom) = FloatingBarPalette.Colors(isDoubao, lap % 2 == 1);
        var overlayHeight = Math.Min(fullHeight, Math.Max(lineWidth, (int)Math.Round(fullHeight * fraction)));
        FillVertical(new Rectangle(lineX, fullTop + fullHeight - overlayHeight, lineWidth, overlayHeight), overlayTop, overlayBottom, fillAlpha);
    }

    void ApplyLayered(Rectangle bounds)
    {
        if (_bitmap is null) return;
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        var hBmp = _bitmap.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memDc, hBmp);
        try
        {
            var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
            var src = new POINT { x = 0, y = 0 };
            var dst = new POINT { x = bounds.Left, y = bounds.Top };
            var constantAlpha = (byte)Math.Round(255 * Math.Clamp(_opacity, AppConfig.FloatingBarMinOpacity, 1.0));
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = constantAlpha, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, int flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);
}

/// <summary>悬浮额度条生命周期与几何/进度推算，数据口径与 macOS FloatingQuotaBarController 保持一致。</summary>
sealed class FloatingQuotaBarController : IDisposable
{
    FloatingQuotaBarForm? _form;

    public event Action<FloatingQuotaBarSide>? BarClicked;

    public Rectangle CurrentBounds => _form?.AppliedBounds ?? Rectangle.Empty;
    public FloatingQuotaBarSide CurrentSide => _form?.Side ?? FloatingQuotaBarSide.Right;
    public FloatingBarSnapshot CurrentSnapshot { get; private set; } = new(false, default, default);

    public void Refresh(AppConfig cfg, UsageSnapshot? usage, string? error, UsageSnapshot? doubaoUsage, string? doubaoError, bool flyoutVisible)
    {
        var snapshot = FloatingBarSnapshot.Build(cfg, usage, doubaoUsage);
        CurrentSnapshot = snapshot;
        if (!cfg.FloatingBarEnabled || flyoutVisible)
        {
            Hide();
            return;
        }
        if (_form is null)
        {
            var created = new FloatingQuotaBarForm();
            created.BarClicked += () => BarClicked?.Invoke(created.Side);
            _form = created;
        }

        var showsDoubao = snapshot.ShowsDoubao;
        var barLength = FloatingQuotaBarLayout.BarLength(showsDoubao);
        var doubaoHeight = showsDoubao ? barLength : 0f;
        var doubaoTop = showsDoubao ? barLength + FloatingQuotaBarLayout.BarGap : 0f;
        var totalHeight = FloatingQuotaBarLayout.StackHeight(showsDoubao);
        var state = new FloatingBarVisualState(
            TotalHeight: totalHeight,
            CursorHeight: barLength,
            DoubaoTop: doubaoTop,
            DoubaoHeight: doubaoHeight,
            ShowsDoubao: showsDoubao,
            CursorProgress: snapshot.Cursor.Progress,
            DoubaoProgress: snapshot.Doubao.Progress,
            CursorLap: snapshot.Cursor.Lap,
            DoubaoLap: snapshot.Doubao.Lap);
        var side = string.Equals(AppConfig.NormalizeFloatingBarSide(cfg.FloatingBarSide), "left", StringComparison.Ordinal)
            ? FloatingQuotaBarSide.Left
            : FloatingQuotaBarSide.Right;
        _form.ApplyState(state, side, cfg.FloatingBarOpacity);
    }

    public void Hide()
    {
        _form?.HideBar();
    }

    public void RefreshChrome()
    {
        _form?.ResetRenderCache();
    }

    public void Dispose()
    {
        _form?.Dispose();
        _form = null;
    }
}