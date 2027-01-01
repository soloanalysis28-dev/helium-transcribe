# Helium Transcribe — build the unsigned Microsoft Store .msix (Alpha 10).
# Run on Windows (CI windows-latest or Halo's PC) from the repo root:
#   pwsh packaging/build-msix.ps1
# Self-contained publish (bundles the .NET 8 runtime, win-x64) with the
# Store flag on, so the GitHub updater is disabled in this build.
# Output: HeliumTranscribe-Store.msix (unsigned — the Store re-signs it).
# Identity placeholders in AppxManifest.xml must be replaced with the
# Partner Center values before a real submission upload.
$ErrorActionPreference = "Stop"

$staging = "msix-staging"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }

dotnet publish src/HeliumTranscribe.App -c Release -r win-x64 `
  --self-contained true -p:StoreBuild=true -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Copy-Item packaging/AppxManifest.xml "$staging/AppxManifest.xml"
New-Item -ItemType Directory -Force "$staging/Assets" | Out-Null
# Logo PNGs ship as .b64 in git (text-only push route); decode them here.
Get-ChildItem packaging/Assets/*.png.b64 | ForEach-Object {
  $name = $_.Name -replace '\.b64$', ''
  [IO.File]::WriteAllBytes("$staging/Assets/$name",
    [Convert]::FromBase64String([IO.File]::ReadAllText($_.FullName)))
}

$makeappx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" |
  Sort-Object FullName -Descending | Select-Object -First 1
if (-not $makeappx) { throw "makeappx.exe not found (Windows SDK missing)" }

& $makeappx.FullName pack /d $staging /p HeliumTranscribe-Store.msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed" }
Write-Host "Built HeliumTranscribe-Store.msix (unsigned; Store re-signs)."
