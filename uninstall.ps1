<#
.SYNOPSIS
  Removes RevitRequest for the current user (what install.ps1 added). No administrator rights needed.
  Your settings and cached sheet lists are kept unless you pass -RemoveSettings.
#>
param(
    [switch]$RemoveSettings,
    # No question asked (used by Settings > Apps "quiet uninstall").
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$dir = $PSScriptRoot
$gui = Join-Path $dir 'RevitRequestGui.exe'
$cli = Join-Path $dir 'revitrequest.exe'
$addinId = '7B4E1E36-5C3A-4F7E-9C21-3F0B7E4A9D11'

if (-not $Quiet) {
    Write-Host "This removes RevitRequest from $dir, its shortcuts, its Revit add-in registration and its PATH entry."
    if ((Read-Host 'Uninstall RevitRequest? [y/N]') -notmatch '^(y|yes)$') { Write-Host 'Nothing changed.'; return }
}

if (@(Get-Process -Name RevitRequestGui, revitrequest -ErrorAction SilentlyContinue).Count -gt 0) {
    throw 'RevitRequest is running. Close it, then uninstall again.'
}
if (@(Get-Process -Name Revit -ErrorAction SilentlyContinue).Count -gt 0) {
    throw 'Revit is running and may have the RevitRequest add-in loaded. Close Revit, then uninstall again.'
}

# Revit add-in manifests (only ours: identified by our add-in id)
Get-ChildItem (Join-Path $env:APPDATA 'Autodesk\Revit\Addins') -Directory -ErrorAction SilentlyContinue | ForEach-Object {
    $m = Join-Path $_.FullName 'RevitRequest.addin'
    if ((Test-Path $m) -and (Select-String -Path $m -Pattern $addinId -SimpleMatch -Quiet)) {
        Remove-Item $m -Force
        Write-Host "Removed add-in registration for Revit $($_.Name)"
    }
}

# Shortcuts (only ones pointing at this install)
$shell = New-Object -ComObject WScript.Shell
foreach ($folder in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
    $lnk = Join-Path $folder 'RevitRequest.lnk'
    if ((Test-Path $lnk) -and $shell.CreateShortcut($lnk).TargetPath -eq $gui) { Remove-Item $lnk -Force; Write-Host "Removed $lnk" }
}

# PATH entry
$envKey = (Get-Item 'HKCU:\').OpenSubKey('Environment', $true)
$raw = [string]$envKey.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
$parts = @($raw -split ';' | Where-Object { $_ })
if ($parts -contains $dir) {
    $envKey.SetValue('Path', (($parts | Where-Object { $_ -ne $dir }) -join ';'), [Microsoft.Win32.RegistryValueKind]::ExpandString)
    Write-Host 'Removed from your PATH'
}
$envKey.Close()

# Settings > Apps entry
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RevitRequest' -Recurse -Force -ErrorAction SilentlyContinue

# Private build tools (.NET SDK downloaded by install.ps1, only used for building)
$tools = Join-Path $env:LOCALAPPDATA 'RevitRequest\build-tools'
if (Test-Path $tools) { Remove-Item $tools -Recurse -Force; Write-Host "Removed $tools" }

if ($RemoveSettings) {
    foreach ($p in (Join-Path $env:APPDATA 'RevitRequest'), (Join-Path $env:LOCALAPPDATA 'RevitRequest')) {
        if (Test-Path $p) { Remove-Item $p -Recurse -Force; Write-Host "Removed $p" }
    }
}

# Program files last. Only delete a folder that really is a RevitRequest install.
if ((Test-Path $gui) -and (Test-Path $cli) -and (Split-Path $dir -Leaf) -eq 'RevitRequest') {
    Set-Location $env:TEMP
    Remove-Item $dir -Recurse -Force
    Write-Host "Removed $dir"
} else {
    Write-Host "Left $dir in place (it does not look like a RevitRequest install folder)." -ForegroundColor Yellow
}
Write-Host 'RevitRequest is uninstalled.' -ForegroundColor Green
if (-not $Quiet) { Read-Host 'Press Enter to close' | Out-Null }
