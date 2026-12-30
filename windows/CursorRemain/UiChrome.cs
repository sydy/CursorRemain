using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using CursorTokenCore;
using Microsoft.Win32;

namespace CursorRemain;

enum UiButtonKind
{
    Secondary,
    Primary,
    Danger,
}

static class UiChrome
{
    static string _colorMode = "system";
    static bool _watchSystem;

    public static string ColorMode => _colorMode;

    public static event Action? ThemeChanged;

    public static void SetColorMode(string? mode)
    {
        _colorMode = mode is "light" or "dark" ? mode : "system";
        if (_colorMode == "system")
        {
            if (_watchSystem) return;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _watchSystem = true;
            return;
        }
        StopThemeWatch();
    }

    public static void StopThemeWatch()
    {
        if (!_watchSystem) return;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _watchSystem = false;
    }

    static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_colorMode != "system") return;
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle))
            return;
        try { ThemeChanged?.Invoke(); }
        catch { }
    }
    public static bool AppsUseLightTheme() => SystemUsesLightTheme();

    static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch
        {
            return true;
        }
    }

    public static bool UseLightTheme() => _colorMode switch
    {
        "light" => true,
        "dark" => false,
        _ => AppsUseLightTheme(),
    };

    public static FormTone.Palette Tone => FormTone.For(UseLightTheme());

    public static Color ColorOf(FormTone.Rgb rgb) => Color.FromArgb(rgb.R, rgb.G, rgb.B);

    public static Font UiFont(float pt = 9f, FontStyle style = FontStyle.Regular)
    {
        foreach (var name in new[] { "Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI" })
        {
            try
            {
                return new Font(name, Math.Max(8f, pt), style, GraphicsUnit.Point);
            }
            catch (ArgumentException) { }
        }
        return SystemFonts.MessageBoxFont ?? Control.DefaultFont;
    }

    /// <summary>释放控件旧字体；系统共享字体由框架持有，不能 Dispose。</summary>
    public static void DisposeOwnedFont(Font? font)
    {
        if (font is null) return;
        if (ReferenceEquals(font, SystemFonts.MessageBoxFont) || ReferenceEquals(font, Control.DefaultFont)) return;
        font.Dispose();
    }

    public static Font? IconFont(float pt = 11f)
    {
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            try
            {
                using var family = new FontFamily(name);
                return new Font(family, Math.Max(7f, pt), FontStyle.Regular, GraphicsUnit.Point);
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public static void Install()
    {
        NativeTheme.PreferAppDarkMode();
        try
        {
            Application.SetDefaultFont(UiFont());
        }
        catch
        {
            // keep ApplicationConfiguration font
        }
    }

    public static Button Button(string text, UiButtonKind kind = UiButtonKind.Secondary)
    {
        var btn = new FlatButton
        {
            Text = text,
            AutoSize = false,
            Margin = new Padding(0, 0, 8, 4),
            Padding = new Padding(FormTone.ButtonPadX, 4, FormTone.ButtonPadX, 4),
            MinimumSize = new Size(FormTone.ButtonMinWidth, FormTone.ButtonMinHeight),
            Size = new Size(FormTone.ButtonMinWidth, FormTone.ButtonMinHeight),
            Tag = kind,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        StyleButton(btn, kind);
        SizeToText(btn, 96);
        return btn;
    }

    public static void SizeToText(Button btn, int dpi)
    {
        var owned = btn.Font is null;
        var font = btn.Font ?? UiFont();
        try
        {
            var raw = TextRenderer.MeasureText(
                btn.Text ?? "",
                font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix).Width;
            var padX = UiLayout.ScalePx(FormTone.ButtonPadX, dpi);
            var w = Math.Max(UiLayout.ScalePx(FormTone.ButtonMinWidth, dpi), raw + padX * 2 + 16);
            var h = UiLayout.ScalePx(FormTone.ButtonMinHeight, dpi);
            btn.AutoSize = false;
            btn.Padding = new Padding(padX, UiLayout.ScalePx(4, dpi), padX, UiLayout.ScalePx(4, dpi));
            btn.MinimumSize = new Size(w, h);
            btn.Size = new Size(w, h);
        }
        finally
        {
            if (owned) font.Dispose();
        }
    }

    public static void Equalize(int dpi, params Button[] buttons)
    {
        if (buttons.Length == 0) return;
        var design = Math.Max(FormTone.ButtonMinWidth, 96);
        using var font = UiFont();
        foreach (var btn in buttons)
        {
            var raw = TextRenderer.MeasureText(btn.Text ?? "", font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            var designText = (int)Math.Ceiling(raw * 96.0 / Math.Max(96, dpi));
            design = Math.Max(design, designText + FormTone.ButtonPadX * 2 + 8);
        }
        var w = UiLayout.ScalePx(design, dpi);
        var h = UiLayout.ScalePx(FormTone.ButtonMinHeight, dpi);
        var padX = UiLayout.ScalePx(FormTone.ButtonPadX, dpi);
        foreach (var btn in buttons)
        {
            btn.AutoSize = false;
            btn.Padding = new Padding(padX, UiLayout.ScalePx(4, dpi), padX, UiLayout.ScalePx(4, dpi));
            btn.MinimumSize = new Size(w, h);
            btn.Size = new Size(w, h);
        }
    }

    public static Label Heading(string text, bool first = false) => new()
    {
        Text = text,
        AutoSize = true,
        Font = UiFont(11f, FontStyle.Bold),
        Margin = new Padding(0, first ? 0 : 12, 0, 6),
    };

    public static Button MenuButton(string text, params (string Title, EventHandler Handler)[] items)
    {
        var btn = Button(text);
        var menu = new ContextMenuStrip();
        foreach (var item in items)
            menu.Items.Add(item.Title, null, item.Handler);
        StyleMenu(menu);
        btn.Click += (_, _) =>
        {
            StyleMenu(menu);
            menu.Show(btn, new Point(0, btn.Height));
        };
        return btn;
    }

    public static HintDot Hint(string summary, string detail) => new(summary, detail);

    public static void StyleMenu(ContextMenuStrip menu)
    {
        var pal = Tone;
        menu.Renderer = new DarkMenuRenderer();
        menu.RenderMode = ToolStripRenderMode.Professional;
        menu.BackColor = ColorOf(pal.Field);
        menu.ForeColor = ColorOf(pal.Text);
        menu.ShowImageMargin = false;
    }

    /// <summary>
    /// Status on the left, actions packed to the right. A Panel (not an AutoSize
    /// TableLayoutPanel) so the bar cannot grow wider than the parent and shove
    /// buttons off-screen.
    /// </summary>
    public static Panel ActionBar(Control leading, params Button[] actions)
    {
        var pack = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty,
            Padding = new Padding(8, 0, 0, 0),
        };
        foreach (var btn in actions)
            pack.Controls.Add(btn);
        if (leading is Label label)
        {
            label.AutoSize = false;
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }
        else
        {
            leading.Dock = DockStyle.Fill;
        }
        var bar = new Panel
        {
            Dock = DockStyle.Fill,
            Height = FormTone.ButtonMinHeight + 12,
            MinimumSize = new Size(0, FormTone.ButtonMinHeight + 12),
            Margin = new Padding(0, 0, 0, 4),
            Padding = Padding.Empty,
        };
        bar.Controls.Add(leading);
        bar.Controls.Add(pack);
        return bar;
    }

    internal const string FieldRowTag = "field-row";

    internal static int FieldPx(int dpi) => UiLayout.ScalePx(FormTone.FieldHeight, dpi);

    internal static void PaintFieldBox(Graphics g, int width, int height, int dpi, bool focused)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var strokeW = focused ? 2f : 1f;
        var radius = UiLayout.ScalePx(FormTone.ButtonRadius, dpi);
        var box = FlyoutLayout.InnerStroke(width, height, radius, strokeW + 2f);
        var bounds = new RectangleF(box.X, box.Y, box.Width, box.Height);
        using var path = RoundRect(bounds, box.Radius);
        using (var br = new SolidBrush(ColorOf(Tone.Field)))
            g.FillPath(br, path);
        using var pen = new Pen(focused ? ColorOf(Tone.Accent) : ColorOf(Tone.Stroke), strokeW);
        g.DrawPath(pen, path);
    }

    internal static void PaintFieldRing(Graphics g, int width, int height, int dpi, bool focused)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var strokeW = focused ? 2f : 1f;
        var radius = UiLayout.ScalePx(FormTone.ButtonRadius, dpi);
        var box = FlyoutLayout.InnerStroke(width, height, radius, strokeW + 2f);
        var bounds = new RectangleF(box.X, box.Y, box.Width, box.Height);
        using var path = RoundRect(bounds, box.Radius);
        using var pen = new Pen(focused ? ColorOf(Tone.Accent) : ColorOf(Tone.Stroke), strokeW);
        g.DrawPath(pen, path);
    }

    internal static void ApplyRoundRegion(Control control, int radius)
    {
        if (!control.IsHandleCreated || control.Width <= 1 || control.Height <= 1) return;
        var d = FlyoutLayout.RoundRegionDiameter(radius);
        var (right, bottom) = FlyoutLayout.RoundRegionExtent(control.Width, control.Height);
        var hrgn = CreateRoundRectRgn(0, 0, right, bottom, d, d);
        if (hrgn == IntPtr.Zero) return;
        var region = Region.FromHrgn(hrgn);
        DeleteObject(hrgn);
        var old = control.Region;
        control.Region = region;
        old?.Dispose();
    }

    internal static void ApplyRingRegion(Control control, int radius, int inset)
    {
        if (!control.IsHandleCreated || control.Width <= 1 || control.Height <= 1) return;
        var hole = Math.Max(2, inset);
        if (control.Width <= hole * 2 || control.Height <= hole * 2) return;
        var d = FlyoutLayout.RoundRegionDiameter(radius);
        var dIn = FlyoutLayout.RoundRegionDiameter(Math.Max(1, radius - hole));
        var (right, bottom) = FlyoutLayout.RoundRegionExtent(control.Width, control.Height);
        var outer = CreateRoundRectRgn(0, 0, right, bottom, d, d);
        var inner = CreateRoundRectRgn(hole, hole, right - hole, bottom - hole, dIn, dIn);
        var dest = CreateRectRgn(0, 0, 0, 0);
        if (outer == IntPtr.Zero || inner == IntPtr.Zero || dest == IntPtr.Zero)
        {
            if (outer != IntPtr.Zero) DeleteObject(outer);
            if (inner != IntPtr.Zero) DeleteObject(inner);
            if (dest != IntPtr.Zero) DeleteObject(dest);
            return;
        }
        CombineRgn(dest, outer, inner, RgnDiff);
        DeleteObject(outer);
        DeleteObject(inner);
        var region = Region.FromHrgn(dest);
        DeleteObject(dest);
        var old = control.Region;
        control.Region = region;
        old?.Dispose();
    }

    public static FieldFrame Frame(Control inner, int height = 0)
    {
        if (inner is TextBox box)
            box.BorderStyle = BorderStyle.None;
        inner.Margin = Padding.Empty;
        var multiline = inner is TextBox { Multiline: true };
        inner.Dock = multiline ? DockStyle.Fill : DockStyle.None;
        var panel = new FieldFrame
        {
            BackColor = ColorOf(Tone.Field),
            Padding = Padding.Empty,
            Height = height > 0 ? height : FormTone.FieldHeight,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 2, 0, 8),
        };
        panel.Controls.Add(inner);
        return panel;
    }

    public static void Apply(Form form)
    {
        var pal = Tone;
        form.Font = UiFont();
        form.BackColor = ColorOf(pal.Window);
        form.ForeColor = ColorOf(pal.Text);
        ApplyTree(form, pal, form.DeviceDpi);
        ApplyTitleBar(form);
        form.Invalidate(true);
    }

    static bool SameRgb(Color color, FormTone.Rgb rgb) => color.ToArgb() == ColorOf(rgb).ToArgb();

    static bool IsThemeSecondary(Color color) =>
        color.ToArgb() == Color.DimGray.ToArgb()
        || SameRgb(color, FormTone.Light.Secondary)
        || SameRgb(color, FormTone.Dark.Secondary);

    static bool IsThemeText(Color color) =>
        color.ToArgb() == SystemColors.ControlText.ToArgb()
        || color.ToArgb() == Color.Black.ToArgb()
        || SameRgb(color, FormTone.Light.Text)
        || SameRgb(color, FormTone.Dark.Text);

    public static void StyleGrid(DataGridView grid)
    {
        var pal = Tone;
        grid.Font = UiFont(9f);
        grid.BorderStyle = BorderStyle.None;
        grid.BackgroundColor = ColorOf(pal.Window);
        grid.GridColor = ColorOf(pal.Hairline);
        grid.EnableHeadersVisualStyles = false;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            Font = UiFont(9f, FontStyle.Bold),
            BackColor = ColorOf(pal.Header),
            ForeColor = ColorOf(pal.Secondary),
            SelectionBackColor = ColorOf(pal.Header),
            SelectionForeColor = ColorOf(pal.Secondary),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
        };
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            Font = UiFont(9f),
            BackColor = ColorOf(pal.Window),
            ForeColor = ColorOf(pal.Text),
            SelectionBackColor = ColorOf(pal.Selection),
            SelectionForeColor = ColorOf(pal.Text),
            Padding = new Padding(8, 0, 8, 0),
        };
        grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = ColorOf(pal.Field),
            ForeColor = ColorOf(pal.Text),
            SelectionBackColor = ColorOf(pal.Selection),
            SelectionForeColor = ColorOf(pal.Text),
        };
        foreach (DataGridViewColumn col in grid.Columns)
        {
            col.DefaultCellStyle.SelectionBackColor = ColorOf(pal.Selection);
            col.DefaultCellStyle.SelectionForeColor = ColorOf(pal.Text);
        }
        grid.CellFormatting -= PaintSelection;
        grid.CellFormatting += PaintSelection;
        grid.CellPainting -= PaintSelectedCell;
        grid.RowHeadersVisible = false;
        grid.HandleCreated -= ThemeGridScroll;
        grid.HandleCreated += ThemeGridScroll;
        grid.ControlAdded -= ThemeGridScrollChild;
        grid.ControlAdded += ThemeGridScrollChild;
        grid.Layout -= ThemeGridScroll;
        grid.Layout += ThemeGridScroll;
        if (grid.IsHandleCreated) ThemeGridScroll(grid, EventArgs.Empty);
        DarkScrollCover.Attach(grid);
    }

    static void ThemeGridScrollChild(object? sender, ControlEventArgs e)
    {
        if (e.Control is VScrollBar or HScrollBar)
            NativeTheme.DarkScroll(e.Control);
    }

    static void PaintSelectedCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (sender is not DataGridView grid || e.Graphics is null || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
        if (!grid.Rows[e.RowIndex].Selected) return;
        using var br = new SolidBrush(ColorOf(Tone.Selection));
        e.Graphics.FillRectangle(br, e.CellBounds);
        e.Paint(e.CellBounds, DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.Border | DataGridViewPaintParts.ErrorIcon);
        e.Handled = true;
    }

    static void PaintSelection(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (sender is not DataGridView grid || e.CellStyle is null || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
        if (!grid.Rows[e.RowIndex].Selected) return;
        e.CellStyle.SelectionBackColor = ColorOf(Tone.Selection);
        e.CellStyle.SelectionForeColor = ColorOf(Tone.Text);
        e.CellStyle.BackColor = ColorOf(Tone.Selection);
        e.CellStyle.ForeColor = ColorOf(Tone.Text);
        if (e.Value is null or DBNull) e.Value = "";
    }

    static void ThemeTextScroll(object? sender, EventArgs e)
    {
        if (sender is TextBox box && box.IsHandleCreated)
            NativeTheme.Strip(box.Handle);
    }

    static void ThemeGridScroll(object? sender, EventArgs e)
    {
        if (sender is not DataGridView grid || !grid.IsHandleCreated) return;
        NativeTheme.DarkTree(grid.Handle);
        foreach (Control child in grid.Controls)
        {
            if (child is VScrollBar or HScrollBar)
                NativeTheme.DarkScroll(child);
        }
    }

    static void ThemeSpin(object? sender, EventArgs e)
    {
        if (sender is NumericUpDown spin && spin.IsHandleCreated)
            NativeTheme.Spin(spin.Handle);
    }

    public static Color HeaderFill() => ColorOf(Tone.Header);
    public static Color SecondaryText() => ColorOf(Tone.Secondary);
    public static Color SelectionFill() => ColorOf(Tone.Selection);
    public static Color GoodText() => ColorOf(Tone.Good);

    static void StyleButton(Button btn, UiButtonKind kind)
    {
        var pal = Tone;
        btn.FlatStyle = FlatStyle.Flat;
        btn.UseVisualStyleBackColor = false;
        btn.FlatAppearance.BorderSize = 0;
        switch (kind)
        {
            case UiButtonKind.Primary:
                btn.BackColor = ColorOf(pal.Accent);
                btn.ForeColor = ColorOf(pal.OnAccent);
                btn.FlatAppearance.BorderColor = ColorOf(pal.Accent);
                btn.FlatAppearance.MouseOverBackColor = ColorOf(pal.AccentHover);
                btn.FlatAppearance.MouseDownBackColor = ColorOf(pal.AccentHover);
                break;
            case UiButtonKind.Danger:
                btn.BackColor = ColorOf(pal.Window);
                btn.ForeColor = ColorOf(pal.Danger);
                btn.FlatAppearance.BorderColor = ColorOf(pal.Danger);
                btn.FlatAppearance.MouseOverBackColor = ColorOf(pal.DangerFill);
                btn.FlatAppearance.MouseDownBackColor = ColorOf(pal.DangerFill);
                break;
            default:
                btn.BackColor = ColorOf(pal.Button);
                btn.ForeColor = ColorOf(pal.Text);
                btn.FlatAppearance.BorderColor = ColorOf(pal.Stroke);
                btn.FlatAppearance.MouseOverBackColor = ColorOf(pal.ButtonHover);
                btn.FlatAppearance.MouseDownBackColor = ColorOf(pal.ButtonHover);
                break;
        }
    }

    static void StyleInput(Control control, FormTone.Palette pal, int dpi)
    {
        var field = ColorOf(pal.Field);
        var text = ColorOf(pal.Text);
        var h = FieldPx(dpi);
        var font = control.FindForm()?.Font;
        if (font is not null) control.Font = font;
        switch (control)
        {
            case TextBox box:
                var framed = box.Parent is FieldFrame;
                box.BorderStyle = BorderStyle.None;
                box.BackColor = field;
                box.ForeColor = text;
                box.HandleCreated -= ThemeTextScroll;
                box.HandleCreated += ThemeTextScroll;
                if (box.IsHandleCreated) ThemeTextScroll(box, EventArgs.Empty);
                if (!box.Multiline)
                {
                    if (framed)
                    {
                        box.MinimumSize = Size.Empty;
                        box.MaximumSize = Size.Empty;
                        box.Dock = DockStyle.None;
                        if (box.Parent is FieldFrame frame)
                            frame.Relayout();
                    }
                    else
                    {
                        box.MinimumSize = new Size(box.MinimumSize.Width, h);
                        box.Height = h;
                        CenterEdit(box);
                    }
                }
                break;
            case ComboBox combo:
                combo.FlatStyle = FlatStyle.Flat;
                combo.BackColor = field;
                combo.ForeColor = text;
                combo.IntegralHeight = false;
                if (combo.Parent is FieldFrame host)
                {
                    combo.Dock = DockStyle.None;
                    combo.MaximumSize = Size.Empty;
                    host.Relayout();
                }
                else
                {
                    combo.MinimumSize = new Size(combo.MinimumSize.Width, h);
                    combo.MaximumSize = new Size(0, h);
                    combo.Height = h;
                    FitComboItem(combo);
                }
                if (combo.IsHandleCreated) NativeTheme.StripCombo(combo.Handle);
                break;
            case NumericUpDown spin:
                spin.BorderStyle = BorderStyle.None;
                spin.BackColor = field;
                spin.ForeColor = text;
                spin.TextAlign = HorizontalAlignment.Center;
                spin.HandleCreated -= ThemeSpin;
                spin.HandleCreated += ThemeSpin;
                if (spin.IsHandleCreated) ThemeSpin(spin, EventArgs.Empty);
                if (spin.Parent is FieldFrame spinHost)
                {
                    spinHost.Width = UiLayout.ScalePx(FormTone.FieldWidthShort, dpi);
                    spinHost.Height = h;
                    spinHost.Relayout();
                }
                else
                {
                    spin.MinimumSize = new Size(spin.MinimumSize.Width, h);
                    spin.Height = h;
                }
                break;
            case FlatDatePicker picker:
                picker.ForeColor = text;
                picker.BackColor = field;
                picker.CalendarForeColor = text;
                picker.CalendarMonthBackground = field;
                picker.CalendarTitleBackColor = ColorOf(pal.Header);
                picker.CalendarTitleForeColor = text;
                picker.CalendarTrailingForeColor = ColorOf(pal.Secondary);
                picker.ApplyTheme();
                if (picker.Parent is FieldFrame dateHost)
                    dateHost.Relayout();
                else
                {
                    picker.MinimumSize = new Size(picker.MinimumSize.Width, h);
                    picker.Height = h;
                }
                break;
            case FlatUnitField unit:
                unit.ApplyTheme();
                if (unit.Parent is FieldFrame unitHost)
                {
                    unitHost.Width = UiLayout.ScalePx(FormTone.FieldWidthDuration, dpi);
                    unitHost.Height = h;
                    unitHost.Relayout();
                }
                else
                {
                    unit.MinimumSize = new Size(unit.MinimumSize.Width, h);
                    unit.Height = h;
                }
                break;
        }
    }

    static void FitComboItem(ComboBox combo)
    {
        var inner = Math.Max(16, combo.Height - 6);
        if (combo.ItemHeight != inner)
            combo.ItemHeight = inner;
    }

    const int EmSetRect = 0x00B3;

    internal static void CenterEdit(TextBox box, int padX = 6)
    {
        void ApplyRect(object? sender, EventArgs e)
        {
            if (!box.IsHandleCreated || box.IsDisposed || box.Multiline || box.ClientSize.Height <= 1) return;
            var fontH = TextRenderer.MeasureText("Ag", box.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
            var top = Math.Max(0, (box.ClientSize.Height - fontH) / 2);
            var rc = new RECT
            {
                Left = padX,
                Top = top,
                Right = Math.Max(padX + 4, box.ClientSize.Width - padX),
                Bottom = box.ClientSize.Height - top,
            };
            _ = SendMessage(box.Handle, EmSetRect, IntPtr.Zero, ref rc);
        }
        box.HandleCreated -= ApplyRect;
        box.HandleCreated += ApplyRect;
        box.Resize -= ApplyRect;
        box.Resize += ApplyRect;
        box.FontChanged -= ApplyRect;
        box.FontChanged += ApplyRect;
        if (box.IsHandleCreated) ApplyRect(box, EventArgs.Empty);
    }

    static void StyleTabs(TabControl tabs, FormTone.Palette pal, int dpi)
    {
        tabs.SizeMode = TabSizeMode.Fixed;
        tabs.BackColor = ColorOf(pal.Window);
        foreach (TabPage page in tabs.TabPages)
        {
            page.UseVisualStyleBackColor = false;
            page.BackColor = ColorOf(pal.Window);
            page.ForeColor = ColorOf(pal.Text);
        }
        tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        tabs.Padding = new Point(16, 7);
        tabs.ItemSize = new Size(UiLayout.ScalePx(FormTone.TabItemWidth, dpi), UiLayout.ScalePx(FormTone.TabItemHeight, dpi));
        tabs.DrawItem -= DrawTab;
        tabs.DrawItem += DrawTab;
    }

    static void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tabs) return;
        var pal = Tone;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var bounds = e.Bounds;
        using (var bg = new SolidBrush(selected ? ColorOf(pal.Window) : ColorOf(pal.Header)))
            e.Graphics.FillRectangle(bg, bounds);
        if (selected)
        {
            using var accent = new SolidBrush(ColorOf(pal.Accent));
            e.Graphics.FillRectangle(accent, bounds.Left + 8, bounds.Bottom - 2, Math.Max(8, bounds.Width - 16), 2);
        }
        var text = e.Index >= 0 && e.Index < tabs.TabPages.Count ? tabs.TabPages[e.Index].Text : "";
        TextRenderer.DrawText(
            e.Graphics,
            text,
            tabs.Font,
            bounds,
            ColorOf(pal.Text),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    static void ApplyTree(Control parent, FormTone.Palette pal, int dpi)
    {
        var window = ColorOf(pal.Window);
        var text = ColorOf(pal.Text);
        var secondary = ColorOf(pal.Secondary);
        switch (parent)
        {
            case Button button:
                StyleButton(button, button.Tag is UiButtonKind kind ? kind : UiButtonKind.Secondary);
                SizeToText(button, dpi);
                return;
            case DataGridView grid:
                StyleGrid(grid);
                return;
            case UsageChartBox plot:
                plot.BackColor = window;
                return;
            case TabControl tabs:
                StyleTabs(tabs, pal, dpi);
                break;
            case TextBox or ComboBox or NumericUpDown or DateTimePicker or FlatDatePicker or FlatUnitField:
                StyleInput(parent, pal, dpi);
                return;
            case CheckBox box:
                box.ForeColor = text;
                box.BackColor = window;
                box.AutoSize = true;
                if (box is FlatCheck)
                {
                    box.FlatStyle = FlatStyle.Flat;
                    box.FlatAppearance.BorderSize = 0;
                    box.FlatAppearance.CheckedBackColor = window;
                    box.FlatAppearance.MouseOverBackColor = window;
                    box.FlatAppearance.MouseDownBackColor = window;
                    return;
                }
                box.FlatStyle = FlatStyle.Standard;
                if (box.IsHandleCreated) NativeTheme.DarkExplorer(box.Handle);
                return;
            case LinkLabel link:
                link.LinkColor = ColorOf(pal.Accent);
                link.ActiveLinkColor = ColorOf(pal.AccentHover);
                link.VisitedLinkColor = ColorOf(pal.Accent);
                link.BackColor = Color.Transparent;
                return;
            case Label label:
                if (IsThemeSecondary(label.ForeColor))
                    label.ForeColor = secondary;
                else if (IsThemeText(label.ForeColor))
                    label.ForeColor = text;
                label.BackColor = Color.Transparent;
                break;
            case FieldFrame frame:
                frame.BackColor = ColorOf(pal.Field);
                if (frame.Controls.Count == 1 && frame.Controls[0] is not TextBox { Multiline: true })
                {
                    var h = FieldPx(dpi);
                    frame.Height = h;
                    frame.MinimumSize = new Size(0, h);
                    frame.MaximumSize = new Size(0, h);
                    frame.Relayout();
                }
                break;
            case AppearanceSegment segment:
                segment.BackColor = window;
                segment.Invalidate();
                return;
            case FloatingBarSideSegment floatingSide:
                floatingSide.BackColor = window;
                floatingSide.Invalidate();
                return;
            case FloatingBarMetricSegment floatingMetric:
                floatingMetric.BackColor = window;
                floatingMetric.Invalidate();
                return;
            case FloatingBarOpacitySlider floatingOpacity:
                floatingOpacity.BackColor = window;
                floatingOpacity.Invalidate();
                return;
            case FieldRowPanel row:
                row.BackColor = window;
                row.ForeColor = text;
                row.Caption.ForeColor = secondary;
                row.Caption.Font = UiFont(9f);
                row.Fit(dpi);
                break;
            case SplitContainer split:
                split.BackColor = ColorOf(pal.Hairline);
                split.Panel1.BackColor = window;
                split.Panel2.BackColor = window;
                break;
            case Panel or TableLayoutPanel or FlowLayoutPanel or TabPage or UserControl:
                parent.BackColor = window;
                parent.ForeColor = text;
                break;
        }

        foreach (Control child in parent.Controls)
            ApplyTree(child, pal, dpi);
    }

    internal static GraphicsPath RoundRect(Rectangle bounds, int radius)
        => RoundRect(new RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height), radius);

    internal static GraphicsPath RoundRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(2f, Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height)));
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // GDI+ DrawRectangle with a 1px pen rasterizes the bottom and right edges one pixel heavy.
    // Fill must stay on device pixels; AntiAlias (set for the chevron) smears a 1px rect across two rows.
    internal static void DrawHairline(Graphics g, Color color, int width, int height)
    {
        if (width < 2 || height < 2) return;
        var smooth = g.SmoothingMode;
        var offset = g.PixelOffsetMode;
        var unit = g.PageUnit;
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.None;
        g.PageUnit = GraphicsUnit.Pixel;
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, 0, 0, width, 1);
        g.FillRectangle(brush, 0, height - 1, width, 1);
        if (height > 2)
        {
            g.FillRectangle(brush, 0, 1, 1, height - 2);
            g.FillRectangle(brush, width - 1, 1, 1, height - 2);
        }
        g.PageUnit = unit;
        g.PixelOffsetMode = offset;
        g.SmoothingMode = smooth;
    }

    internal static void DrawRoundBorder(Graphics g, Color stroke, Color outside, int width, int height, int radius)
    {
        if (width < 2 || height < 2) return;
        var smooth = g.SmoothingMode;
        var offset = g.PixelOffsetMode;
        var unit = g.PageUnit;
        Region? previous = null;
        g.PageUnit = GraphicsUnit.Pixel;
        g.PixelOffsetMode = PixelOffsetMode.None;
        var bounds = new RectangleF(0.5f, 0.5f, Math.Max(1f, width - 1f), Math.Max(1f, height - 1f));
        using var path = RoundRect(bounds, Math.Max(1, radius));
        try
        {
            previous = g.Clip;
            using var outsideRegion = new Region(new Rectangle(0, 0, width, height));
            outsideRegion.Exclude(path);
            g.SmoothingMode = SmoothingMode.None;
            g.SetClip(outsideRegion, CombineMode.Replace);
            using var fill = new SolidBrush(outside);
            g.FillRectangle(fill, 0, 0, width, height);
        }
        finally
        {
            if (previous is not null)
            {
                g.Clip = previous;
                previous.Dispose();
            }
            else g.ResetClip();
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var pen = new Pen(stroke, 1f);
        g.DrawPath(pen, path);
        g.PageUnit = unit;
        g.PixelOffsetMode = offset;
        g.SmoothingMode = smooth;
    }

    static void ApplyTitleBar(Form form)
    {
        void Apply()
        {
            var dark = UseLightTheme() ? 0 : 1;
            _ = DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        }
        if (form.IsHandleCreated) Apply();
        else form.HandleCreated += (_, _) => Apply();
    }

    const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

    const int RgnDiff = 4;

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    static extern int CombineRgn(IntPtr hrgnDest, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int nCombineMode);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

}

static class NativeTheme
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string? pszSubIdList);

    [DllImport("uxtheme.dll", EntryPoint = "#133")]
    static extern int AllowDarkModeForWindow(IntPtr hwnd, bool allow);

    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#104")]
    static extern void RefreshImmersiveColorPolicyState();

    const int WmThemeChanged = 0x031A;

    [DllImport("user32.dll")]
    static extern bool GetComboBoxInfo(IntPtr hwndCombo, ref ComboBoxInfo info);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out Rect lpRect);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? window);

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    const int WmSetRedraw = 0x000B;

    public static void SetRedraw(Control control, bool enabled)
    {
        if (!control.IsHandleCreated) return;
        SendMessage(control.Handle, WmSetRedraw, (IntPtr)(enabled ? 1 : 0), IntPtr.Zero);
        if (enabled)
        {
            control.Invalidate(true);
            control.Update();
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public static void Strip(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        _ = SetWindowTheme(hwnd, "", "");
        const int GwlStyle = -16;
        const int GwlExStyle = -20;
        const int WsBorder = 0x00800000;
        const int WsExClientEdge = 0x00000200;
        const int WsExStaticEdge = 0x00020000;
        const int WsExWindowEdge = 0x00000100;
        const uint SwpNosize = 0x0001;
        const uint SwpNomove = 0x0002;
        const uint SwpNozorder = 0x0004;
        const uint SwpFramechanged = 0x0020;
        var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlStyle, (IntPtr)(style & ~WsBorder));
        var ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)(ex & ~WsExClientEdge & ~WsExStaticEdge & ~WsExWindowEdge));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNosize | SwpNomove | SwpNozorder | SwpFramechanged);
    }

    public static void PreferAppDarkMode()
    {
        try
        {
            SetPreferredAppMode(UiChrome.UseLightTheme() ? 0 : 2);
            RefreshImmersiveColorPolicyState();
        }
        catch
        {
            // older Windows builds omit these ordinals
        }
    }

    public static void StripCombo(IntPtr hwnd)
    {
        Strip(hwnd);
        var info = new ComboBoxInfo { cbSize = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(hwnd, ref info)) return;
        if (info.hwndItem != IntPtr.Zero) Strip(info.hwndItem);
        if (info.hwndList != IntPtr.Zero) Strip(info.hwndList);
    }

    public static void DarkExplorer(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try { AllowDarkModeForWindow(hwnd, !UiChrome.UseLightTheme()); }
        catch { }
        _ = SetWindowTheme(hwnd, UiChrome.UseLightTheme() ? "Explorer" : "DarkMode_Explorer", null);
        SendMessage(hwnd, WmThemeChanged, IntPtr.Zero, IntPtr.Zero);
    }

    public static void DarkScroll(Control scroll)
    {
        if (scroll is null || !scroll.IsHandleCreated) return;
        DarkExplorer(scroll.Handle);
        var child = IntPtr.Zero;
        while ((child = FindWindowEx(scroll.Handle, child, "ScrollBar", null)) != IntPtr.Zero)
            DarkExplorer(child);
    }

    public static void DarkTree(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        DarkExplorer(hwnd);
        var child = IntPtr.Zero;
        while ((child = FindWindowEx(hwnd, child, null, null)) != IntPtr.Zero)
            DarkTree(child);
    }

    public static void Spin(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        Strip(hwnd);
        var child = IntPtr.Zero;
        while ((child = FindWindowEx(hwnd, child, null, null)) != IntPtr.Zero)
        {
            Strip(child);
            var cls = ClassName(child);
            if (cls.Contains("updown", StringComparison.OrdinalIgnoreCase))
                ShowWindow(child, 0);
        }
    }

    static string ClassName(IntPtr hwnd)
    {
        var buf = new char[64];
        var n = GetClassName(hwnd, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : "";
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hWnd, char[] lpClassName, int nMaxCount);

    public static void ComboList(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var info = new ComboBoxInfo { cbSize = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(hwnd, ref info) || info.hwndList == IntPtr.Zero) return;
        DarkExplorer(info.hwndList);
    }

    public static bool ScreenHitsComboList(IntPtr combo, Point screen)
    {
        var info = new ComboBoxInfo { cbSize = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(combo, ref info) || info.hwndList == IntPtr.Zero || !IsWindowVisible(info.hwndList))
            return false;
        if (!GetWindowRect(info.hwndList, out var rc)) return false;
        return screen.X >= rc.Left && screen.X < rc.Right && screen.Y >= rc.Top && screen.Y < rc.Bottom;
    }

    public static Rectangle ComboButton(IntPtr hwnd, int fallbackLeft, int height, int width)
    {
        var info = new ComboBoxInfo { cbSize = Marshal.SizeOf<ComboBoxInfo>() };
        if (hwnd != IntPtr.Zero && GetComboBoxInfo(hwnd, ref info))
        {
            var left = Math.Max(0, Math.Min(info.rcButton.Left, fallbackLeft));
            return Rectangle.FromLTRB(left, 1, Math.Max(left + 1, width - 1), Math.Max(2, height - 1));
        }
        return Rectangle.FromLTRB(fallbackLeft, 1, width - 1, Math.Max(2, height - 1));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ComboBoxInfo
    {
        public int cbSize;
        public Rect rcItem;
        public Rect rcButton;
        public int stateButton;
        public IntPtr hwndCombo;
        public IntPtr hwndItem;
        public IntPtr hwndList;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

sealed class FieldStrokeLayer : Control
{
    const int WsExTransparent = 0x00000020;

    public FieldStrokeLayer()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        UpdateStyles();
        TabStop = false;
        Enabled = false;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExTransparent;
            return cp;
        }
    }

    public void SyncShape()
    {
        if (!IsHandleCreated || Width <= 1 || Height <= 1) return;
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        UiChrome.ApplyRingRegion(this, UiLayout.ScalePx(FormTone.ButtonRadius, dpi), UiLayout.ScalePx(FormTone.FieldInset, dpi));
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SyncShape();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        SyncShape();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(UiChrome.ColorOf(UiChrome.Tone.Field));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var parent = Parent as FieldFrame;
        UiChrome.PaintFieldRing(e.Graphics, Width, Height, DeviceDpi > 0 ? DeviceDpi : 96, parent?.Active ?? false);
    }
}

sealed class FieldFrame : Panel
{
    readonly FieldStrokeLayer _stroke = new();
    bool _active;
    bool _held;

    public FieldFrame()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        UpdateStyles();
        _stroke.Dock = DockStyle.None;
        Controls.Add(_stroke);
    }

    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            Invalidate();
            _stroke.Invalidate();
        }
    }

    public bool Held
    {
        get => _held;
        set
        {
            _held = value;
            RefreshActive();
        }
    }

    public void Relayout() => LayoutInner();

    void RefreshActive() => Active = _held || ContainsFocus;

    void WatchFocus(Control? control)
    {
        if (control is null) return;
        control.GotFocus -= OnChildFocus;
        control.GotFocus += OnChildFocus;
        control.LostFocus -= OnChildBlur;
        control.LostFocus += OnChildBlur;
        control.ControlAdded -= OnNestedAdded;
        control.ControlAdded += OnNestedAdded;
        if (control is ComboBox combo)
        {
            combo.DropDown -= OnComboDropDown;
            combo.DropDown += OnComboDropDown;
            combo.DropDownClosed -= OnComboClosed;
            combo.DropDownClosed += OnComboClosed;
        }
        foreach (Control child in control.Controls)
            WatchFocus(child);
    }

    void OnNestedAdded(object? sender, ControlEventArgs e) => WatchFocus(e.Control);
    void OnChildFocus(object? sender, EventArgs e) => Active = true;
    void OnComboDropDown(object? sender, EventArgs e) => Active = true;
    void OnChildBlur(object? sender, EventArgs e) => QueueRefresh();
    void OnComboClosed(object? sender, EventArgs e) => QueueRefresh();

    void QueueRefresh()
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(() =>
        {
            if (!IsDisposed) RefreshActive();
        });
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        if (Parent is FieldRowPanel { HasCaption: true, FieldWidth: > 0 } row)
        {
            var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            width = Math.Min(width, row.ScaledFieldWidth(dpi));
        }
        base.SetBoundsCore(x, y, width, height, specified);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (Content() is TextBox { Multiline: true })
            return base.GetPreferredSize(proposedSize);
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        var h = UiChrome.FieldPx(dpi);
        var w = proposedSize.Width > 0 ? proposedSize.Width : Math.Max(Width, 80);
        if (Parent is FieldRowPanel { HasCaption: true, FieldWidth: > 0 } row)
            w = Math.Min(w, row.ScaledFieldWidth(dpi));
        return new Size(Math.Max(8, w), h);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        if (e.Control is not null and not FieldStrokeLayer) WatchFocus(e.Control);
        base.OnControlAdded(e);
        LayoutInner();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SyncShape();
        LayoutInner();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        SyncShape();
        LayoutInner();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        LayoutInner();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var window = Parent?.BackColor ?? UiChrome.ColorOf(UiChrome.Tone.Window);
        e.Graphics.Clear(window);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        UiChrome.PaintFieldBox(e.Graphics, Width, Height, DeviceDpi > 0 ? DeviceDpi : 96, _active);
    }

    void SyncShape()
    {
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        UiChrome.ApplyRoundRegion(this, UiLayout.ScalePx(FormTone.ButtonRadius, dpi));
    }

    Control? Content()
    {
        foreach (Control child in Controls)
        {
            if (child is not FieldStrokeLayer)
                return child;
        }
        return null;
    }

    void LayoutInner()
    {
        if (Padding != Padding.Empty)
            Padding = Padding.Empty;
        var inner = Content();
        if (inner is null) return;
        inner.Dock = DockStyle.None;
        inner.Margin = Padding.Empty;
        var box = ClientRectangle;
        if (inner is NumericUpDown or FlatDigitBox or FlatUnitField or TextBox { Multiline: true } or ComboBox or FlatDatePicker)
        {
            inner.Bounds = new Rectangle(box.X, box.Y, Math.Max(8, box.Width), Math.Max(8, box.Height));
            if (inner is ComboBox combo)
            {
                var innerH = Math.Max(16, inner.Height - 6);
                if (combo.ItemHeight != innerH)
                    combo.ItemHeight = innerH;
            }
        }
        else
        {
            var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            var padX = UiLayout.ScalePx(6, dpi);
            var line = Math.Max(inner.Font.Height + 2, inner.PreferredSize.Height);
            inner.Size = new Size(Math.Max(8, box.Width - padX * 2), line);
            inner.Location = new Point(box.X + padX, box.Y + Math.Max(0, (box.Height - line) / 2));
        }
        _stroke.Bounds = box;
        _stroke.BringToFront();
        _stroke.SyncShape();
    }
}

sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkMenuColors()) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var pal = UiChrome.Tone;
        var fill = e.Item.Selected ? UiChrome.ColorOf(pal.Selection) : UiChrome.ColorOf(pal.Field);
        using var br = new SolidBrush(fill);
        e.Graphics.FillRectangle(br, new Rectangle(Point.Empty, e.Item.Size));
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(UiChrome.ColorOf(UiChrome.Tone.Hairline));
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, Math.Max(8, e.Item.Width - 8), y);
    }

    sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color MenuBorder => UiChrome.ColorOf(UiChrome.Tone.Stroke);
        public override Color MenuItemBorder => UiChrome.ColorOf(UiChrome.Tone.Selection);
        public override Color MenuItemSelected => UiChrome.ColorOf(UiChrome.Tone.Selection);
        public override Color MenuItemSelectedGradientBegin => UiChrome.ColorOf(UiChrome.Tone.Selection);
        public override Color MenuItemSelectedGradientEnd => UiChrome.ColorOf(UiChrome.Tone.Selection);
        public override Color ToolStripDropDownBackground => UiChrome.ColorOf(UiChrome.Tone.Field);
        public override Color ImageMarginGradientBegin => UiChrome.ColorOf(UiChrome.Tone.Field);
        public override Color ImageMarginGradientMiddle => UiChrome.ColorOf(UiChrome.Tone.Field);
        public override Color ImageMarginGradientEnd => UiChrome.ColorOf(UiChrome.Tone.Field);
        public override Color SeparatorDark => UiChrome.ColorOf(UiChrome.Tone.Hairline);
        public override Color SeparatorLight => UiChrome.ColorOf(UiChrome.Tone.Hairline);
    }
}

sealed class AppearanceSegment : Control
{
    public event EventHandler? SelectionChanged;

    enum IconKind { Display, Sun, Moon }

    readonly record struct Segment(string Value, string Title, IconKind Icon, int Width);

    static readonly Segment[] Segments = BuildSegments();

    public static int DesignWidth { get; } = 4 + Segments.Sum(s => s.Width);

    string _value = "system";
    readonly List<Rectangle> _hits = [];

    public string Value
    {
        get => _value;
        set
        {
            var next = AppConfig.NormalizeAppearance(value);
            if (next == _value) return;
            _value = next;
            var title = Segments.First(s => s.Value == next).Title;
            AccessibleName = "颜色 " + title;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public AppearanceSegment()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleName = "颜色 跟随系统";
        Height = FormTone.FieldHeight;
        Width = DesignWidth;
    }

    static Segment[] BuildSegments()
    {
        return
        [
            Make("system", "跟随系统", IconKind.Display),
            Make("light", "浅色", IconKind.Sun),
            Make("dark", "深色", IconKind.Moon),
        ];
    }

    static Segment Make(string value, string title, IconKind icon)
    {
        var text = DesignTextWidth(title);
        var textWidth = Math.Max(text, title.Length * 13);
        return new Segment(value, title, icon, 10 + 14 + 6 + textWidth + 12);
    }

    static int DesignTextWidth(string text)
    {
        using var font = UiChrome.UiFont(9f);
        using var bmp = new Bitmap(1, 1);
        bmp.SetResolution(96, 96);
        using var g = Graphics.FromImage(bmp);
        var size = g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic);
        return Math.Max(8, (int)Math.Ceiling(size.Width));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var hit = Hit(e.Location);
        if (hit is not null) Value = hit;
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var index = Array.FindIndex(Segments, s => s.Value == _value);
        if (e.KeyCode == Keys.Left && index > 0)
        {
            Value = Segments[index - 1].Value;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right && index >= 0 && index < Segments.Length - 1)
        {
            Value = Segments[index + 1].Value;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    string? Hit(Point pt)
    {
        for (var i = 0; i < _hits.Count && i < Segments.Length; i++)
            if (_hits[i].Contains(pt)) return Segments[i].Value;
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var light = UiChrome.UseLightTheme();
        var track = UiChrome.ColorOf(light ? pal.Button : pal.Header);
        var chip = UiChrome.ColorOf(light ? pal.Field : pal.ButtonHover);
        var text = UiChrome.ColorOf(pal.Text);
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        int S(int px) => UiLayout.ScalePx(px, dpi);
        var pad = Math.Max(1, S(2));
        var bounds = ClientRectangle;
        bounds.Inflate(-1, -1);
        if (bounds.Width < 4 || bounds.Height < 4) return;
        using (var path = UiChrome.RoundRect(bounds, S(8)))
        using (var brush = new SolidBrush(track))
            g.FillPath(brush, path);

        using var font = UiChrome.UiFont(9f);
        _hits.Clear();
        var x = bounds.X + pad;
        var y = bounds.Y + pad;
        var h = Math.Max(8, bounds.Height - pad * 2);
        foreach (var seg in Segments)
        {
            var w = S(seg.Width);
            if (x + w > bounds.Right - pad) w = Math.Max(8, bounds.Right - pad - x);
            var box = new Rectangle(x, y, w, h);
            _hits.Add(box);
            if (seg.Value == _value)
            {
                var chipBox = box;
                chipBox.Inflate(-1, -1);
                using var chipPath = UiChrome.RoundRect(chipBox, S(6));
                using var chipBrush = new SolidBrush(chip);
                g.FillPath(chipBrush, chipPath);
            }
            var icon = new Rectangle(box.X + S(10), box.Y + Math.Max(0, (box.Height - S(14)) / 2), S(14), S(14));
            DrawIcon(g, icon, seg.Icon, text);
            var label = new Rectangle(icon.Right + S(6), box.Y, Math.Max(0, box.Right - S(8) - icon.Right - S(6)), box.Height);
            TextRenderer.DrawText(g, seg.Title, font, label, text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            x += w;
        }
    }

    static void DrawIcon(Graphics g, Rectangle box, IconKind kind, Color color)
    {
        if (box.Width < 4 || box.Height < 4) return;
        using var pen = new Pen(color, Math.Max(1.1f, box.Width / 14f * 1.35f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        float x = box.X, y = box.Y, w = box.Width, h = box.Height;
        switch (kind)
        {
            case IconKind.Display:
                g.DrawRectangle(pen, x + w * 0.08f, y + h * 0.1f, w * 0.84f, h * 0.56f);
                g.DrawLine(pen, x + w * 0.5f, y + h * 0.66f, x + w * 0.5f, y + h * 0.84f);
                g.DrawLine(pen, x + w * 0.28f, y + h * 0.84f, x + w * 0.72f, y + h * 0.84f);
                break;
            case IconKind.Sun:
            {
                var r = w * 0.16f;
                g.DrawEllipse(pen, x + w / 2f - r, y + h / 2f - r, r * 2f, r * 2f);
                void Ray(float dx, float dy)
                {
                    g.DrawLine(pen,
                        x + w / 2f + dx * w * 0.32f, y + h / 2f + dy * h * 0.32f,
                        x + w / 2f + dx * w * 0.46f, y + h / 2f + dy * h * 0.46f);
                }
                Ray(0, -1); Ray(0, 1); Ray(-1, 0); Ray(1, 0);
                break;
            }
            case IconKind.Moon:
                g.DrawArc(pen, x + w * 0.2f, y + h * 0.08f, w * 0.62f, h * 0.84f, 50, 260);
                break;
        }
    }
}

sealed class FieldRowPanel : Panel
{
    public Label Caption { get; }
    public Control Field { get; }
    public int FieldWidth { get; }
    /// <summary>标签行右侧紧跟的小控件（说明图标）：和 macOS 一样贴在标签后面，不单独占一行。</summary>
    public Control? CaptionTrail { get; private set; }
    public bool HasCaption => Caption is not null && !string.IsNullOrEmpty(Caption.Text);

    public void SetCaptionTrail(Control trail)
    {
        CaptionTrail = trail;
        trail.Margin = Padding.Empty;
        Controls.Add(trail);
        // WinForms 的 Controls 集合是「后加的排在后面」，而标签铺满整行、会把自己后加的小图标
        // 整块盖住（标签本身不透明）。图标必须提到最上层，否则排版位置对、屏幕上看不见。
        trail.BringToFront();
        PerformLayout();
    }

    public int ScaledFieldWidth(int dpi) =>
        FieldWidth > 0 ? UiLayout.ScalePx(FieldWidth, dpi) : Math.Max(8, Width);

    public FieldRowPanel(string label, Control field, int fieldWidth = FormTone.FieldMaxWidth, bool side = false)
    {
        Side = side;
        AutoSize = false;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.None;
        Margin = side ? new Padding(0, 0, 0, 0) : new Padding(0, 4, 0, 6);
        Tag = UiChrome.FieldRowTag;
        FieldWidth = fieldWidth;
        Caption = new Label
        {
            Text = label,
            AutoSize = false,
            Dock = DockStyle.None,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Visible = label.Length > 0,
        };
        Field = field;
        field.Dock = DockStyle.None;
        field.Margin = Padding.Empty;
        Controls.Add(field);
        Controls.Add(Caption);
        Height = side ? UiLayout.ScalePx(FormTone.RowHeight, 96) : FormTone.FieldHeight + (label.Length > 0 ? 24 : 8);
        MinimumSize = new Size(0, Height);
    }

    /// <summary>标签在左固定列、控件贴齐右边线（macOS 设置页的行结构）。</summary>
    public bool Side { get; }

    public void Fit(int dpi)
    {
        var h = MeasureHeight(dpi, Width);
        MinimumSize = new Size(MinimumSize.Width, h);
        Height = h;
        PerformLayout();
    }

    int MeasureHeight(int dpi, int width)
    {
        var fieldH = Math.Max(UiChrome.FieldPx(dpi), Field?.GetPreferredSize(new Size(Math.Max(80, width), 0)).Height ?? 0);
        if (Side)
            return Math.Max(UiLayout.ScalePx(FormTone.RowHeight, dpi), fieldH + UiLayout.ScalePx(8, dpi));
        if (!HasCaption) return fieldH;
        return CaptionHeight(dpi) + UiLayout.ScalePx(4, dpi) + fieldH;
    }

    /// <summary>按钮组 / 勾选框这类按“子控件实际宽度之和”算，避免按首选宽度留出多余空隙。</summary>
    static int FlowContentWidth(FlowLayoutPanel flow)
    {
        var w = 0;
        Control? last = null;
        foreach (Control child in flow.Controls)
        {
            if (!child.Visible) continue;
            w += child.Width + child.Margin.Left + child.Margin.Right;
            last = child;
        }
        if (last is not null) w -= last.Margin.Right;
        return w;
    }

    /// <summary>侧栏模式的标签列宽，超出 42% 宽度时退让。</summary>
    public int SideLabelWidth(int dpi) =>
        Math.Min(UiLayout.ScalePx(FormTone.LabelColumn, dpi), Math.Max(UiLayout.ScalePx(64, dpi), (int)(Width * 0.42f)));

    int CaptionHeight(int dpi) => UiLayout.ScalePx(18, dpi);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var w = proposedSize.Width > 1 ? proposedSize.Width : Math.Max(Width, 80);
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        return new Size(w, MeasureHeight(dpi, w));
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        if (Field is null || Caption is null) return;
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        var want = MeasureHeight(dpi, Width);
        if (Math.Abs(Height - want) > 1)
        {
            MinimumSize = new Size(MinimumSize.Width, want);
            Height = want;
        }
        if (Side)
        {
            LayoutSide(dpi);
            base.OnLayout(levent);
            return;
        }
        var capH = HasCaption ? CaptionHeight(dpi) : 0;
        var gap = HasCaption ? UiLayout.ScalePx(4, dpi) : 0;
        var maxW = ScaledFieldWidth(dpi);
        var fieldW = HasCaption ? Math.Min(Math.Max(8, Width), maxW) : Math.Max(8, Width);
        Field.Dock = DockStyle.None;
        Field.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        Field.MaximumSize = HasCaption && FieldWidth > 0 ? new Size(maxW, 0) : Size.Empty;
        if (HasCaption)
            Caption.SetBounds(0, 0, Math.Max(fieldW, Width), capH);
        else
            Caption.SetBounds(0, 0, 0, 0);
        if (CaptionTrail is { } trail && HasCaption)
        {
            var capTextW = TextRenderer.MeasureText(Caption.Text, Caption.Font,
                new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
            var tx = Math.Min(Math.Max(0, Width - trail.Width), capTextW + UiLayout.ScalePx(8, dpi));
            trail.SetBounds(tx, Math.Max(0, (capH - trail.Height) / 2), trail.Width, trail.Height);
        }
        var fieldH = Math.Max(8, Height - capH - gap);
        Field.SetBounds(0, capH + gap, fieldW, fieldH);
        base.OnLayout(levent);
    }

    /// <summary>标签占左侧固定列，控件贴齐右边线并垂直居中。</summary>
    void LayoutSide(int dpi)
    {
        var labelW = HasCaption ? SideLabelWidth(dpi) : 0;
        var gap = HasCaption ? UiLayout.ScalePx(10, dpi) : 0;
        if (HasCaption)
            Caption.SetBounds(0, 0, labelW, Height);
        else
            Caption.SetBounds(0, 0, 0, 0);

        if (CaptionTrail is { } trail && HasCaption)
        {
            var capTextW = TextRenderer.MeasureText(Caption.Text, Caption.Font,
                new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
            var tx = Math.Min(Math.Max(0, labelW - trail.Width), capTextW + UiLayout.ScalePx(6, dpi));
            trail.SetBounds(tx, Math.Max(0, (Height - trail.Height) / 2), trail.Width, trail.Height);
        }

        var avail = Math.Max(UiLayout.ScalePx(48, dpi), Width - labelW - gap);
        Field.Dock = DockStyle.None;
        Field.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        // 上一轮布局留下的封顶宽度会把 AutoSize 控件“棘轮”式压窄，先清掉再量。
        Field.MaximumSize = Size.Empty;
        // 勾选框、状态文字、按钮组这类“小控件”按内容宽度贴右，不再撑满整段。
        var compact = Field is CheckBox || Field is RadioButton || Field is Label || Field is FlowLayoutPanel
            || Field is Button;
        if (Field is Label text)
        {
            text.AutoSize = false;
            text.TextAlign = ContentAlignment.MiddleRight;
        }
        var pref = Field.GetPreferredSize(new Size(avail, 0));
        int fieldW;
        if (HasCaption && !compact)
        {
            var maxW = FieldWidth > 0 ? ScaledFieldWidth(dpi) : avail;
            fieldW = Math.Min(avail, maxW);
        }
        else
        {
            // 按钮组 / 勾选框这类按“子控件实际宽度之和”算，避免按首选宽度留出多余空隙。
            // 横排控件组只认「子控件宽度之和」（已扣掉最后一个的右边距）：按首选宽度算会把
            // 末尾按钮自带的 8pt 右边距也算进去，整组就会比右边线缩进 8pt。
            var natural = Field is FlowLayoutPanel flow ? FlowContentWidth(flow) : pref.Width;
            // 单控件（勾选框/单选）和横排控件组不额外留 2pt 余量：它们的宽度就是内容本身，
            // 多留的那点会在贴右对齐时变成一条说不清来历的空隙，右边线就跟上面的按钮错开了。
            var slack = Field is FlowLayoutPanel || Field is CheckBox || Field is RadioButton
                ? 0
                : UiLayout.ScalePx(2, dpi);
            // 18pt 的下限是给按钮用的；勾选框本身就只有一个 14pt 的框，套下限会让它离右缘空出几像素。
            var floor = Field is CheckBox || Field is RadioButton ? 0 : UiLayout.ScalePx(18, dpi);
            fieldW = Math.Min(avail, Math.Max(natural + slack, floor));
        }
        Field.MaximumSize = new Size(Math.Max(8, fieldW), 0);
        var fieldH = compact ? pref.Height : Math.Max(UiChrome.FieldPx(dpi), pref.Height);
        // 首选高度是子控件“首选”高度算的，但框住的输入控件（下拉、日期）实际会被撑到 28pt 行高，
        // 比首选高。按实际高度补一遍，容器才不会比里面的控件矮、把控件顶出去。
        if (Field is FlowLayoutPanel content)
        {
            foreach (Control child in content.Controls)
                if (child.Visible) fieldH = Math.Max(fieldH, child.Height + child.Margin.Vertical);
        }
        fieldH = Math.Min(fieldH, Math.Max(8, Height - UiLayout.ScalePx(4, dpi)));
        Field.SetBounds(Math.Max(0, Width - fieldW), Math.Max(0, (Height - fieldH) / 2), fieldW, fieldH);
    }
}

/// <summary>
/// 单行横排的控件组（勾选框 + 说明文字、状态文字 + 按钮这种）。
/// <para>
/// FlowLayoutPanel 只按行排，子控件一律贴顶：一行里 36pt 的状态文字配 26pt 的勾选框时，
/// 勾选框就会高出中线一截，看起来和左边的行标题不在同一水平线上。这里在默认排版之后，
/// 把每个子控件的 Top 挪到竖直中线上，左右顺序不变。
/// </para>
/// </summary>
sealed class RowFlow : FlowLayoutPanel
{
    bool _aligning;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        AlignVertically();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        AlignVertically();
    }

    void AlignVertically()
    {
        if (_aligning) return;
        // 只有单行才对齐；真折成两行时交回 FlowLayoutPanel 自己排，免得几行叠在一起。
        var needed = 0;
        foreach (Control child in Controls)
            if (child.Visible) needed += child.Width + child.Margin.Horizontal;
        if (needed > ClientSize.Width) return;
        _aligning = true;
        try
        {
            foreach (Control child in Controls)
            {
                if (!child.Visible) continue;
                var top = Math.Max(0, (ClientSize.Height - child.Height - child.Margin.Vertical) / 2 + child.Margin.Top);
                if (child.Top != top) child.Top = top;
            }
        }
        finally
        {
            _aligning = false;
        }
    }
}

/// <summary>设置行之间的细分隔线。</summary>
sealed class HairlineRow : Control
{
    public HairlineRow()
    {
        Height = 2;
        Margin = new Padding(0, 0, 0, 0);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var pen = new Pen(UiChrome.ColorOf(UiChrome.Tone.Hairline));
        var y = Math.Max(0, Height / 2);
        e.Graphics.DrawLine(pen, 0, y, Width, y);
    }
}

/// <summary>菜单栏/托盘图标的实时预览：和托盘同一套绘制，按 22px 显示。</summary>
sealed class TrayIconPreview : Control
{
    double? _remaining;
    bool _error;
    string _mode = "ring";

    public TrayIconPreview()
    {
        Size = new Size(26, 26);
        MinimumSize = new Size(26, 26);
        MaximumSize = new Size(26, 26);
        Margin = new Padding(10, 0, 0, 0);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
    }

    public void Show(double? remaining, bool error, string mode)
    {
        if (_remaining == remaining && _error == error && _mode == mode) return;
        _remaining = remaining;
        _error = error;
        _mode = string.IsNullOrEmpty(mode) ? "ring" : mode;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var clear = new SolidBrush(BackColor))
            g.FillRectangle(clear, ClientRectangle);
        var box = Math.Max(10, Math.Min(Width, Height));
        var rect = new Rectangle(0, Math.Max(0, (Height - box) / 2), box, box);
        using var icon = IconRenderer.Make(_remaining, _error, _mode, box);
        using var bmp = icon.ToBitmap();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(bmp, rect);
    }
}

sealed class FlatTabHost : Panel
{
    readonly List<string> _titles = [];
    readonly List<Panel> _pages = [];
    readonly Panel _body = new() { Dock = DockStyle.Fill };
    int _selected;
    int _hover = -1;

    public FlatTabHost()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        Padding = new Padding(SettingsLayout.NavWidth, 0, 0, 0);
        Controls.Add(_body);
    }

    public IReadOnlyList<Panel> Pages => _pages;
    public int TabCount => _pages.Count;
    public event EventHandler? SelectedIndexChanged;

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (value < 0 || value >= _pages.Count || value == _selected) return;
            _selected = value;
            ShowSelected();
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void AddPage(string title, Panel page)
    {
        page.Dock = DockStyle.Fill;
        _titles.Add(title);
        _pages.Add(page);
        _body.Controls.Add(page);
        page.Visible = _pages.Count == 1;
        Invalidate();
    }

    public void PreparePages()
    {
        var bounds = _body.ClientRectangle;
        if (bounds.Width < 8 || bounds.Height < 8) return;
        foreach (var page in _pages)
            page.Bounds = bounds;
    }

    public void FitNav(int dpi)
    {
        var w = UiLayout.ScalePx(SettingsLayout.NavWidth, dpi);
        Padding = new Padding(w, 0, 0, 0);
        _body.Dock = DockStyle.Fill;
        Invalidate();
    }

    int NavSpan => Math.Max(1, Padding.Left);

    int ItemHeight
    {
        get
        {
            var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            return UiLayout.ScalePx(FormTone.TabItemHeight, dpi);
        }
    }

    Rectangle TabSlot(int index)
    {
        var h = ItemHeight;
        return new Rectangle(0, index * h, NavSpan, h);
    }

    int TabAt(Point pt)
    {
        if (pt.X >= NavSpan) return -1;
        for (var i = 0; i < _pages.Count; i++)
        {
            if (TabSlot(i).Contains(pt)) return i;
        }
        return -1;
    }

    void ShowSelected()
    {
        NativeTheme.SetRedraw(this, false);
        try
        {
            for (var i = 0; i < _pages.Count; i++)
            {
                var on = i == _selected;
                if (_pages[i].Visible != on)
                    _pages[i].Visible = on;
                if (on)
                    _pages[i].BringToFront();
            }
        }
        finally
        {
            NativeTheme.SetRedraw(this, true);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        var idx = TabAt(e.Location);
        if (idx >= 0)
            SelectedIndex = idx;
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var idx = TabAt(e.Location);
        if (idx == _hover) return;
        _hover = idx;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(UiChrome.ColorOf(UiChrome.Tone.Window));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var pal = UiChrome.Tone;
        var window = UiChrome.ColorOf(pal.Window);
        var text = UiChrome.ColorOf(pal.Text);
        var secondary = UiChrome.ColorOf(pal.Secondary);
        var accent = UiChrome.ColorOf(pal.Accent);
        var hair = UiChrome.ColorOf(pal.Hairline);
        var header = UiChrome.ColorOf(pal.Header);
        var g = e.Graphics;
        var navW = NavSpan;
        g.Clear(window);
        using (var navBg = new SolidBrush(header))
            g.FillRectangle(navBg, 0, 0, navW, Height);
        using (var line = new SolidBrush(hair))
            g.FillRectangle(line, Math.Max(0, navW - 1), 0, 1, Height);
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        var pad = UiLayout.ScalePx(14, dpi);
        var mark = UiLayout.ScalePx(3, dpi);
        var iconSlot = UiLayout.ScalePx(16, dpi);
        var iconGap = UiLayout.ScalePx(8, dpi);
        using var iconFont = UiChrome.IconFont(11f);
        for (var i = 0; i < _pages.Count; i++)
        {
            var bounds = TabSlot(i);
            var selected = i == _selected;
            var color = selected ? text : secondary;
            if (selected)
            {
                using var fill = new SolidBrush(window);
                g.FillRectangle(fill, bounds);
                using var bar = new SolidBrush(accent);
                g.FillRectangle(bar, bounds.X, bounds.Y + 6, mark, Math.Max(8, bounds.Height - 12));
            }
            else if (i == _hover)
            {
                using var hover = new SolidBrush(window);
                g.FillRectangle(hover, bounds);
            }
            var x = bounds.X + pad;
            var glyph = SettingsLayout.TabGlyph(_titles[i]);
            if (iconFont is not null && glyph.Length > 0)
            {
                var iconBox = new Rectangle(x, bounds.Y, iconSlot, bounds.Height);
                TextRenderer.DrawText(g, glyph, iconFont, iconBox, color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                x += iconSlot + iconGap;
            }
            var label = new Rectangle(x, bounds.Y, Math.Max(8, bounds.Right - x - 8), bounds.Height);
            TextRenderer.DrawText(g, _titles[i], Font, label, color, flags);
        }
    }

}

sealed class FlatCombo : ComboBox
{
    const int WmPaint = 0x000F;
    const int WmWindowPosChanging = 0x0046;
    const int SwpNosize = 0x0001;
    static readonly DropSwitch Switch = new();
    static FlatCombo? _open;

    public FlatCombo()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        IntegralHeight = false;
        MaxDropDownItems = 12;
        Switch.Ensure();
    }

    int DesiredHeight()
    {
        if (Parent is FieldFrame frame && frame.ClientSize.Height > 1)
            return frame.ClientSize.Height;
        return UiChrome.FieldPx(DeviceDpi > 0 ? DeviceDpi : 96);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeTheme.StripCombo(Handle);
        BackColor = UiChrome.ColorOf(UiChrome.Tone.Field);
        ForeColor = UiChrome.ColorOf(UiChrome.Tone.Text);
        ItemHeight = Math.Max(16, DesiredHeight() - 6);
        Height = DesiredHeight();
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        height = DesiredHeight();
        base.SetBoundsCore(x, y, width, height, specified);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        var inner = Math.Max(16, Height - 6);
        if (ItemHeight != inner)
            ItemHeight = inner;
    }

    protected override void OnDropDown(EventArgs e)
    {
        _open = this;
        FitDropDownWidth();
        NativeTheme.ComboList(Handle);
        base.OnDropDown(e);
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        if (_open == this) _open = null;
        base.OnDropDownClosed(e);
    }

    static FlatCombo? OpenCombo =>
        _open is { IsDisposed: false, IsHandleCreated: true, DroppedDown: true } ? _open : null;

    // A click outside an open list only dismisses it. Arm the combo under the cursor
    // and open it on mouse-up so switching dropdowns does not take a second click.
    sealed class DropSwitch : IMessageFilter
    {
        const int WmLButtonDown = 0x0201;
        const int WmLButtonUp = 0x0202;
        bool _installed;
        bool _busy;
        FlatCombo? _arm;

        public void Ensure()
        {
            if (_installed) return;
            Application.AddMessageFilter(this);
            _installed = true;
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (_busy) return false;
            if (m.Msg == WmLButtonDown) return OnDown();
            if (m.Msg == WmLButtonUp) return OnUp();
            return false;
        }

        bool OnDown()
        {
            _arm = null;
            var open = OpenCombo;
            if (open == null) return false;
            var screen = Cursor.Position;
            if (open.RectangleToScreen(open.ClientRectangle).Contains(screen)) return false;
            if (NativeTheme.ScreenHitsComboList(open.Handle, screen)) return false;
            var hit = Hit(screen);
            if (hit == null || hit == open || !hit.Enabled || !hit.Visible) return false;
            _arm = hit;
            _busy = true;
            try { open.DroppedDown = false; }
            finally { _busy = false; }
            return true;
        }

        bool OnUp()
        {
            var hit = _arm;
            _arm = null;
            if (hit == null) return false;
            if (!hit.IsDisposed && hit.IsHandleCreated && hit.Enabled && hit.Visible
                && !hit.DroppedDown
                && hit.RectangleToScreen(hit.ClientRectangle).Contains(Cursor.Position))
            {
                _busy = true;
                try
                {
                    hit.Focus();
                    hit.DroppedDown = true;
                }
                finally { _busy = false; }
            }
            return true;
        }

        static FlatCombo? Hit(Point screen)
        {
            var hwnd = WindowFromPoint(screen);
            return hwnd == IntPtr.Zero ? null : Control.FromChildHandle(hwnd) as FlatCombo;
        }

        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(Point point);
    }

    public void FitDropDownWidth()
    {
        var pad = UiLayout.ScalePx(36, DeviceDpi);
        var max = Math.Max(Width, UiLayout.ScalePx(280, DeviceDpi));
        var w = Width;
        foreach (var item in Items)
        {
            var text = item?.ToString() ?? "";
            w = Math.Max(w, TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + pad);
        }
        DropDownWidth = Math.Min(max, Math.Max(Width, w));
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Graphics is null) return;
        var pal = UiChrome.Tone;
        var edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
        var selected = !edit && (e.State & DrawItemState.Selected) != 0;
        var bg = selected ? UiChrome.ColorOf(pal.Selection) : UiChrome.ColorOf(pal.Field);
        var fg = UiChrome.ColorOf(pal.Text);
        using var br = new SolidBrush(bg);
        e.Graphics.FillRectangle(br, e.Bounds);
        var text = Items[e.Index]?.ToString() ?? "";
        var pad = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 10), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, text, Font, pad, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmWindowPosChanging && m.LParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WindowPos>(m.LParam);
            var want = DesiredHeight();
            if ((pos.Flags & SwpNosize) == 0 && pos.Cy > 0 && pos.Cy != want)
            {
                pos.Cy = want;
                Marshal.StructureToPtr(pos, m.LParam, false);
            }
        }
        const int WmNcPaint = 0x0085;
        if (m.Msg == WmNcPaint)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == WmPaint) PaintChrome();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X, Y, Cx, Cy, Flags;
    }

    void PaintChrome()
    {
        if (!IsHandleCreated || Width <= 1 || Height <= 1) return;
        using var g = Graphics.FromHwnd(Handle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var field = UiChrome.ColorOf(pal.Field);
        var text = UiChrome.ColorOf(pal.Secondary);
        var stroke = UiChrome.ColorOf(Focused || DroppedDown ? pal.Accent : pal.Stroke);
        using (var cover = new SolidBrush(field))
        {
            g.FillRectangle(cover, 0, 0, Width, 3);
            g.FillRectangle(cover, 0, Height - 3, Width, 3);
            g.FillRectangle(cover, 0, 0, 3, Height);
            g.FillRectangle(cover, Width - 3, 0, 3, Height);
        }
        var fallbackLeft = Width - Math.Max(20, UiLayout.ScalePx(20, DeviceDpi));
        var arrow = NativeTheme.ComboButton(Handle, fallbackLeft, Height, Width);
        using (var br = new SolidBrush(field))
            g.FillRectangle(br, arrow);
        DrawChevron(g, arrow, text);
        if (Parent is not FieldFrame)
        {
            var outside = Parent?.BackColor ?? UiChrome.ColorOf(pal.Window);
            if (outside.A == 0) outside = UiChrome.ColorOf(pal.Window);
            var radius = UiLayout.ScalePx(FormTone.ButtonRadius, DeviceDpi > 0 ? DeviceDpi : 96);
            UiChrome.DrawRoundBorder(g, stroke, outside, Width, Height, radius);
        }
    }

    static void DrawChevron(Graphics g, Rectangle area, Color color)
    {
        var cx = area.X + area.Width / 2;
        var cy = area.Y + area.Height / 2;
        using var pen = new Pen(color, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawLines(pen, new[] { new Point(cx - 4, cy - 1), new Point(cx, cy + 3), new Point(cx + 4, cy - 1) });
    }
}

sealed class FlatSpin : NumericUpDown
{
    const int WmPaint = 0x000F;
    readonly System.Windows.Forms.Timer _repeat = new() { Interval = 360 };
    int _press;
    int _hover;

    public FlatSpin()
    {
        BorderStyle = BorderStyle.None;
        DecimalPlaces = 0;
        TextAlign = HorizontalAlignment.Center;
        _repeat.Tick += (_, _) =>
        {
            if (_press == 0) { _repeat.Stop(); return; }
            Step(_press);
            _repeat.Interval = 70;
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _repeat.Dispose();
        base.Dispose(disposing);
    }

    const int WmLButtonDown = 0x0201;
    const int WmLButtonUp = 0x0202;
    const int WmLButtonDblClk = 0x0203;

    Control? NativeButtons => Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "UpDownButtons");
    TextBox? Edit => Controls.OfType<TextBox>().FirstOrDefault();
    int SpinWidth() => Math.Max(22, UiLayout.ScalePx(22, DeviceDpi > 0 ? DeviceDpi : 96));
    Rectangle SpinBox() => new(Math.Max(0, Width - SpinWidth()), 0, SpinWidth() + 1, Height);
    Rectangle UpBox()
    {
        var box = SpinBox();
        return new Rectangle(box.X, box.Y, box.Width, box.Height / 2);
    }
    Rectangle DownBox()
    {
        var box = SpinBox();
        return new Rectangle(box.X, box.Y + box.Height / 2, box.Width, box.Height - box.Height / 2);
    }

    void HideNativeButtons()
    {
        var buttons = NativeButtons;
        if (buttons is null) return;
        buttons.Visible = false;
        buttons.Enabled = false;
        buttons.TabStop = false;
        buttons.SetBounds(-32000, -32000, 0, 0);
    }

    void FitEdit()
    {
        HideNativeButtons();
        var edit = Edit;
        if (edit is null) return;
        edit.BorderStyle = BorderStyle.None;
        edit.Dock = DockStyle.None;
        edit.Margin = Padding.Empty;
        edit.TextAlign = HorizontalAlignment.Center;
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        var spinW = SpinWidth();
        var padX = UiLayout.ScalePx(8, dpi);
        var fontH = Math.Max(edit.Font.Height + 2, TextRenderer.MeasureText("8", edit.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height);
        var h = Math.Min(Math.Max(8, fontH), Math.Max(8, Height - 2));
        var editW = Math.Max(8, Width - spinW - padX);
        edit.MaximumSize = Size.Empty;
        edit.Bounds = new Rectangle(padX, Math.Max(0, (Height - h) / 2), editW, h);
        if (edit.IsHandleCreated) NativeTheme.Strip(edit.Handle);
        UiChrome.CenterEdit(edit, 0);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        HideNativeButtons();
        FitEdit();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeTheme.Spin(Handle);
        BackColor = UiChrome.ColorOf(UiChrome.Tone.Field);
        ForeColor = UiChrome.ColorOf(UiChrome.Tone.Text);
        if (Edit is { } edit)
        {
            edit.BackColor = BackColor;
            edit.ForeColor = ForeColor;
        }
        FitEdit();
        BeginInvoke(FitEdit);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        FitEdit();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitEdit();
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        FitEdit();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var next = UpBox().Contains(e.Location) ? 1 : DownBox().Contains(e.Location) ? -1 : 0;
        if (next != _hover)
        {
            _hover = next;
            Invalidate();
        }
        Cursor = next != 0 ? Cursors.Hand : Cursors.IBeam;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = 0;
        EndRepeat();
        Cursor = Cursors.Default;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (UpBox().Contains(e.Location)) { BeginRepeat(1); return; }
            if (DownBox().Contains(e.Location)) { BeginRepeat(-1); return; }
            if (Edit is { } edit)
            {
                edit.Focus();
                edit.SelectAll();
            }
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        EndRepeat();
        base.OnMouseUp(e);
    }

    void BeginRepeat(int dir)
    {
        Focus();
        Step(dir);
        _press = dir;
        _repeat.Interval = 360;
        _repeat.Start();
        Invalidate();
    }

    void EndRepeat()
    {
        _press = 0;
        _repeat.Stop();
        Invalidate();
    }

    void Step(int dir)
    {
        if (dir > 0) UpButton();
        else DownButton();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is WmLButtonDown or WmLButtonDblClk)
        {
            var raw = m.LParam.ToInt64();
            var pt = new Point((short)(raw & 0xFFFF), (short)((raw >> 16) & 0xFFFF));
            if (UpBox().Contains(pt)) { BeginRepeat(1); return; }
            if (DownBox().Contains(pt)) { BeginRepeat(-1); return; }
        }
        if (m.Msg == WmLButtonUp && _press != 0)
        {
            EndRepeat();
            return;
        }
        try { base.WndProc(ref m); }
        catch (InvalidOperationException) { }
        if (m.Msg == WmPaint)
        {
            HideNativeButtons();
            PaintChrome();
        }
    }

    void PaintChrome()
    {
        if (!IsHandleCreated || Width <= 1 || Height <= 1) return;
        using var g = Graphics.FromHwnd(Handle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var field = UiChrome.ColorOf(pal.Field);
        var stroke = UiChrome.ColorOf(pal.Stroke);
        var text = UiChrome.ColorOf(pal.Secondary);
        var hover = UiChrome.ColorOf(pal.ButtonHover);
        var arrow = SpinBox();
        using (var br = new SolidBrush(field))
        {
            g.FillRectangle(br, arrow);
            g.FillRectangle(br, arrow.X, 0, arrow.Width, 3);
            g.FillRectangle(br, arrow.X, Math.Max(0, Height - 3), arrow.Width, 3);
        }
        var up = UpBox();
        var down = DownBox();
        if (_hover == 1 || _press == 1)
        {
            using var br = new SolidBrush(hover);
            g.FillRectangle(br, up);
        }
        if (_hover == -1 || _press == -1)
        {
            using var br = new SolidBrush(hover);
            g.FillRectangle(br, down);
        }
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        DrawSpinChevron(g, up, text, up: true, dpi);
        DrawSpinChevron(g, down, text, up: false, dpi);
        if (Parent is not FieldFrame)
            UiChrome.DrawHairline(g, stroke, Width, Height);
    }

    internal static void DrawSpinChevron(Graphics g, Rectangle area, Color color, bool up, int dpi)
    {
        var s = Math.Max(3, UiLayout.ScalePx(3, dpi));
        var cx = area.X + area.Width / 2;
        var cy = area.Y + area.Height / 2;
        using var pen = new Pen(color, Math.Max(1.2f, dpi / 96f * 1.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (up)
            g.DrawLines(pen, new[] { new Point(cx - s, cy + s - 1), new Point(cx, cy - s + 1), new Point(cx + s, cy + s - 1) });
        else
            g.DrawLines(pen, new[] { new Point(cx - s, cy - s + 1), new Point(cx, cy + s - 1), new Point(cx + s, cy - s + 1) });
    }
}

sealed class FlatDigitBox : Control
{
    readonly TextBox _edit = new()
    {
        BorderStyle = BorderStyle.None,
        TextAlign = HorizontalAlignment.Center,
        Margin = Padding.Empty,
    };
    readonly System.Windows.Forms.Timer _repeat = new() { Interval = 360 };
    int _value;
    int _min;
    int _max = 23;
    int _press;
    int _hover;

    public event EventHandler? ValueChanged;

    public FlatDigitBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        UpdateStyles();
        _edit.Text = "0";
        _edit.KeyDown += OnEditKeyDown;
        _edit.LostFocus += (_, _) => Commit();
        Controls.Add(_edit);
        _repeat.Tick += (_, _) =>
        {
            if (_press == 0) { _repeat.Stop(); return; }
            Step(_press);
            _repeat.Interval = 70;
        };
        TabStop = true;
        Cursor = Cursors.IBeam;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _repeat.Dispose();
        base.Dispose(disposing);
    }

    public int Minimum
    {
        get => _min;
        set { _min = value; Value = _value; }
    }

    public int Maximum
    {
        get => _max;
        set { _max = value; Value = _value; }
    }

    public int Value
    {
        get => _value;
        set
        {
            var next = Math.Clamp(value, _min, _max);
            if (next == _value && _edit.Text == next.ToString()) return;
            _value = next;
            _edit.Text = next.ToString();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    int Dpi() => DeviceDpi > 0 ? DeviceDpi : 96;
    int SpinWidth() => Math.Max(22, UiLayout.ScalePx(22, Dpi()));
    Rectangle SpinBox() => new(Math.Max(0, Width - SpinWidth()), 0, SpinWidth(), Height);
    Rectangle UpBox()
    {
        var box = SpinBox();
        return new Rectangle(box.X, box.Y, box.Width, box.Height / 2);
    }
    Rectangle DownBox()
    {
        var box = SpinBox();
        return new Rectangle(box.X, box.Y + box.Height / 2, box.Width, box.Height - box.Height / 2);
    }

    void FitEdit()
    {
        var padX = UiLayout.ScalePx(8, Dpi());
        var fontH = Math.Max(_edit.Font.Height + 2, TextRenderer.MeasureText("8", _edit.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height);
        var h = Math.Min(Math.Max(8, fontH), Math.Max(8, Height - 2));
        _edit.Bounds = new Rectangle(padX, Math.Max(0, (Height - h) / 2), Math.Max(8, Width - SpinWidth() - padX), h);
        _edit.BackColor = UiChrome.ColorOf(UiChrome.Tone.Field);
        _edit.ForeColor = UiChrome.ColorOf(UiChrome.Tone.Text);
        if (_edit.IsHandleCreated) NativeTheme.Strip(_edit.Handle);
        UiChrome.CenterEdit(_edit, 0);
    }

    void Commit()
    {
        if (int.TryParse(_edit.Text, out var n))
            Value = n;
        else
            _edit.Text = _value.ToString();
    }

    void Step(int dir) => Value = _value + dir;

    void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Up) { Step(1); e.Handled = true; }
        else if (e.KeyCode == Keys.Down) { Step(-1); e.Handled = true; }
        else if (e.KeyCode == Keys.Enter) { Commit(); e.Handled = true; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        BackColor = UiChrome.ColorOf(UiChrome.Tone.Field);
        ForeColor = UiChrome.ColorOf(UiChrome.Tone.Text);
        FitEdit();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitEdit();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        FitEdit();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent is FieldFrame
            ? UiChrome.ColorOf(UiChrome.Tone.Field)
            : Parent?.BackColor ?? UiChrome.ColorOf(UiChrome.Tone.Window));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var field = UiChrome.ColorOf(pal.Field);
        var text = UiChrome.ColorOf(pal.Secondary);
        var hover = UiChrome.ColorOf(pal.ButtonHover);
        using (var br = new SolidBrush(field))
            g.FillRectangle(br, SpinBox());
        if (_hover == 1 || _press == 1)
        {
            using var br = new SolidBrush(hover);
            g.FillRectangle(br, UpBox());
        }
        if (_hover == -1 || _press == -1)
        {
            using var br = new SolidBrush(hover);
            g.FillRectangle(br, DownBox());
        }
        FlatSpin.DrawSpinChevron(g, UpBox(), text, up: true, Dpi());
        FlatSpin.DrawSpinChevron(g, DownBox(), text, up: false, Dpi());
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var next = UpBox().Contains(e.Location) ? 1 : DownBox().Contains(e.Location) ? -1 : 0;
        if (next != _hover)
        {
            _hover = next;
            Invalidate();
        }
        Cursor = next != 0 ? Cursors.Hand : Cursors.IBeam;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = 0;
        EndRepeat();
        Cursor = Cursors.Default;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (UpBox().Contains(e.Location)) { BeginRepeat(1); return; }
        if (DownBox().Contains(e.Location)) { BeginRepeat(-1); return; }
        _edit.Focus();
        _edit.SelectAll();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        EndRepeat();
        base.OnMouseUp(e);
    }

    void BeginRepeat(int dir)
    {
        Step(dir);
        _press = dir;
        _repeat.Interval = 360;
        _repeat.Start();
        Invalidate();
    }

    void EndRepeat()
    {
        _press = 0;
        _repeat.Stop();
        Invalidate();
    }
}

sealed class FlatButton : Button
{
    public FlatButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        UpdateStyles();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var pal = UiChrome.Tone;
        var window = Parent?.BackColor ?? UiChrome.ColorOf(pal.Window);
        using (var clear = new SolidBrush(window))
            g.FillRectangle(clear, ClientRectangle);

        var hover = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
        var down = hover && (MouseButtons & MouseButtons.Left) != 0;
        var fill = !Enabled
            ? window
            : down ? FlatAppearance.MouseDownBackColor
            : hover ? FlatAppearance.MouseOverBackColor
            : BackColor;
        var stroke = Enabled ? FlatAppearance.BorderColor : UiChrome.ColorOf(pal.Hairline);
        var text = Enabled ? ForeColor : UiChrome.ColorOf(pal.Secondary);
        var radius = UiLayout.ScalePx(FormTone.ButtonRadius, DeviceDpi);
        var bounds = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
        using var path = UiChrome.RoundRect(bounds, radius);
        using (var br = new SolidBrush(fill))
            g.FillPath(br, path);
        using (var pen = new Pen(stroke, 1f))
            g.DrawPath(pen, path);
        TextRenderer.DrawText(
            g,
            Text ?? "",
            Font,
            ClientRectangle,
            text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}

sealed class FlatCheck : CheckBox
{
    public FlatCheck()
    {
        AutoSize = true;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        UpdateStyles();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var box = Math.Max(14, UiLayout.ScalePx(14, DeviceDpi));
        var text = TextRenderer.MeasureText(Text, Font);
        // 没有文字时不预留任何空白：贴右对齐时框的右边线才和上面的按钮、输入框齐平。
        var gap = string.IsNullOrEmpty(Text) ? 0 : 8;
        // 高度至少盛得下框本身 + 上下各 1px，否则框会被控件边界裁掉，四角看着像缺了两块。
        // 这里不再要求 28pt 行高：勾选框自己会把框竖直居中，多出来的高度只会把行撑高。
        var h = Math.Max(box + 2, text.Height + 2);
        return new Size(box + gap + text.Width, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var window = BackColor;
        using (var clear = new SolidBrush(window))
            g.FillRectangle(clear, ClientRectangle);
        var pal = UiChrome.Tone;
        var box = Math.Max(14, UiLayout.ScalePx(14, DeviceDpi));
        var y = Math.Max(0, (Height - box) / 2);
        // 框贴控件左缘画满，右侧不再留 1px 空隙，贴右对齐时才能和上面的按钮、
        // 输入框落在同一条竖线上。宽高各让 1px 给抗锯齿，避免描边被裁掉半格。
        var rect = new Rectangle(0, y, box - 1, box - 1);
        var accent = UiChrome.ColorOf(pal.Accent);
        var stroke = UiChrome.ColorOf(pal.Stroke);
        var field = UiChrome.ColorOf(pal.Field);
        using var path = UiChrome.RoundRect((RectangleF)rect, Math.Max(2f, box * 0.22f));
        using (var br = new SolidBrush(Checked ? accent : field))
            g.FillPath(br, path);
        using (var pen = new Pen(Checked ? accent : stroke))
            g.DrawPath(pen, path);
        if (Checked)
        {
            // 勾按框尺寸取比例，留出四周边距：之前用的是写死的 3px / 4px 偏移，
            // 225% 缩放下勾几乎顶到框的右边和下边，看着像被切掉了一角。
            var w = rect.Width;
            using var mark = new Pen(UiChrome.ColorOf(pal.OnAccent), Math.Max(1.6f, w * 0.10f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            g.DrawLines(mark, new[]
            {
                new PointF(rect.X + w * 0.26f, rect.Y + w * 0.50f),
                new PointF(rect.X + w * 0.43f, rect.Y + w * 0.68f),
                new PointF(rect.X + w * 0.76f, rect.Y + w * 0.30f),
            });
        }
        var textRect = new Rectangle(box + 8, 0, Math.Max(4, Width - box - 8), Height);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            Enabled ? ForeColor : UiChrome.ColorOf(pal.Secondary),
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }
}

sealed class FlatUnitField : Control
{
    readonly TextBox _edit = new()
    {
        BorderStyle = BorderStyle.None,
        Margin = Padding.Empty,
    };
    decimal _value;
    decimal _min;
    decimal _max = 999;
    string _unit = "";
    bool _syncing;

    public event EventHandler? ValueChanged;

    public FlatUnitField()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        UpdateStyles();
        _edit.Text = "0";
        _edit.LostFocus += (_, _) => Commit();
        _edit.KeyDown += OnEditKeyDown;
        Controls.Add(_edit);
        TabStop = true;
        Cursor = Cursors.IBeam;
    }

    public string Unit
    {
        get => _unit;
        set
        {
            _unit = value ?? "";
            FitEdit();
            Invalidate();
        }
    }

    public decimal Minimum
    {
        get => _min;
        set { _min = value; Value = _value; }
    }

    public decimal Maximum
    {
        get => _max;
        set { _max = value; Value = _value; }
    }

    public decimal Value
    {
        get => _value;
        set
        {
            var next = Math.Clamp(value, _min, _max);
            if (next == _value && _edit.Text == Format(next)) return;
            _value = next;
            _syncing = true;
            _edit.Text = Format(next);
            _syncing = false;
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ApplyTheme()
    {
        var pal = UiChrome.Tone;
        BackColor = UiChrome.ColorOf(pal.Field);
        ForeColor = UiChrome.ColorOf(pal.Text);
        _edit.BackColor = BackColor;
        _edit.ForeColor = Enabled ? ForeColor : UiChrome.ColorOf(pal.Secondary);
        if (_edit.IsHandleCreated) NativeTheme.Strip(_edit.Handle);
        FitEdit();
    }

    static string Format(decimal value) => ((int)value).ToString(CultureInfo.InvariantCulture);

    int Dpi() => DeviceDpi > 0 ? DeviceDpi : 96;

    int UnitWidth()
    {
        if (_unit.Length == 0) return 0;
        return TextRenderer.MeasureText(_unit, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
    }

    void FitEdit()
    {
        var pad = UiLayout.ScalePx(SettingsFieldChromePad(), Dpi());
        var gap = UiLayout.ScalePx(6, Dpi());
        var unitW = UnitWidth();
        var fontH = Math.Max(_edit.Font.Height + 2, TextRenderer.MeasureText("8", _edit.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height);
        var h = Math.Min(Math.Max(8, fontH), Math.Max(8, Height - 2));
        _edit.Bounds = new Rectangle(pad, Math.Max(0, (Height - h) / 2), Math.Max(8, Width - pad * 2 - unitW - gap), h);
        UiChrome.CenterEdit(_edit, 0);
        Invalidate();
    }

    static int SettingsFieldChromePad() => 8;

    void Commit()
    {
        if (_syncing) return;
        if (int.TryParse(_edit.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            || int.TryParse(_edit.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out n))
            Value = n;
        else
            _edit.Text = Format(_value);
    }

    void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter) return;
        Commit();
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _edit.Enabled = Enabled;
        ApplyTheme();
        base.OnEnabledChanged(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTheme();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitEdit();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        FitEdit();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        _edit.Font = Font;
        base.OnFontChanged(e);
        FitEdit();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent is FieldFrame
            ? UiChrome.ColorOf(UiChrome.Tone.Field)
            : Parent?.BackColor ?? UiChrome.ColorOf(UiChrome.Tone.Window));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var unit = UiChrome.ColorOf(Enabled ? pal.Secondary : pal.Hairline);
        var gap = UiLayout.ScalePx(6, Dpi());
        var unitW = UnitWidth();
        var box = new Rectangle(_edit.Right + gap, 0, Math.Max(unitW, 8), Height);
        TextRenderer.DrawText(g, _unit, Font, box, unit,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }
}

sealed class FlatDatePicker : Control
{
    readonly TextBox _edit = new()
    {
        BorderStyle = BorderStyle.None,
        Margin = Padding.Empty,
    };
    DateTime _value = DateTime.Now;
    DateTime _min = new(2000, 1, 1);
    DateTime _max = new(2100, 1, 1);
    bool _checked = true;
    bool _hover;
    bool _syncing;
    Form? _popup;

    public event EventHandler? ValueChanged;

    public FlatDatePicker()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        UpdateStyles();
        CustomFormat = "yyyy-MM-dd";
        Height = FormTone.FieldHeight;
        TabStop = true;
        _edit.LostFocus += (_, _) => CommitDraft();
        _edit.KeyDown += OnEditKeyDown;
        Controls.Add(_edit);
    }

    public string CustomFormat { get; set; }
    public bool ShowCheckBox { get; set; }
    public bool ShowUpDown { get; set; }
    public Color CalendarForeColor { get; set; }
    public Color CalendarMonthBackground { get; set; }
    public Color CalendarTitleBackColor { get; set; }
    public Color CalendarTitleForeColor { get; set; }
    public Color CalendarTrailingForeColor { get; set; }

    public DateTime MinDate
    {
        get => _min;
        set { _min = value; Value = _value; }
    }

    public DateTime MaxDate
    {
        get => _max;
        set { _max = value; Value = _value; }
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            SyncDraft();
            FitEdit();
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public DateTime Value
    {
        get => _value;
        set
        {
            var next = Clamp(value);
            if (next == _value)
            {
                SyncDraft();
                return;
            }
            _value = next;
            SyncDraft();
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public override string Text => ShowCheckBox && !Checked ? "" : SettingsStamp.Format(_value, NeedsTime());

    public void ApplyTheme()
    {
        var pal = UiChrome.Tone;
        BackColor = UiChrome.ColorOf(pal.Field);
        ForeColor = UiChrome.ColorOf(pal.Text);
        _edit.BackColor = BackColor;
        _edit.ForeColor = Enabled && (!ShowCheckBox || Checked) ? ForeColor : UiChrome.ColorOf(pal.Secondary);
        if (_edit.IsHandleCreated) NativeTheme.Strip(_edit.Handle);
        FitEdit();
    }

    bool NeedsTime()
    {
        var format = CustomFormat ?? "";
        return format.Contains("HH", StringComparison.Ordinal) || format.Contains("hh", StringComparison.Ordinal)
            || format.Contains("mm", StringComparison.Ordinal);
    }

    DateTime Clamp(DateTime value)
    {
        if (value < _min) return _min;
        if (value > _max) return _max;
        return value;
    }

    int Dpi() => DeviceDpi > 0 ? DeviceDpi : 96;

    int ButtonWidth() => Math.Max(22, UiLayout.ScalePx(28, Dpi()));

    Rectangle ButtonBox()
    {
        var w = ButtonWidth();
        return new Rectangle(Math.Max(0, Width - w), 0, w, Height);
    }

    Rectangle CheckBox()
    {
        var size = Math.Max(12, UiLayout.ScalePx(14, Dpi()));
        return new Rectangle(8, Math.Max(0, (Height - size) / 2), size, size);
    }

    void FitEdit()
    {
        var pad = UiLayout.ScalePx(8, Dpi());
        var left = ShowCheckBox ? CheckBox().Right + 8 : pad;
        var right = ButtonBox().X;
        var fontH = Math.Max(_edit.Font.Height + 2, TextRenderer.MeasureText("8", _edit.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height);
        var h = Math.Min(Math.Max(8, fontH), Math.Max(8, Height - 2));
        var open = !ShowCheckBox || Checked;
        _edit.Visible = open;
        _edit.Enabled = Enabled && open;
        _edit.Bounds = new Rectangle(left, Math.Max(0, (Height - h) / 2), Math.Max(8, right - left - 4), h);
        UiChrome.CenterEdit(_edit, 0);
    }

    void SyncDraft()
    {
        if (_syncing) return;
        _syncing = true;
        _edit.Text = ShowCheckBox && !Checked ? "不限" : SettingsStamp.Format(_value, NeedsTime());
        _syncing = false;
    }

    void CommitDraft()
    {
        if (_syncing || (ShowCheckBox && !Checked)) return;
        if (SettingsStamp.Parse(_edit.Text) is { } date)
        {
            if (!NeedsTime()) date = date.Date;
            Value = date;
        }
        else
            SyncDraft();
    }

    void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            CommitDraft();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.F4 || (e.KeyCode == Keys.Down && e.Alt))
        {
            ShowCalendar();
            e.Handled = true;
        }
    }

    void SyncFrame(bool on)
    {
        if (Parent is FieldFrame frame) frame.Held = on;
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _edit.Enabled = Enabled && (!ShowCheckBox || Checked);
        ApplyTheme();
        base.OnEnabledChanged(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SyncDraft();
        ApplyTheme();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitEdit();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        FitEdit();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        _edit.Font = Font;
        base.OnFontChanged(e);
        FitEdit();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var fill = Parent is FieldFrame
            ? UiChrome.ColorOf(UiChrome.Tone.Field)
            : Parent?.BackColor ?? UiChrome.ColorOf(UiChrome.Tone.Window);
        e.Graphics.Clear(fill);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var field = UiChrome.ColorOf(pal.Field);
        var secondary = UiChrome.ColorOf(pal.Secondary);
        var stroke = UiChrome.ColorOf(pal.Stroke);
        var accent = UiChrome.ColorOf(pal.Accent);
        var bounds = ClientRectangle;
        if (Parent is FieldFrame)
        {
            using var br = new SolidBrush(field);
            g.FillRectangle(br, bounds);
        }
        else
            UiChrome.PaintFieldBox(g, Width, Height, Dpi(), Focused || _popup is { IsDisposed: false });

        if (ShowCheckBox)
        {
            var box = CheckBox();
            using var path = UiChrome.RoundRect(box, 3);
            using (var br = new SolidBrush(Checked ? accent : field))
                g.FillPath(br, path);
            using (var pen = new Pen(Checked ? accent : stroke))
                g.DrawPath(pen, path);
            if (Checked)
            {
                using var mark = new Pen(UiChrome.ColorOf(pal.OnAccent), 1.6f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                g.DrawLines(mark, new[]
                {
                    new Point(box.X + 3, box.Y + box.Height / 2),
                    new Point(box.X + box.Width / 2 - 1, box.Bottom - 4),
                    new Point(box.Right - 3, box.Y + 3),
                });
            }
            if (!Checked)
            {
                var left = box.Right + 8;
                TextRenderer.DrawText(g, "不限", Font, new Rectangle(left, 0, Math.Max(8, ButtonBox().X - left - 4), Height), secondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
        }

        var btn = ButtonBox();
        if (_hover)
        {
            using var br = new SolidBrush(UiChrome.ColorOf(pal.ButtonHover));
            g.FillEllipse(br, Inset(btn, 4));
        }
        DrawCalendarIcon(g, btn, Enabled ? secondary : UiChrome.ColorOf(pal.Hairline));
    }

    static Rectangle Inset(Rectangle box, int pad) =>
        new(box.X + pad, box.Y + pad, Math.Max(4, box.Width - pad * 2), Math.Max(4, box.Height - pad * 2));

    void DrawCalendarIcon(Graphics g, Rectangle box, Color color)
    {
        using var icon = UiChrome.IconFont(11f);
        if (icon is not null)
        {
            TextRenderer.DrawText(g, "\uE787", icon, box, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return;
        }
        var inner = Inset(box, Math.Max(6, box.Width / 4));
        using var pen = new Pen(color, 1.2f);
        g.DrawRectangle(pen, inner);
        g.DrawLine(pen, inner.X, inner.Y + 3, inner.Right, inner.Y + 3);
        using var br = new SolidBrush(color);
        g.FillRectangle(br, inner.X + 2, inner.Y + 6, 2, 2);
        g.FillRectangle(br, inner.X + 6, inner.Y + 6, 2, 2);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var next = ButtonBox().Contains(e.Location);
        if (next != _hover)
        {
            _hover = next;
            Invalidate();
        }
        Cursor = next || (ShowCheckBox && CheckBox().Contains(e.Location)) ? Cursors.Hand : Cursors.IBeam;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Cursor = Cursors.IBeam;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (!Enabled) return;
        Focus();
        if (ShowCheckBox && CheckBox().Contains(e.Location))
        {
            Checked = !Checked;
            return;
        }
        if (ButtonBox().Contains(e.Location))
        {
            if (ShowCheckBox && !Checked)
                Checked = true;
            ShowCalendar();
        }
        base.OnMouseDown(e);
    }

    void ShowCalendar()
    {
        if (_popup is { IsDisposed: false })
        {
            _popup.Close();
            return;
        }
        var stamp = Clamp(_value);
        var view = new FlatMonthView
        {
            Selected = stamp.Date,
            MinDate = _min,
            MaxDate = _max,
            ShowTime = NeedsTime(),
            Hour = stamp.Hour,
            Minute = stamp.Minute,
            MinPopupWidth = Width,
        };
        var popup = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            MinimizeBox = false,
            MaximizeBox = false,
            ControlBox = false,
            AutoScaleMode = AutoScaleMode.None,
            AutoSize = false,
            Padding = Padding.Empty,
            Text = "",
            BackColor = UiChrome.ColorOf(UiChrome.Tone.Window),
        };
        view.Location = Point.Empty;
        view.DatePicked += date =>
        {
            Value = date;
            if (!view.ShowTime && !popup.IsDisposed) popup.Close();
        };
        popup.Controls.Add(view);
        var armed = false;
        void PlacePopup()
        {
            view.FitToDpi();
            popup.ClientSize = view.Size;
            var origin = PointToScreen(new Point(0, Height + 2));
            var work = Screen.FromControl(this).WorkingArea;
            var size = popup.Size;
            var x = Math.Min(origin.X, work.Right - size.Width);
            var y = origin.Y + size.Height > work.Bottom ? origin.Y - Height - size.Height - 2 : origin.Y;
            popup.Location = new Point(Math.Max(work.Left, x), Math.Max(work.Top, y));
        }
        popup.Shown += (_, _) =>
        {
            armed = true;
            PlacePopup();
            SyncFrame(true);
        };
        popup.Deactivate += (_, _) =>
        {
            if (!armed || popup.IsDisposed) return;
            popup.BeginInvoke(() => { if (!popup.IsDisposed) popup.Close(); });
        };
        popup.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_popup, popup)) _popup = null;
            SyncFrame(false);
        };
        popup.Paint += (_, e) =>
        {
            using var pen = new Pen(UiChrome.ColorOf(UiChrome.Tone.Stroke));
            e.Graphics.DrawRectangle(pen, 0, 0, popup.ClientSize.Width - 1, popup.ClientSize.Height - 1);
        };
        _popup = popup;
        var owner = FindForm();
        if (owner is not null) popup.Show(owner);
        else popup.Show();
        PlacePopup();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_popup is { IsDisposed: false })
            _popup.Close();
        base.OnHandleDestroyed(e);
    }
}

sealed class FlatMonthView : Control
{
    static readonly string[] Weekdays = ["一", "二", "三", "四", "五", "六", "日"];

    DateTime _month;
    DateTime _selected;
    DateTime _min = new(2000, 1, 1);
    DateTime _max = new(2100, 1, 1);
    CalendarLayout.Metrics _metrics = CalendarLayout.Measure(96, false);
    int _hover = -1;
    int _hour;
    int _minute;
    bool _showTime;
    int _minPopupWidth;

    public event Action<DateTime>? DatePicked;

    public FlatMonthView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        UpdateStyles();
        _selected = DateTime.Today;
        _month = new DateTime(_selected.Year, _selected.Month, 1);
    }

    public bool ShowTime
    {
        get => _showTime;
        set
        {
            _showTime = value;
            Fit();
        }
    }

    public int Hour
    {
        get => _hour;
        set => _hour = Math.Clamp(value, 0, 23);
    }

    public int Minute
    {
        get => _minute;
        set => _minute = Math.Clamp(value, 0, 59);
    }

    public DateTime MinDate { get => _min; set { _min = value.Date; Invalidate(); } }
    public DateTime MaxDate { get => _max; set { _max = value.Date; Invalidate(); } }
    public int MinPopupWidth
    {
        get => _minPopupWidth;
        set { _minPopupWidth = Math.Max(0, value); Fit(); }
    }

    public DateTime Selected
    {
        get => _selected;
        set
        {
            _selected = value.Date;
            _month = new DateTime(_selected.Year, _selected.Month, 1);
            Invalidate();
        }
    }

    int Dpi() => DeviceDpi > 0 ? DeviceDpi : 96;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var m = CalendarLayout.Measure(Dpi(), _showTime, 0, _minPopupWidth);
        return new Size(m.Width, m.Height);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Fit();
    }

    internal void FitToDpi() => Fit();

    DateTime Stamp() => _selected.Date.AddHours(Hour).AddMinutes(Minute);

    void Pick(DateTime value) => DatePicked?.Invoke(value);

    void Fit()
    {
        _metrics = CalendarLayout.Measure(Dpi(), _showTime, 0, _minPopupWidth);
        Width = _metrics.Width;
        Height = _metrics.Height;
        Invalidate();
    }

    Rectangle NavBox(bool next)
    {
        var m = _metrics;
        var size = UiLayout.ScalePx(24, Dpi());
        var y = m.Pad + (m.HeaderH - size) / 2;
        var right = _showTime ? m.CalW : Width;
        return next
            ? new Rectangle(right - m.Pad - size, y, size, size)
            : _showTime
                ? new Rectangle(right - m.Pad - size * 2 - 8, y, size, size)
                : new Rectangle(m.Pad, y, size, size);
    }

    Rectangle DayBox(int index)
    {
        var m = _metrics;
        var top = m.Pad + m.HeaderH + m.WeekH;
        return new Rectangle(m.GridX + index % 7 * m.Cell, top + index / 7 * m.Cell, m.Cell, m.Cell);
    }

    Rectangle TodayBox()
    {
        var m = _metrics;
        var width = _showTime ? Math.Max(8, m.CalW - m.Pad) : Width - m.Pad * 2;
        return new Rectangle(m.Pad, Height - m.FootH, width, m.FootH - m.Pad / 2);
    }

    Rectangle TimeColumn()
    {
        var m = _metrics;
        return new Rectangle(m.TimeColX, m.Pad, m.TimeColW, Height - m.Pad * 2);
    }

    Rectangle Divider()
    {
        var m = _metrics;
        return new Rectangle(m.CalW + (m.TimeColX - m.CalW) / 2, m.Pad, 1, Height - m.Pad * 2);
    }

    Rectangle TimeTitleBox()
    {
        var col = TimeColumn();
        return new Rectangle(col.X, col.Y, col.Width, _metrics.WeekH);
    }

    Rectangle WheelBox(bool hour)
    {
        var m = _metrics;
        var col = TimeColumn();
        var row = m.TimeWheelRow;
        var blockH = row * 3;
        var top = col.Y + TimeTitleBox().Height + Math.Max(0, (col.Height - TimeTitleBox().Height - blockH) / 2);
        var w = Math.Max(28, (col.Width - 12) / 2);
        var x = hour ? col.X : col.Right - w;
        return new Rectangle(x, top, w, blockH);
    }

    Rectangle WheelRow(bool hour, int slot)
    {
        var box = WheelBox(hour);
        var h = Math.Max(1, box.Height / 3);
        return new Rectangle(box.X, box.Y + slot * h, box.Width, h);
    }

    DateTime FirstGridDay()
    {
        var first = _month;
        var offset = ((int)first.DayOfWeek + 6) % 7;
        return first.AddDays(-offset);
    }

    DateTime DayAt(int index) => FirstGridDay().AddDays(index);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var window = UiChrome.ColorOf(pal.Window);
        var text = UiChrome.ColorOf(pal.Text);
        var secondary = UiChrome.ColorOf(pal.Secondary);
        var accent = UiChrome.ColorOf(pal.Accent);
        var onAccent = UiChrome.ColorOf(pal.OnAccent);
        var hover = UiChrome.ColorOf(pal.ButtonHover);
        using var titleFont = UiChrome.UiFont(10f, FontStyle.Bold);
        using var todayFont = UiChrome.UiFont(9f);
        using var timeTitleFont = UiChrome.UiFont(8.25f);
        using (var bg = new SolidBrush(window))
            g.FillRectangle(bg, ClientRectangle);

        var m = _metrics;
        var title = $"{_month.Year}年{_month.Month}月";
        var titleBox = _showTime
            ? new Rectangle(m.GridX, m.Pad, Math.Max(8, m.CalW - m.GridX - UiLayout.ScalePx(64, Dpi())), m.HeaderH)
            : new Rectangle(0, m.Pad, Width, m.HeaderH);
        var titleAlign = _showTime
            ? TextFormatFlags.Left | TextFormatFlags.VerticalCenter
            : TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g, title, titleFont, titleBox, text,
            titleAlign | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        DrawArrow(g, NavBox(false), text, left: true);
        DrawArrow(g, NavBox(true), text, left: false);

        var weekTop = m.Pad + m.HeaderH;
        for (var i = 0; i < 7; i++)
        {
            var box = new Rectangle(m.GridX + i * m.Cell, weekTop, m.Cell, m.WeekH);
            TextRenderer.DrawText(g, Weekdays[i], Font, box, secondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        var today = DateTime.Today;
        for (var i = 0; i < 42; i++)
        {
            var day = DayAt(i);
            var box = DayBox(i);
            var muted = day.Month != _month.Month;
            var disabled = day < _min || day > _max;
            var on = day == _selected;
            var isToday = day == today;
            if (i == _hover && !disabled)
            {
                using var br = new SolidBrush(hover);
                g.FillEllipse(br, Inset(box, 4));
            }
            if (on)
            {
                using var br = new SolidBrush(accent);
                g.FillEllipse(br, Inset(box, 4));
            }
            else if (isToday)
            {
                using var pen = new Pen(accent);
                g.DrawEllipse(pen, Inset(box, 4));
            }
            var color = disabled ? UiChrome.ColorOf(pal.Hairline) : on ? onAccent : muted ? secondary : text;
            TextRenderer.DrawText(g, day.Day.ToString(), Font, box, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        var foot = TodayBox();
        var todayOn = _hover == 42;
        TextRenderer.DrawText(g, "今天  " + today.ToString("M月d日"), todayFont, foot, todayOn ? accent : secondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

        if (_showTime)
        {
            using (var pen = new Pen(UiChrome.ColorOf(pal.Hairline)))
                g.DrawLine(pen, Divider().X, Divider().Y, Divider().X, Divider().Bottom);
            TextRenderer.DrawText(g, "时间", timeTitleFont, TimeTitleBox(), secondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            DrawWheel(g, hour: true, text, accent, onAccent, hover);
            var colon = new Rectangle(WheelBox(true).Right, WheelBox(true).Y, Math.Max(8, WheelBox(false).X - WheelBox(true).Right), WheelBox(true).Height);
            TextRenderer.DrawText(g, ":", Font, colon, secondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            DrawWheel(g, hour: false, text, accent, onAccent, hover);
        }
    }

    void DrawWheel(Graphics g, bool hour, Color text, Color accent, Color onAccent, Color hover)
    {
        var current = hour ? Hour : Minute;
        var span = hour ? 24 : 60;
        for (var slot = 0; slot < 3; slot++)
        {
            var box = WheelRow(hour, slot);
            var value = WrapClock(current + slot - 1, span);
            var selected = slot == 1;
            var id = WheelHit(hour, slot);
            if (!selected && _hover == id)
            {
                using var path = UiChrome.RoundRect(box, 6);
                using var br = new SolidBrush(hover);
                g.FillPath(br, path);
            }
            if (selected)
            {
                using var br = new SolidBrush(accent);
                using var path = UiChrome.RoundRect(new RectangleF(box.X + 4, box.Y + 2, Math.Max(8, box.Width - 8), Math.Max(8, box.Height - 4)), 6);
                g.FillPath(br, path);
            }
            TextRenderer.DrawText(g, value.ToString("00"), Font, box, selected ? onAccent : text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    static int WrapClock(int value, int span)
    {
        var n = value % span;
        return n < 0 ? n + span : n;
    }

    static int WheelHit(bool hour, int slot) => hour ? 50 + slot : 60 + slot;

    static Rectangle Inset(Rectangle box, int pad) =>
        new(box.X + pad, box.Y + pad, Math.Max(4, box.Width - pad * 2), Math.Max(4, box.Height - pad * 2));

    static void DrawArrow(Graphics g, Rectangle box, Color color, bool left)
    {
        var cx = box.X + box.Width / 2;
        var cy = box.Y + box.Height / 2;
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (left)
            g.DrawLines(pen, new[] { new Point(cx + 3, cy - 5), new Point(cx - 3, cy), new Point(cx + 3, cy + 5) });
        else
            g.DrawLines(pen, new[] { new Point(cx - 3, cy - 5), new Point(cx + 3, cy), new Point(cx - 3, cy + 5) });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var next = Hit(e.Location);
        if (next == _hover) return;
        _hover = next;
        Invalidate();
        Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = -1;
        Cursor = Cursors.Default;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (NavBox(false).Contains(e.Location))
        {
            Shift(-1);
            return;
        }
        if (NavBox(true).Contains(e.Location))
        {
            Shift(1);
            return;
        }
        if (TodayBox().Contains(e.Location))
        {
            var today = DateTime.Today;
            if (today < _min || today > _max) return;
            Selected = today;
            Pick(_showTime ? Stamp() : today);
            return;
        }
        if (_showTime && TryStepWheel(e.Location))
            return;
        var hit = Hit(e.Location);
        if (hit is >= 0 and < 42)
        {
            var day = DayAt(hit);
            if (day < _min || day > _max) return;
            Selected = day;
            Pick(_showTime ? Stamp() : day);
        }
    }

    bool TryStepWheel(Point pt)
    {
        foreach (var hour in new[] { true, false })
        {
            if (WheelRow(hour, 0).Contains(pt))
            {
                StepClock(hour, -1);
                return true;
            }
            if (WheelRow(hour, 2).Contains(pt))
            {
                StepClock(hour, 1);
                return true;
            }
        }
        return false;
    }

    void StepClock(bool hour, int delta)
    {
        if (hour) Hour = WrapClock(Hour + delta, 24);
        else Minute = WrapClock(Minute + delta, 60);
        Invalidate();
        Pick(Stamp());
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!_showTime) return;
        var hour = WheelBox(true).Contains(e.Location);
        var minute = WheelBox(false).Contains(e.Location);
        if (!hour && !minute) return;
        StepClock(hour, e.Delta > 0 ? -1 : 1);
    }

    void Shift(int months)
    {
        var next = _month.AddMonths(months);
        if (next > _max || next.AddMonths(1).AddDays(-1) < _min) return;
        _month = new DateTime(next.Year, next.Month, 1);
        Invalidate();
    }

    int Hit(Point pt)
    {
        if (TodayBox().Contains(pt)) return 42;
        if (_showTime)
        {
            foreach (var hour in new[] { true, false })
            {
                if (WheelRow(hour, 0).Contains(pt)) return WheelHit(hour, 0);
                if (WheelRow(hour, 2).Contains(pt)) return WheelHit(hour, 2);
            }
        }
        for (var i = 0; i < 42; i++)
            if (DayBox(i).Contains(pt)) return i;
        return -1;
    }
}

/// <summary>
/// 设置项说明图标：只在它解释的那一行标签旁边画一个小「ⓘ」，点一下在图标下方弹出说明。
/// macOS 端 InfoHint 就是这么贴着的——不再单独占一行飘在页面里，也不改变页面高度。
/// </summary>
sealed class HintDot : Control
{
    readonly ToolTip _tip = new();
    readonly string _detail;
    bool _hover;
    HintPopup? _popup;
    DateTime _closedAt = DateTime.MinValue;

    public HintDot(string summary, string detail)
    {
        _detail = detail;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        TabStop = false;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        AccessibleName = "说明";
        AccessibleDescription = summary;
        _tip.InitialDelay = 400;
        _tip.SetToolTip(this, summary);
        SyncBox();
    }

    int Dpi => DeviceDpi > 0 ? DeviceDpi : 96;
    int S(int px) => UiLayout.ScalePx(px, Dpi);

    void SyncBox()
    {
        var box = S(18);
        if (Width != box || Height != box) Size = new Size(box, box);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SyncBox();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        SyncBox();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (_popup is { IsDisposed: false })
        {
            _popup.Close();
            return;
        }
        // 弹窗因窗口失活刚关掉时，这一次点击只当「关闭」，别立刻又弹出来。
        if ((DateTime.UtcNow - _closedAt).TotalMilliseconds < 250) return;
        OpenPopup();
    }

    void OpenPopup()
    {
        var form = FindForm();
        if (form is null || !form.Visible) return;
        var popup = new HintPopup(_detail);
        _popup = popup;
        popup.FormClosed += (_, _) =>
        {
            _closedAt = DateTime.UtcNow;
            if (ReferenceEquals(_popup, popup)) _popup = null;
        };
        popup.ShowAt(form, PointToScreen(new Point(Width / 2, Height)));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var box = Math.Min(Width, Height);
        var ring = Math.Max(9, (int)Math.Round(box * 0.80));
        var color = _hover || _popup is { IsDisposed: false }
            ? UiChrome.ColorOf(UiChrome.Tone.Text)
            : UiChrome.ColorOf(UiChrome.Tone.Secondary);
        var cx = Width / 2f;
        var cy = Height / 2f;
        var circle = new RectangleF(cx - ring / 2f, cy - ring / 2f, ring, ring);
        using (var pen = new Pen(color, Math.Max(1f, ring / 12f)))
            g.DrawEllipse(pen, circle);
        // 「i」：上面一个点，下面一竖。
        var dot = Math.Max(1.6f, ring * 0.13f);
        var stemW = Math.Max(1.4f, ring * 0.11f);
        var stemH = ring * 0.32f;
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, cx - dot / 2f, circle.Top + ring * 0.24f, dot, dot);
        g.FillRectangle(brush, cx - stemW / 2f, circle.Top + ring * 0.46f, stemW, stemH);
    }
}

/// <summary>说明弹窗：无边框、贴着图标下方出现，点别处（失活）或按 Esc 就关。</summary>
sealed class HintPopup : Form
{
    const int DesignWidth = 300;
    const int WmLeftDown = 0x0201;
    const int WmRightDown = 0x0204;
    const int WmMiddleDown = 0x0207;
    const int WmNcLeftDown = 0x00A1;
    const int WmMouseWheel = 0x020A;
    readonly Label _text;
    static HintPopup? _open;
    static readonly DismissFilter Filter = new();
    Form? _host;

    public HintPopup(string detail)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        BackColor = UiChrome.ColorOf(UiChrome.Tone.Window);
        Font = UiChrome.UiFont(9f);
        _text = new Label
        {
            Text = detail,
            AutoSize = true,
            ForeColor = UiChrome.ColorOf(UiChrome.Tone.Text),
            Margin = Padding.Empty,
            BackColor = Color.Transparent,
        };
        Controls.Add(_text);
    }

    // 这个气泡只是「看一眼」的说明，不该抢走设置窗口的焦点：一旦它被激活，
    // 主窗口就走一遍 Deactivate → Activate，标题栏、选中的行都会闪一下，
    // 用户看到的就是「点提示的时候窗口失焦了一下」。
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE：显示时不要激活
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW：不占 Alt+Tab
            return cp;
        }
    }

    int Dpi => DeviceDpi > 0 ? DeviceDpi : 96;
    int S(int px) => UiLayout.ScalePx(px, Dpi);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var pad = S(12);
        _text.MaximumSize = new Size(S(DesignWidth) - pad * 2, 0);
        var size = _text.GetPreferredSize(new Size(S(DesignWidth) - pad * 2, 0));
        _text.SetBounds(pad, pad, size.Width, size.Height);
        ClientSize = new Size(size.Width + pad * 2, size.Height + pad * 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        UiChrome.DrawRoundBorder(e.Graphics, UiChrome.ColorOf(UiChrome.Tone.Hairline),
            UiChrome.ColorOf(UiChrome.Tone.Window), Width, Height, S(8));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Application.RemoveMessageFilter(Filter);
        if (ReferenceEquals(_open, this)) _open = null;
        if (_host is not null) _host.Deactivate -= HostDeactivated;
        base.OnFormClosed(e);
    }

    /// <summary>
    /// 气泡不接管焦点，就收不到「点别处」的失活通知，改成在消息层拦：任何一次鼠标按下、
    /// 滚轮，或主窗口自己失活，都把它收起来。
    /// </summary>
    sealed class DismissFilter : IMessageFilter
    {
        public bool PreFilterMessage(ref Message m)
        {
            if (_open is not { IsDisposed: false }) return false;
            switch (m.Msg)
            {
                case WmLeftDown:
                case WmRightDown:
                case WmMiddleDown:
                case WmNcLeftDown:
                case WmMouseWheel:
                    _open.Close();
                    break;
            }
            // 一律放行：点的是输入框就照样把光标放进去，只是顺手收起气泡。
            return false;
        }
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    void HostDeactivated(object? sender, EventArgs e) => Close();

    public void ShowAt(Form owner, Point anchor)
    {
        _host = owner;
        _open = this;
        Application.AddMessageFilter(Filter);
        owner.Deactivate += HostDeactivated;
        Show(owner);
        var work = Screen.FromPoint(anchor).WorkingArea;
        var x = anchor.X - Width / 2;
        var y = anchor.Y + S(6);
        x = Math.Max(work.Left + 4, Math.Min(x, work.Right - Width - 4));
        y = Math.Max(work.Top + 4, Math.Min(y, work.Bottom - Height - 4));
        Location = new Point(x, y);
    }
}

sealed class KpiStrip : FlowLayoutPanel
{
    public float ValuePt { get; set; } = 12f;
    public int ItemGap { get; set; } = 28;

    public KpiStrip()
    {
        AutoSize = true;
        WrapContents = true;
        Margin = new Padding(0, 4, 0, 0);
    }

    public void Bind(params (string Label, string Value)[] items)
    {
        var wanted = items.Where(i => !string.IsNullOrWhiteSpace(i.Value)).ToArray();
        while (Controls.Count > wanted.Length)
            Controls.RemoveAt(Controls.Count - 1);
        for (var i = 0; i < wanted.Length; i++)
        {
            if (i < Controls.Count && Controls[i] is TableLayoutPanel box && box.Controls.Count >= 2)
            {
                box.Controls[0].Text = wanted[i].Label;
                var valueLabel = box.Controls[1];
                var oldFont = valueLabel.Font;
                valueLabel.Text = wanted[i].Value;
                valueLabel.Font = UiChrome.UiFont(ValuePt, FontStyle.Bold);
                UiChrome.DisposeOwnedFont(oldFont);
                continue;
            }
            var fresh = new TableLayoutPanel
            {
                AutoSize = true,
                ColumnCount = 1,
                Margin = new Padding(0, 0, ItemGap, 8),
            };
            fresh.Controls.Add(new Label
            {
                Text = wanted[i].Label,
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0),
            });
            fresh.Controls.Add(new Label
            {
                Text = wanted[i].Value,
                AutoSize = true,
                Font = UiChrome.UiFont(ValuePt, FontStyle.Bold),
                Margin = new Padding(0, 1, 0, 0),
            });
            Controls.Add(fresh);
        }
    }

    int _spreadSlot;

    public void Compact()
    {
        if (_spreadSlot == 0 && Controls.Count > 0 && Controls[0].MinimumSize.IsEmpty) return;
        _spreadSlot = 0;
        foreach (Control box in Controls)
            box.MinimumSize = Size.Empty;
    }

    public void SpreadTo(int width)
    {
        if (Controls.Count == 0 || width < 200) return;
        var slot = Math.Min(200, Math.Max(96, width / Math.Max(4, Controls.Count)));
        if (slot == _spreadSlot) return;
        _spreadSlot = slot;
        foreach (Control box in Controls)
        {
            box.Margin = new Padding(0, 0, ItemGap, 8);
            box.MinimumSize = new Size(slot, 0);
        }
    }
}

/// <summary>
/// Covers the stock WinForms scrollbar, which stays light even after
/// DarkMode_Explorer, and paints a muted rail that matches the window.
/// </summary>
sealed class DarkScrollCover : Control
{
    readonly DataGridView _grid;
    readonly bool _vertical;
    bool _drag;

    DarkScrollCover(DataGridView grid, bool vertical)
    {
        _grid = grid;
        _vertical = vertical;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
    }

    public static void Attach(DataGridView grid)
    {
        if (grid.Controls.OfType<DarkScrollCover>().Any()) return;
        var v = new DarkScrollCover(grid, true);
        var h = new DarkScrollCover(grid, false);
        grid.Controls.Add(v);
        grid.Controls.Add(h);
        void Sync(object? _, EventArgs e)
        {
            v.Sync();
            h.Sync();
        }
        grid.RowsAdded += Sync;
        grid.RowsRemoved += Sync;
        grid.Resize += Sync;
        grid.Scroll += Sync;
        grid.Layout += Sync;
        grid.ClientSizeChanged += Sync;
        Sync(null, EventArgs.Empty);
    }

    public void Sync()
    {
        var bar = Bar();
        if (bar is null || !bar.Visible)
        {
            Visible = false;
            return;
        }
        Bounds = bar.Bounds;
        Visible = true;
        BringToFront();
        Invalidate();
    }

    ScrollBar? Bar()
    {
        foreach (Control child in _grid.Controls)
        {
            if (_vertical && child is VScrollBar vs) return vs;
            if (!_vertical && child is HScrollBar hs) return hs;
        }
        return null;
    }

    Rectangle ThumbRect()
    {
        var bar = Bar();
        if (bar is null || Width <= 0 || Height <= 0) return Rectangle.Empty;
        var span = Math.Max(1, bar.Maximum - bar.Minimum + 1);
        var large = Math.Max(1, bar.LargeChange);
        if (_vertical)
        {
            var thumbH = Math.Max(UiLayout.ScalePx(24, DeviceDpi), (int)(Height * (large / (float)span)));
            var travel = Math.Max(0, Height - thumbH);
            var maxVal = Math.Max(bar.Minimum, bar.Maximum - large + 1);
            var t = maxVal <= bar.Minimum ? 0 : (bar.Value - bar.Minimum) / (float)(maxVal - bar.Minimum);
            return new Rectangle(2, (int)(t * travel), Math.Max(4, Width - 4), thumbH);
        }
        var thumbW = Math.Max(UiLayout.ScalePx(24, DeviceDpi), (int)(Width * (large / (float)span)));
        var travelX = Math.Max(0, Width - thumbW);
        var maxX = Math.Max(bar.Minimum, bar.Maximum - large + 1);
        var tx = maxX <= bar.Minimum ? 0 : (bar.Value - bar.Minimum) / (float)(maxX - bar.Minimum);
        return new Rectangle((int)(tx * travelX), 2, thumbW, Math.Max(4, Height - 4));
    }

    void ScrollTo(int pos)
    {
        var bar = Bar();
        if (bar is null) return;
        var large = Math.Max(1, bar.LargeChange);
        var maxVal = Math.Max(bar.Minimum, bar.Maximum - large + 1);
        var travel = _vertical ? Math.Max(1, Height - ThumbRect().Height) : Math.Max(1, Width - ThumbRect().Width);
        var value = bar.Minimum + (int)Math.Round((pos / (float)travel) * (maxVal - bar.Minimum));
        bar.Value = Math.Clamp(value, bar.Minimum, maxVal);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var pal = UiChrome.Tone;
        e.Graphics.Clear(UiChrome.ColorOf(pal.Window));
        var thumb = ThumbRect();
        if (thumb.Width <= 0 || thumb.Height <= 0) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var br = new SolidBrush(UiChrome.ColorOf(_drag ? pal.ButtonHover : pal.Stroke));
        using var path = UiChrome.RoundRect(thumb, UiLayout.ScalePx(3, DeviceDpi));
        e.Graphics.FillPath(br, path);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _drag = true;
        Capture = true;
        ScrollTo(_vertical ? e.Y : e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag) ScrollTo(_vertical ? e.Y : e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _drag = false;
        Capture = false;
        Invalidate();
    }
}

/// <summary>贴边位置分段控件（左侧 / 右侧），与颜色分段控件同一套胶囊外观。</summary>
sealed class FloatingBarSideSegment : Control
{
    public event EventHandler? SelectionChanged;

    readonly record struct Segment(string Value, string Title, int Width);

    static readonly Segment[] Segments =
    [
        new("left", "左侧", 64),
        new("right", "右侧", 64),
    ];

    public static int DesignWidth { get; } = 4 + Segments.Sum(s => s.Width);

    string _value = "right";
    readonly List<Rectangle> _hits = [];

    public string Value
    {
        get => _value;
        set
        {
            var next = AppConfig.NormalizeFloatingBarSide(value);
            if (next == _value) return;
            _value = next;
            var title = Segments.First(s => s.Value == next).Title;
            AccessibleName = "贴边位置 " + title;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public FloatingBarSideSegment()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleName = "贴边位置 右侧";
        Height = FormTone.FieldHeight;
        Width = DesignWidth;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var hit = Hit(e.Location);
        if (hit is not null) Value = hit;
        base.OnMouseDown(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var index = Array.FindIndex(Segments, s => s.Value == _value);
        if (e.KeyCode == Keys.Left && index > 0)
        {
            Value = Segments[index - 1].Value;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right && index >= 0 && index < Segments.Length - 1)
        {
            Value = Segments[index + 1].Value;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    string? Hit(Point pt)
    {
        for (var i = 0; i < _hits.Count && i < Segments.Length; i++)
            if (_hits[i].Contains(pt)) return Segments[i].Value;
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var light = UiChrome.UseLightTheme();
        var track = UiChrome.ColorOf(light ? pal.Button : pal.Header);
        var chip = UiChrome.ColorOf(light ? pal.Field : pal.ButtonHover);
        var text = UiChrome.ColorOf(Enabled ? pal.Text : pal.Secondary);
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        int S(int px) => UiLayout.ScalePx(px, dpi);
        var pad = Math.Max(1, S(2));
        var bounds = ClientRectangle;
        bounds.Inflate(-1, -1);
        if (bounds.Width < 4 || bounds.Height < 4) return;

        using (var path = UiChrome.RoundRect(bounds, S(8)))
        using (var brush = new SolidBrush(track))
            g.FillPath(brush, path);

        using var font = UiChrome.UiFont(9f);
        _hits.Clear();
        var x = bounds.X + pad;
        var y = bounds.Y + pad;
        var h = Math.Max(8, bounds.Height - pad * 2);
        foreach (var seg in Segments)
        {
            var w = S(seg.Width);
            if (x + w > bounds.Right - pad) w = Math.Max(8, bounds.Right - pad - x);
            var box = new Rectangle(x, y, w, h);
            _hits.Add(box);
            if (seg.Value == _value)
            {
                var chipBox = box;
                chipBox.Inflate(-1, -1);
                using var chipPath = UiChrome.RoundRect(chipBox, S(6));
                using var chipBrush = new SolidBrush(chip);
                g.FillPath(chipBrush, chipPath);
            }
            TextRenderer.DrawText(g, seg.Title, font, box, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += w;
        }
    }
}

/// <summary>悬浮额度条进度类型分段：额度 / 次数。</summary>
sealed class FloatingBarMetricSegment : Control
{
    public event EventHandler? SelectionChanged;

    readonly record struct Segment(string Value, string Title, int Width);

    static readonly Segment[] Segments =
    [
        new("quota", "额度", 64),
        new("count", "次数", 64),
    ];

    public static int DesignWidth { get; } = 4 + Segments.Sum(s => s.Width);

    string _value = "quota";
    readonly List<Rectangle> _hits = [];

    public string Value
    {
        get => _value;
        set
        {
            var next = AppConfig.NormalizeFloatingBarMetric(value);
            if (next == _value) return;
            _value = next;
            var title = Segments.First(s => s.Value == next).Title;
            AccessibleName = "进度显示 " + title;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public FloatingBarMetricSegment()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleName = "进度显示 额度";
        Height = FormTone.FieldHeight;
        Width = DesignWidth;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var hit = Hit(e.Location);
        if (hit is not null) Value = hit;
        base.OnMouseDown(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var index = Array.FindIndex(Segments, s => s.Value == _value);
        if (e.KeyCode == Keys.Left && index > 0)
        {
            Value = Segments[index - 1].Value;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right && index >= 0 && index < Segments.Length - 1)
        {
            Value = Segments[index + 1].Value;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    string? Hit(Point pt)
    {
        for (var i = 0; i < _hits.Count && i < Segments.Length; i++)
            if (_hits[i].Contains(pt)) return Segments[i].Value;
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var light = UiChrome.UseLightTheme();
        var track = UiChrome.ColorOf(light ? pal.Button : pal.Header);
        var chip = UiChrome.ColorOf(light ? pal.Field : pal.ButtonHover);
        var text = UiChrome.ColorOf(Enabled ? pal.Text : pal.Secondary);
        var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        int S(int px) => UiLayout.ScalePx(px, dpi);
        var pad = Math.Max(1, S(2));
        var bounds = ClientRectangle;
        bounds.Inflate(-1, -1);
        if (bounds.Width < 4 || bounds.Height < 4) return;

        using (var path = UiChrome.RoundRect(bounds, S(8)))
        using (var brush = new SolidBrush(track))
            g.FillPath(brush, path);

        using var font = UiChrome.UiFont(9f);
        _hits.Clear();
        var x = bounds.X + pad;
        var y = bounds.Y + pad;
        var h = Math.Max(8, bounds.Height - pad * 2);
        foreach (var seg in Segments)
        {
            var w = S(seg.Width);
            if (x + w > bounds.Right - pad) w = Math.Max(8, bounds.Right - pad - x);
            var box = new Rectangle(x, y, w, h);
            _hits.Add(box);
            if (seg.Value == _value)
            {
                var chipBox = box;
                chipBox.Inflate(-1, -1);
                using var chipPath = UiChrome.RoundRect(chipBox, S(6));
                using var chipBrush = new SolidBrush(chip);
                g.FillPath(chipBrush, chipPath);
            }
            TextRenderer.DrawText(g, seg.Title, font, box, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += w;
        }
    }
}

/// <summary>悬浮额度条透明度滑块：20%–100%，5% 步进，拖动时只更新预览，松手后才提交保存。</summary>
sealed class FloatingBarOpacitySlider : Control
{
    public event EventHandler? ValueChanged;

    public static int DesignWidth => 228;
    const double Min = AppConfig.FloatingBarMinOpacity;
    const double Max = 1.0;
    const double Step = AppConfig.FloatingBarOpacityStep;

    double _value = 1.0;
    double _dragStartValue = 1.0;
    bool _dragging;
    bool _hover;

    public double Value
    {
        get => _value;
        set
        {
            var next = AppConfig.NormalizeFloatingBarOpacity(value);
            if (Math.Abs(next - _value) < 0.0005) return;
            _value = next;
            AccessibleDescription = "透明度 " + (int)Math.Round(_value * 100) + "%";
            Invalidate();
        }
    }

    public FloatingBarOpacitySlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleName = "透明度";
        AccessibleDescription = "透明度 100%";
        Height = FormTone.FieldHeight;
        Width = DesignWidth;
    }

    float Scale() => UiLayout.DpiScale(DeviceDpi > 0 ? DeviceDpi : 96);
    float TrackLeft(float s) => 7f * s;
    float TrackRight(float s) => Math.Max(TrackLeft(s) + 4f * s, ClientSize.Width - 46f * s);

    float ValueToX(double value, float s)
    {
        var t = (float)((Math.Clamp(value, Min, Max) - Min) / (Max - Min));
        return TrackLeft(s) + (TrackRight(s) - TrackLeft(s)) * t;
    }

    double ValueAtX(float x, float s)
    {
        var l = TrackLeft(s);
        var r = TrackRight(s);
        var t = r <= l ? 0 : (x - l) / (r - l);
        var raw = Min + Math.Clamp(t, 0f, 1f) * (Max - Min);
        return AppConfig.NormalizeFloatingBarOpacity(raw);
    }

    void CommitValue(double raw)
    {
        var next = AppConfig.NormalizeFloatingBarOpacity(raw);
        if (Math.Abs(next - _value) < 0.0005) return;
        Value = next;
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !Enabled) return;
        Focus();
        _dragging = true;
        _dragStartValue = _value;
        Capture = true;
        Value = ValueAtX(e.X, Scale());
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
            Value = ValueAtX(e.X, Scale());
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _dragging)
        {
            _dragging = false;
            Capture = false;
            var final = ValueAtX(e.X, Scale());
            Value = final;
            if (Math.Abs(final - _dragStartValue) >= 0.0005)
                ValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_dragging && !Capture)
        {
            _dragging = false;
            Invalidate();
        }
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) { base.OnKeyDown(e); return; }
        var steps = (int)Math.Round((_value - Min) / Step);
        var maxSteps = (int)Math.Round((Max - Min) / Step);
        var next = steps;
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down: next = Math.Max(0, steps - 1); break;
            case Keys.Right or Keys.Up: next = Math.Min(maxSteps, steps + 1); break;
            case Keys.Home: next = 0; break;
            case Keys.End: next = maxSteps; break;
            default: base.OnKeyDown(e); return;
        }
        if (next != steps) CommitValue(Min + next * Step);
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var light = UiChrome.UseLightTheme();
        var s = Scale();
        var bounds = ClientRectangle;
        if (bounds.Width < 8 || bounds.Height < 4) return;
        using (var bg = new SolidBrush(BackColor))
            g.FillRectangle(bg, bounds);

        var cy = bounds.Height / 2f;
        var l = TrackLeft(s);
        var r = TrackRight(s);
        var trackH = 4f * s;
        var track = new RectangleF(l, cy - trackH / 2f, Math.Max(trackH, r - l), trackH);
        var trackColor = Enabled
            ? UiChrome.ColorOf(light ? pal.Stroke : pal.ButtonHover)
            : Color.FromArgb(90, UiChrome.ColorOf(pal.Stroke));
        using (var path = UiChrome.RoundRect(track, trackH / 2f))
        using (var br = new SolidBrush(trackColor))
            g.FillPath(br, path);

        var knobX = ValueToX(_value, s);
        var fill = new RectangleF(l, cy - trackH / 2f, Math.Max(trackH, knobX - l), trackH);
        var accent = Enabled ? UiChrome.ColorOf(pal.Accent) : UiChrome.ColorOf(pal.Secondary);
        using (var path = UiChrome.RoundRect(fill, trackH / 2f))
        using (var br = new SolidBrush(Enabled ? accent : Color.FromArgb(120, accent)))
            g.FillPath(br, path);

        var radius = ((_hover || _dragging) && Enabled ? 8f : 7f) * s;
        using (var shadow = new SolidBrush(Color.FromArgb(light ? 26 : 48, 0, 0, 0)))
            g.FillEllipse(shadow, knobX - radius, cy - radius + 1f * s, radius * 2f, radius * 2f);
        var knobRect = new RectangleF(knobX - radius, cy - radius, radius * 2f, radius * 2f);
        using (var fillBrush = new SolidBrush(Color.White))
            g.FillEllipse(fillBrush, knobRect);
        using (var border = new Pen(accent, Math.Max(1.5f, 2f * s)))
            g.DrawEllipse(border, RectangleF.Inflate(knobRect, -0.8f * s, -0.8f * s));

        var textColor = UiChrome.ColorOf(Enabled ? pal.Text : pal.Secondary);
        using var font = UiChrome.UiFont(9f, FontStyle.Bold);
        var label = new Rectangle((int)Math.Round(r + 6f * s), 0, Math.Max(0, bounds.Width - (int)Math.Round(r + 6f * s)), bounds.Height);
        TextRenderer.DrawText(g, (int)Math.Round(_value * 100) + "%", font, label, textColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
