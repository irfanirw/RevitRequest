using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RevitRequest.Gui;

public enum ThemeMode { System, Light, Dark }

/// <summary>Meaning of a colored text, so it can be re-colored when the theme changes.</summary>
public enum Tone { Normal, Subtle, Success, Warning, Error }

/// <summary>All colors of one theme. To restyle the app, change the values in <see cref="Theme.Dark"/> / <see cref="Theme.Light"/>.</summary>
public sealed record Palette(
    bool IsDark,
    Color Window,      // editor, lists, grids, page background
    Color Surface,     // form background, tab strip, status bar
    Color Control,     // buttons
    Color ControlHover,
    Color Input,       // text boxes, combo boxes
    Color Border,
    Color Text,
    Color SubtleText,
    Color DisabledText,
    Color Accent,      // primary button, selected-tab marker, focus
    Color AccentText,
    Color Selection,
    Color SelectionText,
    Color Header,      // list / grid column headers
    Color GridLine,
    Color Success,
    Color Warning,
    Color Error);

/// <summary>Code colours for the RevCode editor.</summary>
public sealed record SyntaxPalette(Color Plain, Color Keyword, Color ControlKeyword, Color Type, Color Method,
    Color String, Color Number, Color Comment, Color Preprocessor, Color Disabled);

public static class Theme
{
    /// <summary>Editor colours on the dark theme (VS Code "Dark+" style).</summary>
    public static readonly SyntaxPalette DarkSyntax = new(
        Plain: Hex("#D4D4D4"), Keyword: Hex("#569CD6"), ControlKeyword: Hex("#C586C0"), Type: Hex("#4EC9B0"),
        Method: Hex("#DCDCAA"), String: Hex("#CE9178"), Number: Hex("#B5CEA8"), Comment: Hex("#6A9955"),
        Preprocessor: Hex("#9B9B9B"), Disabled: Hex("#6B6B6B"));

    /// <summary>Editor colours on the light theme (Visual Studio light style).</summary>
    public static readonly SyntaxPalette LightSyntax = new(
        Plain: Hex("#1F1F1F"), Keyword: Hex("#0000FF"), ControlKeyword: Hex("#8F08C4"), Type: Hex("#2B91AF"),
        Method: Hex("#74531F"), String: Hex("#A31515"), Number: Hex("#098658"), Comment: Hex("#008000"),
        Preprocessor: Hex("#808080"), Disabled: Hex("#A0A0A0"));

    public static SyntaxPalette Syntax => Current.IsDark ? DarkSyntax : LightSyntax;

    /// <summary>Dark theme, code-editor style. Change these to match another color scheme.</summary>
    public static readonly Palette Dark = new(
        IsDark: true,
        Window: Hex("#1E1E1E"),
        Surface: Hex("#252526"),
        Control: Hex("#3A3D41"),
        ControlHover: Hex("#45494E"),
        Input: Hex("#2D2D30"),
        Border: Hex("#3F3F46"),
        Text: Hex("#D4D4D4"),
        SubtleText: Hex("#9D9D9D"),
        DisabledText: Hex("#6D6D6D"),
        Accent: Hex("#0E639C"),
        AccentText: Hex("#FFFFFF"),
        Selection: Hex("#094771"),
        SelectionText: Hex("#FFFFFF"),
        Header: Hex("#2D2D30"),
        GridLine: Hex("#333337"),
        Success: Hex("#89D185"),
        Warning: Hex("#CCA700"),
        Error: Hex("#F48771"));

    /// <summary>Light theme: close to standard Windows colors.</summary>
    public static readonly Palette Light = new(
        IsDark: false,
        Window: Hex("#FFFFFF"),
        Surface: Hex("#F3F3F3"),
        Control: Hex("#E5E5E5"),
        ControlHover: Hex("#D8E6F2"),
        Input: Hex("#FFFFFF"),
        Border: Hex("#C8C8C8"),
        Text: Hex("#1B1B1B"),
        SubtleText: Hex("#6D6D6D"),
        DisabledText: Hex("#A0A0A0"),
        Accent: Hex("#0067C0"),
        AccentText: Hex("#FFFFFF"),
        Selection: Hex("#CCE4F7"),
        SelectionText: Hex("#000000"),
        Header: Hex("#F7F7F7"),
        GridLine: Hex("#E8E8E8"),
        Success: Hex("#107C10"),
        Warning: Hex("#C75000"),
        Error: Hex("#C42B1C"));

    public static ThemeMode Mode { get; private set; } = ThemeMode.System;
    public static Palette Current { get; private set; } = Light;
    public static event Action Changed;

    static readonly ConditionalWeakTable<Control, object> Tones = new();
    static readonly ConditionalWeakTable<Control, object> Hooked = new();

    public static void Set(ThemeMode mode)
    {
        Mode = mode;
        Current = mode == ThemeMode.Dark || (mode == ThemeMode.System && SystemPrefersDark()) ? Dark : Light;
        Changed?.Invoke();
    }

    public static Color For(Tone tone) => tone switch
    {
        Tone.Subtle => Current.SubtleText,
        Tone.Success => Current.Success,
        Tone.Warning => Current.Warning,
        Tone.Error => Current.Error,
        _ => Current.Text,
    };

    /// <summary>Color a label's text by meaning; kept when the theme changes.</summary>
    public static void SetTone(Control c, Tone tone)
    {
        Tones.AddOrUpdate(c, tone);
        c.ForeColor = For(tone);
    }

    public static void SetTone(ListViewItem.ListViewSubItem sub, Tone tone)
    {
        sub.Tag = tone;
        sub.ForeColor = For(tone);
    }

    public static void SetTone(ListViewItem item, Tone tone)
    {
        item.UseItemStyleForSubItems = false;
        foreach (ListViewItem.ListViewSubItem s in item.SubItems) SetTone(s, tone);
    }

    // ---------------------------------------------------------------- apply

    public static void Apply(Control root)
    {
        root.SuspendLayout();
        try { ApplyTree(root); }
        finally { root.ResumeLayout(true); }
        root.Invalidate(true);
        if (root is Form f) TitleBar(f);
    }

    static void ApplyTree(Control c)
    {
        ApplyOne(c);
        foreach (Control child in c.Controls) ApplyTree(child);
        if (c is FlatTabs tabs) tabs.ApplyTheme(); // after children: tab strip has its own colors
    }

    static void ApplyOne(Control c)
    {
        var p = Current;
        if (c is Button { Tag: "tab" }) return; // styled by FlatTabs
        var tone = Tones.TryGetValue(c, out var t) ? (Tone)t : Tone.Normal;
        c.ForeColor = For(tone);

        switch (c)
        {
            case Form:
                c.BackColor = p.Surface;
                break;
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.UseVisualStyleBackColor = false;
                var primary = Equals(b.Tag, "primary");
                b.BackColor = primary ? p.Accent : p.Control;
                b.ForeColor = primary ? p.AccentText : p.Text;
                b.FlatAppearance.BorderColor = primary ? p.Accent : p.Border;
                b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(p.Accent, 0.2f) : p.ControlHover;
                b.FlatAppearance.MouseDownBackColor = p.Selection;
                break;
            case CheckBox cb:
                cb.FlatStyle = p.IsDark ? FlatStyle.Flat : FlatStyle.Standard;
                cb.FlatAppearance.BorderColor = p.SubtleText;
                cb.BackColor = Color.Transparent;
                break;
            case CodeEditor ce:
                ce.ApplyTheme();
                break;
            case TextBox tb:
                tb.BackColor = tb.ReadOnly && !tb.Multiline ? p.Surface : (tb.Multiline ? p.Window : p.Input);
                tb.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ComboBox cmb:
                cmb.FlatStyle = p.IsDark ? FlatStyle.Flat : FlatStyle.Standard;
                cmb.BackColor = p.Input;
                break;
            case NumericUpDown n:
                n.BackColor = p.Input;
                n.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ListView lv:
                lv.BackColor = p.Window;
                lv.ForeColor = p.Text;
                HookListView(lv);
                foreach (ListViewItem item in lv.Items)
                    foreach (ListViewItem.ListViewSubItem s in item.SubItems)
                        s.ForeColor = s.Tag is Tone st ? For(st) : p.Text;
                break;
            case DataGridView g:
                g.EnableHeadersVisualStyles = false;
                g.BackgroundColor = p.Window;
                g.GridColor = p.GridLine;
                g.BorderStyle = BorderStyle.FixedSingle;
                g.DefaultCellStyle.BackColor = p.Window;
                g.DefaultCellStyle.ForeColor = p.Text;
                g.DefaultCellStyle.SelectionBackColor = p.Selection;
                g.DefaultCellStyle.SelectionForeColor = p.SelectionText;
                g.AlternatingRowsDefaultCellStyle.BackColor = p.IsDark ? Hex("#232324") : Hex("#FAFAFA");
                g.ColumnHeadersDefaultCellStyle.BackColor = p.Header;
                g.ColumnHeadersDefaultCellStyle.ForeColor = p.Text;
                g.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.Header;
                g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
                break;
            case StatusStrip ss:
                ss.Renderer = new ThemedRenderer();
                ss.BackColor = p.Surface;
                foreach (ToolStripItem i in ss.Items) i.ForeColor = p.Text;
                break;
            case SplitContainer sc:
                sc.BackColor = p.Border; // the splitter bar
                break;
            case ListBox lb:     // includes CheckedListBox
                lb.BackColor = p.Window;
                break;
            case GroupBox:
            case Panel:          // includes TableLayoutPanel, FlowLayoutPanel, SplitterPanel
            case UserControl:
            case Label:
                c.BackColor = p.Window;
                break;
        }
        DarkScrollbars(c);
    }

    // ListView headers are always drawn light by Windows; draw them ourselves.
    static void HookListView(ListView lv)
    {
        if (Hooked.TryGetValue(lv, out _)) return;
        Hooked.Add(lv, true);
        lv.OwnerDraw = true;
        lv.DrawColumnHeader += (_, e) =>
        {
            var p = Current;
            using var bg = new SolidBrush(p.Header);
            e.Graphics.FillRectangle(bg, e.Bounds);
            using var line = new Pen(p.Border);
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
            var r = Rectangle.Inflate(e.Bounds, -6, 0);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, lv.Font, r, p.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
        lv.DrawItem += (_, e) => { if (lv.View != View.Details) e.DrawDefault = true; };
        lv.DrawSubItem += (_, e) =>
        {
            var p = Current;
            var selected = e.Item.Selected;
            using (var bg = new SolidBrush(selected ? p.Selection : p.Window))
                e.Graphics.FillRectangle(bg, e.Bounds);
            if (lv.GridLines)
                using (var pen = new Pen(p.GridLine))
                    e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            var color = selected ? p.SelectionText : e.SubItem.Tag is Tone t ? For(t) : p.Text;
            if (selected && e.SubItem.Tag is Tone t2 && t2 != Tone.Normal && !p.IsDark) color = For(t2);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, Rectangle.Inflate(e.Bounds, -5, 0), color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
    }

    // ---------------------------------------------------------------- Windows integration

    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    static void TitleBar(Form f)
    {
        if (!f.IsHandleCreated) return;
        var dark = Current.IsDark ? 1 : 0;
        try { DwmSetWindowAttribute(f.Handle, 20, ref dark, sizeof(int)); } catch { } // DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+/Win11)
    }

    static void DarkScrollbars(Control c)
    {
        if (c is not (TextBox { Multiline: true } or RichTextBox or ListView or DataGridView or TreeView)) return;
        void Set() { try { SetWindowTheme(c.Handle, Current.IsDark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }
        if (c.IsHandleCreated) Set(); else c.HandleCreated += (_, _) => Set();
    }

    static Color Hex(string s) => ColorTranslator.FromHtml(s);
}

/// <summary>Status bar and drop-down menus in theme colors.</summary>
public sealed class ThemedRenderer : ToolStripProfessionalRenderer
{
    public ThemedRenderer() : base(new Colors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? (e.Item.Selected && e.Item.IsOnDropDown ? Theme.Current.SelectionText : Theme.Current.Text) : Theme.Current.DisabledText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Current.Text;
        base.OnRenderArrow(e);
    }

    sealed class Colors : ProfessionalColorTable
    {
        static Palette P => Theme.Current;
        public override Color StatusStripGradientBegin => P.Surface;
        public override Color StatusStripGradientEnd => P.Surface;
        public override Color StatusStripBorder => P.Border;
        public override Color ToolStripDropDownBackground => P.Input;
        public override Color ImageMarginGradientBegin => P.Input;
        public override Color ImageMarginGradientMiddle => P.Input;
        public override Color ImageMarginGradientEnd => P.Input;
        public override Color MenuBorder => P.Border;
        public override Color MenuItemBorder => P.Accent;
        public override Color MenuItemSelected => P.Selection;
        public override Color MenuItemSelectedGradientBegin => P.Selection;
        public override Color MenuItemSelectedGradientEnd => P.Selection;
        public override Color MenuItemPressedGradientBegin => P.Selection;
        public override Color MenuItemPressedGradientEnd => P.Selection;
        public override Color ButtonSelectedHighlight => P.ControlHover;
        public override Color ButtonSelectedGradientBegin => P.ControlHover;
        public override Color ButtonSelectedGradientEnd => P.ControlHover;
        public override Color ButtonPressedGradientBegin => P.Selection;
        public override Color ButtonPressedGradientEnd => P.Selection;
        public override Color ButtonSelectedBorder => P.Border;
        public override Color CheckBackground => P.Selection;
        public override Color CheckSelectedBackground => P.Selection;
        public override Color SeparatorDark => P.Border;
        public override Color SeparatorLight => P.Border;
    }
}

/// <summary>GroupBox whose frame and title follow the theme (the Windows one is always light gray).</summary>
public sealed class ThemedGroupBox : GroupBox
{
    public ThemedGroupBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        e.Graphics.Clear(Parent?.BackColor is { A: > 0 } bg ? bg : p.Window);
        var textSize = TextRenderer.MeasureText(e.Graphics, Text, Font);
        var top = textSize.Height / 2;
        using var pen = new Pen(p.Border);
        e.Graphics.DrawRectangle(pen, 0, top, Width - 1, Height - top - 1);
        var textRect = new Rectangle(8, 0, textSize.Width + 2, textSize.Height);
        using (var bgBrush = new SolidBrush(Parent?.BackColor is { A: > 0 } b ? b : p.Window))
            e.Graphics.FillRectangle(bgBrush, textRect);
        TextRenderer.DrawText(e.Graphics, Text, Font, textRect, Enabled ? p.Text : p.DisabledText, TextFormatFlags.Left);
    }
}
