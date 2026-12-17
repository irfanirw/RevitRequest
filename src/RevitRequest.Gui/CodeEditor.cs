using System.Runtime.InteropServices;
using System.Text;
using RevitRequest.Core;

namespace RevitRequest.Gui;

/// <summary>
/// C# editor for RevCode: syntax colouring (Roslyn parser), red wavy underline on compile errors,
/// its own undo/redo (colour updates would otherwise flood RichEdit's undo), plain-text paste,
/// Ctrl+/ to toggle line comments, Ctrl+wheel zoom.
/// </summary>
public sealed class CodeEditor : RichTextBox
{
    readonly System.Windows.Forms.Timer _debounce = new() { Interval = 180 };
    readonly List<(string Text, int Caret)> _undo = new();
    readonly List<(string Text, int Caret)> _redo = new();
    List<RevCodeDiagnostic> _errors = new();
    string _lastText = "";
    int _lastCaret;
    DateTime _lastPush = DateTime.MinValue;
    bool _internal;

    /// <summary>Raised for edits by the user (not for colour refreshes).</summary>
    public event EventHandler CodeChanged;

    /// <summary>Revit version used to decide which #if REVIT... blocks are active (greyed out otherwise).</summary>
    public int? RevitVersion
    {
        get => _revitVersion;
        set { _revitVersion = value; Rehighlight(); }
    }
    int? _revitVersion;

    public CodeEditor()
    {
        Multiline = true;
        WordWrap = false;
        AcceptsTab = true;
        DetectUrls = false;
        ScrollBars = RichTextBoxScrollBars.Both;
        BorderStyle = BorderStyle.FixedSingle;
        Font = new Font("Consolas", 10.5f);
        HideSelection = false;
        ShortcutsEnabled = true;
        MaxLength = int.MaxValue;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Rehighlight(); };

        var menu = new ContextMenuStrip { Renderer = new ThemedRenderer() };
        menu.Items.Add("Undo", null, (_, _) => Undo2());
        menu.Items.Add("Redo", null, (_, _) => Redo2());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Cut", null, (_, _) => Cut());
        menu.Items.Add("Copy", null, (_, _) => Copy());
        menu.Items.Add("Paste", null, (_, _) => PastePlain());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Toggle comment   Ctrl+/", null, (_, _) => ToggleComment());
        menu.Items.Add("Select all", null, (_, _) => SelectAll());
        menu.Opening += (_, _) =>
        {
            menu.BackColor = Theme.Current.Input;
            foreach (ToolStripItem i in menu.Items) i.ForeColor = Theme.Current.Text;
            menu.Items[0].Enabled = _undo.Count > 0;
            menu.Items[1].Enabled = _redo.Count > 0;
        };
        ContextMenuStrip = menu;
    }

    // ---------------------------------------------------------------- public API

    /// <summary>Replace the whole text (file open, template): resets undo history and error marks.</summary>
    public void SetCode(string code)
    {
        _undo.Clear();
        _redo.Clear();
        _errors.Clear();
        SetTextInternal(Normalize(code), 0);
    }

    /// <summary>Text with Windows line endings, for saving.</summary>
    public string CodeForSave => Text.Replace("\n", "\r\n");

    public void SetDiagnostics(IEnumerable<RevCodeDiagnostic> diagnostics)
    {
        _errors = diagnostics.Where(d => d.Severity == "error").ToList();
        Rehighlight();
    }

    public void ApplyTheme()
    {
        BackColor = Theme.Current.Window;
        ForeColor = Theme.Current.Text;
        Rehighlight();
    }

    // ---------------------------------------------------------------- editing

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (_internal) return;

        // Group quick typing into one undo step; a pause (or a bigger change) starts a new one.
        var now = DateTime.Now;
        if ((now - _lastPush).TotalMilliseconds > 700 || Math.Abs(Text.Length - _lastText.Length) > 1)
        {
            _undo.Add((_lastText, _lastCaret));
            if (_undo.Count > 500) _undo.RemoveAt(0);
            _redo.Clear();
            _lastPush = now;
        }
        _lastText = Text;
        _lastCaret = SelectionStart;
        _errors.Clear(); // positions are stale after an edit
        _debounce.Stop();
        _debounce.Start();
        CodeChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnSelectionChanged(EventArgs e)
    {
        base.OnSelectionChanged(e);
        if (!_internal) _lastCaret = SelectionStart;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.Z: Undo2(); return true;
            case Keys.Control | Keys.Y:
            case Keys.Control | Keys.Shift | Keys.Z: Redo2(); return true;
            case Keys.Control | Keys.V:
            case Keys.Shift | Keys.Insert: PastePlain(); return true;
            case Keys.Control | Keys.OemQuestion:
            case Keys.Control | Keys.Divide: ToggleComment(); return true;
            // RichEdit formatting shortcuts make no sense in a code editor
            case Keys.Control | Keys.L: case Keys.Control | Keys.E: case Keys.Control | Keys.R: case Keys.Control | Keys.J:
            case Keys.Control | Keys.D1: case Keys.Control | Keys.D2: case Keys.Control | Keys.D5:
            case Keys.Control | Keys.Shift | Keys.A: case Keys.Control | Keys.Shift | Keys.L:
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void PastePlain()
    {
        if (ReadOnly || !Clipboard.ContainsText()) return;
        SelectedText = Normalize(Clipboard.GetText());
    }

    void Undo2()
    {
        if (ReadOnly || _undo.Count == 0) return;
        _redo.Add((Text, SelectionStart));
        var (text, caret) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        SetTextInternal(text, caret);
        CodeChanged?.Invoke(this, EventArgs.Empty);
    }

    void Redo2()
    {
        if (ReadOnly || _redo.Count == 0) return;
        _undo.Add((Text, SelectionStart));
        var (text, caret) = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        SetTextInternal(text, caret);
        CodeChanged?.Invoke(this, EventArgs.Empty);
    }

    void ToggleComment()
    {
        if (ReadOnly) return;
        var first = GetLineFromCharIndex(SelectionStart);
        var last = GetLineFromCharIndex(Math.Max(SelectionStart, SelectionStart + SelectionLength - (SelectionLength > 0 ? 1 : 0)));
        var lines = Text.Split('\n');
        var targets = Enumerable.Range(first, last - first + 1).Where(i => i < lines.Length && lines[i].Trim().Length > 0).ToList();
        if (targets.Count == 0) return;
        var uncomment = targets.All(i => lines[i].TrimStart().StartsWith("//"));
        var indent = targets.Min(i => lines[i].Length - lines[i].TrimStart().Length);
        foreach (var i in targets)
        {
            if (uncomment)
            {
                var at = lines[i].IndexOf("//", StringComparison.Ordinal);
                var len = at + 2 < lines[i].Length && lines[i][at + 2] == ' ' ? 3 : 2;
                lines[i] = lines[i].Remove(at, len);
            }
            else lines[i] = lines[i].Insert(indent, "// ");
        }
        _undo.Add((Text, SelectionStart));
        _redo.Clear();
        var start = GetFirstCharIndexFromLine(first);
        SetTextInternal(string.Join("\n", lines), start);
        var end = GetFirstCharIndexFromLine(Math.Min(last + 1, lines.Length - 1));
        Select(start, Math.Max(0, (last + 1 < lines.Length ? end : TextLength) - start));
        CodeChanged?.Invoke(this, EventArgs.Empty);
    }

    void SetTextInternal(string text, int caret)
    {
        _internal = true;
        try
        {
            Text = text;
            _lastText = text;
            _lastCaret = Math.Min(caret, text.Length);
            Select(_lastCaret, 0);
            ScrollToCaret();
        }
        finally { _internal = false; }
        Rehighlight();
    }

    // ---------------------------------------------------------------- colouring

    public bool Rehighlight()
    {
        if (!IsHandleCreated) return false;
        var text = Text;
        var syntax = Theme.Syntax;
        var classes = new CodeClass[text.Length];
        try
        {
            foreach (var s in RevCodeSyntax.Classify(text, RevitVersion))
                for (int i = s.Start, end = Math.Min(text.Length, s.Start + s.Length); i < end; i++) classes[i] = s.Class;
        }
        catch { /* never let colouring break typing */ }

        var errors = new bool[text.Length];
        foreach (var d in _errors)
        {
            var start = IndexOf(d.Line, d.Column);
            var end = d.EndLine > 0 ? IndexOf(d.EndLine, d.EndColumn) : start + 1;
            if (start < 0) continue;
            if (end <= start) end = Math.Min(text.Length, start + 1);
            for (var i = start; i < end && i < text.Length; i++) errors[i] = true;
        }

        var palette = new[] { syntax.Plain, syntax.Keyword, syntax.ControlKeyword, syntax.Type, syntax.Method,
                              syntax.String, syntax.Number, syntax.Comment, syntax.Preprocessor, syntax.Disabled, Theme.Current.Error };
        var rtf = new StringBuilder(text.Length * 2 + 512);
        rtf.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fmodern ").Append(Font.Name).Append(";}}{\\colortbl ;");
        foreach (var c in palette) rtf.Append($@"\red{c.R}\green{c.G}\blue{c.B};");
        rtf.Append('}').Append(@"\f0\fs").Append((int)Math.Round(Font.SizeInPoints * 2)).Append(' ');

        var current = -1;
        var underline = false;
        for (var i = 0; i < text.Length; i++)
        {
            var color = errors[i] ? 11 : (int)classes[i] + 1;
            if (color != current) { rtf.Append(@"\cf").Append(color).Append(' '); current = color; }
            if (errors[i] != underline) { rtf.Append(errors[i] ? @"\ulwave " : @"\ulnone "); underline = errors[i]; }
            var ch = text[i];
            switch (ch)
            {
                case '\\': rtf.Append(@"\\"); break;
                case '{': rtf.Append(@"\{"); break;
                case '}': rtf.Append(@"\}"); break;
                case '\n': rtf.Append(@"\par").Append('\n'); break;
                case '\t': rtf.Append(@"\tab "); break;
                case '\r': break;
                default:
                    if (ch < 128) rtf.Append(ch);
                    else rtf.Append(@"\u").Append((short)ch).Append('?');
                    break;
            }
        }
        rtf.Append('}');

        var selStart = SelectionStart;
        var selLength = SelectionLength;
        var zoom = ZoomFactor;
        var scroll = GetScroll();
        _internal = true;
        SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try
        {
            Rtf = rtf.ToString();
            if (Math.Abs(ZoomFactor - zoom) > 0.001f) ZoomFactor = zoom;
            Select(Math.Min(selStart, TextLength), selLength);
            SetScroll(scroll);
        }
        finally
        {
            SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            _internal = false;
            Invalidate();
        }
        return true;
    }

    int IndexOf(int line, int column)
    {
        var start = GetFirstCharIndexFromLine(line - 1);
        return start < 0 ? -1 : Math.Min(TextLength, start + Math.Max(0, column - 1));
    }

    static string Normalize(string s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Rehighlight();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _debounce.Dispose();
        base.Dispose(disposing);
    }

    // ---------------------------------------------------------------- Win32

    const int WM_SETREDRAW = 0x000B, EM_GETSCROLLPOS = 0x04DD, EM_SETSCROLLPOS = 0x04DE;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref POINT lParam);

    POINT GetScroll() { var p = new POINT(); SendMessage(Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref p); return p; }
    void SetScroll(POINT p) => SendMessage(Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref p);
}
