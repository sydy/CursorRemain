using System.Drawing.Imaging;
using System.Reflection;

namespace CursorRemain;

/// <summary>
/// 悬浮窗内置透明插画素材，来源与 macOS 端 FlyoutArtwork.swift 完全一致：
/// 小狗吉祥物、金色流线、Gork Build / 豆包 真实 App 图标。
/// </summary>
static class FlyoutArtwork
{
    static readonly Lazy<Bitmap?> MascotImage = new(() => Load("CursorRemain.Artwork.mascot.png"));
    static readonly Lazy<Bitmap?> SwirlImage = new(() => Load("CursorRemain.Artwork.swirl.png"));
    static readonly Lazy<Bitmap?> CursorIconImage = new(() => Load("CursorRemain.Artwork.cursorAppIcon.png"));
    static readonly Lazy<Bitmap?> DoubaoIconImage = new(() => Load("CursorRemain.Artwork.doubaoAppIcon.png"));

    public static Bitmap? Mascot => MascotImage.Value;
    public static Bitmap? Swirl => SwirlImage.Value;
    public static Bitmap? CursorAppIcon => CursorIconImage.Value;
    public static Bitmap? DoubaoAppIcon => DoubaoIconImage.Value;

    static Bitmap? Load(string resourceName)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) return null;
            using var image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>按 opacity 绘制图片（GDI+ 原生 DrawImage 不支持整体透明度）。</summary>
    public static void Draw(Graphics g, Bitmap? image, RectangleF rect, float opacity = 1f)
    {
        if (image is null || rect.Width <= 0 || rect.Height <= 0) return;
        if (opacity >= 0.999f)
        {
            g.DrawImage(image, rect);
            return;
        }
        using var attrs = new ImageAttributes();
        var cm = new ColorMatrix { Matrix33 = Math.Clamp(opacity, 0f, 1f) };
        attrs.SetColorMatrix(cm);
        var dest = Rectangle.Round(rect);
        g.DrawImage(image, dest, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attrs);
    }
}