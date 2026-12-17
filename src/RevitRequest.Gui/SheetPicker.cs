using RevitRequest.Shared;

namespace RevitRequest.Gui;

/// <summary>
/// Pop-up for the PDF/DWG sheet selection: tick sheets, or use a saved View/Sheet set instead.
/// Sheet lists come from <see cref="Core.SheetCache"/> (filled by PDF/DWG exports or the Read button,
/// because sheet numbers can only be read by Revit).
/// </summary>
public sealed class SheetPicker : Form
{
    public sealed record ModelEntry(string Path, ModelSheets Sheets, bool Stale);

    readonly RadioButton _useSheets = new() { Text = "Tick the sheets to export", AutoSize = true, Checked = true, Margin = new Padding(3, 3, 3, 6) };
    readonly RadioButton _useSet = new() { Text = "Use a saved View/Sheet set instead:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
    readonly ComboBox _set = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "Search sheet number or name…" };
    readonly Button _tickAll;
    readonly Button _untickAll;
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, EditMode = DataGridViewEditMode.EditOnEnter,
    };
    readonly Label _sources = new() { AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(3, 6, 3, 3) };
    readonly Button _read = new() { AutoSize = true, MinimumSize = new Size(110, 0) };
    readonly Label _summary = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };

    readonly List<ModelEntry> _models;
    readonly Dictionary<string, List<(string Model, SheetSetRow Set)>> _sets = new(StringComparer.OrdinalIgnoreCase);
    readonly int _known;

    /// <summary>Sheet numbers to export, comma separated; empty = all printable sheets. Only when <see cref="SheetSetName"/> is null.</summary>
    public string SheetsText { get; private set; }
    /// <summary>The chosen View/Sheet set, or null when sheets were ticked.</summary>
    public string SheetSetName { get; private set; }
    /// <summary>When the dialog closes with <see cref="DialogResult.Retry"/>: the models to read sheets from.</summary>
    public List<string> ModelsToRead { get; private set; } = new();

    public SheetPicker(List<ModelEntry> models, IReadOnlyList<string> currentPatterns, string currentSet)
    {
        _models = models;
        _known = models.Count(m => m.Sheets != null);

        Text = "Choose sheets for PDF / DWG";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 620);
        MinimumSize = new Size(600, 440);
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;

        _tickAll = MakeButton("Tick all shown", (_, _) => TickShown(true));
        _untickAll = MakeButton("Untick all shown", (_, _) => TickShown(false));

        // grid
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Use", HeaderText = "", Width = 32, SortMode = DataGridViewColumnSortMode.Automatic });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Number", HeaderText = "Sheet number", Width = 120, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "SheetName", HeaderText = "Sheet name", Width = 300, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rev", HeaderText = "Rev", Width = 50, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Models", HeaderText = "In model(s)", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            Visible = models.Count > 1,
        });
        FillRows();
        FillSets();

        // layout
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_sources, 0, 0);
        top.Controls.Add(_read, 1, 0);
        Theme.SetTone(_sources, Tone.Subtle);

        var searchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(18, 0, 0, 4) };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.Controls.Add(_search, 0, 0);
        searchRow.Controls.Add(_tickAll, 1, 0);
        searchRow.Controls.Add(_untickAll, 2, 0);

        var gridHolder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 0, 0, 0) };
        gridHolder.Controls.Add(_grid);

        var setRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
        setRow.Controls.AddRange([_useSet, _set]);

        var ok = new Button { Text = "OK", MinimumSize = new Size(90, 0), AutoSize = true, Tag = "primary" };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 0), AutoSize = true };
        ok.Click += (_, _) => Accept();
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
        body.Controls.Add(gridHolder);
        body.Controls.Add(searchRow);
        body.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
        body.Controls.Add(_useSheets);
        _useSheets.Dock = DockStyle.Top;
        body.Controls.Add(top);
        body.Controls.Add(setRow);
        body.Controls.Add(bottom);
        Controls.Add(body);

        UpdateSources();

        // starting state
        if (!string.IsNullOrWhiteSpace(currentSet))
        {
            if (!_set.Items.Cast<SetItem>().Any(i => i.Name.Equals(currentSet, StringComparison.OrdinalIgnoreCase)))
                _set.Items.Add(new SetItem(currentSet, 0, _known));
            _set.SelectedItem = _set.Items.Cast<SetItem>().First(i => i.Name.Equals(currentSet, StringComparison.OrdinalIgnoreCase));
            _useSet.Checked = true;
        }
        else
        {
            if (_set.Items.Count > 0) _set.SelectedIndex = 0;
            foreach (DataGridViewRow r in _grid.Rows)
                r.Cells["Use"].Value = currentPatterns.Count == 0 || currentPatterns.Any(p => Match((string)r.Cells["Number"].Value, p));
        }

        _useSheets.CheckedChanged += (_, _) => UpdateMode();
        _useSet.CheckedChanged += (_, _) => UpdateMode();
        _set.SelectedIndexChanged += (_, _) => { if (!_useSet.Checked) _useSet.Checked = true; else UpdateMode(); };
        _search.TextChanged += (_, _) => ApplySearch();
        _read.Click += (_, _) => RequestRead();
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += (_, _) => UpdateSummary();
        _grid.CellClick += (_, e) =>
        {
            // click anywhere on a row toggles it (the tick box column handles itself)
            if (e.RowIndex >= 0 && e.ColumnIndex > 0 && _useSheets.Checked) Toggle(_grid.Rows[e.RowIndex]);
        };
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space || !_useSheets.Checked) return;
            var rows = _grid.SelectedRows.Cast<DataGridViewRow>().ToList();
            var tick = rows.Any(r => !IsTicked(r));
            foreach (var r in rows) r.Cells["Use"].Value = tick;
            e.Handled = e.SuppressKeyPress = true;
        };
        KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.F) { _search.Focus(); e.Handled = true; } };

        HandleCreated += (_, _) => Theme.Apply(this);
        Shown += (_, _) => { UpdateMode(); _search.Focus(); };
    }

    sealed record SetItem(string Name, int InModels, int Known)
    {
        public override string ToString() => Known > 1 ? $"{Name}   (in {InModels} of {Known} models)" : Name;
    }

    static Button MakeButton(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(110, 0), Margin = new Padding(6, 0, 0, 0) };
        b.Click += click;
        return b;
    }

    static string Short(string path) => System.IO.Path.GetFileName(path);

    void FillRows()
    {
        var byNumber = new Dictionary<string, (SheetRow Row, List<string> Models)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in _models.Where(m => m.Sheets != null))
            foreach (var s in m.Sheets.Sheets)
            {
                if (!byNumber.TryGetValue(s.Number, out var e)) byNumber[s.Number] = e = (s, new List<string>());
                e.Models.Add(Short(m.Path));
            }
        foreach (var (number, (row, inModels)) in byNumber.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var models = inModels.Count == _known && _known > 1 ? "all" : string.Join(", ", inModels);
            _grid.Rows.Add(false, number, row.Name, row.Revision, models);
        }
    }

    void FillSets()
    {
        foreach (var m in _models.Where(m => m.Sheets != null))
            foreach (var set in m.Sheets.SheetSets)
            {
                if (!_sets.TryGetValue(set.Name, out var list)) _sets[set.Name] = list = new();
                list.Add((Short(m.Path), set));
            }
        foreach (var (name, list) in _sets.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            _set.Items.Add(new SetItem(name, list.Count, _known));
    }

    void UpdateSources()
    {
        var missing = _models.Where(m => m.Sheets == null).Select(m => Short(m.Path)).ToList();
        var stale = _models.Where(m => m.Sheets != null && m.Stale).Select(m => Short(m.Path)).ToList();
        var parts = new List<string>();
        if (_models.Count == 0) parts.Add("Add Revit models on the Export tab first.");
        else if (_known == 0) parts.Add("Sheet numbers can only be read by Revit, and none of these models has been read yet.");
        else parts.Add($"Sheets from {_known} of {_models.Count} model(s).");
        if (missing.Count > 0 && _known > 0) parts.Add("Not read yet: " + string.Join(", ", missing.Take(4)) + (missing.Count > 4 ? $" and {missing.Count - 4} more" : "") + ".");
        if (stale.Count > 0) parts.Add("Saved since last read: " + string.Join(", ", stale.Take(4)) + (stale.Count > 4 ? $" and {stale.Count - 4} more" : "") + ".");
        parts.Add("Lists also update on every PDF/DWG export.");
        _sources.Text = string.Join(" ", parts);

        var toRead = missing.Count + stale.Count;
        _read.Text = toRead > 0 ? $"Read sheets from {toRead} model(s)…" : "Read sheets again…";
        _read.Enabled = _models.Count > 0;
    }

    void RequestRead()
    {
        var targets = _models.Where(m => m.Sheets == null || m.Stale).Select(m => m.Path).ToList();
        if (targets.Count == 0) targets = _models.Select(m => m.Path).ToList();
        var msg = $"Open {targets.Count} model(s) in a background Revit to read their sheet lists?\n\n" +
                  "This takes about as long as opening each model in Revit. You can cancel it on the Export tab.";
        if (MessageBox.Show(this, msg, "Read sheets", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        ModelsToRead = targets;
        DialogResult = DialogResult.Retry;
    }

    static bool IsTicked(DataGridViewRow r) => r.Cells["Use"].Value is true;
    void Toggle(DataGridViewRow r) => r.Cells["Use"].Value = !IsTicked(r);

    void TickShown(bool tick)
    {
        foreach (DataGridViewRow r in _grid.Rows) if (r.Visible) r.Cells["Use"].Value = tick;
    }

    void ApplySearch()
    {
        var q = _search.Text.Trim();
        _grid.CurrentCell = null;
        foreach (DataGridViewRow r in _grid.Rows)
            r.Visible = q.Length == 0 ||
                        ((string)r.Cells["Number"].Value).Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        ((string)r.Cells["SheetName"].Value ?? "").Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    HashSet<string> SetMembers()
    {
        if (_set.SelectedItem is not SetItem item || !_sets.TryGetValue(item.Name, out var list)) return new(StringComparer.OrdinalIgnoreCase);
        return new HashSet<string>(list.SelectMany(l => l.Set.Items), StringComparer.OrdinalIgnoreCase);
    }

    Dictionary<int, bool> _savedTicks;

    void UpdateMode()
    {
        var sets = _useSet.Checked;
        _search.Enabled = _tickAll.Enabled = _untickAll.Enabled = !sets;
        _grid.Columns["Use"].ReadOnly = sets;
        _grid.DefaultCellStyle.ForeColor = sets ? Theme.Current.SubtleText : Theme.Current.Text;
        if (sets)
        {
            // show the set's sheets as ticks (read-only); remember the user's own ticks to restore
            _savedTicks ??= _grid.Rows.Cast<DataGridViewRow>().ToDictionary(r => r.Index, IsTicked);
            var members = SetMembers();
            _search.Text = "";
            foreach (DataGridViewRow r in _grid.Rows) r.Cells["Use"].Value = members.Contains((string)r.Cells["Number"].Value);
        }
        else if (_savedTicks != null)
        {
            foreach (DataGridViewRow r in _grid.Rows) r.Cells["Use"].Value = _savedTicks.GetValueOrDefault(r.Index);
            _savedTicks = null;
        }
        UpdateSummary();
    }

    void UpdateSummary()
    {
        if (_useSet.Checked)
        {
            if (_set.SelectedItem is not SetItem item) { _summary.Text = "No saved View/Sheet sets found in the models read so far."; return; }
            var members = SetMembers();
            var views = members.Count(m => m.StartsWith("View: "));
            _summary.Text = $"Set \"{item.Name}\": {members.Count - views} sheet(s)" + (views > 0 ? $" and {views} view(s)" : "") +
                            (item.InModels < _known ? $". Models without this set will fail PDF/DWG." : ".");
            return;
        }
        var ticked = _grid.Rows.Cast<DataGridViewRow>().Count(IsTicked);
        _summary.Text = _grid.Rows.Count == 0
            ? "No sheets listed yet. Use the Read button above, or OK to keep exporting all printable sheets."
            : ticked == _grid.Rows.Count ? $"All {ticked} sheet(s) ticked: every printable sheet will be exported."
            : $"{ticked} of {_grid.Rows.Count} sheet(s) ticked.";
    }

    void Accept()
    {
        if (_useSet.Checked)
        {
            if (_set.SelectedItem is not SetItem item) { MessageBox.Show(this, "There is no saved View/Sheet set to choose.", "RevitRequest"); return; }
            SheetSetName = item.Name;
            SheetsText = null;
        }
        else
        {
            var rows = _grid.Rows.Cast<DataGridViewRow>().ToList();
            var ticked = rows.Where(IsTicked).Select(r => (string)r.Cells["Number"].Value).ToList();
            if (rows.Count > 0 && ticked.Count == 0) { MessageBox.Show(this, "Tick at least one sheet.", "RevitRequest"); return; }
            SheetSetName = null;
            SheetsText = ticked.Count == rows.Count ? "" : string.Join(", ", ticked);
        }
        DialogResult = DialogResult.OK;
    }

    /// <summary>Same rule as the add-in: trailing * = starts with, otherwise exact (case-insensitive).</summary>
    static bool Match(string value, string pattern) =>
        pattern.EndsWith('*')
            ? value.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)
            : string.Equals(value, pattern, StringComparison.OrdinalIgnoreCase);
}
