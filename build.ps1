# Builds everything into .\dist :
#   dist\RevitRequestGui.exe       Windows app (file picker + checkboxes)
#   dist\revitrequest.exe          command-line version of the same
# By default the apps are small and need the free .NET 8 Desktop Runtime on the PC that runs them
# (https://dotnet.microsoft.com/download/dotnet/8.0 -> ".NET Desktop Runtime", x64).
# Use -SelfContained to bundle .NET instead (no runtime needed, ~170 MB per exe).
#   dist\Addin\<year>\*.dll        Revit add-in, one build per Revit version
# Requires the .NET 8 SDK (and .NET 10 SDK for Revit 2027+). Revit itself is NOT needed to build.
param(
    # Default: Revit 2025 (2025.0 - 2025.5 share one API). Add others if needed, e.g. -RevitVersions 2024,2025,2026
    [int[]]$RevitVersions = @(2025),
    [switch]$SelfContained
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$sdks = (& dotnet --list-sdks) -join "`n"
foreach ($v in $RevitVersions) {
    if ($v -ge 2027 -and $sdks -notmatch '(?m)^1\d\.') {
        Write-Warning "Skipping Revit $v add-in: needs the .NET 10 SDK."
        continue
    }
    Write-Host "== Add-in for Revit $v" -ForegroundColor Cyan
    dotnet build src\RevitRequest.Addin -c Release -p:RevitVersion=$v
    if ($LASTEXITCODE) { throw "Add-in build for Revit $v failed" }
}

foreach ($app in 'RevitRequest.Gui', 'RevitRequest.Cli') {
    Write-Host "== $app" -ForegroundColor Cyan
    if ($SelfContained) {
        dotnet publish src\$app -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
    } else {
        dotnet publish src\$app -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
    }
    if ($LASTEXITCODE) { throw "$app publish failed" }
}

Write-Host "`nDone. Start .\dist\RevitRequestGui.exe (or run .\dist\revitrequest.exe install for the CLI)." -ForegroundColor Green
