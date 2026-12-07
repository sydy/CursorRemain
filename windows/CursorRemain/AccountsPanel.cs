using System.Drawing.Drawing2D;
using CursorTokenCore;

namespace CursorRemain;

enum RowTone
{
    Muted,
    Accent,
    Good,
    Warn,
    Danger,
}

/// <summary>Everything a table row needs to paint itself, snapshotted at refresh time.</summary>
readonly record struct AccountRowModel(
    Account Account,
    string Plan,
    string Stamp,
    string Pill,
    int? Percent,
    bool Active,
    bool Selected,
    bool Expanded,
    bool Tray,
    string StatusText,
    RowTone StatusTone);

/// <summary>Column geometry shared by the card header and every row, so header labels stay on their columns.</summary>
readonly struct AccountColumns
{
    public readonly int Left;
    public readonly int PadRight;
    public readonly int QuotaX;
    public readonly int QuotaW;
    public readonly int StatusX;
    public readonly int StatusW;
    public readonly int OpsX;
    public readonly int OpsW;

    AccountColumns(int left, int padRight, int quotaX, int quotaW, int statusX, int statusW, int opsX, int opsW)
    {
        Left = left;
        PadRight = padRight;
        QuotaX = quotaX;
        QuotaW = quotaW;
        StatusX = statusX;
        StatusW = statusW;
        OpsX = opsX;
        OpsW = opsW;
    }

    public static AccountColumns Compute(int width, int dpi)
    {
        var left = UiLayout.ScalePx(14, dpi);
        var padRight = UiLayout.ScalePx(14, dpi);
        var opsW = UiLayout.ScalePx(104, dpi);
        var statusW = UiLayout.ScalePx(80, dpi);
        var quotaW = UiLayout.ScalePx(136, dpi);
        var quotaX = Math.Max(left + UiLayout.ScalePx(92, dpi), width - padRight - opsW - statusW - quotaW);
        var statusX = quotaX + quotaW;
        var opsX = statusX + statusW;
        return new AccountColumns(left, padRight, quotaX, quotaW, statusX, statusW, opsX, opsW);
    }
}

static class AccountFonts
{
    public static readonly Font Name = UiChrome.UiFont(9f, FontStyle.Bold);
    public static readonly Font Meta = UiChrome.UiFont(8f);
    public static readonly Font Pill = UiChrome.UiFont(8f);
    public static readonly Font Caption = UiChrome.UiFont(8f);
    /// <summary>编辑区右上角链接用的字重；缓存在这里，避免每次排版/重绘都新建并释放一个 Font。</summary>
    public static readonly Font Link = UiChrome.UiFont(9f, FontStyle.Bold);
}

static class AccountPaint
{
    public static Color Mix(Color a, Color b, double t)
    {
        var k = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * k),
            (int)Math.Round(a.R + (b.R - a.R) * k),
            (int)Math.Round(a.G + (b.G - a.G) * k),
            (int)Math.Round(a.B + (b.B - a.B) * k));
    }

    /// <summary>琥珀色不在 FormTone 调色板里，这里单独给额度中档用。</summary>
    public static Color Warn => UiChrome.UseLightTheme()
        ? Color.FromArgb(176, 106, 0)
        : Color.FromArgb(240, 180, 60);

    public static Color Of(RowTone tone) => tone switch
    {
        RowTone.Accent => UiChrome.ColorOf(UiChrome.Tone.Accent),
        RowTone.Good => UiChrome.ColorOf(UiChrome.Tone.Good),
        RowTone.Warn => Warn,
        RowTone.Danger => UiChrome.ColorOf(UiChrome.Tone.Danger),
        _ => UiChrome.ColorOf(UiChrome.Tone.Secondary),
    };

    /// <summary>额度分档：≥70% 绿、≥35% 琥珀、其余红，和效果图一致。</summary>
    public static RowTone TierOf(int pct) => pct >= 70 ? RowTone.Good : pct >= 35 ? RowTone.Warn : RowTone.Danger;
}

/// <summary>圆角 Region 按当前宽高重建，尺寸没变就跳过。</summary>
static class RoundRegionTracker
{
    public static void Sync(Control control, int radius, ref int width, ref int height)
    {
        if (!control.IsHandleCreated || control.Width <= 1 || control.Height <= 1) return;
        if (width == control.Width && height == control.Height) return;
        width = control.Width;
        height = control.Height;
        UiChrome.ApplyRoundRegion(control, radius);
    }
}

/// <summary>
/// The account table: a painted header strip, one painted row per account, and the
/// inline editor pinned directly under the selected row. Scrolls with the settings page instead of
/// owning a scrollbar, so the editor never detaches from the row it belongs to.
/// </summary>
sealed class AccountsCard : Panel
{
    public const int HeaderDesignHeight = 30;
    public const int RowDesignHeight = 46;

    public event Action<Account>? RowSelected;
    public event Action<Account>? RowToggleClicked;
    /// <summary>点了「设为托盘 / 托盘展示」，改托盘圆环的展示源。</summary>
    public event Action<Account>? RowTrayClicked;

    readonly List<AccountRowModel> _models = [];
    Control? _editor;
    bool _laying;
    int _hover = -1;

    public AccountsCard()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        Margin = new Padding(0, 0, 0, 8);
    }

    int Dpi => DeviceDpi > 0 ? DeviceDpi : 96;
    int S(int px) => UiLayout.ScalePx(px, Dpi);

    // 自绘卡片没有天然首选宽度（Panel 默认 200），而外层纵向栈按首选宽度收敛；
    // 这里按 UiForms 写入的 MinimumSize 上报，整条 AutoSize 链才不会被压窄。
    public override Size GetPreferredSize(Size proposed)
        => new(Math.Max(MinimumSize.Width, S(320)), Math.Max(MinimumSize.Height, Height));

    public int HeaderHeight => S(HeaderDesignHeight);
    public int RowHeight => S(RowDesignHeight);

    public bool EditorMounted => _editor is not null;

    public int RowCount => _models.Count;

    public void SetContent(IEnumerable<AccountRowModel> models, Control? editor)
    {
        _models.Clear();
        _models.AddRange(models);
        if (_editor != editor)
        {
            if (_editor is not null)
            {
                _editor.SizeChanged -= OnEditorSizeChanged;
                if (_editor.Parent == this) Controls.Remove(_editor);
            }
            _editor = editor;
            if (_editor is not null)
            {
                _editor.SizeChanged += OnEditorSizeChanged;
                // 先隐藏再挂到卡片上，避免在首次布局归位前以默认 (0,0) 位置短暂绘制错位帧。
                _editor.Visible = false;
                Controls.Add(_editor);
            }
        }
        _hover = -1;
        PerformLayout();
        Invalidate();
    }

    void OnEditorSizeChanged(object? sender, EventArgs e)
    {
        if (_laying) return;
        PerformLayout();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiChrome.ApplyRoundRegion(this, S(10));
    }

    int _regionW = -1;
    int _regionH = -1;

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        RoundRegionTracker.Sync(this, S(10), ref _regionW, ref _regionH);
    }

    int RowTop(int index)
    {
        var y = HeaderHeight;
        var rowH = RowHeight;
        for (var i = 0; i < index && i < _models.Count; i++)
        {
            y += rowH;
            if (_models[i].Expanded && _editor is not null)
                y += _editor.Height;
        }
        return y;
    }

    Rectangle RowBounds(int index, int width)
        => new(0, RowTop(index), width, RowHeight);

    int IndexAt(Point p)
    {
        if (p.Y < HeaderHeight) return -1;
        for (var i = 0; i < _models.Count; i++)
        {
            var top = RowTop(i);
            if (p.Y >= top && p.Y < top + RowHeight) return i;
        }
        return -1;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_laying) return;
        var width = ClientSize.Width;
        if (width <= 4) return;
        _laying = true;
        try
        {
            var y = HeaderHeight;
            var rowH = RowHeight;
            var inline = _editor;
            var placed = false;
            for (var i = 0; i < _models.Count; i++)
            {
                y += rowH;
                if (placed || !_models[i].Expanded || inline is null) continue;
                // 先让它可见再排版：不可见控件会被 WinForms 跳过布局，Height 还是挂载时的旧值，
                // 卡片就会按一个错误高度摆位——先小后大、画一帧再跳回去，正是展开时看到的卡顿。
                if (!inline.Visible) inline.Visible = true;
                // 左右各留 1px：那两列是卡片自己的边线，子窗口压上去就会把轮廓切断（见编辑区的
                // OnPaintBackground 注释）。内容的内缩由编辑区自己按 PadX 算，不受这 1px 影响。
                var boxW = Math.Max(S(40), width - AccountEditorPanel.EdgeInset * 2);
                inline.Width = boxW;
                inline.PerformLayout();
                inline.SetBounds(AccountEditorPanel.EdgeInset, y, boxW, inline.Height);
                placed = true;
                y += inline.Height;
            }
            // 编辑器被挂到卡片上但当前没有展开行时，保持隐藏，避免残留旧位置的一帧。
            if (inline is not null && !placed && inline.Visible)
                inline.Visible = false;
            var want = Math.Max(S(70), y);
            if (Height != want)
                Height = want;
        }
        finally
        {
            _laying = false;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = IndexAt(e.Location);
        if (index != _hover)
        {
            var width = ClientSize.Width;
            if (_hover >= 0 && _hover < _models.Count) Invalidate(RowBounds(_hover, width));
            _hover = index;
            if (_hover >= 0) Invalidate(RowBounds(_hover, width));
        }
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hover >= 0 && _hover < _models.Count)
        {
            var width = ClientSize.Width;
            Invalidate(RowBounds(_hover, width));
        }
        _hover = -1;
        Cursor = Cursors.Default;
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        var index = IndexAt(e.Location);
        if (index < 0) return;
        var model = _models[index];
        var width = ClientSize.Width;
        var cols = AccountColumns.Compute(width, Dpi);
        if (e.X >= cols.OpsX)
        {
            // 操作列里两个链接：靠右的「编辑/收起」，靠左的「设为托盘/托盘展示」。
            if (e.X >= EditLeft(width, model.Expanded))
                RowToggleClicked?.Invoke(model.Account);
            else if (e.X >= TrayLeft(width, model.Tray))
                RowTrayClicked?.Invoke(model.Account);
            else
                RowSelected?.Invoke(model.Account);
            return;
        }
        RowSelected?.Invoke(model.Account);
    }

    /// <summary>操作列右侧「编辑/收起」链接的左边界。</summary>
    int EditLeft(int width, bool expanded)
        => width - AccountColumns.Compute(width, Dpi).PadRight - TextWidth(expanded ? "收起" : "编辑");

    /// <summary>操作列左侧「设为托盘/托盘展示」链接的左边界。</summary>
    int TrayLeft(int width, bool tray)
        => EditLeft(width, false) - S(16) - TextWidth(tray ? "托盘展示" : "设为托盘");

    int TextWidth(string text)
        => TextRenderer.MeasureText(text, AccountFonts.Meta, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;

    static string InitialOf(string label)
        => string.IsNullOrWhiteSpace(label) ? "?" : System.Globalization.StringInfo.GetNextTextElement(label.Trim());

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(UiChrome.ColorOf(UiChrome.Tone.Window));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var pal = UiChrome.Tone;
        var header = HeaderHeight;
        var cols = AccountColumns.Compute(Width, Dpi);

        using (var strip = new SolidBrush(UiChrome.ColorOf(pal.Header)))
            g.FillRectangle(strip, 0, 0, Width, header);
        using (var line = new SolidBrush(UiChrome.ColorOf(pal.Hairline)))
            g.FillRectangle(line, 0, header - 1, Width, 1);

        var secondary = UiChrome.ColorOf(pal.Secondary);
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, "账号", AccountFonts.Caption, new Rectangle(cols.Left, 0, cols.QuotaX - cols.Left, header), secondary, flags);
        TextRenderer.DrawText(g, "额度", AccountFonts.Caption, new Rectangle(cols.QuotaX, 0, cols.QuotaW, header), secondary, flags);
        TextRenderer.DrawText(g, "状态", AccountFonts.Caption, new Rectangle(cols.StatusX, 0, cols.StatusW, header), secondary, flags);
        TextRenderer.DrawText(g, "操作", AccountFonts.Caption, new Rectangle(cols.OpsX, 0, Width - cols.OpsX - cols.PadRight, header), secondary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // 所有行都画在同一张图上：行不再是独立子窗口，滚动/切换时只重画这一层。
        var y = header;
        for (var i = 0; i < _models.Count; i++)
        {
            DrawRow(g, _models[i], i, y);
            y += RowHeight;
            if (_models[i].Expanded && _editor is not null)
                y += _editor.Height;
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        UiChrome.DrawRoundBorder(g, UiChrome.ColorOf(pal.Hairline), UiChrome.ColorOf(pal.Window), Width, Height, S(10));
        g.SmoothingMode = SmoothingMode.None;
    }

    void DrawRow(Graphics g, AccountRowModel model, int index, int top)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        var cols = AccountColumns.Compute(Width, Dpi);
        var window = UiChrome.ColorOf(pal.Window);
        var text = UiChrome.ColorOf(pal.Text);
        var secondary = UiChrome.ColorOf(pal.Secondary);
        var accent = UiChrome.ColorOf(pal.Accent);
        var selected = model.Selected;
        var rowH = RowHeight;
        var mid = top + rowH / 2;

        var bg = selected
            ? AccountPaint.Mix(window, UiChrome.ColorOf(pal.Selection), 0.55)
            : index == _hover ? UiChrome.ColorOf(pal.Button) : window;
        using (var fill = new SolidBrush(bg))
            g.FillRectangle(fill, 0, top, Width, rowH);

        if (selected)
        {
            using var bar = new SolidBrush(accent);
            // macOS 的选中标记是 3pt 宽、贴着卡片左沿的一整条，这里跟它对齐。
            g.FillRectangle(bar, 0, top, S(3), rowH);
        }

        // Avatar
        var avatar = S(24);
        var ax = cols.Left;
        var ay = mid - avatar / 2;
        using (var path = UiChrome.RoundRect(new Rectangle(ax, ay, avatar, avatar), S(6)))
        using (var face = new SolidBrush(model.Active ? AccountPaint.Mix(bg, accent, 0.20) : UiChrome.ColorOf(pal.Button)))
            g.FillPath(face, path);
        TextRenderer.DrawText(g, InitialOf(model.Account.DisplayLabel), AccountFonts.Meta, new Rectangle(ax, ay, avatar, avatar),
            model.Active ? accent : secondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Name + kind pill: the pill hugs the name instead of floating at the column edge.
        var nameX = ax + avatar + S(9);
        var pillW = string.IsNullOrEmpty(model.Pill)
            ? 0
            : TextRenderer.MeasureText(model.Pill, AccountFonts.Pill, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(10);
        var nameRoom = Math.Max(S(40), cols.QuotaX - S(6) - nameX - (pillW > 0 ? pillW + S(8) : 0));
        var rawNameW = TextRenderer.MeasureText(model.Account.DisplayLabel, AccountFonts.Name, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
        var nameW = Math.Max(S(20), Math.Min(rawNameW + S(12), nameRoom));
        TextRenderer.DrawText(g, model.Account.DisplayLabel, AccountFonts.Name,
            new Rectangle(nameX, top + S(3), nameW, S(20)), text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (pillW > 0)
        {
            var pillRect = new Rectangle(nameX + nameW + S(8), top + S(6), pillW, S(15));
            using (var path = UiChrome.RoundRect(pillRect, S(4)))
            using (var face = new SolidBrush(model.Account.IsDoubao ? AccountPaint.Mix(bg, accent, 0.18) : UiChrome.ColorOf(pal.Hairline)))
                g.FillPath(face, path);
            TextRenderer.DrawText(g, model.Pill, AccountFonts.Pill, pillRect,
                model.Account.IsDoubao ? accent : secondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // 托盘源标记：一眼看出托盘圆环上的数字来自哪个账号。
        if (model.Tray && !model.Account.IsDoubao)
        {
            var trayText = "托盘";
            var trayW = TextRenderer.MeasureText(trayText, AccountFonts.Pill, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(10);
            var trayX = (pillW > 0 ? nameX + nameW + S(8) + pillW : nameX + nameW) + S(6);
            var trayRect = new Rectangle(trayX, top + S(6), trayW, S(15));
            if (trayX + trayW < cols.QuotaX - S(6))
            {
                using var path = UiChrome.RoundRect(trayRect, S(4));
                using var face = new SolidBrush(AccountPaint.Mix(bg, accent, 0.28));
                g.FillPath(face, path);
                TextRenderer.DrawText(g, trayText, AccountFonts.Pill, trayRect, accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        var meta = string.Join("  ·  ", new[] { model.Plan, model.Stamp }.Where(x => !string.IsNullOrEmpty(x)));
        if (meta.Length > 0)
            TextRenderer.DrawText(g, meta, AccountFonts.Meta,
                new Rectangle(nameX, top + S(23), Math.Max(S(30), cols.QuotaX - S(6) - nameX), S(16)), secondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Quota bar + percent
        var trackW = Math.Max(S(24), cols.QuotaW - S(42));
        var trackH = S(4);
        var trackY = mid - trackH / 2;
        using (var path = UiChrome.RoundRect(new Rectangle(cols.QuotaX, trackY, trackW, trackH), trackH / 2))
        using (var track = new SolidBrush(UiChrome.ColorOf(pal.Hairline)))
            g.FillPath(track, path);
        var pct = model.Percent is { } value ? Math.Clamp(value, 0, 100) : (int?)null;
        if (pct is { } p && p > 0)
        {
            var tone = AccountPaint.TierOf(p);
            var fillW = Math.Max(S(4), (int)Math.Round(trackW * p / 100.0));
            using var path = UiChrome.RoundRect(new Rectangle(cols.QuotaX, trackY, fillW, trackH), trackH / 2);
            using var fill = new SolidBrush(AccountPaint.Of(tone));
            g.FillPath(fill, path);
        }
        var pctText = pct is { } shown ? shown + "%" : "—";
        TextRenderer.DrawText(g, pctText, AccountFonts.Meta,
            new Rectangle(cols.QuotaX + trackW + S(6), mid - S(9), S(36), S(18)),
            pct is { } c ? AccountPaint.Of(AccountPaint.TierOf(c)) : secondary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Status dot + label
        var dot = S(6);
        using (var brush = new SolidBrush(AccountPaint.Of(model.StatusTone)))
            g.FillEllipse(brush, cols.StatusX, mid - dot / 2, dot, dot);
        TextRenderer.DrawText(g, model.StatusText, AccountFonts.Meta,
            new Rectangle(cols.StatusX + S(10), mid - S(9), Math.Max(S(30), cols.StatusW - S(12)), S(18)),
            AccountPaint.Of(model.StatusTone),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Row action: 右侧「编辑/收起」，左侧「设为托盘/托盘展示」
        var editRight = Width - cols.PadRight;
        TextRenderer.DrawText(g, model.Expanded ? "收起" : "编辑", AccountFonts.Meta,
            new Rectangle(cols.OpsX, mid - S(9), editRight - cols.OpsX, S(18)),
            selected || model.Expanded ? accent : secondary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (!model.Account.IsDoubao)
        {
            var trayText = model.Tray ? "托盘展示" : "设为托盘";
            var trayW = TextWidth(trayText);
            var trayRight = EditLeft(Width, false) - S(16);
            var trayRect = new Rectangle(trayRight - trayW, mid - S(9) + S(1), trayW + S(2), S(18));
            if (trayRect.Left > cols.OpsX + S(2))
                TextRenderer.DrawText(g, trayText, AccountFonts.Meta, trayRect,
                    model.Tray ? accent : secondary,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        g.SmoothingMode = SmoothingMode.None;
        using (var line = new SolidBrush(UiChrome.ColorOf(pal.Hairline)))
            g.FillRectangle(line, 0, top + rowH - 1, Math.Max(1, Width), 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
    }
}

sealed class AccountEditorPanel : Panel
{
    public const string DoubaoNote = "豆包额度只在本机显示，Cookie 加密保存且不参与云同步；拉取间隔最短 5 分钟。";

    public event EventHandler? RenameClicked;
    public event EventHandler? DeleteClicked;
    public event EventHandler? ReloginClicked;

    readonly Panel _fields;
    readonly Control _kindRow;
    readonly Control _channelRow;
    readonly Control _costRow;
    readonly Control _startRow;
    readonly Control _durationRow;
    readonly Control _endRow;
    readonly Label _note;
    Rectangle _link1 = Rectangle.Empty;
    Rectangle _link2 = Rectangle.Empty;
    Rectangle _link0 = Rectangle.Empty;
    int _linkHover;
    string _caption = "编辑";
    string _name = "";
    string _link1Text = "重命名";
    string _link2Text = "删除账号";
    string _link0Text = "重新登录";
    bool _showRelogin;
    bool _doubao;
    bool _laying;
    string? _lastKey;
    string _arrangeKey = "";
    int _arrangeHeight;

    public AccountEditorPanel(Control kindRow, Control channelRow, Control costRow, Control startRow, Control durationRow, Control endRow)
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        Margin = Padding.Empty;

        _kindRow = kindRow;
        _channelRow = channelRow;
        _costRow = costRow;
        _startRow = startRow;
        _durationRow = durationRow;
        _endRow = endRow;

        // 字段行不再交给 TableLayoutPanel：它在这里同时踩了两个坑——
        // 1) AutoSize + 百分比列会把外面写进来的宽度改回「首选宽度」，网格宽度和卡片对不齐；
        // 2) 页面级 CollapseHiddenRows 会把隐藏行的 RowStyle 钉成 Absolute 0，而「开始时间/有效时间」
        //    之后重新可见时没人恢复，整行永久塌陷、子控件溢出到面板边界外（截图里那条被裁掉的半行）。
        // 现在由一个普通容器承载，三列网格在 OnLayout 里手工排布，行高即字段行自己的高度。
        _fields = new Panel { Margin = Padding.Empty, Padding = Padding.Empty };
        foreach (var row in new[] { kindRow, channelRow, costRow, startRow, durationRow })
        {
            row.Dock = DockStyle.None;
            row.Margin = Padding.Empty;
            _fields.Controls.Add(row);
        }

        _startRow.Visible = false;
        _durationRow.Visible = false;
        _endRow.Visible = false;
        // 结束时间这行由本面板定位；AutoSize 会被里面的 AutoSize 标签撑到无上限宽度。
        _endRow.AutoSize = false;
        _endRow.Dock = DockStyle.None;
        _endRow.Margin = Padding.Empty;

        _note = new Label
        {
            AutoSize = true,
            ForeColor = Color.DimGray,
            Text = DoubaoNote,
            Visible = false,
            Margin = Padding.Empty,
        };

        Controls.Add(_fields);
        Controls.Add(_endRow);
        Controls.Add(_note);
    }

    int Dpi => DeviceDpi > 0 ? DeviceDpi : 96;
    int S(int px) => UiLayout.ScalePx(px, Dpi);

    /// <summary>
    /// 内缩量自己算，不用 <see cref="Control.Padding"/>：WinForms 在按 DPI 缩放控件时会
    /// 连 Padding 再乘一遍缩放比（225% 下 14pt 变成 72px），编辑区正文就会比账号行右移一大截，
    /// 和上面那行的头像／下面的字段列对不齐——macOS 那边是同一套 padding，两端差的就是这一点。
    /// 减去 <see cref="EdgeInset"/>：编辑区在卡片里左右各让了 1px 给卡片边线，补回来才能和账号行
    /// 的 14pt 左内缩落在同一条竖线上。
    /// </summary>
    int PadX => Math.Max(0, S(14) - EdgeInset);

    /// <summary>编辑区让给卡片边线的宽度：卡片那圈描边是 1 个设备像素粗（与 DPI 无关）。</summary>
    public const int EdgeInset = 1;

    int PadY => S(10);

    bool _temporary;

    public void SetAccount(Account? account, bool doubao)
    {
        var key = $"{account?.Id}:{doubao}:{account?.Label}:{account?.AuthFailed}";
        if (key == _lastKey) return;
        _lastKey = key;
        _doubao = doubao;
        // 账号名在上面的行里已经有了，编辑区标题不再重复一遍。
        _caption = doubao ? "豆包账号" : "编辑中";
        _name = account?.DisplayLabel ?? "";
        _link1Text = doubao ? "重新登录" : "重命名";
        _link2Text = doubao ? "删除豆包账号" : "删除账号";
        // Cursor 账号 token 失效时单给一个强调色的「重新登录」：豆包本来就有 link1，Cursor 原来只有重命名。
        _showRelogin = !doubao && account is { AuthFailed: true };
        _fields.Visible = !doubao;
        _note.Visible = doubao;
        _startRow.Visible = _temporary && !doubao;
        _durationRow.Visible = _temporary && !doubao;
        _endRow.Visible = _temporary && !doubao;
        PerformLayout();
        Invalidate();
    }

    /// <summary>Mirrors the 临时账号 toggle: the 截止 hint only makes sense for temporary accounts.</summary>
    public void SetTemporary(bool temporary)
    {
        _temporary = temporary;
        var show = temporary && !_doubao;
        if (_startRow.Visible == show && _durationRow.Visible == show && _endRow.Visible == show) return;
        _startRow.Visible = show;
        _durationRow.Visible = show;
        _endRow.Visible = show;
        PerformLayout();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_laying) return;
        _laying = true;
        try
        {
            var width = ClientSize.Width;
            if (width < S(80)) return;
            var height = Arrange(width);
            if (Height != height)
                Height = height;
        }
        finally
        {
            _laying = false;
        }
    }

    /// <summary>把标题行、三列字段网格、结束时间、说明按当前宽度摆一遍，返回面板应有的高度。</summary>
    int Arrange(int width)
    {
        // 一次刷新里往往会连着排好几次（SetContent、SetAccount、SetTemporary、ResumeLayout），
        // 只要宽度和内容没变就直接吐上次算好的高度，别再把 5 条字段行重新量一遍。
        var key = $"{width}|{_fields.Visible}|{_startRow.Visible}|{_durationRow.Visible}|{_endRow.Visible}|{_doubao}|{_caption}|{_name}|{_link1Text}|{_link2Text}|{_showRelogin}|{Dpi}";
        if (key == _arrangeKey) return _arrangeHeight;

        var left = PadX;
        var inner = Math.Max(S(60), width - PadX * 2);
        var y = PadY + S(2);

        var font = AccountFonts.Link;
        _link2 = LinkBounds(_link2Text, left + inner, y, font);
        _link1 = LinkBounds(_link1Text, _link2.Left - S(16), y, font);
        _link0 = _showRelogin ? LinkBounds(_link0Text, _link1.Left - S(16), y, font) : Rectangle.Empty;
        var headH = Math.Max(S(18), _link2.Height);
        y += headH + S(8);

        if (_fields.Visible)
        {
            var fieldsH = ArrangeFields(left, y, inner);
            y += fieldsH + S(2);
        }

        if (_endRow.Visible)
        {
            _endRow.SetBounds(left, y, inner, _endRow.Height);
            if (_endRow is FieldRowPanel endFit) endFit.Fit(Dpi);
            _endRow.SetBounds(left, y, inner, _endRow.Height);
            y += _endRow.Height + S(2);
        }

        // 「仅当前账号…」那句不再单独占一行：和 macOS 一样挂在「实际成本（¥）」标签后的 ⓘ 里。
        var block = _note;
        if (block.Visible)
        {
            block.MaximumSize = new Size(inner, 0);
            var blockH = Math.Max(S(16), block.GetPreferredSize(new Size(inner, int.MaxValue)).Height);
            block.SetBounds(left, y, inner, blockH);
            y += blockH + S(2);
        }

        _arrangeKey = key;
        _arrangeHeight = Math.Max(S(88), y + PadY);
        return _arrangeHeight;
    }

    /// <summary>三列网格：第一行三格，临时账号的第二行是「开始时间 + 有效时间（跨两格）」。</summary>
    int ArrangeFields(int left, int top, int inner)
    {
        var dpi = Dpi;
        var gutter = S(10);
        var colW = Math.Max(S(70), (inner - gutter * 2) / 3);
        var x1 = colW + gutter;
        var x2 = (colW + gutter) * 2;
        var w2 = Math.Max(S(70), inner - x2);
        var showTemp = _startRow.Visible && _durationRow.Visible;
        var wTemp = Math.Max(S(70), inner - x1);

        // 先定宽再量高：FieldRowPanel 的首选高度按自己的宽度算，顺序反了会先用旧宽度量一遍。
        _kindRow.Width = colW;
        _channelRow.Width = colW;
        _costRow.Width = w2;
        _startRow.Width = colW;
        _durationRow.Width = wTemp;

        var row0H = 0;
        foreach (var row in new[] { _kindRow, _channelRow, _costRow })
        {
            if (row is FieldRowPanel fit) fit.Fit(dpi);
            row0H = Math.Max(row0H, row.Height);
        }

        var row1H = 0;
        if (showTemp)
        {
            foreach (var row in new[] { _startRow, _durationRow })
            {
                if (row is FieldRowPanel fit) fit.Fit(dpi);
                row1H = Math.Max(row1H, row.Height);
            }
        }

        var gridH = row0H + (showTemp ? S(2) + row1H : 0);
        _fields.SetBounds(left, top, inner, gridH);
        _kindRow.SetBounds(0, 0, colW, row0H);
        _channelRow.SetBounds(x1, 0, colW, row0H);
        _costRow.SetBounds(x2, 0, w2, row0H);
        if (showTemp)
        {
            var y1 = row0H + S(2);
            _startRow.SetBounds(0, y1, colW, row1H);
            _durationRow.SetBounds(x1, y1, wTemp, row1H);
        }
        return gridH;
    }

    /// <summary>
    /// 标题行文字的统一绘制标志：量宽度用的是 <see cref="TextFormatFlags.NoPadding"/>，画的时候也必须带上，
    /// 否则 GDI 会在左右各留 ~7px（216dpi 下）的内边距，文字从矩形左边偏移 7px 起步，
    /// 右边就超出矩形、最后一个字被矩形右边缘切掉（「编辑中」的「中」、「重命名」的「名」、「删除账号」的「号」）。
    /// 再加上 NoClipping 兜底，字形外沿永远不留缺口。
    /// </summary>
    const TextFormatFlags RowTextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
        | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping;

    static Rectangle LinkBounds(string text, int rightX, int y, Font font)
    {
        var size = TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
        // 宽度按量出来的值，右边缘对齐 rightX。
        return new Rectangle(rightX - size.Width, y, size.Width, size.Height);
    }

    Color LinkColor(int index) => index == 2
        ? UiChrome.ColorOf(UiChrome.Tone.Danger)
        : UiChrome.ColorOf(UiChrome.Tone.Secondary);

    /// <summary>所有链接文字的包围盒（整块重绘悬停态用）。</summary>
    Rectangle LinksBounds()
    {
        var box = Rectangle.Empty;
        foreach (var r in new[] { _link0, _link1, _link2 })
        {
            if (r.IsEmpty) continue;
            box = box.IsEmpty ? r : Rectangle.Union(box, r);
        }
        return box;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hover = _link0.Contains(e.Location) ? 3 : _link1.Contains(e.Location) ? 1 : _link2.Contains(e.Location) ? 2 : 0;
        Cursor = hover == 0 ? Cursors.Default : Cursors.Hand;
        if (hover != _linkHover)
        {
            _linkHover = hover;
            var links = LinksBounds();
            if (!links.IsEmpty) Invalidate(Rectangle.Inflate(links, 2, 2));
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _linkHover = 0;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (_link0.Contains(e.Location))
        {
            ReloginClicked?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (_link1.Contains(e.Location))
        {
            if (_doubao) ReloginClicked?.Invoke(this, EventArgs.Empty);
            else RenameClicked?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (_link2.Contains(e.Location))
            DeleteClicked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(UiChrome.ColorOf(UiChrome.Tone.Window));
        // 卡片那圈 1px 边线是父控件画的，子窗口会把卡片压在自己下面的那一列整块盖掉
        //（WS_CLIPCHILDREN 让父控件根本画不到子窗口底下），卡片轮廓在经过编辑区这一段就断成缺口
        // ——原始截图里红框圈出来的就是这个。所以编辑区在卡片里左右各让 1px（见 AccountsCard.OnLayout
        // 的 SetBounds），自己不再压住边线，轮廓也就不会断。macOS 整张卡片是同一个被 clipShape 裁过的
        // 视图，不存在这种覆盖，那边看不到断口。
        // 和 macOS 一样：编辑区不再是「另一张卡片」，只是账号行之间的一段留白，
        // 下沿补一条和账号行同位置的细分隔线把下一行分开。分隔线在 macOS 那边是通到卡片两边的，
        // 这里也不再左右内缩，否则会像一条“悬空短线”。
        var pal = UiChrome.Tone;
        g.SmoothingMode = SmoothingMode.None;
        using var line = new SolidBrush(UiChrome.ColorOf(pal.Hairline));
        g.FillRectangle(line, 0, Math.Max(0, Height - 1), Math.Max(1, Width), 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;

        var text = UiChrome.ColorOf(pal.Text);
        var y = PadY + S(2);
        // macOS 的编辑区标题是正文色 + 半粗，不是灰色小字：灰字配上面那行的选中蓝底会显得发虚。
        var capSize = TextRenderer.MeasureText(_caption, AccountFonts.Link, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, _caption, AccountFonts.Link,
            new Rectangle(PadX, y, capSize.Width + S(4), Math.Max(S(18), capSize.Height)), text,
            RowTextFlags);
        var nameX = PadX + capSize.Width + S(8);
        // 首次绘制、布局尚未归位时链接矩形为空，用面板右边界兜底，避免账号名被压到负宽度。
        var link1Left = _link1.IsEmpty ? Math.Max(nameX, ClientSize.Width - PadX) : _link1.Left;
        var nameW = Math.Max(S(40), link1Left - S(10) - nameX);
        // 豆包行在表格里不列账号名（它自己就是那条提示），这里要写出来；
        // Cursor 账号的名字上一行已经显示，再写一遍是重复。
        if (_doubao)
            TextRenderer.DrawText(g, _name, AccountFonts.Name,
                new Rectangle(nameX, y, nameW, Math.Max(S(18), capSize.Height)), text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping);

        var font = AccountFonts.Link;
        var c1 = LinkColor(1);
        var c2 = LinkColor(2);
        if (_linkHover == 1) c1 = AccountPaint.Mix(c1, text, 0.5);
        if (_linkHover == 2) c2 = AccountPaint.Mix(c2, text, 0.45);
        if (!_link0.IsEmpty)
        {
            // 失效账号的救急入口，用强调色，别混在灰色操作里。
            var c0 = UiChrome.ColorOf(UiChrome.Tone.Accent);
            if (_linkHover == 3) c0 = AccountPaint.Mix(c0, text, 0.35);
            TextRenderer.DrawText(g, _link0Text, font, _link0, c0, RowTextFlags);
        }
        if (!_link1.IsEmpty)
            TextRenderer.DrawText(g, _link1Text, font, _link1, c1, RowTextFlags);
        if (!_link2.IsEmpty)
            TextRenderer.DrawText(g, _link2Text, font, _link2, c2, RowTextFlags);
    }
}

/// <summary>Page header: 账号 + counts/sync on the left, 检查状态 / 添加账号 on the right.</summary>
sealed class AccountHeaderRow : Panel
{
    readonly Label _title;
    readonly Label _meta;
    readonly Button _check;
    readonly Button _add;
    bool _laying;

    public AccountHeaderRow(Label title, Label meta, Button check, Button add)
    {
        DoubleBuffered = true;
        Margin = new Padding(0, 0, 0, 10);
        _title = title;
        _meta = meta;
        _check = check;
        _add = add;
        _title.AutoSize = true;
        _meta.AutoSize = true;
        Controls.Add(_title);
        Controls.Add(_meta);
        Controls.Add(_check);
        Controls.Add(_add);
    }

    int Dpi => DeviceDpi > 0 ? DeviceDpi : 96;
    int S(int px) => UiLayout.ScalePx(px, Dpi);

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_laying) return;
        _laying = true;
        try
        {
            var width = ClientSize.Width;
            var height = Math.Max(S(34), Math.Max(_add.Height, _title.Height) + S(10));
            if (Height != height) Height = height;
            _add.Location = new Point(width - _add.Width, (height - _add.Height) / 2);
            _check.Location = new Point(_add.Left - S(8) - _check.Width, (height - _check.Height) / 2);
            var titleY = (height - _title.Height) / 2;
            _title.Location = new Point(0, titleY);
            var metaX = _title.Right + S(10);
            var metaW = Math.Max(S(60), _check.Left - S(10) - metaX);
            _meta.MaximumSize = new Size(metaW, 0);
            _meta.Location = new Point(metaX, titleY + Math.Max(0, (_title.Height - _meta.Height) / 2));
        }
        finally
        {
            _laying = false;
        }
    }
}

/// <summary>Compact 豆包 block: title + state, one wrapping note, and the cookie/login actions.</summary>
sealed class DoubaoCard : Panel
{
    public override Size GetPreferredSize(Size proposed)
        => new(Math.Max(MinimumSize.Width, Math.Max(240, Width)), Math.Max(MinimumSize.Height, Height));

    readonly Label _title;
    readonly Label _state;
    readonly Label _hint;
    readonly FlowLayoutPanel _actions;
    bool _laying;

    public DoubaoCard(Label title, Label state, Label hint, FlowLayoutPanel actions)
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        Margin = new Padding(0, 4, 0, 6);
        _title = title;
        _state = state;
        _hint = hint;
        _actions = actions;
        Controls.Add(_title);
        Controls.Add(_state);
        Controls.Add(_hint);
        Controls.Add(_actions);
    }

    int Dpi => DeviceDpi > 0 ? DeviceDpi : 96;
    int S(int px) => UiLayout.ScalePx(px, Dpi);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiChrome.ApplyRoundRegion(this, S(10));
    }

    int _doubaoRegionW = -1;
    int _doubaoRegionH = -1;

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        RoundRegionTracker.Sync(this, S(10), ref _doubaoRegionW, ref _doubaoRegionH);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_laying) return;
        _laying = true;
        try
        {
            var width = ClientSize.Width;
            if (width < S(80)) return;
            var pad = S(14);
            var inner = width - pad * 2;
            var y = pad - S(4);
            _title.Location = new Point(pad, y);
            _state.MaximumSize = new Size(inner, 0);
            _state.Location = new Point(pad + _title.Width + S(8), y + Math.Max(0, (_title.Height - _state.Height) / 2));
            y += Math.Max(_title.Height, _state.Height) + S(4);
            _hint.MaximumSize = new Size(inner, 0);
            var hintH = Math.Max(S(16), _hint.GetPreferredSize(new Size(inner, int.MaxValue)).Height);
            _hint.SetBounds(pad, y, inner, hintH);
            y += hintH + S(10);
            _actions.Width = inner;
            _actions.PerformLayout();
            var actionsH = Math.Max(S(28), _actions.GetPreferredSize(new Size(inner, int.MaxValue)).Height);
            _actions.SetBounds(pad, y, inner, actionsH);
            y += actionsH + pad - S(2);
            if (Height != y) Height = y;
        }
        finally
        {
            _laying = false;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = UiChrome.RoundRect(new RectangleF(0.5f, 0.5f, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), S(10));
        using var fill = new SolidBrush(UiChrome.ColorOf(UiChrome.Tone.Header));
        g.FillPath(fill, path);
        // 子控件默认按父级 BackColor 填底，而这张卡的底色是自己画的，流式按钮面板就会留下一块白底
        // （右侧空出来的那截、按钮下沿那一条）。让它的底色跟卡面同步。
        if (_actions.BackColor != fill.Color) _actions.BackColor = fill.Color;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pal = UiChrome.Tone;
        UiChrome.DrawRoundBorder(g, UiChrome.ColorOf(pal.Hairline), UiChrome.ColorOf(pal.Window), Width, Height, S(10));
    }
}

