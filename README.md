# RevitRequest

Batch **IFC**, **Navisworks NWC**, **PDF**, **DWG** and **Excel element lists** from `.rvt` files,
**without opening the model in the Revit UI**. Everything it uses is free on top of the Revit you already have.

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
| File info | Reads the `.rvt` directly | Version, worksharing, central path, last user. **No Revit needed** |

Supported: Revit **2022 – 2026** (2027 too if built with the .NET 10 SDK). Local and network `.rvt` files.
Cloud (ACC/BIM 360) models are not supported.

## Setup (Windows)

1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download) (free; needed only to build).
2. Build:
   ```powershell
   .\build.ps1
   ```
   You get `dist\revitrequest.exe` and `dist\Addin\<year>\`. Copy the whole `dist` folder wherever you like.
3. Register the add-in with every installed Revit:
   ```powershell
   .\dist\revitrequest.exe install
   ```
4. **One time only:** start Revit normally. When it asks about the *RevitRequest* add-in, choose
   **Always Load**. Without this, the first background run waits on that prompt.
5. Optional: install the free Navisworks NWC Export Utility for your Revit version(s).

## Usage

```powershell
# What version is this file? (instant, no Revit)
revitrequest info D:\Projects\Tower.rvt
revitrequest info D:\Projects            # every .rvt in a folder

# Everything
revitrequest export D:\Projects\Tower.rvt --all --out D:\Exports

# Only some sheets to PDF + DWG, one combined PDF
revitrequest export D:\Projects\Tower.rvt --pdf --dwg --sheets "A1*,A201" --pdf-combine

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
src/Shared/              job/result/element models shared by CLI and add-in (no dependencies)
src/RevitRequest.Addin/  Revit add-in: open in memory, export, element dump
src/RevitRequest.Cli/    revitrequest.exe: info, export, query, install, Excel writer
build.ps1                builds the add-in per Revit version + self-contained CLI into .\dist
```

The add-in compiles against the free `Nice3point.Revit.Api.*` reference packages, so it builds on
any machine. Build one Revit version with `dotnet build src\RevitRequest.Addin -c Release -p:RevitVersion=2024`.
