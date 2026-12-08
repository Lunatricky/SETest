<#
  Publishes SE Blueprint Organizer:
    1. builds the solution in Release (newest Visual Studio msbuild, VS 2022 preferred),
    2. runs the unit tests (a failing test stops the publish),
    3. lays the folder out in publish\SEBlueprintOrganizer (app files at the top; the data\ folder is created by the app on its first run),
    4. zips it to publish\SEBlueprintOrganizer-<version>-<date>.zip (unzip anywhere; updating keeps data\),
    5. deploys that folder to your own copy (-Dest). data\ in the destination is never overwritten. When the destination has no data\ yet,
       the settings are carried over from -CarryFrom (an older copy) by COPYING; the older folder is never modified.
  Usage: powershell -ExecutionPolicy Bypass -File tools\publish.ps1 [-Dest C:\Users\Morto\Tools\SEBlueprintOrganizer] [-CarryFrom C:\Users\Morto\Tools\SETest]
                                                                     [-NoDeploy] [-SkipTests] [-Config Release]
#>
param(
  [string]$Dest = "$env:USERPROFILE\Tools\SEBlueprintOrganizer",
  [string]$CarryFrom = "$env:USERPROFILE\Tools\SETest",
  [string]$Config = "Release",
  [switch]$NoDeploy,
  [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw "vswhere not found: $vswhere" }
$msb = & $vswhere -latest -version "[17.0,18.0)" -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if (-not $msb) {
  $msb = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
  if (-not $msb) { throw "No msbuild found" }
  Write-Warning "VS 2022 msbuild not found; using $msb"
}

# ---- 1. build ----
Write-Host "== build ($Config): $msb"
& $msb "$root\SEBlueprintOrganizer.sln" /restore /p:Configuration=$Config /m /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }
$out = Join-Path $root "src\SEBlueprintOrganizer\bin\$Config"

# ---- 2. unit tests ----
if ($SkipTests) { Write-Warning "unit tests skipped" }
else {
  $tests = Join-Path $root "tests\SEBlueprintOrganizer.Core.Tests\bin\$Config\SEBlueprintOrganizer.Core.Tests.exe"
  Write-Host "== unit tests: $tests"
  $o = & $tests 2>&1 | ForEach-Object { "$_" }
  $o | Where-Object { $_ -match '^FAIL' } | ForEach-Object { Write-Host $_ -ForegroundColor Red }
  $summary = $o | Where-Object { $_ -match '\d+ passed, \d+ failed' } | Select-Object -Last 1
  Write-Host $summary
  if ($LASTEXITCODE -ne 0) { throw "unit tests failed ($LASTEXITCODE): the publish is stopped" }
}

# ---- 3. lay out the folder ----
$version = ([xml](Get-Content "$root\src\SEBlueprintOrganizer\SEBlueprintOrganizer.csproj")).Project.PropertyGroup.Version | Select-Object -First 1
$pub = Join-Path $root 'publish'
$stage = Join-Path $pub 'SEBlueprintOrganizer'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Get-ChildItem $out -File | Where-Object { $_.Extension -notin '.pdb' -and $_.Name -notin 'settings.json', 'bpindex.json', 'workshop-titles.json', 'bpo.log', 'setest.log', 'setest.exe', 'setest.exe.config' } |
  ForEach-Object { Copy-Item $_.FullName -Destination $stage -Force }
Copy-Item "$root\README.md" $stage -Force
Write-Host "== folder: $stage"
Get-ChildItem $stage | ForEach-Object { Write-Host ("   {0,-45} {1,10:N0} bytes" -f $_.Name, $_.Length) }

# ---- 4. zip ----
$zip = Join-Path $pub ("SEBlueprintOrganizer-{0}-{1:yyyyMMdd}.zip" -f $version, (Get-Date))
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
Write-Host ("== zip: {0} ({1:N0} bytes)" -f $zip, (Get-Item $zip).Length)

# ---- 5. deploy to your own copy ----
if ($NoDeploy) { Write-Host "-NoDeploy: nothing deployed"; return }
function Running($folder) { @(Get-Process SEBlueprintOrganizer, bpo -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($folder, [StringComparison]::OrdinalIgnoreCase) }) }
foreach ($p in (Running $Dest)) {
  Write-Host "running from $Dest (pid $($p.Id)); asking it to close..."
  [void]$p.CloseMainWindow()          # window mode: closes normally and stops its watcher
  [void]$p.WaitForExit(8000)
}
$still = Running $Dest
if ($still) { throw "SE Blueprint Organizer is still running from $Dest (pid $($still.Id -join ', ')). Close it (or Ctrl+C a 'bpo watch' console), then publish again." }
New-Item -ItemType Directory -Force -Path $Dest | Out-Null
Get-ChildItem $stage -File | ForEach-Object { Copy-Item $_.FullName -Destination $Dest -Force }
$data = Join-Path $Dest 'data'
if (-not (Test-Path $data)) {
  New-Item -ItemType Directory -Force -Path $data | Out-Null
  if ($CarryFrom -and (Test-Path $CarryFrom)) {
    # copy only (the older folder is never touched): its settings and caches, the log under its new name
    foreach ($f in 'settings.json', 'bpindex.json', 'workshop-titles.json') {
      $src = @("$CarryFrom\data\$f", "$CarryFrom\$f") | Where-Object { Test-Path $_ } | Select-Object -First 1
      if ($src) { Copy-Item $src "$data\$f"; Write-Host "carried over $f from $src" }
    }
    $log = @("$CarryFrom\data\bpo.log", "$CarryFrom\bpo.log", "$CarryFrom\setest.log") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($log) { Copy-Item $log "$data\bpo.log"; Write-Host "carried over the log from $log (now data\bpo.log)" }
  }
}
if (-not (Test-Path "$data\settings.json")) {
  & (Join-Path $Dest 'SEBlueprintOrganizer.exe') config | Out-Null   # first run writes the default settings.json into data\
  Write-Host "Created $data\settings.json"
}
Write-Host "== published to $Dest (data\ kept as it was)"
Write-Host "   zip: $zip"
