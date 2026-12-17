using System.Diagnostics;
using RevitRequest.Core;
using RevitRequest.Shared;

namespace RevitRequest.Gui;

public sealed class MainForm : Form, IRunHost
{
    static readonly string[] IfcVersions =
        ["(Revit default)", "IFC2x3CV2", "IFC2x3", "IFC4", "IFC4RV", "IFC4DTV", "IFC4x3", "IFC2x3BFM", "IFC2x3FM", "IFCCOBIE", "IFC2x2"];

    // 1. Files
    readonly ListView _files = new()
    {
        View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, AllowDrop = true,
        HideSelection = false, GridLines = true, ShowItemToolTips = true,
    };

    // 2. What to export
    readonly CheckBox _ifc = MakeCheck("IFC");
    readonly CheckBox _nwc = MakeCheck("Navisworks (NWC)");
    readonly CheckBox _pdf = MakeCheck("PDF (sheets)");
    readonly CheckBox _dwg = MakeCheck("DWG (sheets)");
    readonly CheckBox _xlsx = MakeCheck("Excel element list");

    // Options
    readonly TextBox _sheets = MakeText("All printable sheets — Choose… to tick sheets, or type e.g. A1*, A201");
    readonly Button _chooseSheets = new() { Text = "Choose…", AutoSize = true, Margin = new Padding(3, 0, 0, 0) };
    readonly ToolTip _tips = new();
    readonly TextBox _viewSet = MakeText("Optional saved View/Sheet Set name");
    readonly TextBox _view3d = MakeText("Whole model — or a 3D view name");
    readonly ComboBox _ifcVersion = MakeCombo(IfcVersions);
    readonly TextBox _dwgSetup = MakeText("Revit default — or saved setup name");
    readonly TextBox _categories = MakeText("All model categories — or e.g. Doors, Walls");
    readonly ComboBox _revitVersion = MakeCombo();
    readonly NumericUpDown _timeout = new() { Minimum = 5, Maximum = 1440, Value = 120, Width = 80 };
    readonly CheckBox _pdfCombine = MakeCheck("Combine PDFs into one file");
    readonly CheckBox _typeParams = MakeCheck("Include type parameters in Excel");
    readonly CheckBox _keepOpen = MakeCheck("Keep Revit open after run (troubleshooting)");

    // 3. Output + run
    readonly TextBox _outDir = new() { Dock = DockStyle.Fill };
    readonly Button _run = new() { Text = "▶  Run export", AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
    readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    readonly Button _openOut = new() { Text = "Open output folder", AutoSize = true };
    readonly ProgressBar _progress = new() { Style = ProgressBarStyle.Marquee, Width = 180, Visible = false, MarqueeAnimationSpeed = 30 };
    readonly Label _status = new() { AutoSize = true, Padding = new Padding(8, 8, 0, 0) };
    readonly TextBox _log = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9f),
    };

    readonly QueryPanel _query = new() { Dock = DockStyle.Fill };
    readonly RevCodePanel _revCode;
    Panel _exportPage;
    bool _busy;
    readonly ThemeToggle _themeToggle = new();
    readonly FlatTabs _tabs = new() { Dock = DockStyle.Fill };
    readonly Dictionary<int, string> _installed = SafeInstalled();
    readonly GuiSettings _settings = GuiSettings.Load();
    CancellationTokenSource _cts;

    public MainForm()
    {
        Text = "RevitRequest — batch export from Revit models";
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1100, 860);
        MinimumSize = new Size(900, 700);

        _exportPage = _tabs.AddPage("Export", BuildExportLayout());
        _tabs.AddPage("Query elements", _query);
        _revCode = new RevCodePanel(this) { Dock = DockStyle.Fill };
        _tabs.AddPage("RevCode (C#)", _revCode);

        var statusStrip = new StatusStrip { SizingGrip = false };
        statusStrip.Items.Add(new ToolStripStatusLabel(_installed.Count == 0
            ? "No Revit 2022+ found in Program Files\\Autodesk — exporting needs an installed, licensed Revit. Querying still works."
            : "Installed Revit: " + string.Join(", ", _installed.Keys)) { Spring = true, TextAlign = ContentAlignment.MiddleLeft });
        _themeToggle.ModeRequested += SetTheme;
        _tabs.SetHeaderRight(_themeToggle);

        Controls.Add(_tabs);
        Controls.Add(statusStrip);

        WireEvents();
        ApplySettings();
        UpdateEnabled();

        Theme.Changed += () => { if (!IsDisposed) Theme.Apply(this); };
        HandleCreated += (_, _) => Theme.Apply(this); // also sets the dark title bar, which needs a window handle
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemThemeMaybeChanged;
        Disposed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemThemeMaybeChanged;
        SetTheme(_settings.Theme);
    }

    void SetTheme(ThemeMode mode)
    {
        _settings.Theme = mode;
        Theme.Set(mode);
    }

    void OnSystemThemeMaybeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (Theme.Mode == ThemeMode.System && e.Category == Microsoft.Win32.UserPreferenceCategory.General)
            BeginInvoke(() => SetTheme(ThemeMode.System));
    }

    // ---------------------------------------------------------------- layout

    Control BuildExportLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 60));

        // 1. Files
        _files.Columns.Add("File", 260);
        _files.Columns.Add("Saved in", 70);
        _files.Columns.Add("Opens with", 80);
        _files.Columns.Add("Workshared", 80);
        _files.Columns.Add("Folder", 330);
        _files.Columns.Add("Result", 160);

        var fileButtons = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        fileButtons.Controls.AddRange([
            MakeButton("Add files…", (_, _) => AddFiles()),
            MakeButton("Add folder…", (_, _) => AddFolder()),
            MakeButton("Remove", (_, _) => RemoveSelected()),
            MakeButton("Clear", (_, _) => _files.Items.Clear()),
        ]);
        var filesGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        filesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filesGrid.Controls.Add(_files, 0, 0);
        filesGrid.Controls.Add(fileButtons, 1, 0);
        root.Controls.Add(Group("1. Revit models — add files, a folder, or drag && drop them here", filesGrid, fill: true), 0, 0);

        // 2. Export choices + options
        var checks = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        checks.Controls.AddRange([_ifc, _nwc, _pdf, _dwg, _xlsx]);

        var opts = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Fill };
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var sheetsCell = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        sheetsCell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sheetsCell.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sheetsCell.Controls.Add(_sheets, 0, 0);
        sheetsCell.Controls.Add(_chooseSheets, 1, 0);
        AddRow(opts, "Sheets (PDF/DWG):", sheetsCell, "View/Sheet set:", _viewSet);
        AddRow(opts, "3D view (NWC/IFC):", _view3d, "IFC version:", _ifcVersion);
        AddRow(opts, "DWG export setup:", _dwgSetup, "Categories (Excel):", _categories);
        var timeoutRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        timeoutRow.Controls.AddRange([_timeout, new Label { Text = "minutes per Revit session", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }]);
        AddRow(opts, "Revit version:", _revitVersion, "Timeout:", timeoutRow);
        var flags = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0) };
        flags.Controls.AddRange([_pdfCombine, _typeParams, _keepOpen]);
        opts.Controls.Add(flags, 0, opts.RowCount);
        opts.SetColumnSpan(flags, 4);
        opts.RowCount++;

        var middle = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        middle.Controls.Add(Group("2. Export", checks), 0, 0);
        middle.Controls.Add(Group("Options", opts), 1, 0);
        root.Controls.Add(middle, 0, 1);

        // 3. Output folder
        var outRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
        outRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outRow.Controls.Add(_outDir, 0, 0);
        outRow.Controls.Add(MakeButton("Browse…", (_, _) => BrowseOutput()), 1, 0);
        outRow.Controls.Add(_openOut, 2, 0);
        root.Controls.Add(Group("3. Output folder", outRow), 0, 2);

        // Run
        var runRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 4, 0, 4) };
        _run.Font = new Font(Font, FontStyle.Bold);
        _run.Tag = "primary";
        runRow.Controls.AddRange([_run, _cancel, _progress, _status]);
        root.Controls.Add(runRow, 0, 3);

        root.Controls.Add(Group("Log", _log, fill: true), 0, 4);
        return root;
    }

    // ---------------------------------------------------------------- behaviour

    void WireEvents()
    {
        foreach (var c in new[] { _ifc, _nwc, _pdf, _dwg, _xlsx }) c.CheckedChanged += (_, _) => UpdateEnabled();
        _files.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _files.DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths); };
        _files.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _run.Click += async (_, _) => await RunExport();
        _cancel.Click += (_, _) => { _cts?.Cancel(); _status.Text = "Cancelling — stopping Revit…"; };
        _openOut.Click += (_, _) => OpenFolder(_outDir.Text);
        _chooseSheets.Click += async (_, _) => await ChooseSheets();
        _viewSet.TextChanged += (_, _) => UpdateEnabled();
        FormClosing += OnFormClosing;
    }

    void UpdateEnabled()
    {
        var sheets = _pdf.Checked || _dwg.Checked;
        var usingSet = !string.IsNullOrWhiteSpace(_viewSet.Text);
        _sheets.Enabled = sheets && !usingSet;
        _chooseSheets.Enabled = _viewSet.Enabled = sheets;
        _tips.SetToolTip(_sheets, usingSet
            ? "Not used: the View/Sheet set on the right decides which sheets are exported. Clear it to use this."
            : "Sheet numbers, comma separated. A trailing * means \"starts with\" (A1* = A101, A102…). Empty = all printable sheets.");
        _pdfCombine.Enabled = _pdf.Checked;
        _dwgSetup.Enabled = _dwg.Checked;
        _view3d.Enabled = _nwc.Checked || _ifc.Checked;
        _ifcVersion.Enabled = _ifc.Checked;
        _categories.Enabled = _typeParams.Enabled = _xlsx.Checked;
    }

    void AddFiles()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Select Revit models", Multiselect = true,
            Filter = "Revit projects (*.rvt)|*.rvt|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddPaths(dlg.FileNames);
    }

    void AddFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Add every .rvt in this folder (and subfolders). Backups like *.0001.rvt are skipped.", UseDescriptionForTitle = true };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddPaths([dlg.SelectedPath]);
    }

    void AddPaths(IEnumerable<string> paths)
    {
        List<string> files;
        try { files = ExportService.ExpandFiles(paths, "*.rvt"); }
        catch (Exception ex) { Warn(ex.Message); return; }

        var existing = new HashSet<string>(FilePaths(), StringComparer.OrdinalIgnoreCase);
        _files.BeginUpdate();
        foreach (var f in files.Where(f => f.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase) && !ExportService.IsBackup(f) && existing.Add(f)))
            _files.Items.Add(FileItem(f));
        _files.EndUpdate();
    }

    ListViewItem FileItem(string path)
    {
        string saved = "?", opens = "?", ws = "?";
        var problem = false;
        try
        {
            var info = RvtInfo.Read(path);
            saved = info.Version?.ToString() ?? "?";
            ws = info.Workshared is null ? "?" : info.Workshared.Value ? "Yes (detached)" : "No";
            var pick = RevitLauncher.PickVersion(info.Version, _installed);
            opens = pick?.ToString() ?? (_installed.Count == 0 ? "—" : "none");
            problem = _installed.Count > 0 && pick is null;
        }
        catch (Exception ex) { saved = "unreadable"; problem = true; Log($"{path}: {ex.Message}"); }

        var item = new ListViewItem([Path.GetFileName(path), saved, opens, ws, Path.GetDirectoryName(path), ""]) { Tag = path };
        if (problem)
        {
            Theme.SetTone(item, Tone.Error);
            item.ToolTipText = "No installed Revit can open this file (needs the same or a newer version).";
        }
        return item;
    }

    void RemoveSelected()
    {
        foreach (ListViewItem i in _files.SelectedItems) _files.Items.Remove(i);
    }

    void BrowseOutput()
    {
        using var dlg = new FolderBrowserDialog { Description = "Choose the output folder", UseDescriptionForTitle = true, SelectedPath = _outDir.Text };
        if (dlg.ShowDialog(this) == DialogResult.OK) _outDir.Text = dlg.SelectedPath;
    }

    List<string> FilePaths() => _files.Items.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();

    ExportRequest BuildRequest() => new()
    {
        Files = FilePaths(),
        OutputDirectory = _outDir.Text.Trim(),
        RevitVersion = _revitVersion.SelectedItem is int v ? v : null,
        Timeout = TimeSpan.FromMinutes((double)_timeout.Value),
        Options = new ExportJob
        {
            Ifc = _ifc.Checked,
            Nwc = _nwc.Checked,
            Pdf = _pdf.Checked,
            Dwg = _dwg.Checked,
            Elements = _xlsx.Checked,
            Sheets = SplitList(_sheets.Text),
            ViewSetName = NullIfEmpty(_viewSet.Text),
            View3DName = NullIfEmpty(_view3d.Text),
            IfcVersion = _ifcVersion.SelectedIndex > 0 ? (string)_ifcVersion.SelectedItem : null,
            DwgSetupName = NullIfEmpty(_dwgSetup.Text),
            PdfCombine = _pdfCombine.Checked,
            Categories = SplitList(_categories.Text),
            IncludeTypeParameters = _typeParams.Checked,
            ExitRevitWhenDone = !_keepOpen.Checked,
        },
    };

    async Task RunExport()
    {
        if (_files.Items.Count == 0) { Warn("Add at least one .rvt file first."); return; }
        if (!(_ifc.Checked || _nwc.Checked || _pdf.Checked || _dwg.Checked || _xlsx.Checked)) { Warn("Tick at least one export type."); return; }
        if (string.IsNullOrWhiteSpace(_outDir.Text)) { Warn("Choose an output folder."); return; }
        if (_installed.Count == 0) { Warn("No Revit 2022+ is installed on this PC, so nothing can be exported."); return; }

        if (!TryBeginRun(_exportPage)) return;
        var req = BuildRequest();
        foreach (ListViewItem i in _files.Items) { i.SubItems[5].Text = "Waiting…"; Theme.SetTone(i.SubItems[5], Tone.Subtle); i.UseItemStyleForSubItems = false; }
        _log.Clear();
        SetRunning(true);
        _cts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        try
        {
            var summary = await Task.Run(() => ExportService.Run(req, Log, _cts.Token));
            ShowResults(summary);
            var json = summary.Files.Select(f => f.ElementsJson).FirstOrDefault(j => j != null && File.Exists(j));
            if (json != null) _query.SetFile(json);

            var msg = summary.Success
                ? $"Finished in {sw.Elapsed:h\\:mm\\:ss}. All exports succeeded."
                : $"Finished in {sw.Elapsed:h\\:mm\\:ss} with problems. See the Result column and the log.";
            _status.Text = msg;
            if (!_cts.IsCancellationRequested &&
                MessageBox.Show(this, msg + "\n\nOpen the output folder?", "RevitRequest", MessageBoxButtons.YesNo,
                    summary.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning) == DialogResult.Yes)
                OpenFolder(summary.OutputDirectory);
        }
        catch (OperationCanceledException) { _status.Text = "Cancelled."; }
        catch (UsageException ex) { Warn(ex.Message); _status.Text = ""; }
        catch (Exception ex)
        {
            Log("ERROR: " + ex);
            _status.Text = "Failed: " + ex.Message;
            MessageBox.Show(this, ex.Message, "RevitRequest", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetRunning(false);
            EndRun();
            _cts.Dispose();
            _cts = null;
        }
    }

    /// <summary>Sheet picker; loops when the user asks to read sheet lists from the models first.</summary>
    async Task ChooseSheets()
    {
        if (_files.Items.Count == 0) { Warn("Add Revit models first: the sheet list comes from them."); return; }
        while (true)
        {
            var entries = FilePaths().Select(f =>
            {
                var list = SheetCache.Load(f, out var stale);
                return new SheetPicker.ModelEntry(f, list, stale);
            }).ToList();
            using var dlg = new SheetPicker(entries, SplitList(_sheets.Text), _viewSet.Text.Trim());
            var answer = dlg.ShowDialog(this);
            if (answer == DialogResult.OK)
            {
                if (dlg.SheetSetName != null) _viewSet.Text = dlg.SheetSetName;
                else { _viewSet.Text = ""; _sheets.Text = dlg.SheetsText; }
                return;
            }
            if (answer != DialogResult.Retry || !await ReadSheets(dlg.ModelsToRead)) return;
        }
    }

    /// <summary>Opens models in a background Revit just to read their sheets. True when it ran to the end.</summary>
    async Task<bool> ReadSheets(List<string> models)
    {
        if (_installed.Count == 0) { Warn("No Revit 2022+ is installed on this PC, so sheet lists can't be read."); return false; }
        if (!TryBeginRun(_exportPage)) return false;
        SetRunning(true);
        _status.Text = $"Reading sheet lists from {models.Count} model(s) in a background Revit…";
        Log($"--- Reading sheet lists ({models.Count} model(s)) ---");
        _cts = new CancellationTokenSource();
        try
        {
            var summary = await Task.Run(() => ExportService.ReadSheets(models, ForcedRevitVersion, Timeout, KeepRevitOpen, Log, _cts.Token));
            var failed = models.Count(m => SheetCache.Load(m, out var stale) == null || stale);
            _status.Text = failed == 0 ? "Sheet lists read." : $"Sheet lists read; {failed} model(s) could not be read (see the log).";
            return !_cts.IsCancellationRequested;
        }
        catch (OperationCanceledException) { _status.Text = "Cancelled."; return false; }
        catch (Exception ex)
        {
            Log("ERROR: " + ex);
            _status.Text = "Failed: " + ex.Message;
            Warn(ex.Message);
            return false;
        }
        finally
        {
            SetRunning(false);
            EndRun();
            _cts.Dispose();
            _cts = null;
        }
    }

    public void ShowResults(ExportSummary summary)
    {
        var byFile = summary.Files.ToDictionary(f => f.File, StringComparer.OrdinalIgnoreCase);
        foreach (ListViewItem i in _files.Items)
        {
            var cell = i.SubItems[5];
            i.UseItemStyleForSubItems = false;
            if (!byFile.TryGetValue((string)i.Tag, out var fr)) { cell.Text = "Skipped / not run"; Theme.SetTone(cell, Tone.Error); }
            else if (!fr.Opened) { cell.Text = "Could not open"; Theme.SetTone(cell, Tone.Error); }
            else if (fr.Errors.Count > 0) { cell.Text = $"{fr.Outputs.Count} ok, {fr.Errors.Count} failed"; Theme.SetTone(cell, Tone.Warning); }
            else { cell.Text = $"OK ({fr.Outputs.Count} files)"; Theme.SetTone(cell, Tone.Success); }
        }
    }

    void SetRunning(bool running)
    {
        _run.Enabled = !running;
        _cancel.Enabled = running;
        _progress.Visible = running;
        _files.Enabled = !running;
        if (running) _chooseSheets.Enabled = false; else UpdateEnabled();
        if (running) _status.Text = "Running — Revit is working in the background. This can take a while for big models.";
    }

    void Log(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Log(line)); return; }
        _log.AppendText(line + Environment.NewLine);
    }

    // ---------------------------------------------------------------- IRunHost (shared with the RevCode tab)

    public List<string> ModelFiles => FilePaths();
    public string OutputDirectory => string.IsNullOrWhiteSpace(_outDir.Text) ? _settings.OutputDirectory : _outDir.Text.Trim();
    public Dictionary<int, string> InstalledRevits => _installed;
    public int? ForcedRevitVersion => _revitVersion.SelectedItem is int v ? v : null;
    public TimeSpan Timeout => TimeSpan.FromMinutes((double)_timeout.Value);
    public bool KeepRevitOpen => _keepOpen.Checked;

    public bool TryBeginRun(Control owner)
    {
        if (_busy) { Warn("Something is already running. Wait for it to finish or cancel it."); return false; }
        _busy = true;
        // Lock every tab except the one running, so the model list and options can't change mid-run.
        for (var i = 0; i < _tabs.Pages.Count; i++)
            if (!_tabs.Pages[i].Contains(owner) && _tabs.Pages[i] != owner) _tabs.SetPageEnabled(i, false);
        return true;
    }

    public void EndRun()
    {
        _busy = false;
        for (var i = 0; i < _tabs.Pages.Count; i++) _tabs.SetPageEnabled(i, true);
    }

    void IRunHost.OpenFolder(string path) => OpenFolder(path);

    void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (_busy)
        {
            if (MessageBox.Show(this, "An export is running. Stop it and close Revit?", "RevitRequest",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; return; }
            _cts?.Cancel();
            _revCode.CancelRun();
        }
        SaveSettings();
    }

    // ---------------------------------------------------------------- settings

    void ApplySettings()
    {
        var s = _settings;
        _revitVersion.Items.Add("Auto (match each file)");
        foreach (var v in _installed.Keys.OrderBy(v => v)) _revitVersion.Items.Add(v);
        _revitVersion.SelectedIndex = Math.Max(0, _revitVersion.Items.IndexOf(s.RevitVersion));
        _ifcVersion.SelectedIndex = Math.Max(0, Array.IndexOf(IfcVersions, s.IfcVersion));

        _ifc.Checked = s.Ifc; _nwc.Checked = s.Nwc; _pdf.Checked = s.Pdf; _dwg.Checked = s.Dwg; _xlsx.Checked = s.Xlsx;
        _sheets.Text = s.Sheets ?? ""; _viewSet.Text = s.ViewSet ?? ""; _view3d.Text = s.View3D ?? "";
        _dwgSetup.Text = s.DwgSetup ?? ""; _categories.Text = s.Categories ?? "";
        _pdfCombine.Checked = s.PdfCombine; _typeParams.Checked = s.TypeParams; _keepOpen.Checked = s.KeepRevitOpen;
        _timeout.Value = Math.Clamp(s.TimeoutMinutes <= 0 ? 120 : s.TimeoutMinutes, (int)_timeout.Minimum, (int)_timeout.Maximum);
        _outDir.Text = s.OutputDirectory ?? "";
        if (s.Files is { Count: > 0 }) AddPaths(s.Files.Where(File.Exists));
        if (!string.IsNullOrEmpty(s.ElementsJson) && File.Exists(s.ElementsJson)) _query.SetFile(s.ElementsJson, load: false);
        _revCode.Code = s.RevCodeScript;
        _revCode.ScriptFile = s.RevCodeFile;
        _revCode.SaveCopy = s.RevCodeSaveCopy;
        _revCode.EnsureStarterScript();
    }

    void SaveSettings()
    {
        var s = _settings;
        s.Files = FilePaths();
        s.OutputDirectory = _outDir.Text;
        s.Ifc = _ifc.Checked; s.Nwc = _nwc.Checked; s.Pdf = _pdf.Checked; s.Dwg = _dwg.Checked; s.Xlsx = _xlsx.Checked;
        s.Sheets = _sheets.Text; s.ViewSet = _viewSet.Text; s.View3D = _view3d.Text;
        s.IfcVersion = _ifcVersion.SelectedIndex > 0 ? (string)_ifcVersion.SelectedItem : null;
        s.DwgSetup = _dwgSetup.Text; s.Categories = _categories.Text;
        s.PdfCombine = _pdfCombine.Checked; s.TypeParams = _typeParams.Checked; s.KeepRevitOpen = _keepOpen.Checked;
        s.RevitVersion = _revitVersion.SelectedItem is int v ? v : 0;
        s.TimeoutMinutes = (int)_timeout.Value;
        s.ElementsJson = _query.FilePath;
        s.RevCodeScript = _revCode.Code;
        s.RevCodeFile = _revCode.ScriptFile;
        s.RevCodeSaveCopy = _revCode.SaveCopy;
        s.Save();
    }

    // ---------------------------------------------------------------- helpers

    static Dictionary<int, string> SafeInstalled()
    {
        try { return RevitLauncher.InstalledRevits(); } catch { return new Dictionary<int, string>(); }
    }

    static CheckBox MakeCheck(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 3, 12, 3) };
    static TextBox MakeText(string placeholder) => new() { PlaceholderText = placeholder, Dock = DockStyle.Fill, MinimumSize = new Size(160, 0) };
    static ComboBox MakeCombo(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        c.Items.AddRange(items);
        return c;
    }
    static Button MakeButton(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(110, 0) };
        b.Click += click;
        return b;
    }

    static GroupBox Group(string title, Control content, bool fill = false)
    {
        var g = new ThemedGroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        if (!fill) { g.AutoSize = true; g.AutoSizeMode = AutoSizeMode.GrowAndShrink; }
        content.Dock = DockStyle.Fill;
        g.Controls.Add(content);
        return g;
    }

    static void AddRow(TableLayoutPanel t, string label1, Control c1, string label2, Control c2)
    {
        var row = t.RowCount++;
        t.Controls.Add(MakeLabel(label1), 0, row);
        t.Controls.Add(c1, 1, row);
        t.Controls.Add(MakeLabel(label2), 2, row);
        t.Controls.Add(c2, 3, row);
    }

    static Label MakeLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

    static List<string> SplitList(string s) =>
        s.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    void Warn(string msg) => MessageBox.Show(this, msg, "RevitRequest", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    static void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetFullPath(path)}\"") { UseShellExecute = true });
    }
}
