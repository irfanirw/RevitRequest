using System.Data;
using RevitRequest.Core;
using RevitRequest.Shared;

namespace RevitRequest.Gui;

/// <summary>Filter an exported *.elements.json and save the result to Excel. No Revit needed.</summary>
public sealed class QueryPanel : UserControl
{
    const string AllCategories = "(all categories)";
    const int MaxGridRows = 10_000;
    static readonly string[] BasicColumns = ["Id", "Category", "Family", "Type", "Level"];

    readonly TextBox _path = new() { Dock = DockStyle.Fill, PlaceholderText = "…\\Model\\Model.elements.json (created by an Excel export)" };
    readonly ComboBox _category = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly TextBox _where = new()
    {
        Multiline = true, Height = 64, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true,
    };
    readonly TextBox _columns = new() { Dock = DockStyle.Fill, ReadOnly = true, Cursor = Cursors.Hand, PlaceholderText = "Default: all parameters (one category) or basic columns — click Choose… to tick the ones you want" };
    readonly Button _chooseColumns = new() { Text = "Choose…", AutoSize = true, MinimumSize = new Size(110, 0) };
    List<string> _selectedColumns = new();
    readonly Button _runQuery = new() { Text = "Run query", AutoSize = true, MinimumSize = new Size(110, 0) };
    readonly Button _save = new() { Text = "Save to Excel…", AutoSize = true, MinimumSize = new Size(110, 0), Enabled = false };
    readonly Label _count = new() { AutoSize = true, Padding = new Padding(8, 8, 0, 0) };
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        RowHeadersVisible = false,
    };

    ModelElements _set;
    string _loadedPath;
    List<ElementRow> _rows = new();

    public string FilePath => string.IsNullOrWhiteSpace(_path.Text) ? null : _path.Text.Trim();

    public QueryPanel()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var browse = new Button { Text = "Browse…", AutoSize = true, MinimumSize = new Size(110, 0) };
        browse.Click += (_, _) => Browse();
        Row(form, "Element list:", _path, browse);
        Row(form, "Category:", _category, null);
        var help = new Label
        {
            AutoSize = true, Margin = new Padding(3, 4, 3, 3),
            Text = "One condition per line, all must match:\n" +
                   "  Level=Level 1     Mark!=D01     Comments~demolish\n" +
                   "  Width>800     Area<10     Mark?  (has a value)\n" +
                   "Type parameters: Type: Fire Rating=60",
        };
        Theme.SetTone(help, Tone.Subtle);
        Row(form, "Where:", _where, help);
        Row(form, "Columns:", _columns, _chooseColumns);
        root.Controls.Add(form, 0, 0);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.AddRange([_runQuery, _save, _count]);
        root.Controls.Add(buttons, 0, 1);
        root.Controls.Add(_grid, 0, 2);
        Controls.Add(root);

        _path.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadFileAsync(); } };
        _path.Leave += async (_, _) => { if (_set == null || !SamePath(_loadedPath, FilePath)) await LoadFileAsync(); };
        _runQuery.Click += (_, _) => RunQuery();
        _chooseColumns.Click += (_, _) => ChooseColumns();
        _columns.Click += (_, _) => ChooseColumns();
        _columns.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Space) { e.SuppressKeyPress = true; ChooseColumns(); }
            else if (e.KeyCode is Keys.Delete or Keys.Back) { e.SuppressKeyPress = true; SetColumns(new()); }
        };
        _save.Click += async (_, _) => await Save();
        _category.SelectedIndexChanged += (_, _) => { if (_set != null) RunQuery(); };
    }

    public async void SetFile(string path, bool load = true)
    {
        _path.Text = path;
        if (load) await LoadFileAsync();
    }

    void Browse()
    {
        using var dlg = new OpenFileDialog { Title = "Open element list", Filter = "Element lists (*.elements.json)|*.elements.json|JSON (*.json)|*.json" };
        if (dlg.ShowDialog(this) == DialogResult.OK) SetFile(dlg.FileName);
    }

    async Task LoadFileAsync()
    {
        var path = FilePath;
        if (path == null || !File.Exists(path)) return;
        try
        {
            UseWaitCursor = true;
            _count.Text = "Loading…";
            var set = await Task.Run(() => Json.Read<ModelElements>(path));
            _set = set;
            _loadedPath = path;
            _category.Items.Clear();
            _category.Items.Add(AllCategories);
            foreach (var c in set.Elements.Select(e => e.Category).Distinct().OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
                _category.Items.Add(c);
            _category.SelectedIndex = 0; // triggers RunQuery
        }
        catch (Exception ex)
        {
            _count.Text = "";
            MessageBox.Show(this, $"Could not read {path}:\n{ex.Message}", "RevitRequest", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    void RunQuery()
    {
        if (_set == null) { MessageBox.Show(this, "Choose an element list first (run an export with 'Excel element list' ticked).", "RevitRequest"); return; }
        try
        {
            var cats = _category.SelectedItem is string c && c != AllCategories ? new List<string> { c } : new List<string>();
            var where = _where.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            _rows = ElementQuery.Filter(_set.Elements, cats, where);
            ShowRows(_rows, Columns(cats.Count == 1));
            _save.Enabled = _rows.Count > 0;
            _count.Text = $"{_rows.Count:N0} element(s)" + (_rows.Count > MaxGridRows ? $" — showing first {MaxGridRows:N0}; Save to Excel for all" : "");
        }
        catch (UsageException ex) { MessageBox.Show(this, ex.Message, "RevitRequest", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    List<string> UserColumns() => _selectedColumns.ToList();

    void SetColumns(List<string> columns)
    {
        _selectedColumns = columns;
        _columns.Text = string.Join(", ", columns);
        if (_set != null) RunQuery();
    }

    void ChooseColumns()
    {
        if (_set == null) { MessageBox.Show(this, "Choose an element list first, so the parameters can be listed.", "RevitRequest"); return; }
        var category = _category.SelectedItem as string;
        var elements = category == null || category == AllCategories
            ? _set.Elements
            : _set.Elements.Where(e => string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();

        var filled = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in elements)
            foreach (var kv in e.Parameters)
                filled[kv.Key] = filled.GetValueOrDefault(kv.Key) + (string.IsNullOrWhiteSpace(kv.Value) ? 0 : 1);
        var basic = BasicColumns.Skip(1).Select(b => new ColumnPicker.Choice(b,
            elements.Count(e => !string.IsNullOrWhiteSpace(ElementQuery.Field(e, b))), elements.Count, true));
        var parameters = filled
            .Where(kv => !BasicColumns.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key.StartsWith("Type: ") ? 1 : 0).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new ColumnPicker.Choice(kv.Key, kv.Value, elements.Count, true));

        using var dlg = new ColumnPicker(basic.Concat(parameters), _selectedColumns, elements.Count, category ?? AllCategories);
        if (dlg.ShowDialog(this) == DialogResult.OK) SetColumns(dlg.Selected);
    }

    List<string> Columns(bool singleCategory)
    {
        var user = UserColumns();
        if (user.Count > 0) return new[] { "Id" }.Concat(user.Where(u => !u.Equals("Id", StringComparison.OrdinalIgnoreCase))).ToList();
        if (!singleCategory) return BasicColumns.ToList();
        return BasicColumns.Concat(_rows.SelectMany(r => r.Parameters.Keys).Distinct()
            .OrderBy(k => k.StartsWith("Type: ") ? 1 : 0).ThenBy(k => k, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    void ShowRows(List<ElementRow> rows, List<string> columns)
    {
        var table = new DataTable();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cols = columns.Where(used.Add).ToList();
        foreach (var c in cols) table.Columns.Add(c, c == "Id" ? typeof(long) : typeof(string));
        table.BeginLoadData();
        foreach (var r in rows.Take(MaxGridRows))
            table.Rows.Add(cols.Select(c => c == "Id" ? (object)r.Id : ElementQuery.Field(r, c) ?? "").ToArray());
        table.EndLoadData();
        _grid.DataSource = table;
        foreach (DataGridViewColumn col in _grid.Columns) col.Width = Math.Clamp(col.HeaderText.Length * 8 + 30, 70, 220);
    }

    async Task Save()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "Excel workbook (*.xlsx)|*.xlsx", DefaultExt = "xlsx",
            FileName = Path.GetFileNameWithoutExtension(_set.SourceFile ?? "query") + "-query.xlsx",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var rows = _rows;
        var cols = UserColumns();
        try
        {
            UseWaitCursor = true;
            await Task.Run(() => XlsxWriter.Write(dlg.FileName, rows, _set.SourceFile, cols));
            _count.Text = $"Saved {rows.Count:N0} element(s) to {dlg.FileName}";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "RevitRequest", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { UseWaitCursor = false; }
    }

    static void Row(TableLayoutPanel t, string label, Control c, Control extra)
    {
        var row = t.RowCount++;
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(3, 7, 3, 3) }, 0, row);
        t.Controls.Add(c, 1, row);
        if (extra != null) t.Controls.Add(extra, 2, row);
    }

    static bool SamePath(string a, string b) =>
        a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
