using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using CursorTokenCore;

namespace CursorRemain;

/// <summary>
/// 点击贴边发丝线后弹出的简洁进度窗尺寸（1x 逻辑像素），与 macOS FloatingProgressLayout 对齐。
/// 只展示 Cursor / 豆包两行等长横向圆角胶囊进度条，不再弹出完整额度总览浮窗。
/// </summary>
static class FloatingProgressLayout
{
    public const float W = 304f;
    public const float PaddingX = 22f;
    public const float PaddingY = 20f;
    public const float HeaderHeight = 20f;
    public const float HeaderGap = 8f;
    /// <summary>弹窗内圆角胶囊进度条高度（贴边线仍保持 1pt 发丝线，不受此值影响）。</summary>
    public const float BarHeight = 8f;
    public const float RowGap = 20f;
    public const float CornerRadius = 18f;
    public const float GapFromBar = 14f;
    public const float ScreenMargin = 8f;

    public static float Height(bool showsDoubao)
    {
        var row = HeaderHeight + HeaderGap + BarHeight;
        return PaddingY * 2 + row * (showsDoubao ? 2 : 1) + (showsDoubao ? RowGap : 0);
    }
}

/// <summary>
/// 简洁进度窗：云白极简面板 + 与贴边悬浮条同色的圆角胶囊进度条、低透明度满格轨道与等长满格尺度。
/// 窗口与贴边进度条整体同高并上下对齐；点击外部、Esc 或再次点击进度条关闭。
/// </summary>
sealed class FloatingProgressForm : Form
{
    readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 160 };
    readonly Dictionary<(int Key, FontStyle Style), Font> _fonts = [];

    FloatingBarSnapshot _snapshot = new(false, default, default);
    FlyoutShadowWindow? _shadow;
    float _s = 1f;
    Rectangle _barBounds = Rectangle.Empty;
    bool _barOnRight = true;

    FlyoutTheme Theme => new(!UiChrome.UseLightTheme());

    public FloatingProgressForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.PanelBase;
        AccessibleName = "进度窗口";

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!ContainsFocus) Hide();
        };
        Deactivate += (_, _) =>
        {
            if (!Visible) return;
            _hideTimer.Stop();
            _hideTimer.Start();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            _hideTimer.Stop();
            Hide();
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

    public void Render(FloatingBarSnapshot snapshot)
    {
        _snapshot = snapshot;
        BackColor = Theme.PanelBase;
        if (IsHandleCreated) ApplyScaledSize();
        if (Visible) SyncShadow();
        Invalidate();
    }

    public void RefreshChrome()
    {
        BackColor = Theme.PanelBase;
        if (Visible) SyncShadow();
        Invalidate();
    }

    public void ShowBeside(Rectangle barBounds, bool barOnRight)
    {
        _barBounds = barBounds;
        _barOnRight = barOnRight;
        _hideTimer.Stop();
        if (!IsHandleCreated) CreateHandle();
        ApplyScaledSize();
        PlaceBesideBar();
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
        Activate();
        if (IsHandleCreated) SetForegroundWindow(Handle);
    }

    public void Reposition(Rectangle barBounds, bool barOnRight)
    {
        _barBounds = barBounds;
        _barOnRight = barOnRight;
        if (!Visible || barBounds.IsEmpty) return;
        ApplyScaledSize();
        PlaceBesideBar();
        SyncShadow();
    }

    void PlaceBesideBar()
    {
        if (_barBounds.IsEmpty) return;
        var work = Screen.FromRectangle(_barBounds).WorkingArea;
        var margin = (int)Math.Round(FloatingProgressLayout.ScreenMargin * _s);
        var gap = (int)Math.Round(FloatingProgressLayout.GapFromBar * _s);
        var x = _barOnRight ? _barBounds.Left - gap - Width : _barBounds.Right + gap;
        var minX = work.Left + margin;
        var maxX = Math.Max(minX, work.Right - margin - Width);
        x = Math.Clamp(x, minX, maxX);
        var minY = work.Top + margin;
        var maxY = Math.Max(minY, work.Bottom - margin - Height);
        var y = _barBounds.Top + (_barBounds.Height - Height) / 2;
        y = Math.Clamp(y, minY, maxY);
        Location = new Point(x, y);
    }

    void SyncShadow()
    {
        if (IsDisposed || !IsHandleCreated) return;
        _shadow ??= new FlyoutShadowWindow();
        _shadow.Sync(this, Theme.Dark, FloatingProgressLayout.CornerRadius);
    }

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
        e.Graphics.Clear(Theme.PanelBase);
    }

    void ApplyScaledSize()
    {
        _s = UiLayout.DpiScale(DeviceDpi);
        var w = Math.Max(1, (int)Math.Round(FloatingProgressLayout.W * _s));
        var h = Math.Max(1, (int)Math.Round(FloatingProgressLayout.Height(_snapshot.ShowsDoubao) * _s));
        ClientSize = new Size(w, h);
        ApplyRoundedRegion();
    }

    void ApplyRoundedRegion()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        var radius = (int)Math.Round(FloatingProgressLayout.CornerRadius * UiLayout.DpiScale(DeviceDpi));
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

    float TextWidth(Graphics g, string? text, float px, FontStyle style = FontStyle.Regular)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        using var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap };
        return g.MeasureString(text, GetFont(px, style), int.MaxValue, sf).Width / _s;
    }

    void DrawText(Graphics g, string? text, float px, FontStyle style, Color color, RectangleF dRect,
        StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool ellipsis = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var brush = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = h,
            LineAlignment = v,
            Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        g.DrawString(text, GetFont(px, style), brush, SR(dRect), sf);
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

    void DrawPanelBackdrop(Graphics g, FlyoutTheme th)
    {
        var full = new RectangleF(0, 0, FloatingProgressLayout.W, FloatingProgressLayout.Height(_snapshot.ShowsDoubao));
        var state = g.Save();
        using (var clip = RoundRect(SR(full), S(FloatingProgressLayout.CornerRadius))) g.SetClip(clip, CombineMode.Intersect);
        using (var baseBrush = new SolidBrush(th.PanelBase)) g.FillRectangle(baseBrush, SR(full));
        RadialGlow(g, 54, 42, 225, 138, th.PanelGlowBlue, FlyoutTheme.ClearColor);
        RadialGlow(g, full.Right - 10, full.Bottom - 10, 205, 138, th.PanelGlowGold, FlyoutTheme.ClearColor);
        g.Restore(state);
        StrokeRoundInside(g, full, FloatingProgressLayout.CornerRadius, th.PanelOuterBorder, 1f);
    }

    void DrawProgressBar(Graphics g, RectangleF designRect, double progress, bool isDoubao, int lap)
    {
        var full = SR(designRect);
        var radius = full.Height / 2f;
        var fraction = (float)Math.Clamp(progress, 0, 1);
        var trackAlpha = (int)Math.Round(255 * FloatingQuotaBarLayout.TrackOpacity);
        var fillAlpha = (int)Math.Round(255 * FloatingQuotaBarLayout.FillOpacity);

        void FillRounded(RectangleF rect, Color leftColor, Color rightColor, int alpha)
        {
            using var path = RoundRect(rect, radius);
            using var brush = new LinearGradientBrush(
                rect,
                Color.FromArgb(alpha, leftColor),
                Color.FromArgb(alpha, rightColor),
                LinearGradientMode.Horizontal)
            { WrapMode = WrapMode.TileFlipXY };
            g.FillPath(brush, path);
        }

        var trackRect = new RectangleF(full.X, full.Y, full.Width, full.Height);
        if (lap <= 0)
        {
            // 第一圈：8pt 圆角胶囊轨道（22% 不透明度）上叠加以原始平台色填充。
            var (normalTop, normalBottom) = FloatingBarPalette.Colors(isDoubao, false);
            FillRounded(trackRect, normalBottom, normalTop, trackAlpha);
            if (fraction <= 0f) return;
            var fillW = Math.Min(full.Width, Math.Max(full.Height, full.Width * fraction));
            FillRounded(new RectangleF(full.X, full.Y, fillW, full.Height), normalBottom, normalTop, fillAlpha);
            return;
        }

        // 已走满整圈：整条保留上一圈的完整颜色，再从起点把当前这一圈的新颜色叠加在上面。
        var (baseTop, baseBottom) = FloatingBarPalette.Colors(isDoubao, (lap - 1) % 2 == 1);
        FillRounded(trackRect, baseBottom, baseTop, fillAlpha);
        if (fraction <= 0f) return;
        var (overlayTop, overlayBottom) = FloatingBarPalette.Colors(isDoubao, lap % 2 == 1);
        var overlayW = Math.Min(full.Width, Math.Max(full.Height, full.Width * fraction));
        FillRounded(new RectangleF(full.X, full.Y, overlayW, full.Height), overlayBottom, overlayTop, fillAlpha);
    }

    void DrawMetricRow(Graphics g, FlyoutTheme th, RectangleF rect, string name, FloatingBarPlatformMetric metric, bool isDoubao)
    {
        var header = new RectangleF(rect.X, rect.Y, rect.Width, FloatingProgressLayout.HeaderHeight);
        DrawText(g, name, 13f, FontStyle.Bold, th.HeaderTitle, header, StringAlignment.Near, StringAlignment.Center, ellipsis: false);

        var valueW = TextWidth(g, metric.Value, 13f, FontStyle.Bold);
        var valueColor = metric.Waiting ? th.HeaderSubtitle : th.HeaderTitle;
        DrawText(g, metric.Value, 13f, FontStyle.Bold, valueColor,
            new RectangleF(header.Right - valueW - 4, header.Y - 0.5f, valueW + 4, header.Height),
            StringAlignment.Far, StringAlignment.Center, ellipsis: false);

        if (!string.IsNullOrEmpty(metric.Prefix))
        {
            var prefixW = TextWidth(g, metric.Prefix, 11f, FontStyle.Regular);
            var prefixRight = header.Right - valueW - 5f;
            DrawText(g, metric.Prefix, 11f, FontStyle.Regular, th.HeaderSubtitle,
                new RectangleF(prefixRight - prefixW - 4, header.Y + 1f, prefixW + 4, header.Height),
                StringAlignment.Far, StringAlignment.Center, ellipsis: false);
        }

        var barRect = new RectangleF(
            rect.X,
            rect.Y + FloatingProgressLayout.HeaderHeight + FloatingProgressLayout.HeaderGap,
            rect.Width,
            FloatingProgressLayout.BarHeight);
        DrawProgressBar(g, barRect, metric.Progress, isDoubao, lap: metric.Lap);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var th = Theme;
        _s = UiLayout.DpiScale(DeviceDpi);
        DrawPanelBackdrop(g, th);

        var x = FloatingProgressLayout.PaddingX;
        var w = FloatingProgressLayout.W - FloatingProgressLayout.PaddingX * 2;
        var y = FloatingProgressLayout.PaddingY;
        var rowH = FloatingProgressLayout.HeaderHeight + FloatingProgressLayout.HeaderGap + FloatingProgressLayout.BarHeight;
        DrawMetricRow(g, th, new RectangleF(x, y, w, rowH), "Cursor", _snapshot.Cursor, isDoubao: false);
        if (_snapshot.ShowsDoubao)
        {
            y += rowH + FloatingProgressLayout.RowGap;
            DrawMetricRow(g, th, new RectangleF(x, y, w, rowH), "豆包", _snapshot.Doubao, isDoubao: true);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hideTimer.Dispose();
            foreach (var font in _fonts.Values) font.Dispose();
            _fonts.Clear();
            _shadow?.Dispose();
            _shadow = null;
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);
}