using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CursorTokenCore;

namespace CursorRemain;

/// <summary>
/// 独立的分层外阴影窗口：主浮窗使用 26px 圆角 Region 裁剪，系统 CS_DROPSHADOW 不会跟随圆角，
/// 这里用逐像素 alpha 的 WS_EX_LAYERED 窗口在主浮窗后方绘制平滑的柔和投影。
/// </summary>
sealed class FlyoutShadowWindow : Form
{
    const int WsPopup = unchecked((int)0x80000000);
    const int WsExLayered = 0x00080000;
    const int WsExTransparent = 0x00000020;
    const int WsExToolwindow = 0x00000080;
    const int WsExNoactivate = 0x08000000;
    const int SwpNoSize = 0x0001;
    const int SwpNoMove = 0x0002;
    const int SwpNoActivate = 0x0010;
    const int SwpNoSendChanging = 0x0400;

    // 1x 设计尺寸。
    const float MarginLogical = 32f;
    const float SpreadLogical = 22f;
    const float OffsetYLogical = 8f;
    const float CornerLogical = 26f;

    Bitmap? _bitmap;
    string _cacheKey = "";
    float _cornerLogical = CornerLogical;

    protected override bool ShowWithoutActivation => true;

    public FlyoutShadowWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        TabStop = false;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style = WsPopup;
            cp.ExStyle |= WsExLayered | WsExTransparent | WsExToolwindow | WsExNoactivate;
            return cp;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    public void Sync(Form owner, bool dark, float cornerLogical = CornerLogical)
    {
        if (owner.IsDisposed || !owner.IsHandleCreated || owner.Width <= 0 || owner.Height <= 0) return;
        _cornerLogical = Math.Max(2f, cornerLogical);
        var scale = UiLayout.DpiScale(owner.DeviceDpi);
        var margin = (int)Math.Ceiling(MarginLogical * scale);
        var bounds = new Rectangle(owner.Left - margin, owner.Top - margin, owner.Width + margin * 2, owner.Height + margin * 2);
        var key = $"{owner.Width}x{owner.Height}@{owner.DeviceDpi}:{dark}:{_cornerLogical:0.##}";
        if (key != _cacheKey || _bitmap is null)
        {
            _bitmap?.Dispose();
            _bitmap = RenderShadow(bounds.Width, bounds.Height, owner.Width, owner.Height, scale, dark, _cornerLogical);
            _cacheKey = key;
        }

        if (!IsHandleCreated) CreateHandle();
        Bounds = bounds;
        ApplyLayered(bounds);
        if (!Visible) Show();
        // 保持阴影窗口位于主浮窗正下方（Z 序紧随其后）。
        SetWindowPos(Handle, owner.Handle, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoSendChanging);
    }

    static Bitmap RenderShadow(int width, int height, int panelW, int panelH, float scale, bool dark, float cornerLogical)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var margin = MarginLogical * scale;
        var spread = SpreadLogical * scale;
        var offsetY = OffsetYLogical * scale;
        var radius = cornerLogical * scale;
        const int layers = 26;
        // 与卡片阴影同样的多层级联策略：用很低的逐层 alpha 叠加出平滑衰减。
        var target = dark ? 0.34 : 0.20;
        var perLayer = Math.Clamp((int)Math.Round(255 * target / layers), 1, 255);
        using var brush = new SolidBrush(Color.FromArgb(perLayer, 0, 0, 0));
        var panel = new RectangleF(margin, margin + offsetY, panelW, panelH);
        for (var i = layers; i >= 1; i--)
        {
            var grow = spread * i / layers;
            var r = RectangleF.Inflate(panel, grow, grow);
            using var path = RoundRectPath(r, radius + grow);
            g.FillPath(brush, path);
        }
        return bmp;
    }

    static GraphicsPath RoundRectPath(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        var arc = new RectangleF(r.X, r.Y, d, d);
        path.AddArc(arc, 180, 90);
        arc.X = r.Right - d; path.AddArc(arc, 270, 90);
        arc.Y = r.Bottom - d; path.AddArc(arc, 0, 90);
        arc.X = r.X; path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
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
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            _ = UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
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