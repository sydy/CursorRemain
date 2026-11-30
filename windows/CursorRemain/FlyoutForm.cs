using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using CursorTokenCore;

namespace CursorRemain;

sealed class FlyoutForm : Form
{
    readonly Action _dismissBalloon, _refresh, _web, _settings, _copy, _report, _compare, _doubaoLogin;
    readonly System.Windows.Forms.Timer _activateTimer = new() { Interval = 220 };
    readonly System.Windows.Forms.Timer _holdTimer = new() { Interval = 180 };
    readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 160 };
    readonly List<HitTarget> _hits = [];
    UsageSnapshot? _usage;
    string? _error;
    string? _updated;
    string? _accountLabel;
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

    protected override bool ShowWithoutActivation => true;

    public FlyoutForm(Action dismissBalloon, Action refresh, Action web, Action settings, Action copy, Action report, Action compare, Action doubaoLogin)
    {
        _dismissBalloon = dismissBalloon;
        _doubaoLogin = doubaoLogin;
        _refresh = refresh;
        _web = web;
        _settings = settings;
        _copy = copy;
        _report = report;
        _compare = compare;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        ApplyPalette();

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
                case "report": _report(); break;
                case "compare": _compare(); break;
                case "settings": _settings(); break;
                case "doubaologin": _doubaoLogin(); break;
                case "web": _web(); break;
            }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CsDropShadow = 0x00020000;
            const int WsExToolwindow = 0x00000080;
            var cp = base.CreateParams;
            cp.ClassStyle |= CsDropShadow;
            cp.ExStyle |= WsExToolwindow;
            return cp;
        }
    }

    public void Render(UsageSnapshot? usage, string? error, string? updated, AppConfig cfg, List<HistoryPoint>? history = null, double? dailyAvg = null,
        UsageSnapshot? doubaoUsage = null, string? doubaoError = null, string? doubaoUpdated = null)
    {
        _usage = usage;
        _error = error;
        _updated = updated;
        _accountLabel = cfg.DisplayAccount?.DisplayLabel;
        if (history is not null) _history = history;
        _dailyAvg = dailyAvg;
        var doubao = cfg.ActiveDoubaoAccount;
        _showsDoubao = doubao is not null;
        _doubaoWindows = doubaoUsage?.Windows.ToArray() ?? [];
        _doubaoError = _showsDoubao ? doubaoError : null;
        _doubaoUpdated = doubaoUpdated;
        _doubaoLabel = doubao?.DisplayLabel;
        _doubaoMembership = doubao?.MembershipType;
        ApplyPalette();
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
        if (!Visible) Show();
        else BringToFront();
        _activateTimer.Start();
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
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyRoundedRegion();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Palette.Window);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var pal = Palette;
        var s = UiLayout.DpiScale(DeviceDpi);
        var pad = Px(FlyoutLayout.Padding);
        var gap = Px(FlyoutLayout.ColumnGap);
        var leftW = Px(FlyoutLayout.LeftWidth);
        var radius = Px(FlyoutLayout.CornerRadius);
        var penWidth = Math.Max(1f, s);
        using (var fill = RoundRect(new RectangleF(0, 0, Width, Height), radius))
        using (var bg = new SolidBrush(pal.Window))
            g.FillPath(bg, fill);
        var stroke = FlyoutLayout.InnerStroke(Width, Height, radius, penWidth);
        using (var path = RoundRect(new RectangleF(stroke.X, stroke.Y, stroke.Width, stroke.Height), stroke.Radius))
        using (var border = new Pen(pal.Border, penWidth))
            g.DrawPath(border, path);

        _hits.Clear();
        var btnH = Px(FlyoutLayout.ToolButtonHeight);
        if (_showsDoubao)
        {
            DrawStacked(g, pal, s);
        }
        else
        {
            var btnGap = 4 * s;
            var contentBottom = Height - pad - btnH - btnGap;
            var left = new RectangleF(pad, pad, leftW, Math.Max(0, contentBottom - pad));
            DrawLeft(g, left, pal, s);
            var right = new RectangleF(pad + leftW + gap, pad, Width - pad * 2 - leftW - gap, Math.Max(0, contentBottom - pad));
            DrawRight(g, right, pal, s);
        }
        DrawButtons(g, new RectangleF(pad, Height - pad - btnH, Width - pad * 2, btnH), pal, s);
    }

    /// <summary>Stacked mode: each card is only as tall as its content, and the shorter column is centered.</summary>
    void DrawStacked(Graphics g, FlyoutPalette pal, float s)
    {
        var pad = Px(FlyoutLayout.Padding);
        StackedInners(out var cursorInner, out var doubaoInner);
        var cardGap = Px(FlyoutLayout.StackedCardGap);
        var cardW = Width - pad * 2;
        var cursorCard = new RectangleF(pad, pad, cardW, Px(FlyoutLayout.StackedCard(cursorInner)));
        var doubaoCard = new RectangleF(pad, cursorCard.Bottom + cardGap, cardW, Px(FlyoutLayout.StackedCard(doubaoInner)));
        DrawFlyoutCard(g, cursorCard, pal);
        DrawFlyoutCard(g, doubaoCard, pal);
        DrawStackedCursor(g, cursorCard, pal, s);
        DrawStackedDoubao(g, doubaoCard, pal, s);
    }

    void DrawFlyoutCard(Graphics g, RectangleF card, FlyoutPalette pal)
    {
        using var path = RoundRect(card, Px(FlyoutLayout.CardRadius));
        using var bg = new SolidBrush(pal.Card);
        g.FillPath(bg, path);
    }

    void DrawStackedCursor(Graphics g, RectangleF card, FlyoutPalette pal, float s)
    {
        var cp = Px(FlyoutLayout.CardPadding);
        var ring = Px(FlyoutLayout.StackedRingSize);
        var ringGap = Px(FlyoutLayout.StackedRingGap);
        var inner = new RectangleF(card.X + cp, card.Y + cp, card.Width - cp * 2, card.Height - cp * 2);

        var error = _usage is null && _error is { Length: > 0 };
        var unlimited = _usage?.IsUnlimited == true;
        var remaining = _usage?.RemainingPercent;
        var tone = ToneColor(remaining, error, unlimited);

        CursorStack(out var meterCount, out var hasPrepaid, out var hasAmount, out var infoLines, out var cursorError, out var updated);
        var textH = Px(FlyoutLayout.StackedCursorText(meterCount, hasPrepaid, hasAmount, infoLines, cursorError, updated));
        var ringCol = Px(FlyoutLayout.StackedRingColumn);
        var ringY = inner.Y + Math.Max(0, (inner.Height - ringCol) / 2f);
        var gauge = new RectangleF(inner.X, ringY, ring, ring);
        DrawGauge(g, gauge, remaining, error, unlimited, tone, pal, s, compact: true);

        // Cursor 的状态胶囊留在圆环下方。
        using (var pillFont = UiChrome.UiFont(7.5f))
        {
            var pill = StatusText.StatusPillText(remaining, error);
            var pillSize = g.MeasureString(pill, pillFont);
            var pillW = pillSize.Width + 14 * s;
            var pillH = Px(FlyoutLayout.StackedPillHeight);
            var pillRect = new RectangleF(inner.X + (ring - pillW) / 2, gauge.Bottom + Px(FlyoutLayout.StackedPillGap), pillW, pillH);
            using (var pillPath = RoundRect(pillRect, pillRect.Height / 2))
            using (var pillBg = new SolidBrush(Color.FromArgb(64, tone)))
                g.FillPath(pillBg, pillPath);
            DrawString(g, pill, pillFont, pal.Text, pillRect, StringAlignment.Center, StringAlignment.Center);
        }

        var x = inner.X + ring + ringGap;
        var w = inner.Right - x;
        var y = inner.Y + Math.Max(0, (inner.Height - textH) / 2f);
        var lineH = Px(FlyoutLayout.StackedLineHeight);
        var rowGap = Px(FlyoutLayout.StackedRowGap);
        var barH = Px(FlyoutLayout.BarHeight);
        var meterGap = Px(FlyoutLayout.StackedMeterGap);
        var step = lineH + meterGap + barH;
        var planH = Px(FlyoutLayout.StackedPlanHeight);
        using var capFont = UiChrome.UiFont(8.25f);
        using var valueFont = UiChrome.UiFont(8.25f, FontStyle.Bold);

        if (_usage is { } usage && !error)
        {
            DrawString(g, StatusText.FormatPlanCaption(usage.MembershipType, _accountLabel), capFont, pal.Secondary,
                new RectangleF(x, y, w, planH));
            y += planH + rowGap;

            if (usage.IsXSubscription && usage.PrepaidRemainingCents is { } prepaid)
            {
                DrawLabeled(g, "预付余额", UsageParser.FormatUsdCents(prepaid), capFont, valueFont, pal, new RectangleF(x, y, w, lineH));
                y += lineH + rowGap;
            }
            if (usage.ShowsAmount)
            {
                DrawLabeled(g, "金额", UsageParser.FormatSpendRange(usage.UsedCents, usage.LimitCents), capFont, valueFont, pal,
                    new RectangleF(x, y, w, lineH));
                if (usage.UsedCents is { } used && usage.LimitCents is { } limit && limit > 0)
                    DrawBar(g, new RectangleF(x, y + lineH + meterGap, w, barH), used / limit, Color.FromArgb(48, 209, 88), pal);
                y += step + rowGap;
            }
            if (!usage.IsXSubscription && (usage.AutoPercentUsed is not null || usage.ApiPercentUsed is not null || usage.ShowsGrokBot))
            {
                var meters = 0;
                if (usage.AutoPercentUsed is { } auto)
                {
                    DrawMeter(g, new RectangleF(x, y, w, step), "First-party", auto, Color.FromArgb(50, 180, 170), capFont, valueFont, pal, s);
                    y += step;
                    meters++;
                }
                if (usage.ApiPercentUsed is { } api)
                {
                    if (meters > 0) y += meterGap;
                    DrawMeter(g, new RectangleF(x, y, w, step), "API", api, Color.FromArgb(142, 142, 147), capFont, valueFont, pal, s);
                    y += step;
                    meters++;
                }
                if (usage.ShowsGrokBot && usage.GrokBotPercentUsed is { } grok)
                {
                    if (meters > 0) y += meterGap;
                    DrawMeter(g, new RectangleF(x, y, w, step), "Grok Bot", grok, Color.FromArgb(99, 102, 241), capFont, valueFont, pal, s);
                    y += step;
                    meters++;
                }
                y += rowGap;
            }

            var parts = new List<string>();
            if (!usage.IsXSubscription && usage.TotalTokens is > 0)
                parts.Add("Token " + UsageParser.FormatTokenCount(usage.TotalTokens));
            if (usage.IsXSubscription && usage.UsageResetAt is { } weeklyReset)
                parts.Add("重置 " + StatusText.FormatResetDate(weeklyReset));
            else if (!usage.IsXSubscription && usage.BillingCycleEnd is { } end)
                parts.Add(StatusText.CycleEndLabel(usage) + " " + StatusText.FormatResetDate(end, usage.BillingCycleEndOverridden));
            if (parts.Count > 0)
            {
                DrawString(g, string.Join(" · ", parts), capFont, pal.Secondary, new RectangleF(x, y, w, lineH));
                y += lineH + Px(FlyoutLayout.StackedInfoGap);
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            DrawString(g, SparklineGeometry.TrendSummary(_history, _dailyAvg, CurrentRemaining(), now), capFont, pal.Secondary,
                new RectangleF(x, y, w, lineH));
            y += lineH + Px(FlyoutLayout.StackedInfoGap);
            var est = StatusText.FormatEstimateCaption(usage);
            DrawString(g, est, capFont, EstimateColor(est, pal), new RectangleF(x, y, w, lineH));
            y += lineH + rowGap;
        }
        else
        {
            DrawString(g, StatusText.FormatFlyoutError(_error), capFont, pal.Secondary, new RectangleF(x, y, w, planH * 2));
            y += planH * 2 + rowGap;
            if (_updated is { Length: > 0 })
            {
                DrawString(g, "更新  " + _updated, capFont, pal.Secondary, new RectangleF(x, y, w, lineH));
                y += lineH + rowGap;
            }
        }

        var link = UsageParser.DashboardLinkLabel(_usage);
        using var linkFont = UiChrome.UiFont(8.25f);
        var linkSize = g.MeasureString(link, linkFont);
        var linkRect = new RectangleF(x, y, Math.Min(w, linkSize.Width + 4 * s), lineH + 2 * s);
        DrawString(g, link, linkFont, pal.Accent, linkRect, StringAlignment.Near, StringAlignment.Center);
        _hits.Add(new("web", Rectangle.Round(linkRect)));
    }

    void DrawStackedDoubao(Graphics g, RectangleF card, FlyoutPalette pal, float s)
    {
        var cp = Px(FlyoutLayout.CardPadding);
        var ring = Px(FlyoutLayout.StackedRingSize);
        var ringGap = Px(FlyoutLayout.StackedRingGap);
        var inner = new RectangleF(card.X + cp, card.Y + cp, card.Width - cp * 2, card.Height - cp * 2);
        var rows = _doubaoWindows;
        var titleH = Px(FlyoutLayout.DoubaoTitleHeight);
        var rowH = Px(FlyoutLayout.DoubaoRowHeight);
        using var capFont = UiChrome.UiFont(8.25f);
        using var valueFont = UiChrome.UiFont(8.25f, FontStyle.Bold);

        var error = !string.IsNullOrWhiteSpace(_doubaoError);
        UsageWindow? head = null;
        foreach (var key in new[] { "1m", "package", "7d", "5h" })
        {
            foreach (var window in rows)
                if (window.Key == key) { head = window; break; }
            if (head is not null) break;
        }
        if (head is null && rows.Length > 0) head = rows[0];
        var unlimited = head?.Unlimited ?? false;
        double? remaining = null;
        if (!error && head is not null)
            remaining = unlimited ? 100 : 100 - head.UsedPercent;
        var tone = ToneColor(remaining, error, unlimited);
        var textH = Px(FlyoutLayout.StackedDoubaoText(rows.Length, error));
        var ringY = inner.Y + Math.Max(0, (inner.Height - ring) / 2f);
        var textY = inner.Y + Math.Max(0, (inner.Height - textH) / 2f);
        var gauge = new RectangleF(inner.X, ringY, ring, ring);
        DrawGauge(g, gauge, remaining, error, unlimited, tone, pal, s, compact: true);

        var x = inner.X + ring + ringGap;
        var w = inner.Right - x;
        var title = new List<string> { "豆包" };
        if (!string.IsNullOrWhiteSpace(_doubaoMembership)) title.Add(_doubaoMembership!);
        if (!string.IsNullOrWhiteSpace(_doubaoUpdated)) title.Add("更新 " + ShortClock(_doubaoUpdated));
        DrawString(g, string.Join(" · ", title), capFont, pal.Text,
            new RectangleF(x, textY, w * 0.6f, titleH));
        if (!string.IsNullOrWhiteSpace(_doubaoLabel))
            DrawString(g, _doubaoLabel!, capFont, pal.Secondary,
                new RectangleF(x, textY, w, titleH), StringAlignment.Far);

        var y = textY + titleH + Px(FlyoutLayout.StackedRowGap);
        if (error)
        {
            DrawString(g, StatusText.ShortError(_doubaoError, 64), capFont, Color.FromArgb(231, 76, 60),
                new RectangleF(x, y, w, Px(FlyoutLayout.StackedPlanHeight) * 2));
            return;
        }
        if (rows.Length == 0)
        {
            DrawString(g, "等待刷新…", capFont, pal.Secondary, new RectangleF(x, y, w, rowH));
            return;
        }
        var row = new RectangleF(x, y, w, rowH);
        for (var i = 0; i < rows.Length; i++)
        {
            DrawDoubaoRow(g, row, rows[i], pal, s, capFont, valueFont);
            row.Y += rowH;
            if (i + 1 < rows.Length) row.Y += Px(FlyoutLayout.StackedRowGap);
        }
    }

    void DrawLeft(Graphics g, RectangleF box, FlyoutPalette pal, float s)
    {
        var error = _usage is null && _error is { Length: > 0 };
        var unlimited = _usage?.IsUnlimited == true;
        var remaining = _usage?.RemainingPercent;
        var tone = ToneColor(remaining, error, unlimited);
        var ring = Px(FlyoutLayout.RingSize);
        var gauge = new RectangleF(box.X + (box.Width - ring) / 2, box.Y, ring, ring);
        DrawGauge(g, gauge, remaining, error, unlimited, tone, pal, s);

        var caption = error || _usage is null
            ? StatusText.FormatFlyoutError(_error)
            : StatusText.FormatPlanCaption(_usage.MembershipType, _accountLabel);
        using var planFont = UiChrome.UiFont(9f);
        var planTop = gauge.Bottom + 10 * s;
        var planSize = g.MeasureString(caption, planFont, (int)box.Width);
        var planRect = new RectangleF(box.X, planTop, box.Width, Math.Min(planSize.Height + 4, 42 * s));
        DrawString(g, caption, planFont, pal.Secondary, planRect, StringAlignment.Center);

        var link = UsageParser.DashboardLinkLabel(_usage);
        using var linkFont = UiChrome.UiFont(9f);
        var linkSize = g.MeasureString(link, linkFont);
        var linkRect = new RectangleF(
            box.X + (box.Width - linkSize.Width) / 2,
            planRect.Bottom + 6 * s,
            linkSize.Width + 4,
            linkSize.Height + 4);
        DrawString(g, link, linkFont, pal.Accent, linkRect, StringAlignment.Center, StringAlignment.Center);
        _hits.Add(new("web", Rectangle.Round(linkRect)));
    }

    void DrawGauge(Graphics g, RectangleF box, double? remaining, bool error, bool unlimited, Color tone, FlyoutPalette pal, float s, bool compact = false)
    {
        var line = Math.Max(2f, Px(compact ? FlyoutLayout.StackedRingLine : FlyoutLayout.RingLine));
        var inset = line / 2 + 0.5f;
        var ring = RectangleF.Inflate(box, -inset, -inset);
        using (var track = new Pen(pal.Track, line))
            g.DrawEllipse(track, ring);
        float progress = error ? 0 : unlimited ? 1 : remaining is { } r ? (float)Math.Clamp(r / 100.0, 0, 1) : 0;
        if (progress >= 0.995f)
        {
            using var pen = new Pen(tone, line);
            g.DrawEllipse(pen, ring);
        }
        else if (progress > 0.004f)
        {
            using var pen = new Pen(tone, line) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, ring, -90, progress * 360);
        }

        using var capFont = UiChrome.UiFont(compact ? 7.5f : 8.25f);
        using var numFont = UiChrome.UiFont(compact ? 15f : (unlimited ? 16f : 21f), FontStyle.Bold);
        using var pctFont = UiChrome.UiFont(compact ? 9.5f : 11f, FontStyle.Bold);
        using var pillFont = UiChrome.UiFont(compact ? 7.5f : 8.25f);
        var cx = box.X + box.Width / 2;
        var cy = box.Y + box.Height / 2;
        var capTop = compact ? cy - 24 * s : cy - 36 * s;
        var capHeight = compact ? 12 * s : 16 * s;
        DrawString(g, "剩余", capFont, pal.Secondary, new RectangleF(box.X, capTop, box.Width, capHeight), StringAlignment.Center, StringAlignment.Center);

        var numTop = compact ? cy - 12 * s : cy - 16 * s;
        var numHeight = compact ? 24 * s : 28 * s;
        if (unlimited)
            DrawString(g, "不限量", numFont, pal.Text, new RectangleF(box.X, numTop, box.Width, numHeight), StringAlignment.Center, StringAlignment.Center);
        else if (remaining is { } pct && !error)
        {
            var num = pct.ToString("0.0");
            var numSize = g.MeasureString(num, numFont);
            var pctSize = g.MeasureString("%", pctFont);
            var total = numSize.Width + pctSize.Width - 4 * s;
            var numRect = new RectangleF(cx - total / 2, numTop, numSize.Width, numHeight);
            var pctRect = new RectangleF(numRect.Right - 4 * s, compact ? cy - 6 * s : cy - 10 * s, pctSize.Width, compact ? 18 * s : 22 * s);
            DrawString(g, num, numFont, pal.Text, numRect, StringAlignment.Near, StringAlignment.Center);
            DrawString(g, "%", pctFont, pal.Secondary, pctRect, StringAlignment.Near, StringAlignment.Center);
        }
        else
            DrawString(g, error ? "—" : "…", numFont, pal.Secondary, new RectangleF(box.X, numTop, box.Width, numHeight), StringAlignment.Center, StringAlignment.Center);

        // 叠放模式胶囊画在圆环下方，环内只有「剩余 + 百分比」。
        if (compact) return;

        var pill = StatusText.StatusPillText(remaining, error);
        var pillSize = g.MeasureString(pill, pillFont);
        var pillRect = new RectangleF(cx - (pillSize.Width + 20 * s) / 2, cy + 16 * s, pillSize.Width + 20 * s, pillSize.Height + 6 * s);
        using (var pillPath = RoundRect(pillRect, pillRect.Height / 2))
        using (var pillBg = new SolidBrush(Color.FromArgb(64, tone)))
            g.FillPath(pillBg, pillPath);
        DrawString(g, pill, pillFont, pal.Text, pillRect, StringAlignment.Center, StringAlignment.Center);
    }

    void DrawRight(Graphics g, RectangleF box, FlyoutPalette pal, float s)
    {
        var y = box.Y;
        var error = _usage is null && _error is { Length: > 0 };
        using var capFont = UiChrome.UiFont(8.25f);
        using var valueFont = UiChrome.UiFont(8.25f, FontStyle.Bold);
        var barH = Px(FlyoutLayout.BarHeight);

        if (_usage is { } usage && !error)
        {
            if (usage.ShowsAmount)
            {
                var hasBar = usage.UsedCents is { } && usage.LimitCents is > 0;
                var amountH = 16 * s + (hasBar ? 6 * s + barH : 0);
                y = DrawCard(g, box.X, y, box.Width, pal, amountH, inner =>
                {
                    var row = inner;
                    row.Height = 16 * s;
                    DrawLabeled(g, "金额", UsageParser.FormatSpendRange(usage.UsedCents, usage.LimitCents), capFont, valueFont, pal, row);
                    if (usage.UsedCents is { } used && usage.LimitCents is { } limit && limit > 0)
                        DrawBar(g, new RectangleF(inner.X, inner.Y + 20 * s, inner.Width, barH), used / limit, Color.FromArgb(48, 209, 88), pal);
                });
            }
            if (usage.IsXSubscription && usage.PrepaidRemainingCents is { } prepaid)
            {
                y = DrawCard(g, box.X, y, box.Width, pal, 16 * s, inner =>
                    DrawLabeled(g, "预付余额", UsageParser.FormatUsdCents(prepaid), capFont, valueFont, pal, inner));
            }
            if (!usage.IsXSubscription && (usage.AutoPercentUsed is not null || usage.ApiPercentUsed is not null || usage.ShowsGrokBot))
            {
                var rows = (usage.AutoPercentUsed is null ? 0 : 1) + (usage.ApiPercentUsed is null ? 0 : 1) + (usage.ShowsGrokBot ? 1 : 0);
                var meterH = rows * (18 * s + barH) + Math.Max(0, rows - 1) * 8 * s;
                y = DrawCard(g, box.X, y, box.Width, pal, meterH, inner =>
                {
                    if (usage.AutoPercentUsed is { } auto)
                    {
                        inner.Y = DrawMeter(g, inner, "First-party", auto, Color.FromArgb(50, 180, 170), capFont, valueFont, pal, s);
                        inner.Y += 8 * s;
                    }
                    if (usage.ApiPercentUsed is { } api)
                    {
                        inner.Y = DrawMeter(g, inner, "API", api, Color.FromArgb(142, 142, 147), capFont, valueFont, pal, s);
                        if (usage.ShowsGrokBot) inner.Y += 8 * s;
                    }
                    if (usage.ShowsGrokBot && usage.GrokBotPercentUsed is { } grok)
                        DrawMeter(g, inner, "Grok Bot", grok, Color.FromArgb(99, 102, 241), capFont, valueFont, pal, s);
                });
            }
            var parts = new List<string>();
            if (!usage.IsXSubscription && usage.TotalTokens is > 0)
                parts.Add("Token " + UsageParser.FormatTokenCount(usage.TotalTokens));
            if (usage.IsXSubscription && usage.UsageResetAt is { } weeklyReset)
                parts.Add("重置 " + StatusText.FormatResetDate(weeklyReset));
            else if (!usage.IsXSubscription && usage.BillingCycleEnd is { } end)
                parts.Add(StatusText.CycleEndLabel(usage) + " " + StatusText.FormatResetDate(end, usage.BillingCycleEndOverridden));
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var trend = SparklineGeometry.TrendSummary(_history, _dailyAvg, CurrentRemaining(), now);
            var infoRows = (parts.Count > 0 ? 1 : 0) + 2;
            var infoH = infoRows * 16 * s + Math.Max(0, infoRows - 1) * 2 * s;
            y = DrawCard(g, box.X, y, box.Width, pal, infoH, inner =>
            {
                if (parts.Count > 0)
                {
                    DrawString(g, string.Join(" · ", parts), capFont, pal.Secondary, new RectangleF(inner.X, inner.Y, inner.Width, 16 * s));
                    inner.Y += 18 * s;
                }
                DrawString(g, trend, capFont, pal.Secondary, new RectangleF(inner.X, inner.Y, inner.Width, 16 * s));
                inner.Y += 18 * s;
                var est = StatusText.FormatEstimateCaption(usage);
                DrawString(g, est, capFont, EstimateColor(est, pal), new RectangleF(inner.X, inner.Y, inner.Width, 16 * s));
            });
        }
        else if (_updated is { Length: > 0 })
        {
            DrawString(g, "更新  " + _updated, capFont, pal.Secondary, new RectangleF(box.X, y, box.Width, 16 * s));
            y += 20 * s;
        }
    }

    /// <summary>One Doubao window row: label, expiry, value, bar. Shared by both flyout modes.</summary>
    void DrawDoubaoRow(Graphics g, RectangleF row, UsageWindow window, FlyoutPalette pal, float s, Font capFont, Font valueFont)
    {
        var remaining = window.Unlimited ? 100 : 100 - window.UsedPercent;
        var tone = ToneColor(remaining, false, window.Unlimited);
        var label = window.Count is > 1 ? $"{window.Label}（{window.Count} 项）" : window.Label;
        if (window.IsCurrentPeriod)
        {
            var reset = UsageParser.DoubaoResetText(window);
            label += " · " + (reset.Length == 0 ? "开始使用后计时" : reset);
        }
        else if (window.Key == "incentive" && !string.IsNullOrWhiteSpace(window.ResetAt))
        {
            var expiry = ExpiryCaption(window.ResetAt!);
            if (expiry.Length > 0) label += " · " + expiry;
        }
        using (var dot = new SolidBrush(tone))
            g.FillEllipse(dot, row.X, row.Y + 4 * s, 6 * s, 6 * s);
        DrawString(g, label, capFont, pal.Secondary, new RectangleF(row.X + 12 * s, row.Y, row.Width * 0.7f, 16 * s));
        var value = UsageParser.DoubaoWindowText(window);
        if (window.Key == "incentive" && !window.Unlimited && !window.Exhausted)
            value += " · 剩 " + PercentText(100 - window.UsedPercent);
        DrawString(g, value, valueFont, pal.Text,
            new RectangleF(row.X, row.Y, row.Width, 16 * s), StringAlignment.Far);
        DrawBar(g, new RectangleF(row.X, row.Y + 18 * s, row.Width, Px(FlyoutLayout.BarHeight)),
            window.Unlimited ? 1 : window.UsedPercent / 100, tone, pal);
    }

    static string ExpiryCaption(string iso)
    {
        if (!DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var date)) return "";
        return (date.Year == DateTime.Now.Year ? $"{date.Month}-{date.Day}" : $"{date.Year}-{date.Month}-{date.Day}") + " 到期";
    }

    static string PercentText(double value)
    {
        var rounded = Math.Round(Math.Clamp(value, 0, 100), 1);
        var text = rounded.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        return (text.EndsWith(".0", StringComparison.Ordinal) ? text[..^2] : text) + "%";
    }

    static string ShortClock(string iso)
    {
        var local = AccountSync.ParseIso(iso)?.ToLocalTime();
        return local is null ? "" : local.Value.ToString("HH:mm");
    }

    float DrawCard(Graphics g, float x, float y, float width, FlyoutPalette pal, float innerHeight, Action<RectangleF> content)
    {
        var pad = Px(FlyoutLayout.CardPadding);
        var height = innerHeight + pad * 2;
        var card = new RectangleF(x, y, width, height);
        using (var path = RoundRect(card, Px(FlyoutLayout.CardRadius)))
        using (var bg = new SolidBrush(pal.Card))
            g.FillPath(bg, path);
        content(new RectangleF(x + pad, y + pad, width - pad * 2, innerHeight));
        return y + height + Px(FlyoutLayout.CardGap);
    }

    float DrawMeter(Graphics g, RectangleF box, string title, double percent, Color color, Font cap, Font value, FlyoutPalette pal, float s)
    {
        using (var dot = new SolidBrush(color))
            g.FillEllipse(dot, box.X, box.Y + 4 * s, 6 * s, 6 * s);
        DrawString(g, title, cap, pal.Secondary, new RectangleF(box.X + 12 * s, box.Y, box.Width / 2, 16 * s));
        DrawString(g, percent.ToString("0.0") + "%", value, pal.Text, new RectangleF(box.X, box.Y, box.Width, 16 * s), StringAlignment.Far);
        var barY = box.Y + 18 * s;
        DrawBar(g, new RectangleF(box.X, barY, box.Width, Px(FlyoutLayout.BarHeight)), percent / 100, color, pal);
        return barY + Px(FlyoutLayout.BarHeight);
    }

    static void DrawLabeled(Graphics g, string title, string value, Font cap, Font valueFont, FlyoutPalette pal, RectangleF row)
    {
        DrawString(g, title, cap, pal.Secondary, row, StringAlignment.Near);
        DrawString(g, value, valueFont, pal.Text, row, StringAlignment.Far);
    }

    static void DrawBar(Graphics g, RectangleF box, double fraction, Color color, FlyoutPalette pal)
    {
        var r = box.Height / 2;
        using (var track = RoundRect(box, r))
        using (var bg = new SolidBrush(pal.Track))
            g.FillPath(bg, track);
        var w = (float)(box.Width * Math.Clamp(fraction, 0, 1));
        if (w < 1) return;
        using var fill = RoundRect(new RectangleF(box.X, box.Y, Math.Max(w, box.Height), box.Height), r);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, fill);
    }

    double? CurrentRemaining()
    {
        if (_usage is { RemainingPercent: var pct }) return pct;
        return _history.Count > 0 ? _history[^1].Remaining : null;
    }

    void DrawButtons(Graphics g, RectangleF box, FlyoutPalette pal, float s)
    {
        var items = new List<(string Id, string Icon, string Label)>
        {
            ("copy", "\uE8C8", "复制"),
            ("refresh", "\uE72C", "刷新"),
            ("report", "\uE9D9", "报表"),
            ("compare", "\uE9F9", "对比"),
            ("settings", "\uE713", StatusText.FlyoutSettingsTitle(_error)),
        };
        // 豆包登录失效时给一个直达登录窗口的按钮，不再绕设置页。
        if (!string.IsNullOrWhiteSpace(_doubaoError))
            items.Insert(items.Count - 1, ("doubaologin", "\uE77B", "登录豆包"));
        using var font = UiChrome.UiFont(9f);
        using var iconFont = IconFont(11f);
        using var measure = new StringFormat(StringFormat.GenericTypographic);
        var hasIcon = iconFont is not null;
        var sizes = new (float Width, float Height)[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var text = g.MeasureString(items[i].Label, font, int.MaxValue, measure);
            sizes[i] = FlyoutLayout.ToolButtonSize(text.Width, text.Height, hasIcon, s);
        }
        var gap = Px(FlyoutLayout.ToolButtonGap);
        var (_, _, frames) = FlyoutLayout.ArrangeToolButtons(sizes, box.Width, gap);
        var padX = FlyoutLayout.ToolButtonPadX * s;
        var iconSlot = hasIcon ? FlyoutLayout.ToolButtonIcon * s : 0;
        var iconTextGap = hasIcon ? FlyoutLayout.ToolButtonIconGap * s : 0;
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var fr = frames[i];
            var text = g.MeasureString(it.Label, font, int.MaxValue, measure);
            var contentW = iconSlot + iconTextGap + text.Width;
            var rect = new RectangleF(box.X + fr.X, box.Y + Math.Max(0, (box.Height - fr.Height) / 2), fr.Width, fr.Height);
            var bg = _hover == it.Id ? pal.ButtonHover : pal.Button;
            using (var path = RoundRect(rect, rect.Height / 2))
            using (var brush = new SolidBrush(bg))
                g.FillPath(brush, path);
            var inner = Math.Max(0, rect.Width - padX * 2);
            var tx = rect.X + padX + Math.Max(0, (inner - contentW) / 2);
            if (hasIcon)
            {
                DrawFittedString(g, it.Icon, iconFont!, pal.Secondary, new RectangleF(tx, rect.Y, iconSlot, rect.Height), StringAlignment.Center, StringAlignment.Center);
                tx += iconSlot + iconTextGap;
            }
            DrawFittedString(g, it.Label, font, pal.Secondary, new RectangleF(tx, rect.Y, Math.Max(0, rect.Right - padX - tx), rect.Height), StringAlignment.Near, StringAlignment.Center);
            _hits.Add(new(it.Id, Rectangle.Round(rect)));
        }
    }

    string? HitAt(Point pt)
    {
        for (var i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Rect.Contains(pt)) return _hits[i].Id;
        return null;
    }

    public void RefreshChrome()
    {
        ApplyPalette();
        Invalidate();
    }

    void ApplyPalette()
    {
        Palette = FlyoutPalette.For(UiChrome.UseLightTheme());
        BackColor = Palette.Window;
        ForeColor = Palette.Text;
    }

    FlyoutPalette Palette { get; set; } = FlyoutPalette.For(false);

    /// <summary>Which stacked-cursor rows are visible. Mirrors the macOS text-column height.</summary>
    void CursorStack(out int meters, out bool prepaid, out bool amount, out int infoLines, out bool error, out bool updated)
    {
        meters = 0;
        prepaid = false;
        amount = false;
        infoLines = 0;
        updated = _updated is { Length: > 0 };
        if (_usage is not { } usage)
        {
            error = true;
            return;
        }
        error = false;
        updated = false;
        if (!usage.IsXSubscription && (usage.AutoPercentUsed is not null || usage.ApiPercentUsed is not null || usage.ShowsGrokBot))
        {
            if (usage.AutoPercentUsed is not null) meters++;
            if (usage.ApiPercentUsed is not null) meters++;
            if (usage.GrokBotPercentUsed is not null) meters++;
        }
        prepaid = usage.IsXSubscription && usage.PrepaidRemainingCents is not null;
        amount = usage.ShowsAmount;
        var meta = (!usage.IsXSubscription && usage.TotalTokens is > 0)
            || (usage.IsXSubscription && usage.UsageResetAt is not null)
            || (!usage.IsXSubscription && usage.BillingCycleEnd is not null);
        infoLines = meta ? 3 : 2;
    }

    void StackedInners(out int cursorInner, out int doubaoInner)
    {
        CursorStack(out var meters, out var prepaid, out var amount, out var infoLines, out var error, out var updated);
        cursorInner = FlyoutLayout.StackedCursorInner(meters, prepaid, amount, infoLines, error, updated);
        doubaoInner = FlyoutLayout.StackedDoubaoInner(_doubaoWindows.Length, !string.IsNullOrWhiteSpace(_doubaoError));
    }

    void ApplyScaledSize()
    {
        var w = UiLayout.ScalePx(FlyoutLayout.Width, DeviceDpi);
        StackedInners(out var cursorInner, out var doubaoInner);
        var h = UiLayout.ScalePx(FlyoutLayout.HeightWithDoubao(_showsDoubao, cursorInner, doubaoInner), DeviceDpi);
        ClientSize = new Size(w, h);
        ApplyRoundedRegion();
    }

    void ApplyRoundedRegion()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        var radius = UiLayout.ScalePx(FlyoutLayout.CornerRadius, DeviceDpi);
        var d = FlyoutLayout.RoundRegionDiameter(radius);
        var (right, bottom) = FlyoutLayout.RoundRegionExtent(Width, Height);
        var hrgn = CreateRoundRectRgn(0, 0, right, bottom, d, d);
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
            // Win11 DWMWCP_ROUND is ~8px and fights the 16px GDI region, leaving
            // square ears where the two clips disagree. We own the 16px shape.
            const int DwmwaWindowCornerPreference = 33;
            const int DwmwcpDoNotRound = 1;
            var pref = DwmwcpDoNotRound;
            _ = DwmSetWindowAttribute(Handle, DwmwaWindowCornerPreference, ref pref, sizeof(int));
        }
        catch { }
    }

    int Px(int design) => UiLayout.ScalePx(design, DeviceDpi);

    static Color ToneColor(double? remaining, bool error, bool unlimited)
    {
        var (r, g, b) = RemainingTone.Rgb(remaining, error, unlimited);
        return Color.FromArgb(r, g, b);
    }

    static Color EstimateColor(string text, FlyoutPalette pal)
    {
        if (text.Contains("撑到") || text.Contains("可撑过")) return Color.FromArgb(48, 209, 88);
        if (text.Contains("耗尽") || text.Contains("紧张")) return Color.FromArgb(231, 76, 60);
        return pal.Secondary;
    }

    static Font? IconFont(float pt)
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

    static void DrawString(Graphics g, string text, Font font, Color color, RectangleF rect,
        StringAlignment align = StringAlignment.Near, StringAlignment valign = StringAlignment.Near, bool noWrap = false)
    {
        using var brush = new SolidBrush(color);
        using var sf = new StringFormat
        {
            Alignment = align,
            LineAlignment = valign,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.LineLimit | (noWrap ? StringFormatFlags.NoWrap : 0),
        };
        g.DrawString(text, font, brush, rect, sf);
    }

    static void DrawFittedString(Graphics g, string text, Font font, Color color, RectangleF rect,
        StringAlignment align = StringAlignment.Near, StringAlignment valign = StringAlignment.Center)
    {
        using var brush = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = align,
            LineAlignment = valign,
            Trimming = StringTrimming.None,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.LineLimit,
        };
        g.DrawString(text, font, brush, rect, sf);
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _activateTimer.Dispose();
            _holdTimer.Dispose();
            _hideTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);

    readonly record struct HitTarget(string Id, Rectangle Rect);
}

readonly struct FlyoutPalette
{
    public required Color Window { get; init; }
    public required Color Card { get; init; }
    public required Color Text { get; init; }
    public required Color Secondary { get; init; }
    public required Color Accent { get; init; }
    public required Color Track { get; init; }
    public required Color Border { get; init; }
    public required Color Button { get; init; }
    public required Color ButtonHover { get; init; }

    public static FlyoutPalette For(bool light)
    {
        var tone = FormTone.For(light);
        Color Solid(FormTone.Rgb c) => Color.FromArgb(c.R, c.G, c.B);
        return light
            ? new()
            {
                Window = Solid(tone.Window),
                Card = Color.FromArgb(18, 0, 0, 0),
                Text = Solid(tone.Text),
                Secondary = Solid(tone.Secondary),
                Accent = Solid(tone.Accent),
                Track = Color.FromArgb(28, 0, 0, 0),
                Border = Color.FromArgb(40, 0, 0, 0),
                Button = Color.FromArgb(22, 0, 0, 0),
                ButtonHover = Color.FromArgb(40, 0, 0, 0),
            }
            : new()
            {
                Window = Solid(tone.Window),
                Card = Color.FromArgb(22, 255, 255, 255),
                Text = Solid(tone.Text),
                Secondary = Solid(tone.Secondary),
                Accent = Solid(tone.Accent),
                Track = Color.FromArgb(36, 255, 255, 255),
                Border = Color.FromArgb(40, 255, 255, 255),
                Button = Color.FromArgb(24, 255, 255, 255),
                ButtonHover = Color.FromArgb(42, 255, 255, 255),
            };
    }
}
