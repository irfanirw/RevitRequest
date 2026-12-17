using System.Diagnostics;
using RevitRequest.Core;
using RevitRequest.Shared;

namespace RevitRequest.Gui;

/// <summary>RevCode tab: write C# against the Revit API and run it on every model in the Export list.</summary>
public sealed class RevCodePanel : UserControl
{
    readonly IRunHost _host;

    readonly ComboBox _template = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly ComboBox _compileFor = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly Button _open = Btn("Open…");
    readonly Button _saveAs = Btn("Save as…");
    readonly Button _check = Btn("✓ Check (F6)");
    readonly Button _run = new() { Text = "▶  Run on models (F5)", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
    readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    readonly CheckBox _saveCopy = new() { Text = "Save modified models as copies (<model>_RevCode.rvt)", AutoSize = true, Padding = new Padding(8, 4, 0, 0) };
    readonly Label _target = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(8, 7, 0, 0) };

    readonly TextBox _editor = new()
    {
        Multiline = true, AcceptsReturn = true, AcceptsTab = true, WordWrap = false, ScrollBars = ScrollBars.Both,
        Dock = DockStyle.Fill, Font = new Font("Consolas", 10.5f), MaxLength = 0, HideSelection = false,
    };
    readonly Label _caret = new() { AutoSize = true, Dock = DockStyle.Right, Padding = new Padding(0, 3, 6, 3), ForeColor = SystemColors.GrayText };
    readonly Label _fileLabel = new() { AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(4, 3, 0, 3), ForeColor = SystemColors.GrayText };

    readonly ListView _problems = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, GridLines = true, HideSelection = false };
    readonly TextBox _output = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9f), BackColor = SystemColors.Window,
    };
    readonly TabControl _bottom = new() { Dock = DockStyle.Fill };
    readonly Label _status = new() { AutoSize = true, Padding = new Padding(8, 8, 0, 0) };

    string _filePath;
    bool _dirty;
    CancellationTokenSource _cts;

    public RevCodePanel(IRunHost host)
    {
        _host = host;
        BuildLayout();

        foreach (var (name, _) in RevCodeTemplates.All) _template.Items.Add(name);
        foreach (var v in host.InstalledRevits.Keys.OrderByDescending(v => v)) _compileFor.Items.Add(v);
        if (_compileFor.Items.Count > 0) _compileFor.SelectedIndex = 0;
        if (host.InstalledRevits.Count == 0)
        {
            _check.Enabled = _run.Enabled = false;
            _status.Text = "No Revit installed: scripts can be written and saved, but checking and running need Revit's API.";
        }

        _template.SelectedIndexChanged += (_, _) => LoadTemplate();
        _open.Click += (_, _) => OpenScript();
        _saveAs.Click += (_, _) => SaveScriptAs();
        _check.Click += async (_, _) => await CheckAsync();
        _run.Click += async (_, _) => await RunAsync();
        _cancel.Click += (_, _) => { _cts?.Cancel(); _status.Text = "Cancelling — stopping Revit…"; };
        _editor.TextChanged += (_, _) => { _dirty = true; UpdateCaret(); };
        _editor.KeyDown += EditorKeyDown;
        _editor.KeyUp += (_, _) => UpdateCaret();
        _editor.MouseUp += (_, _) => UpdateCaret();
        _problems.DoubleClick += (_, _) => { if (_problems.SelectedItems.Count > 0 && _problems.SelectedItems[0].Tag is RevCodeDiagnostic d) GoTo(d.Line, d.Column); };
        VisibleChanged += (_, _) => UpdateTarget();
    }

    public void CancelRun() => _cts?.Cancel();

    // ---------------------------------------------------------------- state for settings

    public string Code
    {
        get => _editor.Text;
        set { _editor.Text = (value ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"); _dirty = false; UpdateCaret(); }
    }
    public bool SaveCopy { get => _saveCopy.Checked; set => _saveCopy.Checked = value; }
    public string ScriptFile { get => _filePath; set { _filePath = File.Exists(value) ? value : null; _fileLabel.Text = _filePath ?? "(unsaved script)"; } }

    public void EnsureStarterScript()
    {
        if (string.IsNullOrWhiteSpace(_editor.Text)) { Code = RevCodeTemplates.All[0].Code; ScriptFile = null; }
    }

    // ---------------------------------------------------------------- layout

    void BuildLayout()
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        bar.Controls.AddRange([
            Lbl("Template:"), _template, _open, _saveAs, Sep(),
            Lbl("Compile for Revit:"), _compileFor, _check, _run, _cancel,
        ]);
        _run.Font = new Font(Font, FontStyle.Bold);

        var bar2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        bar2.Controls.AddRange([_saveCopy, _target, _status]);

        var editorHeader = new Panel { Dock = DockStyle.Bottom, Height = 22 };
        editorHeader.Controls.Add(_fileLabel);
        editorHeader.Controls.Add(_caret);
        var editorPanel = new Panel { Dock = DockStyle.Fill };
        editorPanel.Controls.Add(_editor);
        editorPanel.Controls.Add(editorHeader);

        _problems.Columns.Add("", 70);
        _problems.Columns.Add("Line", 50);
        _problems.Columns.Add("Col", 45);
        _problems.Columns.Add("Code", 70);
        _problems.Columns.Add("Message", 800);
        var problemsPage = new TabPage("Problems");
        problemsPage.Controls.Add(_problems);
        var outputPage = new TabPage("Output");
        outputPage.Controls.Add(_output);
        _bottom.TabPages.AddRange([problemsPage, outputPage]);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
        split.Panel1.Controls.Add(editorPanel);
        split.Panel2.Controls.Add(_bottom);
        HandleCreated += (_, _) => { try { split.SplitterDistance = Math.Max(200, (int)(split.Height * 0.62)); } catch { } };

        Controls.Add(split);
        Controls.Add(bar2);
        Controls.Add(bar);
    }

    // ---------------------------------------------------------------- editor helpers

    void EditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F5) { e.SuppressKeyPress = true; _ = RunAsync(); return; }
        if (e.KeyCode == Keys.F6) { e.SuppressKeyPress = true; _ = CheckAsync(); return; }
        if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; _editor.SelectAll(); return; }
        if (e.Control && e.KeyCode == Keys.S) { e.SuppressKeyPress = true; SaveScript(); return; }
        if (e.KeyCode == Keys.Tab && !e.Shift && _editor.SelectionLength == 0)
        {
            e.SuppressKeyPress = true;
            _editor.SelectedText = "    ";
            return;
        }
        if (e.KeyCode == Keys.Enter)
        {
            // Keep the current line's indentation, one level deeper after '{'.
            e.SuppressKeyPress = true;
            var line = _editor.GetLineFromCharIndex(_editor.SelectionStart);
            var text = line < _editor.Lines.Length ? _editor.Lines[line] : "";
            var col = _editor.SelectionStart - _editor.GetFirstCharIndexFromLine(line);
            var before = text[..Math.Min(col, text.Length)];
            var indent = new string(before.TakeWhile(char.IsWhiteSpace).ToArray());
            if (before.TrimEnd().EndsWith("{")) indent += "    ";
            _editor.SelectedText = Environment.NewLine + indent;
        }
    }

    void UpdateCaret()
    {
        var i = _editor.SelectionStart;
        var line = _editor.GetLineFromCharIndex(i);
        var col = i - _editor.GetFirstCharIndexFromLine(line) + 1;
        _caret.Text = $"Ln {line + 1}, Col {col}{(_dirty ? "   •  modified" : "")}";
    }

    void GoTo(int line, int column)
    {
        var start = _editor.GetFirstCharIndexFromLine(Math.Max(0, line - 1));
        if (start < 0) return;
        _editor.Focus();
        _editor.Select(Math.Min(_editor.TextLength, start + Math.Max(0, column - 1)), 0);
        _editor.ScrollToCaret();
        UpdateCaret();
    }

    void UpdateTarget()
    {
        var n = _host.ModelFiles.Count;
        _target.Text = n == 0 ? "No models yet: add them on the Export tab." : $"Runs on the {n} model(s) in the Export tab → {_host.OutputDirectory}";
    }

    // ---------------------------------------------------------------- templates / files

    void LoadTemplate()
    {
        if (_template.SelectedIndex < 0) return;
        if (_dirty && !string.IsNullOrWhiteSpace(_editor.Text) &&
            MessageBox.Show(this, "Replace the current script with this template?", "RevCode", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        Code = RevCodeTemplates.All[_template.SelectedIndex].Code;
        ScriptFile = null;
        _problems.Items.Clear();
    }

    void OpenScript()
    {
        using var dlg = new OpenFileDialog { Title = "Open RevCode script", Filter = "C# script (*.cs)|*.cs|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Code = File.ReadAllText(dlg.FileName);
        ScriptFile = dlg.FileName;
    }

    void SaveScript()
    {
        if (_filePath == null) { SaveScriptAs(); return; }
        File.WriteAllText(_filePath, _editor.Text);
        _dirty = false;
        UpdateCaret();
    }

    void SaveScriptAs()
    {
        using var dlg = new SaveFileDialog { Title = "Save RevCode script", Filter = "C# script (*.cs)|*.cs", DefaultExt = "cs", FileName = Path.GetFileName(_filePath ?? "MyRevCode.cs") };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dlg.FileName, _editor.Text);
        ScriptFile = dlg.FileName;
        _dirty = false;
        UpdateCaret();
    }

    // ---------------------------------------------------------------- check / run

    async Task<bool> CheckAsync()
    {
        if (_compileFor.SelectedItem is not int ver) return false;
        var code = _editor.Text;
        _check.Enabled = false;
        _status.Text = $"Compiling for Revit {ver}…";
        try
        {
            var dll = Path.Combine(Path.GetTempPath(), "RevitRequest", $"check-{ver}-{Environment.ProcessId}.dll");
            var sw = Stopwatch.StartNew();
            var result = await Task.Run(() => RevCodeCompiler.Compile(code, ver, dll));
            ShowProblems(result.Diagnostics);
            var errors = result.Errors.Count();
            var warnings = result.Diagnostics.Count - errors;
            _status.Text = result.Success
                ? $"✓ No errors for Revit {ver}" + (warnings > 0 ? $" ({warnings} warning(s))" : "") + $"  ·  {sw.ElapsedMilliseconds} ms"
                : $"✗ {errors} error(s) for Revit {ver}. Double-click a problem to jump to it.";
            _status.ForeColor = result.Success ? Color.ForestGreen : Color.Firebrick;
            if (!result.Success) _bottom.SelectedIndex = 0;
            return result.Success;
        }
        catch (Exception ex)
        {
            _status.Text = "Could not compile: " + ex.Message;
            _status.ForeColor = Color.Firebrick;
            return false;
        }
        finally { _check.Enabled = _host.InstalledRevits.Count > 0; }
    }

    void ShowProblems(List<RevCodeDiagnostic> diags)
    {
        _problems.BeginUpdate();
        _problems.Items.Clear();
        foreach (var d in diags)
        {
            var item = new ListViewItem([d.Severity == "error" ? "✗ error" : "⚠ warning", d.Line.ToString(), d.Column.ToString(), d.Code, d.Message])
            {
                Tag = d,
                ForeColor = d.Severity == "error" ? Color.Firebrick : Color.DarkOrange,
            };
            _problems.Items.Add(item);
        }
        _problems.EndUpdate();
    }

    async Task RunAsync()
    {
        if (!_run.Enabled) return;
        var files = _host.ModelFiles;
        if (files.Count == 0) { Warn("Add models on the Export tab first."); return; }
        if (string.IsNullOrWhiteSpace(_editor.Text)) { Warn("The script is empty."); return; }
        if (!await CheckAsync()) return;
        if (!_host.TryBeginRun(this)) return;

        _output.Clear();
        _bottom.SelectedIndex = 1;
        SetRunning(true);
        _cts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        try
        {
            var req = new ExportRequest
            {
                Files = files,
                OutputDirectory = _host.OutputDirectory,
                RevitVersion = _host.ForcedRevitVersion,
                Timeout = _host.Timeout,
                Script = _editor.Text,
                Options = new ExportJob { SaveModifiedCopy = _saveCopy.Checked, ExitRevitWhenDone = !_host.KeepRevitOpen },
            };
            var summary = await Task.Run(() => ExportService.Run(req, Log, _cts.Token));
            _host.ShowResults(summary);
            _status.Text = summary.Success
                ? $"✓ Ran on {summary.Files.Count} model(s) in {sw.Elapsed:h\\:mm\\:ss}."
                : $"Finished in {sw.Elapsed:h\\:mm\\:ss} with problems. See Output.";
            _status.ForeColor = summary.Success ? Color.ForestGreen : Color.DarkOrange;
            if (!_cts.IsCancellationRequested && summary.Files.Any(f => f.Outputs.Count > 0) &&
                MessageBox.Show(this, _status.Text + "\n\nOpen the output folder?", "RevCode", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                _host.OpenFolder(summary.OutputDirectory);
        }
        catch (OperationCanceledException) { _status.Text = "Cancelled."; }
        catch (UsageException ex) { Log(ex.Message); _status.Text = ex.Message.Split('\n')[0]; _status.ForeColor = Color.Firebrick; }
        catch (Exception ex) { Log("ERROR: " + ex); _status.Text = "Failed: " + ex.Message; _status.ForeColor = Color.Firebrick; }
        finally
        {
            SetRunning(false);
            _host.EndRun();
            _cts.Dispose();
            _cts = null;
        }
    }

    void SetRunning(bool running)
    {
        _run.Enabled = _check.Enabled = _template.Enabled = _open.Enabled = !running;
        _cancel.Enabled = running;
        _editor.ReadOnly = running;
        if (running) { _status.Text = "Running in a hidden Revit session…"; _status.ForeColor = SystemColors.ControlText; }
    }

    void Log(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Log(line)); return; }
        _output.AppendText(line + Environment.NewLine);
    }

    void Warn(string msg) => MessageBox.Show(this, msg, "RevCode", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    static Button Btn(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(90, 0) };
    static Label Lbl(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(4, 7, 0, 0) };
    static Control Sep() => new Label { Width = 1, Height = 24, BorderStyle = BorderStyle.Fixed3D, Margin = new Padding(8, 3, 8, 3) };
}
