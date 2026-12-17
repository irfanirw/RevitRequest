namespace RevitRequest.Gui;

/// <summary>
/// Simple tab control that can be fully themed (the Windows TabControl strip can't be made dark).
/// Header row of flat buttons, one content panel visible at a time.
/// </summary>
public sealed class FlatTabs : Panel
{
    readonly TableLayoutPanel _headerRow = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
    readonly FlowLayoutPanel _header = new() { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0) };
    readonly Panel _body = new() { Dock = DockStyle.Fill };
    readonly List<Button> _buttons = new();
    int _selected = -1;

    public List<Panel> Pages { get; } = new();
    public event EventHandler SelectedIndexChanged;

    public FlatTabs()
    {
        _headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _headerRow.Controls.Add(_header, 0, 0);
        Controls.Add(_body);
        Controls.Add(_headerRow);
    }

    /// <summary>Puts a control at the right end of the tab strip (e.g. the light/dark switch).</summary>
    public void SetHeaderRight(Control c)
    {
        c.Anchor = AnchorStyles.Right;
        _headerRow.Controls.Add(c, 1, 0);
    }

    public Panel AddPage(string title, Control content, Padding? padding = null)
    {
        var page = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = padding ?? new Padding(6) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        _body.Controls.Add(page);
        Pages.Add(page);

        var index = _buttons.Count;
        var b = new Button
        {
            Text = title, AutoSize = true, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 1, 0),
            Padding = new Padding(12, 4, 12, 5), TabStop = false, Tag = "tab",
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => SelectedIndex = index;
        b.Paint += (_, e) =>
        {
            if (index != _selected) return;
            using var accent = new SolidBrush(Theme.Current.Accent);
            e.Graphics.FillRectangle(accent, 0, b.Height - 2, b.Width, 2);
        };
        _buttons.Add(b);
        _header.Controls.Add(b);
        if (_selected < 0) SelectedIndex = 0;
        return page;
    }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (value < 0 || value >= Pages.Count || value == _selected) return;
            _selected = value;
            for (var i = 0; i < Pages.Count; i++) Pages[i].Visible = i == value;
            ApplyTheme();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetPageEnabled(int index, bool enabled)
    {
        _buttons[index].Enabled = enabled;
        Pages[index].Enabled = enabled;
    }

    public void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = p.Surface;
        _headerRow.BackColor = p.Surface;
        _header.BackColor = p.Surface;
        foreach (Control c in _headerRow.Controls) if (c != _header) { c.BackColor = p.Surface; c.Invalidate(); }
        _body.BackColor = p.Window;
        for (var i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i];
            var on = i == _selected;
            b.BackColor = on ? p.Window : p.Surface;
            b.ForeColor = on ? p.Text : p.SubtleText;
            b.FlatAppearance.MouseOverBackColor = on ? p.Window : p.ControlHover;
            b.FlatAppearance.MouseDownBackColor = p.Window;
            b.Invalidate();
        }
        foreach (var page in Pages) page.BackColor = p.Window;
    }
}
