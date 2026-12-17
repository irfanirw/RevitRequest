using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace RevitRequest.Gui;

/// <summary>
/// Light/dark switch for the top-right corner: a sun, a pill-shaped switch and a moon.
/// Click (or Space/Enter) flips between light and dark; right-click offers "Follow Windows".
/// Paints itself from <see cref="Theme.Current"/>, so it needs no styling from Theme.Apply.
/// </summary>
public sealed class ThemeToggle : Control
{
    readonly ToolTip _tip = new();
    readonly ContextMenuStrip _menu = new();
    bool _hover;

    /// <summary>Raised when the user picks a mode; the owner calls Theme.Set and saves the choice.</summary>
    public event Action<ThemeMode> ModeRequested;

    public ThemeToggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
        Margin = new Padding(0, 0, 8, 0);

        foreach (var (text, mode) in new[] { ("Light", ThemeMode.Light), ("Dark", ThemeMode.Dark), ("Follow Windows", ThemeMode.System) })
            _menu.Items.Add(new ToolStripMenuItem(text, null, (_, _) => ModeRequested?.Invoke(mode)) { Tag = mode });
        _menu.Opening += (_, _) =>
        {
            _menu.Renderer = new ThemedRenderer();
            _menu.BackColor = Theme.Current.Surface;
            foreach (ToolStripMenuItem i in _menu.Items)
            {
                i.ForeColor = Theme.Current.Text;
                i.Checked = (ThemeMode)i.Tag == Theme.Mode;
            }
        };
        ContextMenuStrip = _menu;

        Theme.Changed += OnThemeChanged;
        OnThemeChanged();
    }

    protected override Size DefaultSize => new(92, 26);

    [Browsable(false)]
    public bool IsDark => Theme.Current.IsDark;

    void OnThemeChanged()
    {
        if (IsDisposed) return;
        var next = IsDark ? "light" : "dark";
        var current = Theme.Mode == ThemeMode.System ? $"following Windows ({(IsDark ? "dark" : "light")})" : $"{(IsDark ? "dark" : "light")} mode";
        _tip.SetToolTip(this, $"Now {current}. Click for {next} mode; right-click to follow Windows.");
        AccessibleName = "Dark mode";
        AccessibleDescription = IsDark ? "On" : "Off";
        Invalidate();
    }

    void Flip() => ModeRequested?.Invoke(IsDark ? ThemeMode.Light : ThemeMode.Dark);

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left) Flip();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Space or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter) { Flip(); e.Handled = true; }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var scale = DeviceDpi / 96f;
        float icon = 14 * scale, gap = 6 * scale;
        float trackW = 36 * scale, trackH = 18 * scale;
        var totalW = icon + gap + trackW + gap + icon;
        var x0 = (Width - totalW) / 2f;
        var cy = Height / 2f;

        var dark = p.IsDark;
        var dim = p.SubtleText;

        // sun (left): bright in light mode
        DrawSun(g, x0 + icon / 2, cy, icon / 2, dark ? dim : p.Text);

        // track + knob
        var track = new RectangleF(x0 + icon + gap, cy - trackH / 2, trackW, trackH);
        using (var path = Pill(track))
        {
            var fill = dark ? p.Accent : p.Control;
            if (_hover) fill = dark ? ControlPaint.Light(fill, 0.25f) : p.ControlHover;
            using var b = new SolidBrush(fill);
            g.FillPath(b, path);
            using var pen = new Pen(dark ? p.Accent : p.Border, 1);
            g.DrawPath(pen, path);
        }
        var knobD = trackH - 6 * scale;
        var knobX = dark ? track.Right - 3 * scale - knobD : track.Left + 3 * scale;
        using (var kb = new SolidBrush(dark ? p.AccentText : p.SubtleText))
            g.FillEllipse(kb, knobX, cy - knobD / 2, knobD, knobD);

        // moon (right): bright in dark mode
        DrawMoon(g, track.Right + gap + icon / 2, cy, icon / 2, Parent?.BackColor ?? p.Surface, dark ? p.Text : dim);

        if (Focused && ShowFocusCues)
        {
            using var fp = new Pen(p.Accent, 1) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(fp, 0, 0, Width - 1, Height - 1);
        }
    }

    static GraphicsPath Pill(RectangleF r)
    {
        var path = new GraphicsPath();
        var d = r.Height;
        path.AddArc(r.Left, r.Top, d, d, 90, 180);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 180);
        path.CloseFigure();
        return path;
    }

    static void DrawSun(Graphics g, float cx, float cy, float r, Color color)
    {
        using var b = new SolidBrush(color);
        using var pen = new Pen(color, Math.Max(1.2f, r / 6)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var core = r * 0.45f;
        g.FillEllipse(b, cx - core, cy - core, core * 2, core * 2);
        for (var i = 0; i < 8; i++)
        {
            var a = i * Math.PI / 4;
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            g.DrawLine(pen, cx + c * r * 0.68f, cy + s * r * 0.68f, cx + c * r, cy + s * r);
        }
    }

    static void DrawMoon(Graphics g, float cx, float cy, float r, Color background, Color color)
    {
        var rr = r * 0.85f;
        using var b = new SolidBrush(color);
        g.FillEllipse(b, cx - rr, cy - rr, rr * 2, rr * 2);
        using var cut = new SolidBrush(background);
        g.FillEllipse(cut, cx - rr + rr * 0.7f, cy - rr - rr * 0.35f, rr * 2, rr * 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Changed -= OnThemeChanged;
            _tip.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
