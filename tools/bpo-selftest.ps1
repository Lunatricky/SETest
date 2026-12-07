<#
  SE Blueprint Organizer sandbox self-test (CLI). Never writes a real blueprint, manifest or recipe:
   - copies the built exe to %TEMP%\bpo-sandbox\app with its own settings.json (BlueprintsDir = sandbox\Blueprints\local,
     history = sandbox\Blueprints\.history, IngameScriptsDir = sandbox\scripts),
   - copies a few real blueprints and the FS manifest + recipe.json into the sandbox (read-only from the source),
   - checks the real source blueprints are byte-identical afterwards.
  Usage: powershell -ExecutionPolicy Bypass -File tools\bpo-selftest.ps1 [-Exe src\SETest\bin\Debug\SETest.exe] [-Format auto|zip|7z]
#>
param(
  [string]$Exe = "$PSScriptRoot\..\src\SETest\bin\Debug\SETest.exe",
  [string]$Format = "auto"
)
$ErrorActionPreference = 'Stop'
$script:fail = 0; $script:pass = 0
function Check($name, [bool]$cond, $detail = '') {
  if ($cond) { $script:pass++; Write-Host "PASS  $name" -ForegroundColor Green }
  else { $script:fail++; Write-Host "FAIL  $name $detail" -ForegroundColor Red }
}
function Run([string[]]$a) { $ErrorActionPreference = 'Continue'; $o = & $x @a 2>&1 | ForEach-Object { "$_" } | Out-String; @{ Code = $LASTEXITCODE; Out = $o } }
function Hash($f) { (Get-FileHash $f -Algorithm SHA256).Hash }
function WriteJson($obj, $path) { ($obj | ConvertTo-Json -Depth 6) | Set-Content $path -Encoding UTF8 }

$realBp = "$env:APPDATA\SpaceEngineers\Blueprints\local"
$fsProj = "$env:USERPROFILE\source\repos\FlightSystems\Flight Systems"
$fsDeploy = "$env:APPDATA\SpaceEngineers\IngameScripts\local\Flight Systems\script.cs"
$sources = @('Bushy nuke trigger script', 'H2 Missile_1', 'chip', 'chip_1')
$Exe = (Resolve-Path $Exe).Path
foreach ($b in $sources) { if (-not (Test-Path "$realBp\$b\bp.sbc")) { throw "source blueprint not found: $b" } }
$before = @{}; foreach ($b in $sources) { Get-ChildItem "$realBp\$b" -File | ForEach-Object { $before[$_.FullName] = Hash $_.FullName } }

# ---------------- sandbox ----------------
$sb = Join-Path $env:TEMP 'bpo-sandbox'
if (Test-Path $sb) { Remove-Item $sb -Recurse -Force }
$local = "$sb\Blueprints\local"; $hist = "$sb\Blueprints\.history"
New-Item -ItemType Directory "$sb\app", $local, "$sb\scripts\Flight Systems", "$sb\scripts\GM", "$sb\scripts\CS", "$sb\proj\FS", "$sb\proj\GM", "$sb\proj\CS" | Out-Null
Copy-Item (Join-Path (Split-Path $Exe) '*') "$sb\app" -Exclude settings.json, setest.log, bpindex.json*
Copy-Item $fsDeploy "$sb\scripts\Flight Systems\script.cs"
Set-Content "$sb\scripts\GM\script.cs" "// fake GPS Manager`r`nvoid Main(){}" -Encoding UTF8
Set-Content "$sb\scripts\CS\script.cs" "// fake Combat Systems`r`nvoid Main(){}" -Encoding UTF8
# FS: the real manifest (legacy name setest.json) and recipe, copied; repo points at the real FS repo for the git stamp (read-only)
$fsm = Get-Content "$fsProj\setest.json" -Raw | ConvertFrom-Json
$fsm | Add-Member -NotePropertyName repo -NotePropertyValue "$env:USERPROFILE\source\repos\FlightSystems" -Force
WriteJson $fsm "$sb\proj\FS\setest.json"
Copy-Item "$fsProj\recipe.json" "$sb\proj\FS\recipe.json"
# GM: new manifest name, no recipe.json (recipe steps must be skipped, not errors)
WriteJson ([ordered]@{ code = 'GM'; name = 'GPS Manager'; pbTag = '[GM]'; deploy = 'GM'; repo = "$env:USERPROFILE\source\repos\FlightSystems"; customData = @('GPS Manager'); ownsWholePbCustomData = $false }) "$sb\proj\GM\blueprint-organizer.json"
WriteJson ([ordered]@{ code = 'CS'; name = 'Combat Systems'; pbTag = '[CS]'; deploy = 'CS'; repo = "$env:USERPROFILE\source\repos\FlightSystems"; customData = @('Combat*'); ownsWholePbCustomData = $false }) "$sb\proj\CS\blueprint-organizer.json"
WriteJson ([ordered]@{
  BlueprintsDir = $local; BackupDir = "$sb\Blueprints\_setest-backup"; IngameScriptsDir = "$sb\scripts"; TestPrefix = 'TEST-'; StableMs = 800; MaxScriptChars = 100000
  WatcherCustomData = 'none'; GitExe = 'git'; WatcherOnWithWindow = $false; SnapshotsPerFamily = 2; SnapshotFormat = $Format
  ProjectFolders = @("$sb\proj\FS", "$sb\proj\GM", "$sb\proj\CS")
}) "$sb\app\settings.json"
$x = "$sb\app\SETest.exe"
New-Item -ItemType Directory "$local\Ships", "$local\Drones", "$local\Missiles", "$local\Weapons\Old", "$local\_setest-backup" -Force | Out-Null
Copy-Item "$realBp\Bushy nuke trigger script" "$local\Ships\Bushy" -Recurse
Copy-Item "$realBp\Bushy nuke trigger script" "$local\Drones\Survey Drone" -Recurse
Copy-Item "$realBp\H2 Missile_1" "$local\Missiles\H2 Missile_1" -Recurse
Copy-Item "$realBp\chip" "$local\Weapons\chip" -Recurse
Copy-Item "$realBp\chip_1" "$local\Weapons\chip_1" -Recurse
Copy-Item "$realBp\chip" "$local\Weapons\Old\chip copy" -Recurse
Copy-Item "$realBp\chip" "$local\_setest-backup\chip" -Recurse
Write-Host "Sandbox: $sb  (format $Format)"

# ---------------- library ----------------
$r = Run @('lib')
Check "lib runs" ($r.Code -eq 0) $r.Out
Check "lib lists nested folders" ($r.Out -match 'Ships/Bushy' -and $r.Out -match 'Weapons/Old/chip copy' -and $r.Out -match 'Missiles/H2 Missile_1') $r.Out
Check "lib skips _setest-backup" ($r.Out -notmatch '_setest-backup') $r.Out
Check "lib counts 6 blueprints" ($r.Out -match '6 blueprint\(s\)') $r.Out

$r = Run @('dupes')
Check "dupes: exact chip / chip copy" ($r.Out -match 'EXACT chip' -and $r.Out -match 'Weapons/Old/chip copy') $r.Out
Check "dupes: Bushy and Survey Drone are exact (same grid, different names)" ($r.Out -match '(?s)EXACT (Bushy|Survey Drone).*(Drones/Survey Drone|Ships/Bushy)') $r.Out
Write-Host $r.Out

# ---------------- tag PBs (legacy push --pick; it snapshots to .history now) ----------------
$r = Run @('push', 'FS', '--blueprint', "$local\Ships\Bushy", '--pick', '#0')
Check "legacy push tags Bushy PB with [FS]" ($r.Code -eq 0) $r.Out
Check "legacy push snapshotted to .history (no _setest-backup)" ((Test-Path $hist) -and -not (Test-Path "$sb\Blueprints\_setest-backup")) $r.Out
$r = Run @('push', 'FS', '--blueprint', "$local\Missiles\H2 Missile_1", '--pick', '#0')
Check "legacy push tags H2 Missile_1 PB with [FS]" ($r.Code -eq 0) $r.Out
$r = Run @('push', 'GM', '--blueprint', "$local\Drones\Survey Drone", '--pick', '#0')
Check "legacy push tags Survey Drone PB with [GM]" ($r.Code -eq 0) $r.Out

# ---------------- Update scripts: preview, fresh install ----------------
$sbc = "$local\Ships\Bushy\bp.sbc"
$h0 = Hash $sbc
$r = Run @('update', 'Ships/Bushy', '--dry-run')
Check "update --dry-run previews" ($r.Code -eq 0 -and $r.Out -match 'PREVIEW' -and $r.Out -match 'Fill default') $r.Out
Check "dry run writes nothing" ((Hash $sbc) -eq $h0)
$r = Run @('update', 'Ships/Bushy')
Check "update Bushy" ($r.Code -eq 0 -and $r.Out -match 'UPDATED') $r.Out
$t = [IO.File]::ReadAllText($sbc)
Check "script stamped FS in file" ($t -match '// FS [0-9a-f]{7}')
Check "fresh install wrote [Toggles] and [Params]" ($t -match '\[Toggles\]' -and $t -match '\[Params\]')
Check "bp.sbcB5 deleted" (-not (Test-Path "$sbc`B5"))
$sc = Get-Content "$local\Ships\Bushy\setest-bp.json" -Raw | ConvertFrom-Json
Check "sidecar records FS push with fresh sections" ($sc.lastPushed.FS.sha -and @($sc.lastPushed.FS.freshSections).Count -ge 2) ($sc | ConvertTo-Json -Depth 5)
$snaps = @(Get-ChildItem $hist -Recurse -Include *.zip, *.7z)
Check "snapshots compressed in Blueprints\.history" ($snaps.Count -ge 1) ($snaps | Out-String)

# player value + foreign section, then update again: player value kept, nothing else lost
$recipe = Get-Content "$sb\proj\FS\recipe.json" -Raw | ConvertFrom-Json
$paramsBody = ($recipe.setups.Minimal.customData | Where-Object { $_.section -eq 'Params' }).text
$key = (($paramsBody -split "`n") | Where-Object { $_ -match '^\s*[^;#=\[][^=]*=' } | Select-Object -First 1).Split('=')[0].Trim()
$t = [IO.File]::ReadAllText($sbc)
$t2 = [regex]::Replace($t, '(\[Params\][^<]*?\n)' + [regex]::Escape($key) + '=[^\n<]*', ('$1' + $key + '=777'), 1)
$t2 = $t2.Replace('[Toggles]', "[Combat Systems]`nArmed=true`n`n[Toggles]")
Check "test edit applied (player value + foreign section)" ($t2 -ne $t -and $t2 -match "$([regex]::Escape($key))=777")
[IO.File]::WriteAllText($sbc, $t2, (New-Object Text.UTF8Encoding $false))
$r = Run @('update', 'Ships/Bushy')
Check "second update" ($r.Code -eq 0 -and $r.Out -match 'UPDATED') $r.Out
$t = [IO.File]::ReadAllText($sbc)
Check "player value kept ($key=777)" ($t -match "$([regex]::Escape($key))=777")
Check "foreign section left in place by Update scripts" ($t -match '\[Combat Systems\]')
$sc = Get-Content "$local\Ships\Bushy\setest-bp.json" -Raw | ConvertFrom-Json
Check "not a fresh install the second time" (-not $sc.lastPushed.FS.freshSections) ($sc.lastPushed.FS | ConvertTo-Json)

# ---------------- Static test (read-only) ----------------
$h1 = Hash $sbc; $sch = Hash "$local\Ships\Bushy\setest-bp.json"
$r = Run @('static-test', 'Ships/Bushy')
Check "static test runs" ($r.Code -eq 0 -or $r.Code -eq 2) $r.Out
Check "static: tagged PB holds the FS script" ($r.Out -match '\[FS\] Tagged PBs contain a script: [^\r\n]*\([0-9a-f]{7}') $r.Out
Check "static: foreign section flagged for review" ($r.Out -match 'Combat Systems\], owned by CS') $r.Out
Check "static: INI defaults skipped (not a fresh install)" ($r.Out -match 'INI default validation: skipped: not a fresh install') $r.Out
Check "static test wrote nothing" ((Hash $sbc) -eq $h1 -and (Hash "$local\Ships\Bushy\setest-bp.json") -eq $sch)
Write-Host $r.Out

# ---------------- optional recipe (GM has none) ----------------
$r = Run @('update', 'Drones/Survey Drone')
Check "update without recipe.json succeeds" ($r.Code -eq 0 -and $r.Out -match 'UPDATED' -and $r.Out -match 'no recipe.json') $r.Out
$r = Run @('static-test', 'Drones/Survey Drone')
Check "static: recipe skipped, not an error" ($r.Code -eq 0 -and $r.Out -match 'Recipe: skipped: GPS Manager has no recipe.json') $r.Out

# ---------------- bulk update from the script view ----------------
$r = Run @('update', '--all-with', 'FS')
Check "bulk: every FS grid updated independently" ($r.Code -eq 0 -and $r.Out -match 'Ships/Bushy: UPDATED' -and $r.Out -match 'Missiles/H2 Missile_1: UPDATED' -and $r.Out -match '2 updated') $r.Out
$r = Run @('update', '--all-with', 'FS', '--exclude', 'Missiles/H2 Missile_1')
Check "bulk: unticked grid excluded" ($r.Out -match '1 updated' -and $r.Out -notmatch 'H2 Missile_1: UPDATED') $r.Out
Write-Host $r.Out

# ---------------- failure restores from the snapshot ----------------
# a PB holding another script's stamp is skipped unless --force; force + broken script path is not easy to fake, so check the skip
$r = Run @('update', 'Drones/Survey Drone', '--code', 'FS')
Check "grid without an FS tag is skipped, not failed" ($r.Out -match 'SKIPPED' -and $r.Out -match 'no PB tagged \[FS\]') $r.Out

# ---------------- history, retention, restore ----------------
$r = Run @('history')
Check "history lists snapshots" ($r.Code -eq 0 -and $r.Out -match 'Before Update scripts') $r.Out
$perFam = Get-ChildItem $hist -Directory | ForEach-Object { @(Get-ChildItem $_.FullName -Include *.zip, *.7z -Recurse).Count }
Check "retention: at most 2 per family" (($perFam | Measure-Object -Maximum).Maximum -le 2) ($perFam -join ',')
$cur = Hash $sbc
[IO.File]::WriteAllText($sbc, 'broken')
$bushySnap = (Run @('history')).Out -split "`n" | Where-Object { $_ -match '\[Ships/Bushy\]' } | Select-Object -First 1
$bid = ([regex]::Match($bushySnap, '\s(\S+/\S+)\s')).Groups[1].Value
$r = Run @('restore', $bid)
Check "restore puts a snapshot back" ($r.Code -eq 0 -and (Get-Content $sbc -Raw) -ne 'broken') $r.Out

# ---------------- move keeps source paths, delete snapshots first ----------------
WriteJson ([ordered]@{ family = 'chip'; source = 'Weapons/chip'; scripts = @(); tags = @() }) "$local\Weapons\chip_1\setest-bp.json"
$r = Run @('move', 'Weapons/chip', 'Archive')
Check "move" ($r.Code -eq 0 -and (Test-Path "$local\Archive\chip\bp.sbc") -and $r.Out -match '1 sidecar source') $r.Out
Check "source path follows the move" ((Get-Content "$local\Weapons\chip_1\setest-bp.json" -Raw) -match 'Archive/chip')
$r = Run @('delete', 'Weapons/Old/chip copy')
Check "delete without --yes only plans" ($r.Code -eq 2 -and (Test-Path "$local\Weapons\Old\chip copy")) $r.Out
$r = Run @('delete', 'Weapons/Old/chip copy', '--yes')
Check "delete with snapshot" ($r.Code -eq 0 -and -not (Test-Path "$local\Weapons\Old\chip copy") -and $r.Out -match 'snapshot') $r.Out

# ---------------- real blueprints untouched ----------------
$same = $true; foreach ($k in $before.Keys) { if (-not (Test-Path $k) -or (Hash $k) -ne $before[$k]) { $same = $false; Write-Host "changed: $k" } }
Check "real source blueprints unchanged" $same
Check "no .history next to the real local" (-not (Test-Path "$env:APPDATA\SpaceEngineers\Blueprints\.history")) "a real .history exists (made by the app itself, not by this test?)"

Write-Host ""
Write-Host "$script:pass passed, $script:fail failed  (sandbox kept: $sb)"
exit $script:fail
