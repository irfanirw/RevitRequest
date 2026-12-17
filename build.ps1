# Builds everything into .\dist :
#   dist\revitrequest.exe          self-contained CLI (no .NET install needed)
#   dist\Addin\<year>\*.dll        Revit add-in, one build per Revit version
# Requires the .NET 8 SDK (and .NET 10 SDK for Revit 2027+). Revit itself is NOT needed to build.
param(
    [int[]]$RevitVersions = @(2022, 2023, 2024, 2025, 2026, 2027)
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$sdks = (& dotnet --list-sdks) -join "`n"
foreach ($v in $RevitVersions) {
    if ($v -ge 2027 -and $sdks -notmatch '^1\d\.') {
        Write-Warning "Skipping Revit $v add-in: needs the .NET 10 SDK."
        continue
    }
    Write-Host "== Add-in for Revit $v" -ForegroundColor Cyan
    dotnet build src\RevitRequest.Addin -c Release -p:RevitVersion=$v
    if ($LASTEXITCODE) { throw "Add-in build for Revit $v failed" }
}

Write-Host "== CLI" -ForegroundColor Cyan
dotnet publish src\RevitRequest.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist
if ($LASTEXITCODE) { throw "CLI publish failed" }

Write-Host "`nDone. Next: .\dist\revitrequest.exe install" -ForegroundColor Green
