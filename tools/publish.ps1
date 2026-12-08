<#
  Builds SEBlueprintOrganizer with the newest Visual Studio msbuild (VS 2022 preferred) and copies it to the portable folder.
  settings.json and setest.log in the destination are never overwritten.
  Usage: powershell -ExecutionPolicy Bypass -File tools\publish.ps1 [-Dest C:\Users\Morto\Tools\SETest] [-Config Release]
#>
param(
  [string]$Dest = "$env:USERPROFILE\Tools\SETest",
  [string]$Config = "Release"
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
Write-Host "msbuild: $msb"
& $msb "$root\SEBlueprintOrganizer.sln" /restore /p:Configuration=$Config /m /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }

$out = Join-Path $root "src\SEBlueprintOrganizer\bin\$Config"
$running = @(Get-Process SEBlueprintOrganizer, SETest, bpo, setest -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Dest, [StringComparison]::OrdinalIgnoreCase) })
foreach ($p in $running) {
  Write-Host "SEBlueprintOrganizer is running from $Dest (pid $($p.Id)); asking it to close..."
  [void]$p.CloseMainWindow()          # window mode: closes normally and stops its watcher
  [void]$p.WaitForExit(8000)
}
$still = @(Get-Process SEBlueprintOrganizer, SETest, bpo, setest -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Dest, [StringComparison]::OrdinalIgnoreCase) })
if ($still) { throw "SEBlueprintOrganizer is still running from $Dest (pid $($still.Id -join ', ')). Close it (or Ctrl+C a 'bpo watch' console), then publish again." }
New-Item -ItemType Directory -Force -Path $Dest | Out-Null
Get-ChildItem $out -File | Where-Object { $_.Name -notin @('settings.json', 'setest.log') } | ForEach-Object { Copy-Item $_.FullName -Destination $Dest -Force }
Write-Host "Published to $Dest"
if (-not (Test-Path (Join-Path $Dest 'settings.json'))) {
  & (Join-Path $Dest 'SEBlueprintOrganizer.exe') config | Out-Null   # first run writes the default settings.json
  Write-Host "Created $Dest\settings.json"
}
