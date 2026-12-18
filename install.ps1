<#
.SYNOPSIS
  Builds RevitRequest and installs it for the current Windows user only. No administrator rights needed.

.DESCRIPTION
  Everything goes to places a normal user can write to:
    App files        %LocalAppData%\Programs\RevitRequest
    Revit add-in     %AppData%\Autodesk\Revit\Addins\<year>\RevitRequest.addin   (Revit's per-user add-in folder)
    Shortcuts        Start menu (and desktop) of this user
    "Apps" entry     HKCU (Settings > Apps lists it, with Uninstall)
    Command line     this user's PATH (revitrequest.exe)
  If no .NET 8 SDK is installed, a private copy is downloaded to %LocalAppData%\RevitRequest\build-tools
  (Microsoft's dotnet-install script, per-user, no admin). If the .NET 8 Desktop Runtime is not installed
  (Revit 2025 installs it), the apps are built self-contained so they run without it.

  Easiest: double-click install.cmd. It starts this script with "-ExecutionPolicy Bypass" for this one
  PowerShell process only, which needs no admin rights and changes no system setting.

.EXAMPLE
  .\install.cmd
  .\install.cmd -RevitVersions 2024,2025 -NoDesktopShortcut
#>
param(
    # Revit versions to build the add-in for. Default: the Revit versions installed on this PC (2025 if none found).
    [int[]]$RevitVersions,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\RevitRequest'),
    [switch]$NoDesktopShortcut,
    [switch]$NoPath,
    # Always bundle .NET into the apps (bigger, ~170 MB each), even if the Desktop Runtime is installed.
    [switch]$SelfContained,
    # Use the existing .\dist folder instead of building again.
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar on Windows PowerShell 5

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Info($text) { Write-Host "   $text" }
function Warn($text) { Write-Host "   $text" -ForegroundColor Yellow }
# Windows PowerShell 5 turns any stderr line of a program into a terminating error when
# $ErrorActionPreference is Stop; run programs whose output we inspect with it relaxed.
function Invoke-Quiet([scriptblock]$block) {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { & $block } finally { $ErrorActionPreference = $old }
}

if ($env:OS -ne 'Windows_NT') { throw 'RevitRequest installs on Windows only.' }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    Warn 'You are running as administrator. That is not needed: RevitRequest installs for the user running'
    Warn 'this script. Run it as yourself so the Revit add-in and shortcuts end up in YOUR profile.'
}

# ------------------------------------------------------------------ things that must not be running
$running = @(Get-Process -Name RevitRequestGui, revitrequest -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) { throw 'RevitRequest is running. Close it, then run the installer again.' }
if (@(Get-Process -Name Revit -ErrorAction SilentlyContinue).Count -gt 0 -and (Test-Path (Join-Path $InstallDir 'Addin'))) {
    throw 'Revit is running and has the RevitRequest add-in loaded, so it cannot be updated. Close Revit, then run the installer again.'
}

# ------------------------------------------------------------------ which Revit versions
$installedRevits = @(Get-ChildItem (Join-Path $env:ProgramFiles 'Autodesk') -Directory -Filter 'Revit 20*' -ErrorAction SilentlyContinue |
    Where-Object { Test-Path (Join-Path $_.FullName 'Revit.exe') } |
    ForEach-Object { if ($_.Name -match '^Revit (20\d\d)$') { [int]$Matches[1] } } |
    Where-Object { $_ -ge 2022 } | Sort-Object -Unique)
if (-not $RevitVersions) {
    $RevitVersions = if ($installedRevits.Count -gt 0) { $installedRevits } else { @(2025) }
}
Step "Revit"
Info ("Installed on this PC: " + $(if ($installedRevits.Count) { $installedRevits -join ', ' } else { 'none found (exports need Revit; Query still works)' }))
Info ("Add-in will be built for: " + ($RevitVersions -join ', '))

$haveSource = Test-Path (Join-Path $PSScriptRoot 'src')
$dist = Join-Path $PSScriptRoot 'dist'
if (-not $haveSource) {
    if (-not (Test-Path (Join-Path $dist 'RevitRequestGui.exe'))) { throw 'Neither the source (src) nor a built dist folder is next to this script.' }
    $SkipBuild = $true   # a ready-made package: just install it
}

if (-not $SkipBuild) {
    # ------------------------------------------------------------------ .NET SDK (per-user if missing)
    Step '.NET SDK'
    $needMajor = if (($RevitVersions | Measure-Object -Maximum).Maximum -ge 2027) { 10 } else { 8 }
    function Get-SdkMajors {
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { return @() }
        @(Invoke-Quiet { & dotnet --list-sdks 2>$null } | Where-Object { "$_" -match '^\d+\.' } | ForEach-Object { [int](("$_" -split '\.')[0]) })
    }
    $majors = Get-SdkMajors
    if (-not ($majors | Where-Object { $_ -ge $needMajor })) {
        $toolsDir = Join-Path $env:LOCALAPPDATA 'RevitRequest\build-tools\dotnet'
        if (-not (Test-Path (Join-Path $toolsDir 'dotnet.exe')) -or
            -not (@(Invoke-Quiet { & (Join-Path $toolsDir 'dotnet.exe') --list-sdks 2>$null }) -match "^$needMajor\.")) {
            Info "No .NET $needMajor SDK found. Downloading a private copy for this user to $toolsDir"
            Info '(Microsoft dotnet-install script; no admin rights needed; about 250 MB).'
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            $installer = Join-Path $env:TEMP 'dotnet-install.ps1'
            Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer -UseBasicParsing
            & $installer -Channel "$needMajor.0" -InstallDir $toolsDir -NoPath
            Remove-Item $installer -ErrorAction SilentlyContinue
        }
        $env:DOTNET_ROOT = $toolsDir
        $env:PATH = "$toolsDir;$env:PATH"
        $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    Info ("Using .NET SDK " + (Invoke-Quiet { & dotnet --version } | Select-Object -First 1))

    # ------------------------------------------------------------------ runtime check -> small or self-contained build
    $desktopRuntime = Get-ChildItem (Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App') -Directory -Filter '8.*' -ErrorAction SilentlyContinue
    if (-not $SelfContained -and -not $desktopRuntime) {
        Info '.NET 8 Desktop Runtime is not installed (installing it needs admin), so the apps will bundle .NET instead.'
        $SelfContained = $true
    }

    Step 'Build'
    & (Join-Path $PSScriptRoot 'build.ps1') -RevitVersions $RevitVersions -SelfContained:$SelfContained
}

# ------------------------------------------------------------------ copy files
Step "Install to $InstallDir"
foreach ($f in 'RevitRequestGui.exe', 'revitrequest.exe') {
    if (-not (Test-Path (Join-Path $dist $f))) { throw "Build output missing: dist\$f" }
}
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Get-ChildItem $dist -Force | Where-Object { $_.Name -notlike '*.pdb' } | ForEach-Object {
    Copy-Item $_.FullName -Destination $InstallDir -Recurse -Force
}
foreach ($f in 'uninstall.ps1', 'uninstall.cmd', 'README.md') {
    $src = Join-Path $PSScriptRoot $f
    if (Test-Path $src) { Copy-Item $src -Destination $InstallDir -Force }
}
$gui = Join-Path $InstallDir 'RevitRequestGui.exe'
$cli = Join-Path $InstallDir 'revitrequest.exe'
# Locally built files carry no "downloaded from the internet" mark; files from a downloaded zip might.
Get-ChildItem $InstallDir -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
Info 'Files copied.'

# ------------------------------------------------------------------ Revit add-in (per-user add-in folder)
Step 'Register the Revit add-in (for this user)'
if ($installedRevits.Count -eq 0) {
    Warn 'No Revit found; skipped. Run "revitrequest install" after installing Revit.'
}
foreach ($v in $installedRevits) {
    $out = (Invoke-Quiet { & $cli install --revit $v 2>&1 } | ForEach-Object { "$_" }) -join ' '
    if ($LASTEXITCODE -eq 0) { Info "Revit ${v}: $out" }
    else { Warn "Revit ${v}: not registered ($out). Build the add-in for it with: .\install.cmd -RevitVersions $v" }
}

# ------------------------------------------------------------------ shortcuts
Step 'Shortcuts'
$shell = New-Object -ComObject WScript.Shell
function New-Shortcut($path) {
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath = $gui
    $lnk.WorkingDirectory = $InstallDir
    $lnk.IconLocation = "$gui,0"
    $lnk.Description = 'Batch IFC / NWC / PDF / DWG / Excel export from Revit models'
    $lnk.Save()
    Info $path
}
New-Shortcut (Join-Path ([Environment]::GetFolderPath('Programs')) 'RevitRequest.lnk')
if (-not $NoDesktopShortcut) { New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'RevitRequest.lnk') }

# ------------------------------------------------------------------ PATH (user) for the command line
if (-not $NoPath) {
    Step 'Command line'
    $envKey = (Get-Item 'HKCU:\').OpenSubKey('Environment', $true)
    $raw = [string]$envKey.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    $parts = @($raw -split ';' | Where-Object { $_ })
    if ($parts -notcontains $InstallDir) {
        $envKey.SetValue('Path', (($parts + $InstallDir) -join ';'), [Microsoft.Win32.RegistryValueKind]::ExpandString)
        Info "Added to your PATH. Open a new terminal to use: revitrequest --help"
    } else { Info 'Already on your PATH.' }
    $envKey.Close()
    # Tell Explorer the environment changed, so new terminals see the PATH without signing out.
    if (-not ('RR.Native' -as [type])) {
        Add-Type -Namespace RR -Name Native -MemberDefinition @'
[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
'@
    }
    $r = [UIntPtr]::Zero
    [void][RR.Native]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$r)
}

# ------------------------------------------------------------------ Settings > Apps entry (per-user)
$size = [int]((Get-ChildItem $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
$version = (Get-Item $gui).VersionInfo.ProductVersion
if (-not $version) { $version = '1.0.0' }
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RevitRequest'
New-Item -Path $uninstallKey -Force | Out-Null
$props = @{
    DisplayName     = 'RevitRequest'
    DisplayVersion  = ($version -split '\+')[0]
    Publisher       = 'RevitRequest'
    InstallLocation = $InstallDir
    DisplayIcon     = "$gui,0"
    InstallDate     = (Get-Date -Format 'yyyyMMdd')
    UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\uninstall.ps1`""
    QuietUninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\uninstall.ps1`" -Quiet"
}
foreach ($k in $props.Keys) { Set-ItemProperty -Path $uninstallKey -Name $k -Value $props[$k] }
Set-ItemProperty -Path $uninstallKey -Name EstimatedSize -Value $size -Type DWord
Set-ItemProperty -Path $uninstallKey -Name NoModify -Value 1 -Type DWord
Set-ItemProperty -Path $uninstallKey -Name NoRepair -Value 1 -Type DWord

Write-Host "`nRevitRequest is installed for $env:USERNAME." -ForegroundColor Green
Write-Host '  Start it from the Start menu or the desktop shortcut "RevitRequest".'
if ($installedRevits.Count -gt 0) {
    Write-Host '  ONE TIME ONLY: open Revit normally and choose "Always Load" when it asks about the RevitRequest add-in.' -ForegroundColor Yellow
}
Write-Host '  Uninstall: Settings > Apps > RevitRequest, or run uninstall.cmd in the install folder.'
