namespace RevitRequest.Gui;

/// <summary>
/// Pop-up for choosing the Query columns: tick parameters on the left (with search), set their order on the right.
/// Ticking nothing means "default columns".
/// </summary>
public sealed class ColumnPicker : Form
{
    /// <summary>A parameter; <paramref name="Filled"/> of <paramref name="Total"/> elements have a value for it.</summary>
    public sealed record Choice(string Name, int Filled, int Total, bool Known)
    {
        public override string ToString() => Known ? $"{Name}   ({Filled:N0} of {Total:N0} have a value)" : Name + "   (not in this category)";
    }

    readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "Search parameters…" };
    readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly CheckBox _hideEmpty = new() { Text = "Hide parameters with no values", AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    readonly CheckedListBox _available = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly ListBox _chosen = new() { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly Label _summary = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };

    readonly List<Choice> _all;
    readonly List<string> _order;   // ticked columns, in display order
    readonly int _total;
    bool _refreshing;

    /// <summary>The chosen columns in order; empty = default columns.</summary>
    public List<string> Selected => _order.ToList();

    public ColumnPicker(IEnumerable<Choice> available, IEnumerable<string> selected, int elementCount, string categoryLabel)
    {
        _total = elementCount;
        _order = selected.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _all = available.ToList();
        foreach (var s in _order.Where(s => !_all.Any(a => a.Name.Equals(s, StringComparison.OrdinalIgnoreCase))).ToList())
            _all.Add(new Choice(s, 0, elementCount, false));

        Text = "Choose columns — " + categoryLabel;
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(760, 560);
        MinimumSize = new Size(560, 400);
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;

        _kind.Items.AddRange(["All parameters", "Instance parameters", "Type parameters"]);
        _kind.SelectedIndex = 0;

        // left: filters + tick list
        var filters = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filters.Controls.Add(_search, 0, 0);
        filters.Controls.Add(_kind, 1, 0);
        filters.Controls.Add(_hideEmpty, 0, 1);
        filters.SetColumnSpan(_hideEmpty, 2);

        var tickRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false };
        tickRow.Controls.AddRange([
            MakeButton("Tick all shown", (_, _) => TickShown(true)),
            MakeButton("Untick all shown", (_, _) => TickShown(false)),
        ]);

        var left = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 6, 0) };
        left.Controls.Add(_available);
        left.Controls.Add(tickRow);
        left.Controls.Add(filters);
        left.Controls.Add(Caption("Available parameters"));

        // right: order
        var orderButtons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        orderButtons.Controls.AddRange([
            MakeButton("Move up", (_, _) => MoveChosen(-1)),
            MakeButton("Move down", (_, _) => MoveChosen(+1)),
            MakeButton("Remove", (_, _) => RemoveChosen()),
            MakeButton("Clear all", (_, _) => { _order.Clear(); RefreshAll(); }),
        ]);
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        right.Controls.Add(_chosen);
        right.Controls.Add(orderButtons);
        right.Controls.Add(Caption("Columns, in order (Id is always first)"));

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        split.Controls.Add(left, 0, 0);
        split.Controls.Add(right, 1, 0);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, MinimumSize = new Size(90, 0), AutoSize = true, Tag = "primary" };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 0), AutoSize = true };
        AcceptButton = ok;
        CancelButton = cancel;
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 3, Padding = new Padding(0, 8, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_summary, 0, 0);
        bottom.Controls.Add(ok, 1, 0);
        bottom.Controls.Add(cancel, 2, 0);
        Theme.SetTone(_summary, Tone.Subtle);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        body.Controls.Add(split);
        body.Controls.Add(bottom);
        Controls.Add(body);

        _search.TextChanged += (_, _) => RefreshAvailable();
        _kind.SelectedIndexChanged += (_, _) => RefreshAvailable();
        _hideEmpty.CheckedChanged += (_, _) => RefreshAvailable();
        _available.ItemCheck += OnItemCheck;
        _chosen.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { RemoveChosen(); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Up) { MoveChosen(-1); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Down) { MoveChosen(+1); e.Handled = true; }
        };
        _chosen.DoubleClick += (_, _) => RemoveChosen();
        KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.F) { _search.Focus(); e.Handled = true; } };

        HandleCreated += (_, _) => Theme.Apply(this);
        Shown += (_, _) => _search.Focus();
        RefreshAll();
    }

    static Label Caption(string text) =>
        new() { Text = text, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 4), Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };

    static Button MakeButton(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(100, 0), Margin = new Padding(0, 0, 6, 6) };
        b.Click += click;
        return b;
    }

    bool IsTicked(string name) => _order.Contains(name, StringComparer.OrdinalIgnoreCase);

    IEnumerable<Choice> Filtered()
    {
        var q = _search.Text.Trim();
        return _all.Where(c =>
            (q.Length == 0 || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) &&
            (_kind.SelectedIndex switch { 1 => !c.Name.StartsWith("Type: "), 2 => c.Name.StartsWith("Type: "), _ => true }) &&
            (!_hideEmpty.Checked || c.Filled > 0 || IsTicked(c.Name)));
    }

    void RefreshAll() { RefreshAvailable(); RefreshChosen(); }

    void RefreshAvailable()
    {
        _refreshing = true;
        _available.BeginUpdate();
        _available.Items.Clear();
        foreach (var c in Filtered()) _available.Items.Add(c, IsTicked(c.Name));
        _available.EndUpdate();
        _refreshing = false;
    }

    void RefreshChosen(int select = -1)
    {
        _chosen.BeginUpdate();
        _chosen.Items.Clear();
        foreach (var name in _order) _chosen.Items.Add(name);
        _chosen.EndUpdate();
        if (select >= 0 && select < _chosen.Items.Count) _chosen.SelectedIndex = select;
        _summary.Text = _order.Count == 0
            ? "Nothing ticked: default columns will be shown."
            : $"{_order.Count} column(s) ticked · {_all.Count(a => a.Known)} parameters in {_total:N0} element(s)";
    }

    void OnItemCheck(object sender, ItemCheckEventArgs e)
    {
        if (_refreshing) return;
        var name = ((Choice)_available.Items[e.Index]).Name;
        if (e.NewValue == CheckState.Checked) { if (!IsTicked(name)) _order.Add(name); }
        else _order.RemoveAll(o => o.Equals(name, StringComparison.OrdinalIgnoreCase));
        BeginInvoke(() => RefreshChosen());
    }

    void TickShown(bool tick)
    {
        foreach (var c in Filtered().ToList())
        {
            if (tick && !IsTicked(c.Name)) _order.Add(c.Name);
            if (!tick) _order.RemoveAll(o => o.Equals(c.Name, StringComparison.OrdinalIgnoreCase));
        }
        RefreshAll();
    }

    void MoveChosen(int delta)
    {
        var i = _chosen.SelectedIndex;
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _order.Count) return;
        (_order[i], _order[j]) = (_order[j], _order[i]);
        RefreshChosen(j);
    }

    void RemoveChosen()
    {
        var i = _chosen.SelectedIndex;
        if (i < 0) return;
        _order.RemoveAt(i);
        RefreshAll();
        if (_chosen.Items.Count > 0) _chosen.SelectedIndex = Math.Min(i, _chosen.Items.Count - 1);
    }
}
