# RevitRequest

Batch **IFC**, **Navisworks NWC**, **PDF**, **DWG** and **Excel element lists** from `.rvt` files,
**without opening the model in the Revit UI**. Everything it uses is free on top of the Revit you already have.

Use the Windows app (`RevitRequestGui.exe`): pick files, tick boxes, click **Run export**.
Or use the command line:

```
revitrequest export "D:\Projects\Tower.rvt" --all --out D:\Exports
```

## How it works (and why Revit is still required)

There is **no free tool that can read `.rvt` files without Revit**. The format is closed. The
only non-Autodesk reader (ODA BimRv SDK) is paid, and Autodesk's cloud service (APS) bills per job.
So RevitRequest uses the free route: your installed, licensed Revit acts as a hidden engine.

1. `revitrequest.exe` reads each file's version straight from the `.rvt` (no Revit needed) and
   picks the matching installed Revit.
2. It starts `Revit.exe /nosplash` with a job file. A small add-in sees the job, opens each
   model **in memory only** (no view window, never saved, detached from central so the central file
   and other users are untouched), and auto-dismisses dialogs and warnings.
3. It runs the exports, writes a result file, and closes Revit. The CLI then builds the Excel files.

The add-in does **nothing** when you start Revit normally. It only activates when launched by RevitRequest.

| Feature | Uses | Notes |
|---|---|---|
| IFC | Revit's built-in IFC exporter | Install the free open-source [IFC for Revit](https://github.com/Autodesk/revit-ifc/releases) to get the latest exporter |
| NWC | Autodesk **Navisworks NWC Export Utility** (free) | Must be installed for each Revit version, otherwise NWC reports an error |
| PDF | Revit native PDF export (2022+) | One PDF per sheet, or `--pdf-combine` |
| DWG | Revit native DWG export | One self-contained DWG per sheet, optional saved export setup |
| Element list / query / xlsx | Revit API → JSON → Excel (ClosedXML) | Query the JSON later **without Revit** |
| **RevCode**: your own C# commands | Compiled by the app (Roslyn), run on each model in the same hidden Revit session | Print to a log, build Excel tables, optionally save modified copies |
| File info | Reads the `.rvt` directly | Version, worksharing, central path, last user. **No Revit needed** |

**Target: Revit 2025** (any 2025.x update, including 2025.5). `build.ps1` builds the 2025 add-in by default.
Revit 2022–2026 can also be built with `.\build.ps1 -RevitVersions 2024,2025,2026`, and 2027 with the .NET 10 SDK.
Local and network `.rvt` files.

On a PC with Revit 2025, the **.NET 8 Desktop Runtime is already installed** (Revit 2025 needs it), so the
small build of RevitRequest runs with nothing extra to install.
Cloud (ACC/BIM 360) models are not supported.

## Setup (Windows)

### Install for your user (no administrator rights needed)

1. Get the code: on GitHub choose **Code → Download ZIP** and unzip it, or `git clone` it.
   If you downloaded a ZIP, first right-click it → **Properties** → tick **Unblock** → OK, then unzip.
2. Close Revit, then double-click **`install.cmd`**.

That's it. The installer:

| What | Where (all per-user, writable without admin) |
|---|---|
| App files | `%LocalAppData%\Programs\RevitRequest` |
| Revit add-in registration, one per installed Revit | `%AppData%\Autodesk\Revit\Addins\<year>\RevitRequest.addin` |
| Start menu + desktop shortcut "RevitRequest" | your Start menu / desktop |
| `revitrequest` command | your user `PATH` |
| Uninstall entry | Settings → Apps (current user) |

- It builds the add-in for every Revit 2022+ it finds on the PC.
- If no .NET 8 SDK is installed, it downloads a private copy for your user to
  `%LocalAppData%\RevitRequest\build-tools`, using Microsoft's official `dotnet-install` script.
- If the .NET 8 Desktop Runtime is missing, the apps are built with .NET bundled in, so no system-wide
  install is needed. Revit 2025 already installs that runtime.
- `install.cmd` starts PowerShell with `-ExecutionPolicy Bypass` for that one process only. That is what
  lets an unsigned script run without admin rights, and it changes no system setting.
- Run it as yourself, not "as administrator". Otherwise the add-in and shortcuts land in the admin's profile.

Options (pass them to `install.cmd`): `-RevitVersions 2024,2025`, `-InstallDir D:\Tools\RevitRequest`,
`-NoDesktopShortcut`, `-NoPath`, `-SelfContained`, `-SkipBuild` (reuse `dist`).

**One time only, after installing:** start Revit normally. When it asks about the *RevitRequest*
add-in, choose **Always Load**. Without this, the first background run waits on that prompt.
Optional: install the free Navisworks NWC Export Utility for your Revit version(s).

**Update:** get the new code and run `install.cmd` again (close RevitRequest and Revit first).
Settings are kept.

**Uninstall:** Settings → Apps → RevitRequest → Uninstall, or run `uninstall.cmd` in the install
folder. Add `-RemoveSettings` to also delete your settings and cached sheet lists.

If your company blocks programs in `%LocalAppData%` (AppLocker or similar), install to a folder
IT allows with `-InstallDir`, or ask IT.

### Build only (no install)

1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download) (free; needed only to build).
2. Build:
   ```powershell
   .\build.ps1                 # small apps, need the .NET 8 Desktop Runtime (Revit 2025 installs it)
   .\build.ps1 -SelfContained  # or: bundle .NET (~170 MB each), runs on any Windows PC
   ```
   You get `dist\RevitRequestGui.exe`, `dist\revitrequest.exe` and `dist\Addin\<year>\`. Copy the
   whole `dist` folder wherever you like, but keep the `Addin` folder next to the `.exe` files.
3. Register the add-in. The GUI does this automatically on the first export. For the CLI, run
   `.\dist\revitrequest.exe install`.

## Windows app

Start `RevitRequestGui.exe`.

**Export tab**
1. **Revit models.** Use **Add files…** or **Add folder…** (searches subfolders, skips `*.0001.rvt`
   backups), or drag files and folders onto the list. Each file shows the Revit version it was
   saved in, which installed Revit will open it, and whether it is workshared. Files no installed
   Revit can open are shown in red.
2. **Export.** Tick IFC, Navisworks (NWC), PDF, DWG and/or Excel element list. Options only become
   active when the export they apply to is ticked: sheet filter or View/Sheet set, 3D view, IFC
   version, DWG setup, categories, combined PDF, type parameters, Revit version, timeout.

   **Which sheets (PDF/DWG).** Leave *Sheets* empty for every printable sheet, or click **Choose…**
   to tick sheets in a pop-up. The pop-up shows sheet number, name, current revision and, with
   several models, which model has each sheet. It has a search box and *Tick all shown* /
   *Untick all shown*. Clicking a row ticks it; Space ticks the selected rows. You can also type
   sheet numbers yourself, where a trailing `*` means "starts with": `A1*, A201` = A101, A102, … and A201.

   You can use a saved **View/Sheet set** from the model instead. Pick it at the bottom of the pop-up
   or type its name. When a set is given, the *Sheets* box is greyed out and ignored; clear the set
   to use the *Sheets* box again.

   Only Revit can read sheet numbers from a model. So the first time, the pop-up offers
   **Read sheets from N model(s)…**: Revit opens each model in the background just to read its
   sheets. The lists are then kept (in `%LocalAppData%\RevitRequest\sheet-lists`) and refreshed
   automatically on every PDF/DWG export. A model saved since its list was read is flagged, so you
   can read it again.
3. **Output folder**, then **Run export**. The log shows progress live. When the run finishes, the
   *Result* column shows OK, partial or failed for each file. **Cancel** stops Revit.

**Light / dark mode.** Click the ☀ / ☾ switch at the top right, next to the tabs, to flip between
light and dark (Space or Enter also works when it has focus). Right-click it and choose *Follow Windows* to
match Windows' app setting instead. All colors are defined in one place, `src/RevitRequest.Gui/Theme.cs`
(`Theme.Dark` and `Theme.Light`), so the palette can be changed in one place.

Your choices and file list are remembered between sessions (`%AppData%\RevitRequest\gui-settings.json`).

**Query elements tab** (no Revit needed)
After an export with *Excel element list*, the element list is loaded here automatically. Pick a
category and type conditions, one per line (`Level=Level 1`, `Type: Fire Rating~60`, `Width>800`).
To pick columns, click **Choose…** next to *Columns*. A pop-up lists every parameter in the chosen
category, each with a tick box. You can search them, show only instance or only type parameters, and hide
parameters that have no values. The right side of the pop-up sets the column order (*Move up* / *Move down*).
Tick nothing to get the default columns. Results appear in a grid. **Save to Excel…** writes the full result.

**RevCode (C#) tab**
Write your own C# against the Revit API and run it on every model in the Export list. The script
runs in the same hidden Revit session as the exports.

- **Template.** Pick a starting point: rooms → Excel, count by category, untagged doors, sheet
  list, warnings report, fill wall comments, or a full class with helpers.
- **✓ Check (F6)** compiles against the selected installed Revit's API in about a second. Errors appear under
  *Problems* with line numbers; double-click one to jump to it.
- **▶ Run on models (F5)** checks again, then runs. Output appears live under *Output*.
- **Save modified models as copies.** When ticked, a model the script changed is saved as
  `<model>_RevCode.rvt` in the output folder. When unticked, changes are discarded. Originals are
  never overwritten.
- **Editor.** C# syntax colouring that follows the light/dark theme: keywords, types, methods, strings,
  numbers and comments. `#if REVIT…` blocks that don't apply to the selected Revit version are greyed
  out. After Check, compile errors get a red wavy underline in the code.
- Open/Save `.cs` files. Auto-indent; Tab inserts 4 spaces. Ctrl+S save, Ctrl+Z / Ctrl+Y undo/redo,
  Ctrl+/ toggle comment, Ctrl+mouse wheel zoom. Paste is always plain text.

## RevCode scripts

Two ways to write one. Common usings (`System.*`, `System.Linq`, `Autodesk.Revit.DB.*`) are added for you.

**Statements only.** `doc` and `ctx` are already there:

```csharp
var table = ctx.Table("Rooms", "Number", "Name", "Area (m²)");
foreach (var room in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).Cast<SpatialElement>())
    if (room.Area > 0)
        table.AddRow(room.Number, room.Name, Math.Round(UnitUtils.ConvertFromInternalUnits(room.Area, UnitTypeId.SquareMeters), 2));
ctx.WriteLine($"{table.Rows.Count} rooms");
```

**Full code.** Any classes, with one `public static void Run(Document doc, RevCodeContext ctx)`:

```csharp
public class LevelsReport
{
    public static void Run(Document doc, RevCodeContext ctx)
    {
        foreach (var l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
            ctx.WriteLine($"{l.Name}: {l.Elevation * 304.8:0} mm");
    }
}
```

| `ctx` member | What it does |
|---|---|
| `ctx.WriteLine(x)` | Live log line, also saved to `<model>.revcode.txt` |
| `ctx.Table("Name", "Col A", "Col B").AddRow(a, b)` | Adds a sheet to `<model>.revcode.xlsx` (same name = same table) |
| `ctx.ModelPath`, `ctx.OutputDirectory`, `ctx.RevitVersion` | Info about the current model and run, and a folder for your own files |

Notes:
- To modify the model, use a `Transaction` as in any Revit add-in. Nothing is kept unless "save
  copies" is on.
- There is no Revit UI in the background session (no `UIDocument`, no selection, no dialogs).
- Version-specific code: `#if REVIT2025_OR_GREATER … #endif`. `REVIT2024` and so on are also defined.
- Scripts are compiled outside Revit against that version's own `RevitAPI.dll`: .NET Framework 4.8
  for 2022–2024, .NET 8 for 2025–2026. A script that compiles will load in that version.
- CLI: `revitrequest revcode D:\Projects --script audit.cs --out D:\Exports [--save-copy]`, or
  `revitrequest revcode --check --script audit.cs` to compile only.

## Command line

```powershell
# What version is this file? (instant, no Revit)
revitrequest info D:\Projects\Tower.rvt
revitrequest info D:\Projects            # every .rvt in a folder

# Everything
revitrequest export D:\Projects\Tower.rvt --all --out D:\Exports

# Only some sheets to PDF + DWG, one combined PDF
revitrequest export D:\Projects\Tower.rvt --pdf --dwg --sheets "A1*,A201" --pdf-combine

# List the sheets and sheet sets of a model (reads with Revit only if not cached yet; --refresh to force)
revitrequest sheets D:\Projects\Tower.rvt

# Use a saved View/Sheet Set and a saved DWG setup
revitrequest export Tower.rvt --pdf --dwg --view-set "Issue 03" --dwg-setup "AIA Layers"

# NWC and IFC4 from the "Navis" 3D view
revitrequest export Tower.rvt --nwc --ifc --view3d Navis --ifc-version IFC4

# Whole folder (backups like *.0001.rvt are skipped). Files are grouped per Revit version.
revitrequest export D:\Projects --xlsx --categories "Doors,Windows,Rooms"
```

Output layout:

```
D:\Exports\
  Tower\
    Tower.ifc
    Tower.nwc
    Tower.elements.json      <- full element + parameter dump
    Tower.elements.xlsx      <- Summary sheet + one sheet per category
    PDF\*.pdf
    DWG\*.dwg
  _jobs\                     <- job file, log and result for each run
```

### Querying elements (no Revit needed)

After one `--xlsx` export, query the JSON as often as you like:

```powershell
revitrequest query Tower.elements.json --category Doors --where "Level=Level 1"
revitrequest query Tower.elements.json --category Doors --where "Type: Fire Rating~60" --columns "Mark,Level,Width" --xlsx fire-doors.xlsx
revitrequest query Tower.elements.json --category Walls --where "Area>10" --where "Comments?"
```

| Operator | Meaning |
|---|---|
| `Name=Value` / `Name!=Value` | equals / not equals (case-insensitive) |
| `Name~text` | contains |
| `Name>n` / `Name<n` | numeric compare on the leading number (`"2400 mm"` → 2400) |
| `Name?` | has a value |

Fields: `Id`, `UniqueId`, `Category`, `Family`, `Type`, `Level`, any instance parameter, or any
type parameter as `Type: <name>`. Values are Revit's display strings in the model's units.

## Troubleshooting

- **Timed out / nothing happens on first run.** Revit is waiting on the add-in security prompt.
  Do step 4 of Setup. Use `--keep-revit-open` to watch what Revit is doing.
- **Per-run log:** `<out>\_jobs\job-*.log`. It includes every dialog that was auto-dismissed.
- **"Navisworks exporter not installed".** Install the NWC Export Utility for that Revit year.
- **Licensing.** Each run uses your normal Revit license, like opening Revit by hand.

## Project layout

```
src/Shared/              job/result/element models shared by everything (no dependencies)
src/RevitRequest.Addin/  Revit add-in: open in memory, export, element dump
src/RevitRequest.Core/   file info, Revit launching, export orchestration, query, Excel writer, RevCode compiler
src/RevitRequest.Gui/    RevitRequestGui.exe: Windows Forms app (Export, Query, RevCode tabs)
src/RevitRequest.Cli/    revitrequest.exe: info, export, query, sheets, revcode, install
build.ps1                builds the add-in per Revit version + both apps into .\dist
install.cmd / .ps1       per-user install (no admin): builds, copies, registers add-in, shortcuts, PATH
uninstall.cmd / .ps1     removes what install added (copied into the install folder)
```

The add-in compiles against the free `Nice3point.Revit.Api.*` reference packages, so it builds on
any machine. Build one Revit version with `dotnet build src\RevitRequest.Addin -c Release -p:RevitVersion=2024`.
