using System.Drawing;

namespace CursorRemain;

/// <summary>
/// 「云白极简」悬浮窗配色（方案 A）：纯白磁面卡、细描边、轻阴影，
/// 深浅色使用同一套低饱和、克制的表面语言。
/// </summary>
readonly struct FlyoutTheme
{
    public bool Dark { get; }

    public FlyoutTheme(bool dark) => Dark = dark;

    static Color H(uint hex, double alpha = 1) => Color.FromArgb(
        (int)Math.Round(Math.Clamp(alpha, 0, 1) * 255),
        (int)((hex >> 16) & 0xFF),
        (int)((hex >> 8) & 0xFF),
        (int)(hex & 0xFF));

    static Color W(double alpha) => Color.FromArgb((int)Math.Round(Math.Clamp(alpha, 0, 1) * 255), 255, 255, 255);
    static readonly Color Clear = Color.FromArgb(0, 255, 255, 255);

    // 面板
    public Color PanelBase => Dark ? H(0x0B121D) : H(0xF7FAFE);
    public Color PanelGlowBlue => Dark ? H(0x437DFF, 0.16) : H(0x5C96FF, 0.115);
    public Color PanelGlowGold => Dark ? H(0xF5AA46, 0.085) : H(0xF5C074, 0.085);
    public Color PanelOuterBorder => Dark ? W(0.085) : W(0.96);

    // 头部
    public Color HeaderTitle => Dark ? H(0xF2F6FC) : H(0x0F172A);
    public Color HeaderSubtitle => Dark ? H(0x8595AD) : H(0x7B8BA0);
    public Color HeaderClock => Dark ? H(0x9AABC2) : H(0x64748B);
    public Color HeaderClockBg => Dark ? W(0.055) : H(0xFFFFFF, 0.78);
    public Color HeaderClockBorder => Dark ? W(0.075) : H(0x94A3B8, 0.16);
    public Color BrandBg => Dark ? H(0x162A23) : H(0xE5F2EA);
    public Color BrandFg => Dark ? H(0x8AC2A4) : H(0x5F8D72);
    public Color BrandHole => Dark ? H(0x162A23) : H(0xE5F2EA);

    // Gork Build 卡片
    public Color CursorCardBg => Dark ? H(0x111C2D) : H(0xFFFFFF);
    public Color CursorCardGlow => Dark ? H(0x4380FF, 0.13) : H(0x3B82F6, 0.06);
    public Color CursorBorder => Dark ? W(0.085) : H(0x94A3B8, 0.18);
    public Color CursorCardShadow => Dark ? H(0x000000, 0.24) : H(0x0F172A, 0.10);
    public Color CursorHeaderTitle => Dark ? H(0xF3F7FF) : H(0x0F172A);
    public Color CursorNumber => Dark ? H(0xF4F8FF) : H(0x0F172A);
    public Color CursorLabel => Dark ? H(0x8FA3BF) : H(0x74849A);
    public Color CursorAccent => Dark ? H(0xA8C6FF) : H(0x2B5CC5);
    public Color CursorPillBg => Dark ? H(0x6EA0FF, 0.13) : H(0xEEF4FF);
    public Color CursorPillBorder => Dark ? H(0x6EA0FF, 0.10) : Clear;
    public Color CursorPillText => Dark ? H(0xA8C6FF) : H(0x2B5CC5);
    public Color CursorIconButtonBg => Dark ? W(0.055) : H(0xF3F6FB);
    public Color CursorIconButtonBorder => Dark ? W(0.065) : Clear;
    public Color CursorIconButtonFg => Dark ? H(0x9BB0CC) : H(0x5B6B82);
    public Color CursorTrack => Dark ? W(0.085) : H(0xEDF1F7);
    public Color CursorMetricBg => Dark ? W(0.045) : H(0xF7F9FC);
    public Color CursorMetricBorder => Dark ? W(0.055) : H(0x94A3B8, 0.07);
    public Color CursorMetricTitle => Dark ? H(0x9EB0C8) : H(0x62738A);
    public Color CursorMetricValue => Dark ? H(0xE8F1FF) : H(0x1D4ED8);
    public Color CursorMetricSub => Dark ? H(0x7386A0) : H(0x95A3B6);
    public Color CursorFactBg => Dark ? W(0.04) : H(0xF7F9FC);
    public Color CursorFactBorder => Dark ? W(0.05) : Clear;
    public Color CursorFactIconColor => Dark ? H(0x8BA3C6) : H(0x64748B);
    public Color CursorFactLabel => Dark ? H(0x8799B2) : H(0x7C8BA1);
    public Color CursorFactText => Dark ? H(0xDCE8F8) : H(0x1E293B);
    public Color CursorTrendIconBg => Dark ? H(0x5EEAD4, 0.12) : H(0xE8F8EF);
    public Color CursorTrendIconFg => Dark ? H(0x5EEAD4) : H(0x14996A);
    public Color CursorTrendTitle => Dark ? H(0xEAF2FF) : H(0x0F172A);
    public Color CursorErrorBg => Dark ? H(0xF87171, 0.075) : H(0xFFF7F5);
    public Color CursorErrorBorder => Dark ? H(0xF87171, 0.16) : H(0xFCE4DC);
    public Color CursorErrorText => Dark ? H(0xFCA9A3) : H(0xB42318);

    // 趋势图
    public Color TrendLine => Dark ? H(0x5EEAD4) : H(0x10B981);
    public Color TrendAxis => Dark ? H(0x71829A) : H(0x94A3B8);
    public Color TrendGrid => Dark ? W(0.085) : H(0x16233B, 0.075);
    public Color TrendDotCore => Dark ? H(0x111C2D) : H(0xFFFFFF);
    public Color ChartTrack => Dark ? W(0.075) : H(0xEEF2F7);
    public Color ChartFillTop => Dark ? H(0x5EEAD4) : H(0x34D399);
    public Color ChartFillBottom => Dark ? H(0x2EBF9A) : H(0x10B981);
    public Color ChartVal => Dark ? H(0x7588A2) : H(0x94A3B8);
    public Color ChartValToday => Dark ? H(0x5EEAD4) : H(0x0F9F6E);
    public Color ChartDate => Dark ? H(0x71829A) : H(0x98A5B6);
    public Color ChartDateToday => Dark ? H(0xF3F7FF) : H(0x0F172A);
    public Color ToggleBg => Dark ? W(0.07) : H(0xEEF2F7);
    public Color ToggleBorder => Clear;
    public Color ToggleFg => Dark ? H(0x71839D) : H(0x94A3B8);
    public Color ToggleOnBg => Dark ? H(0x25344B) : H(0xFFFFFF);
    public Color ToggleOnFg => Dark ? H(0xECF4FF) : H(0x1E293B);
    public Color ToggleShadow => Dark ? H(0x000000, 0.25) : H(0x0F172A, 0.12);
    public Color PillNeutralBg => Dark ? W(0.07) : H(0xEEF2F7);
    public Color PillNeutralText => Dark ? H(0x9EB0C8) : H(0x66758A);
    public Color PillNeutralDot => Dark ? H(0x8FA3BF) : H(0x8D9AAF);
    public Color PillGoodBg => Dark ? H(0x34D399, 0.13) : H(0xE8F8EF);
    public Color PillGoodText => Dark ? H(0x6EE7B7) : H(0x0F8F62);
    public Color PillGoodDot => Dark ? H(0x34D399) : H(0x10B981);
    public Color PillBadBg => Dark ? H(0xF87171, 0.12) : H(0xFFF0F1);
    public Color PillBadText => Dark ? H(0xFFA09A) : H(0xBE123C);
    public Color PillBadDot => Dark ? H(0xFF7A7A) : H(0xE11D48);

    // 豆包卡片
    public Color DoubaoCardBg => Dark ? H(0x1A1B24) : H(0xFFFFFF);
    public Color DoubaoCardGlow => Dark ? H(0xF5B45A, 0.11) : H(0xFBBF24, 0.09);
    public Color DoubaoBorder => Dark ? W(0.08) : H(0xB48C5A, 0.16);
    public Color DoubaoCardShadow => Dark ? H(0x000000, 0.28) : H(0x0F172A, 0.10);
    public float DoubaoSwirlOpacity => Dark ? 0.16f : 0.10f;
    public Color DoubaoTitle => Dark ? H(0xF3F7FF) : H(0x0F172A);
    public Color DoubaoNumber => Dark ? H(0xFFE2B4) : H(0x8F4F12);
    public Color DoubaoLabel => Dark ? H(0xC9A678) : H(0xA17A50);
    public Color DoubaoAccent => Dark ? H(0xF2C27D) : H(0xB45309);
    public Color DoubaoAccount => Dark ? H(0xB99D77) : H(0xA2835C);
    public Color DoubaoPillBg => Dark ? H(0xF5B45A, 0.13) : H(0xFFF4E4);
    public Color DoubaoPillBorder => Dark ? H(0xF5B45A, 0.10) : Clear;
    public Color DoubaoPillText => Dark ? H(0xF2C27D) : H(0xB45309);
    public Color DoubaoReloginBg => Dark ? H(0xF5B45A, 0.12) : H(0xFFF7EB);
    public Color DoubaoReloginBorder => Dark ? H(0xF5B45A, 0.26) : H(0xD97706, 0.22);
    public Color DoubaoReloginText => Dark ? H(0xFFD396) : H(0xB45309);
    public Color DoubaoDetailBg => Dark ? W(0.045) : H(0xFFF8EE);
    public Color DoubaoDetailBorder => Dark ? W(0.06) : H(0xD9A45B, 0.18);
    public Color DoubaoDetailLabel => Dark ? H(0xF1DAB8) : H(0x5F4526);
    public Color DoubaoDetailCaption => Dark ? H(0xA88F6E) : H(0xA18461);
    public Color DoubaoDetailValue => Dark ? H(0xFFD38F) : H(0xB45309);
    public Color DoubaoDetailSub => Dark ? H(0xC4A77F) : H(0x9A7A54);
    public Color DoubaoBarTrack => Dark ? W(0.10) : H(0xF4EADF);
    public Color DoubaoErrorBg => Dark ? H(0xF87171, 0.085) : H(0xFFF7F5);
    public Color DoubaoErrorBorder => Dark ? H(0xF87171, 0.18) : H(0xFCE4DC);
    public Color DoubaoErrorText => Dark ? H(0xFCA9A3) : H(0xB42318);
    public Color DoubaoErrorIcon => Dark ? H(0xFF8B84) : H(0xE5484D);

    // 底部按钮
    public Color ToolbarBg => Dark ? W(0.055) : H(0xFFFFFF, 0.80);
    public Color ToolbarBorder => Dark ? W(0.07) : H(0x94A3B8, 0.14);
    public Color ToolbarHoverBg => Dark ? W(0.09) : W(1.0);
    public Color ToolbarText => Dark ? H(0xC2D0E2) : H(0x3D4C61);
    public Color ToolbarIcon => Dark ? H(0x8FA3BE) : H(0x64748B);

    public static Color ClearColor => Clear;
}