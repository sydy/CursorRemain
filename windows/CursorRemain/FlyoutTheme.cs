using System.Drawing;

namespace CursorRemain;

/// <summary>
/// 3A「余量看板」悬浮窗配色，逐项对齐 macOS FlyoutTheme。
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
    public Color PanelBase => Dark ? H(0x101722) : H(0xF2F6FB);
    public Color PanelTop => Dark ? H(0x101827, 0.56) : H(0xF5F8FD, 0.60);
    public Color PanelBottom => Dark ? H(0x080D15, 0.64) : H(0xE8EEF7, 0.50);
    public Color PanelOuterBorder => Dark ? W(0.16) : H(0x9FB4D1, 0.42);
    public Color PanelSpecularRim => W(Dark ? 0.34 : 0.96);
    public Color PanelRefractionRim => Dark ? H(0x8BB2EA, 0.38) : H(0xBFD3EE, 0.68);
    public Color PanelBottomReflection => W(Dark ? 0.07 : 0.30);
    public Color PanelEdgeLight => W(Dark ? 0.07 : 0.34);
    public Color PanelGlassSheen => W(Dark ? 0.14 : 0.46);
    public Color PanelGlassStreak => W(Dark ? 0.20 : 0.54);
    public Color HeaderDivider => Dark ? W(0.07) : H(0x1E293B, 0.06);
    public Color SparkleGold => Dark ? H(0xE6CC96, 0.80) : H(0xD9B678, 0.75);
    public Color SparkleBlue => Dark ? H(0x9EC0F0, 0.60) : H(0x8DAEDB, 0.55);
    public Color PanelTopHighlight => W(Dark ? 0.20 : 0.94);
    public Color PanelGlowBlue => H(0xC6DDF8, Dark ? 0.20 : 0.40);
    public Color PanelGlowGold => H(0xF7E2C4, Dark ? 0.14 : 0.28);
    public Color PanelGlowMint => H(0xD2E7D8, Dark ? 0.08 : 0.20);

    // 头部
    public Color HeaderTitle => Dark ? H(0xF4F7FC) : H(0x101827);
    public Color HeaderSubtitle => Dark ? H(0x99A6B9) : H(0x7B8799);
    public Color HeaderClock => Dark ? H(0x94A1B5) : H(0x7B8799);
    public Color BrandTop => Dark ? H(0x7FA98E) : H(0x6F8F76);
    public Color BrandBottom => Dark ? H(0xB2D0B7) : H(0xA6C0A8);
    public Color BrandCenter => Dark ? H(0x5C8B72) : H(0x587A63);

    // 通用
    public Color PrimaryText => Dark ? H(0xF2F5FA) : H(0x141C2B);
    public Color SecondaryText => Dark ? H(0xA5B2C5) : H(0x6F7C90);
    public Color TertiaryText => Dark ? H(0x7D8BA0) : H(0x98A4B5);

    // Cursor
    public Color CursorNumber => Dark ? H(0xEAF2FF) : H(0x10244C);
    public Color CursorLabel => Dark ? H(0x98AECF) : H(0x6C80A1);
    public Color CursorErrorText => Dark ? H(0xB8C7DC) : H(0x4A6088);
    public Color CursorHeaderTitle => Dark ? H(0xF1F6FF) : H(0x15233D);
    public Color CursorAccent => Dark ? H(0x8AB4FF) : H(0x2B5CC5);
    public Color CursorBorder => Dark ? H(0x3A577F, 0.94) : H(0xA9BFDF, 0.94);
    public Color CursorTop => Dark ? H(0x17243A, 0.66) : H(0xE8F1FD, 0.70);
    public Color CursorBottom => Dark ? H(0x0F1929, 0.72) : H(0xDCE7F7, 0.58);
    public Color CursorSheen => W(Dark ? 0.10 : 0.50);
    public Color CursorGlow => H(0x9EC0F0, Dark ? 0.24 : 0.46);
    public Color CursorTopHighlight => W(Dark ? 0.24 : 0.88);
    public Color CursorSpecularRim => W(Dark ? 0.30 : 0.95);
    public Color CursorRefractionRim => Dark ? H(0x7CA6E8, 0.34) : H(0x9DBBE6, 0.62);
    public Color CursorBottomShade => H(0x315887, Dark ? 0.18 : 0.08);
    public Color CursorCardShadow => H(0x2E4F82, Dark ? 0.30 : 0.13);
    public Color CursorPillBg => H(0xDCE6F6, Dark ? 0.16 : 0.86);
    public Color CursorPillBorder => H(0xB4C7E3, Dark ? 0.30 : 0.80);
    public Color CursorPillText => Dark ? H(0xA9C8FF) : H(0x2C57B4);
    public Color CursorIconButtonBg => W(Dark ? 0.08 : 0.58);
    public Color CursorIconButtonBorder => H(0xBFCFE5, Dark ? 0.30 : 0.82);
    public Color CursorMetricTitle => Dark ? H(0xBED0EB) : H(0x274A86);
    public Color CursorMetricValue => Dark ? H(0x95BCFF) : H(0x2459BE);
    public Color CursorMetricSub => Dark ? H(0x8196B6) : H(0x7487A2);
    public Color CursorMetricBg => Dark ? W(0.07) : H(0xEBF2FC, 0.44);
    public Color CursorMetricTop => W(Dark ? 0.10 : 0.54);
    public Color CursorMetricBorder => Dark ? H(0x5A7DAC, 0.42) : H(0xB9CDE8, 0.88);
    public Color CursorTileShadow => H(0x34568A, Dark ? 0.0 : 0.05);
    public Color CursorTrack => Dark ? W(0.10) : H(0xCBD8EA, 0.60);
    public Color CursorFactBg => Dark ? W(0.065) : H(0xEDF3FC, 0.44);
    public Color CursorFactTop => W(Dark ? 0.09 : 0.50);
    public Color CursorFactBorder => Dark ? H(0x5A7CAA, 0.38) : H(0xBED0E9, 0.82);
    public Color CursorFactText => Dark ? H(0xDCE8FB) : H(0x1B345F);
    public Color CursorFactIconBg => Dark ? H(0x223B61) : H(0xE4EDFA);
    public Color CursorFactIconColor => Dark ? H(0x9CC0FF) : H(0x2D60C6);
    public Color CursorTrendTitle => Dark ? H(0xE4EEFF) : H(0x1E3A6B);
    public Color CursorTrendIconBg => H(0x3E9B6B, Dark ? 0.22 : 0.12);
    public Color TrendLine => Dark ? H(0x57C793) : H(0x3D956B);
    public Color TrendAxis => Dark ? H(0x8191A8) : H(0x8B98AC);
    public Color TrendGrid => Dark ? W(0.085) : H(0x16233B, 0.075);
    public Color TrendDotCore => Dark ? H(0x142033) : W(1);
    public Color PillNeutralBg => Dark ? W(0.08) : H(0xE9EEF5);
    public Color PillNeutralText => Dark ? H(0xA9B7CA) : H(0x66758A);
    public Color PillGoodBg => Dark ? H(0x1C3D30) : H(0xDCF2E5);
    public Color PillGoodText => Dark ? H(0x73DCA9) : H(0x2A7E55);
    public Color PillBadBg => Dark ? H(0x412321) : H(0xFBE5E2);
    public Color PillBadText => Dark ? H(0xFF9488) : H(0xB33F35);
    public Color CursorErrorBg => Dark ? H(0x2A2226, 0.55) : H(0xFFF3F1, 0.72);
    public Color CursorErrorBorder => Dark ? H(0x6B4048, 0.5) : H(0xF3C9C2, 0.8);

    // 豆包
    public Color DoubaoNumber => Dark ? H(0xFFE2B4) : H(0x6E3D0D);
    public Color DoubaoLabel => Dark ? H(0xC9A678) : H(0xA27B4C);
    public Color DoubaoTitle => Dark ? H(0xFFE6BE) : H(0x4B2B09);
    public Color DoubaoAccent => Dark ? H(0xF3BE6E) : H(0xA25F14);
    public Color DoubaoBorder => Dark ? H(0x6A5030, 0.92) : H(0xDCC196, 0.94);
    public Color DoubaoTop => Dark ? H(0x2A2115, 0.66) : H(0xFCF3E4, 0.72);
    public Color DoubaoBottom => Dark ? H(0x19130C, 0.72) : H(0xEFDFC5, 0.58);
    public Color DoubaoSheen => W(Dark ? 0.08 : 0.50);
    public Color DoubaoGlow => H(0xF0CB96, Dark ? 0.24 : 0.42);
    public Color DoubaoTopHighlight => W(Dark ? 0.22 : 0.86);
    public Color DoubaoSpecularRim => W(Dark ? 0.26 : 0.92);
    public Color DoubaoRefractionRim => Dark ? H(0xE2B878, 0.32) : H(0xE6C28B, 0.60);
    public Color DoubaoBottomShade => H(0xA87834, Dark ? 0.16 : 0.07);
    public Color DoubaoCardShadow => H(0x8E6938, Dark ? 0.26 : 0.12);
    public Color DoubaoPillBg => H(0xF0E1C8, Dark ? 0.26 : 0.82);
    public Color DoubaoPillBorder => H(0xDFC8A1, Dark ? 0.42 : 0.88);
    public Color DoubaoPillText => Dark ? H(0xF2C582) : H(0x84511C);
    public Color DoubaoAccount => Dark ? H(0xB99D77) : H(0xA2835C);
    public Color DoubaoDetailBg => Dark ? W(0.065) : H(0xFDF7EC, 0.46);
    public Color DoubaoDetailTop => W(Dark ? 0.09 : 0.46);
    public Color DoubaoDetailBorder => Dark ? H(0x96764A, 0.55) : H(0xDFC8A2, 0.88);
    public Color DoubaoDetailShadow => H(0xA67C3D, Dark ? 0.0 : 0.045);
    public Color DoubaoDetailLabel => Dark ? H(0xF1DAB8) : H(0x6D4B26);
    public Color DoubaoDetailCaption => Dark ? H(0xA88F6E) : H(0xAE9370);
    public Color DoubaoDetailValue => Dark ? H(0xFFD38F) : H(0x8B4E0F);
    public Color DoubaoDetailSub => Dark ? H(0xC4A77F) : H(0x8E6D44);
    public Color DoubaoBarTrack => Dark ? W(0.10) : H(0xEADBC2, 0.66);
    public Color DoubaoErrorBg => H(0xB94135, Dark ? 0.18 : 0.075);
    public Color DoubaoErrorBorder => H(0xC95A4D, Dark ? 0.35 : 0.22);
    public Color DoubaoErrorText => Dark ? H(0xFFA095) : H(0xB94135);

    // 底部按钮
    public Color ToolbarBg => W(Dark ? 0.08 : 0.42);
    public Color ToolbarTop => W(Dark ? 0.14 : 0.60);
    public Color ToolbarBorder => Dark ? W(0.16) : H(0xFFFFFF, 0.84);
    public Color ToolbarShadow => H(0x30466A, Dark ? 0.16 : 0.10);
    public Color ToolbarText => Dark ? H(0xCBD4E1) : H(0x36465C);
    public Color ToolbarIcon => Dark ? H(0xA9B6C9) : H(0x4A5C75);

    public static Color ClearColor => Clear;
}