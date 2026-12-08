<#
  SE Blueprint Organizer sandbox self-test (CLI). Never writes a real blueprint, manifest or recipe:
   - copies the built exe to %TEMP%\bpo-sandbox\app with its own settings.json (BlueprintsDir = sandbox\Blueprints\local,
     history = sandbox\Blueprints\.history, IngameScriptsDir = sandbox\scripts),
   - copies a few real blueprints and the FS manifest + recipe.json into the sandbox (read-only from the source),
   - checks the real source blueprints are byte-identical afterwards.
  Usage: powershell -ExecutionPolicy Bypass -File tools\bpo-selftest.ps1 [-Exe src\SEBlueprintOrganizer\bin\Debug\SEBlueprintOrganizer.exe] [-Format auto|zip|7z]
#>
param(
  [string]$Exe = "$PSScriptRoot\..\src\SEBlueprintOrganizer\bin\Debug\SEBlueprintOrganizer.exe",
  [string]$Format = "auto"
)
$ErrorActionPreference = 'Stop'
$script:fail = 0; $script:pass = 0
function Check($name, [bool]$cond, $detail = '') {
  if ($cond) { $script:pass++; Write-Host "PASS  $name" -ForegroundColor Green }
  else { $script:fail++; Write-Host "FAIL  $name $detail" -ForegroundColor Red }
}
$env:BPO_NO_PROMPT = '1'   # never wait for an answer in the sandbox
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
$x = "$sb\app\SEBlueprintOrganizer.exe"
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

# ---------------- v2: Assign script (untagged PBs) ----------------
Copy-Item "$realBp\Bushy nuke trigger script" "$local\Ships\Bushy v2test" -Recurse
$v2 = "$local\Ships\Bushy v2test\bp.sbc"
$r = Run @('pbs', 'Ships/Bushy v2test')
Check "pbs lists an untagged PB" ($r.Code -eq 0 -and $r.Out -match '#0\s' -and $r.Out -match 'untagged') $r.Out
$hv = Hash $v2
$r = Run @('tag', 'Ships/Bushy v2test', '--code', 'FS', '--pb', '#0', '--dry-run')
Check "tag --dry-run previews, writes nothing" ($r.Code -eq 0 -and $r.Out -match 'PREVIEW' -and (Hash $v2) -eq $hv) $r.Out
$r = Run @('tag', 'Ships/Bushy v2test', '--code', 'FS', '--pb', '#0')
Check "tag writes [FS] with a snapshot" ($r.Code -eq 0 -and $r.Out -match 'WRITTEN' -and $r.Out -match 'snapshot' -and ([IO.File]::ReadAllText($v2) -match '\[FS\]')) $r.Out
$r = Run @('pbs', 'Ships/Bushy v2test')
Check "pbs shows FS on #0" ($r.Out -match '#0\s.*FS') $r.Out
$hv = Hash $v2
$r = Run @('tag', 'Ships/Bushy v2test', '--code', 'CS', '--pb', '#0')
Check "a PB with another project's tag: asks (exit 2), nothing written" ($r.Code -eq 2 -and $r.Out -match 'carries FS' -and $r.Out -match '--force' -and (Hash $v2) -eq $hv) $r.Out
$r = Run @('tag', 'Ships/Bushy v2test', '--code', 'CS', '--pb', '#0', '--force')
$t = [IO.File]::ReadAllText($v2)
Check "tag --force replaces the FS tag: PB named 'Programmable Block [CS]'" ($r.Code -eq 0 -and $r.Out -match 'WRITTEN' -and $t -match '<CustomName>Programmable Block \[CS\]</CustomName>' -and $t -notmatch '\[FS\]') $r.Out
$r = Run @('tag', 'Ships/Bushy v2test', '--code', 'FS', '--pb', '#0', '--force')
Check "tag back to FS" ($r.Code -eq 0 -and ([IO.File]::ReadAllText($v2) -match '<CustomName>Programmable Block \[FS\]</CustomName>')) $r.Out
$r = Run @('update', 'Ships/Bushy v2test')
Check "Update scripts finds the newly tagged PB" ($r.Code -eq 0 -and $r.Out -match 'UPDATED') $r.Out

# ---------------- v2: projection cleaner ----------------
New-Item -ItemType Directory "$local\Synthetic\Carrier" -Force | Out-Null
$blk = { param($t, $s, $x) "<MyObjectBuilder_CubeBlock xsi:type=`"$t`"><SubtypeName>$s</SubtypeName><Min x=`"$x`" y=`"0`" z=`"0`" /><BlockOrientation Forward=`"Forward`" Up=`"Up`" /><ColorMaskHSV x=`"0`" y=`"0`" z=`"0`" /></MyObjectBuilder_CubeBlock>" }
$grid = { param($tag, $name, $blocks) "<$tag><SubtypeName /><EntityId>1</EntityId><GridSizeEnum>Small</GridSizeEnum><CubeBlocks>$blocks</CubeBlocks><DisplayName>$name</DisplayName></$tag>" }
$proj = { param($name, $x, $inner) "<MyObjectBuilder_CubeBlock xsi:type=`"MyObjectBuilder_Projector`"><SubtypeName>LargeProjector</SubtypeName><Min x=`"$x`" y=`"1`" z=`"0`" /><CustomName>$name</CustomName><ProjectedGrids>$inner</ProjectedGrids><KeepProjection>true</KeepProjection></MyObjectBuilder_CubeBlock>" }
$bomblet = & $grid 'MyObjectBuilder_CubeGrid' 'Bomblet' ((& $blk 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 0) + (& $blk 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 1))
$missile = & $grid 'MyObjectBuilder_CubeGrid' 'Missile' ((& $blk 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 0) + (& $proj 'Inner printer' 1 $bomblet))
$carrier = & $grid 'CubeGrid' 'Carrier' ((& $blk 'MyObjectBuilder_CubeBlock' 'LargeBlockArmorBlock' 0) + (& $proj 'Printer' 2 $missile))
$xml = "<?xml version=`"1.0`"?>`n<Definitions xmlns:xsd=`"http://www.w3.org/2001/XMLSchema`" xmlns:xsi=`"http://www.w3.org/2001/XMLSchema-instance`"><ShipBlueprints><ShipBlueprint xsi:type=`"MyObjectBuilder_ShipBlueprintDefinition`"><Id Type=`"MyObjectBuilder_ShipBlueprintDefinition`" Subtype=`"Carrier`" /><DisplayName>Morto</DisplayName><CubeGrids>$carrier</CubeGrids></ShipBlueprint></ShipBlueprints></Definitions>"
[IO.File]::WriteAllText("$local\Synthetic\Carrier\bp.sbc", $xml, (New-Object Text.UTF8Encoding $false))
New-Item -ItemType Directory "$local\Synthetic\Carrier 2" -Force | Out-Null
[IO.File]::WriteAllText("$local\Synthetic\Carrier 2\bp.sbc", $xml, (New-Object Text.UTF8Encoding $false))
$r = Run @('projections', 'Synthetic/Carrier')
Check "projections lists the nested projector" ($r.Code -eq 0 -and $r.Out -match '2 projector\(s\), 2 holding a projection, 1 nested') $r.Out
$hc = Hash "$local\Synthetic\Carrier\bp.sbc"
$r = Run @('clean-projections', 'Synthetic/Carrier', '--dry-run')
Check "clean-projections --dry-run writes nothing" ($r.Code -eq 0 -and $r.Out -match 'PREVIEW' -and (Hash "$local\Synthetic\Carrier\bp.sbc") -eq $hc) $r.Out
$r = Run @('clean-projections', 'Synthetic/Carrier')
Check "nested projection cleared with a snapshot" ($r.Code -eq 0 -and $r.Out -match 'WRITTEN' -and $r.Out -match 'snapshot') $r.Out
$r = Run @('projections', 'Synthetic/Carrier')
Check "outer projection kept, nested gone" ($r.Out -match '2 projector\(s\), 1 holding a projection, 0 nested') $r.Out

# ---------------- v2: compare ----------------
$r = Run @('compare', 'Ships/Bushy', 'Drones/Survey Drone')
Check "compare: Bushy and Survey Drone are the same build" ($r.Code -eq 0 -and $r.Out -match 'same build') $r.Out
$r = Run @('compare', 'Ships/Bushy', 'Weapons/chip_1')
Check "compare: different blueprints reported (exit 2)" ($r.Code -eq 2 -and $r.Out -match 'different:' -and $r.Out -match 'Grids:') $r.Out
$snapLine = (Run @('history')).Out -split "`n" | Where-Object { $_ -match 'Before Clear projections' } | Select-Object -First 1
$sid = ([regex]::Match($snapLine, '\s(\S+/\S+)\s')).Groups[1].Value
$r = Run @('compare', 'Synthetic/Carrier', '--snapshot', $sid)
Check "compare with a snapshot shows the removed projection" ($r.Code -eq 2 -and $r.Out -match 'only in A' -and $r.Out -match 'Bomblet') $r.Out

# ---------------- v2: thumbnails ----------------
Add-Type -AssemblyName System.Drawing
$png = "$sb\thumb-test.png"
$bmp = New-Object System.Drawing.Bitmap 64, 36; $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::SteelBlue); $g.Dispose(); $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
$r = Run @('thumb', 'Ships/Bushy v2test', '--set', $png)
Check "thumb --set replaces thumb.png with a snapshot" ($r.Code -eq 0 -and $r.Out -match 'WRITTEN' -and (Hash "$local\Ships\Bushy v2test\thumb.png") -eq (Hash $png)) $r.Out
$r = Run @('thumb', 'Synthetic/Carrier')
Check "thumb reports a missing thumb.png (exit 2)" ($r.Code -eq 2) $r.Out
$r = Run @('lib', '--no-thumb')
Check "lib --no-thumb lists Synthetic/Carrier" ($r.Out -match 'Synthetic/Carrier') $r.Out
$wj = "$local\Ships\Bushy v2test\thumb-workshop.jpg"
$r = Run @('thumb', 'Ships/Bushy v2test', '--workshop-jpg')
$jb = if (Test-Path $wj) { [IO.File]::ReadAllBytes($wj) } else { @() }
Check "thumb --workshop-jpg writes a JPG under 2 MB" ($r.Code -eq 0 -and $jb.Length -gt 3 -and $jb[0] -eq 0xFF -and $jb[1] -eq 0xD8 -and $jb.Length -lt 2MB -and $r.Out -match 'quality 90') $r.Out
Check "thumb --workshop-jpg leaves thumb.png as it is" ((Hash "$local\Ships\Bushy v2test\thumb.png") -eq (Hash $png))
$r = Run @('thumb', 'Synthetic/Carrier', '--workshop-jpg')
Check "workshop jpg without thumb.png: exit 2" ($r.Code -eq 2 -and $r.Out -match 'no thumb.png') $r.Out

# ---------------- v3: rename ----------------
$bin = Split-Path $Exe
Check "build makes SEBlueprintOrganizer.exe, bpo.exe and setest.exe" ((Test-Path "$bin\SEBlueprintOrganizer.exe") -and (Test-Path "$bin\bpo.exe") -and (Test-Path "$bin\setest.exe"))
foreach ($alias in 'bpo.exe', 'setest.exe') {
  $xa = "$sb\app\$alias"
  $o = & $xa help 2>&1 | Out-String
  Check "$alias runs and shows the bpo command line" ($LASTEXITCODE -eq 0 -and $o -match 'SE Blueprint Organizer \(bpo, alias setest\)' -and $o -match 'bpo tag') $o
}

# ---------------- v2: legacy _setest-backup (read only) and import ----------------
$lb = "$sb\Blueprints\_setest-backup"
New-Item -ItemType Directory "$lb\chip\20261101-101010", "$lb\_deleted" -Force | Out-Null
Copy-Item "$realBp\chip\bp.sbc" "$lb\chip\20261101-101010\bp.sbc"
Set-Content "$lb\chip\setest-bp-20261101-101010.json" '{"family":"chip"}' -Encoding ASCII
$gone = "$sb\gone\Retired ship"; New-Item -ItemType Directory $gone -Force | Out-Null; Copy-Item "$realBp\chip_1\bp.sbc" "$gone\bp.sbc"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($gone, "$lb\_deleted\Retired ship-20261103-111111.zip")
WriteJson ([ordered]@{ deleted = @([ordered]@{ name = 'Retired ship'; path = "$local\Retired ship"; zip = "$lb\_deleted\Retired ship-20261103-111111.zip"; deletedAt = '2026-11-03T11:11:11Z'; expiresAt = '2026-11-10T00:00:00Z'; bytes = 1; zipBytes = 1; files = 1 }) }) "$lb\_deleted\deleted.json"
$tree = { (Get-ChildItem $lb -Recurse -File | Sort-Object FullName | ForEach-Object { $_.FullName + '|' + (Hash $_.FullName) + '|' + $_.LastWriteTimeUtc.Ticks }) -join "`n" }
$t0 = & $tree
$r = Run @('legacy')
Check "legacy lists folder copy, deleted zip and sidecar copy" ($r.Code -eq 0 -and $r.Out -match '1 folder copies, 1 deleted-blueprint zips, 1 sidecar copies') $r.Out
$r = Run @('legacy', 'import')
Check "legacy import without --yes only plans (exit 2)" ($r.Code -eq 2 -and $r.Out -match 'would be imported') $r.Out
$r = Run @('legacy', 'import', '--yes')
Check "legacy import adds the deleted blueprint" ($r.Code -eq 0 -and $r.Out -match 'imported\s+deleted\s+_deleted\\Retired ship') $r.Out
$r = Run @('history')
Check "history shows the imported snapshot under its original date" ($r.Out -match '2026-11-03 \d\d:11:11\s+Retired ship/.*Imported from _setest-backup') $r.Out
$r = Run @('legacy', 'import', '--yes')
Check "second import imports nothing again" ($r.Out -match '0 backup\(s\) imported') $r.Out
$r = Run @('deleted', 'purge')
Check "deleted purge is off" ($r.Code -eq 0 -and $r.Out -match 'Purge is off') $r.Out
$r = Run @('deleted', 'restore', 'Retired ship')
Check "deleted restore from the legacy zip keeps the zip" ($r.Code -eq 0 -and (Test-Path "$local\Retired ship\bp.sbc") -and (Test-Path "$lb\_deleted\Retired ship-20261103-111111.zip")) $r.Out
Check "_setest-backup unchanged by list, import, purge and restore" ((& $tree) -eq $t0)
# left untagged for the GUI shots (Assign script dialog)
Copy-Item "$realBp\Bushy nuke trigger script" "$local\Ships\Bushy fresh" -Recurse
# carries CS, for the GUI shots (tag-replace confirmation when assigning FS)
Copy-Item "$realBp\Bushy nuke trigger script" "$local\Ships\Bushy cs" -Recurse
$r = Run @('tag', 'Ships/Bushy cs', '--code', 'CS', '--pb', '#0')
Check "setup: Bushy cs tagged [CS]" ($r.Code -eq 0 -and ([IO.File]::ReadAllText("$local\Ships\Bushy cs\bp.sbc") -match '<CustomName>Programmable Block \[CS\]</CustomName>')) $r.Out

# ---------------- v5: several scripts at once (FS + CS) ----------------
# the duplicated PB still holds the FS program, so --force is needed for the CS script to overwrite it (the normal guard)
$two = "$local\Ships\Bushy two"
Copy-Item "$local\Ships\Bushy v2test" $two -Recurse
Remove-Item "$two\setest-bp.json" -Force -ErrorAction SilentlyContinue
$t = [IO.File]::ReadAllText("$two\bp.sbc")
$m = [regex]::Match($t, '<MyObjectBuilder_CubeBlock xsi:type="MyObjectBuilder_MyProgrammableBlock"[^>]*>.*?</MyObjectBuilder_CubeBlock>', 'Singleline')
Check "setup: found the PB block to duplicate" $m.Success
$dup = $m.Value -replace '<Min x="-?\d+"', '<Min x="9"' -replace '<EntityId>\d+</EntityId>', '<EntityId>777001</EntityId>'
[IO.File]::WriteAllText("$two\bp.sbc", $t.Replace($m.Value, $m.Value + $dup))
$r = Run @('tag', 'Ships/Bushy two', '--code', 'CS', '--pb', '#1', '--force')
Check "setup: Bushy two has an FS PB and a CS PB" ($r.Code -eq 0) $r.Out
$r = Run @('pbs', 'Ships/Bushy two')
Check "pbs lists #0 FS and #1 CS" ($r.Out -match '#0\s.*FS' -and $r.Out -match '#1\s.*CS') $r.Out
$r = Run @('lib', '--code', 'FS,CS')
Check "lib --code FS,CS lists only the grid with both" ($r.Out -match 'Bushy two' -and $r.Out -notmatch 'Bushy cs' -and $r.Out -match '1 blueprint') $r.Out
$r = Run @('lib', '--code', 'FS,CS', '--any')
Check "lib --code FS,CS --any lists grids with either" ($r.Out -match 'Bushy two' -and $r.Out -match 'Bushy cs' -and $r.Out -match 'Bushy v2test') $r.Out
$r = Run @('update', '--all-with', 'FS,CS', '--force', '--dry-run')
Check "update --all-with FS,CS (all of them) dry run: only Bushy two, both scripts" ($r.Code -eq 0 -and $r.Out -match 'Ships/Bushy two: PREVIEW' -and $r.Out -notmatch 'Bushy cs: ' -and $r.Out -match '\n\s+FS\s+Preview' -and $r.Out -match '\n\s+CS\s+Preview' -and $r.Out -match '1 updated \(dry run\)') $r.Out
$h2 = Hash "$two\bp.sbc"
Check "dry run wrote nothing" ((Hash "$two\bp.sbc") -eq $h2)
$snapBefore = @(Get-ChildItem $hist -Recurse -Include *.zip, *.7z).Count
$r = Run @('update', '--all-with', 'FS,CS', '--force')
$snapAfter = @(Get-ChildItem $hist -Recurse -Include *.zip, *.7z).Count
$t2 = [IO.File]::ReadAllText("$two\bp.sbc")
Check "multi-script update: one grid, both scripts stamped" ($r.Code -eq 0 -and $r.Out -match 'Ships/Bushy two: UPDATED' -and $t2 -match '// FS [0-9a-f]{7}' -and $t2 -match '// CS [0-9a-f]{7}' -and $r.Out -match '1 updated') $r.Out
Check "exactly one snapshot for the two scripts" (($snapAfter - $snapBefore) -eq 1) "before $snapBefore after $snapAfter"
$r = Run @('update', '--all-with', 'FS,CS', '--any', '--dry-run')
Check "--any: every grid carrying FS or CS, each with the scripts it carries" ($r.Out -match 'Ships/Bushy two: PREVIEW' -and $r.Out -match 'Ships/Bushy cs: PREVIEW' -and $r.Out -match 'Ships/Bushy v2test: PREVIEW') $r.Out
$r = Run @('update', '--all-with', 'FS,GM')
Check "no grid carries FS and GM: exit 3, nothing written" ($r.Code -eq 3 -and $r.Out -match 'No blueprint carries all of FS, GM') $r.Out
Write-Host $r.Out

# ---------------- v6: bp.sbcB5 check ----------------
$b5root = "$local\B5Test"
New-Item -ItemType Directory "$b5root\NoB5", "$b5root\OldB5", "$b5root\OkB5" -Force | Out-Null
foreach ($n in 'NoB5', 'OldB5', 'OkB5') { Copy-Item "$local\Ships\Bushy\bp.sbc" "$b5root\$n\bp.sbc"; Set-Content "$b5root\$n\bp.sbcB5" 'binary' }
Remove-Item "$b5root\NoB5\bp.sbcB5"
$t0 = (Get-Item "$b5root\OldB5\bp.sbc").LastWriteTimeUtc
(Get-Item "$b5root\OldB5\bp.sbcB5").LastWriteTimeUtc = $t0.AddHours(-2)
(Get-Item "$b5root\OkB5\bp.sbcB5").LastWriteTimeUtc = $t0.AddMinutes(1)
$r = Run @('b5', 'check')
Check "b5 check lists the missing and the stale B5, not the ok one" ($r.Code -eq 0 -and $r.Out -match 'B5Test/NoB5' -and $r.Out -match 'B5Test/OldB5' -and $r.Out -notmatch 'B5Test/OkB5' -and $r.Out -match 'missing\s+B5Test/NoB5' -and $r.Out -match 'older than bp.sbc\s+B5Test/OldB5') $r.Out
$r = Run @('lib', '--missing-b5')
Check "lib --missing-b5 lists both" ($r.Out -match 'B5Test/NoB5' -and $r.Out -match 'B5Test/OldB5' -and $r.Out -notmatch 'B5Test/OkB5') $r.Out
$r = Run @('b5', 'delete-stale', 'B5Test/OkB5', '--yes')
Check "delete-stale on an up-to-date B5 leaves it" ($r.Out -match 'not stale' -and (Test-Path "$b5root\OkB5\bp.sbcB5")) $r.Out
$r = Run @('b5', 'delete-stale', 'B5Test/OldB5', '--dry-run')
Check "delete-stale --dry-run lists only the stale one and deletes nothing" ($r.Code -eq 0 -and $r.Out -match 'would delete stale bp.sbcB5: B5Test/OldB5' -and $r.Out -notmatch 'NoB5' -and (Test-Path "$b5root\OldB5\bp.sbcB5")) $r.Out
$h0 = Hash "$b5root\OldB5\bp.sbc"
$snapB = @(Get-ChildItem $hist -Recurse -Include *.zip, *.7z).Count
$r = Run @('b5', 'delete-stale', 'B5Test/OldB5', '--yes')
$snapA = @(Get-ChildItem $hist -Recurse -Include *.zip, *.7z).Count
Check "delete-stale --yes removes the stale B5 only" ($r.Code -eq 0 -and -not (Test-Path "$b5root\OldB5\bp.sbcB5") -and (Test-Path "$b5root\OkB5\bp.sbcB5") -and $r.Out -match 'WRITTEN') $r.Out
Check "delete-stale leaves bp.sbc unchanged and takes one snapshot" ((Hash "$b5root\OldB5\bp.sbc") -eq $h0 -and ($snapA - $snapB) -eq 1) "snapshots $snapB -> $snapA"
$r = Run @('b5', 'check')
Check "after delete-stale: OldB5 is listed as missing" ($r.Out -match 'missing\s+B5Test/OldB5') $r.Out
$r = Run @('b5', 'delete-stale', 'B5Test/OldB5', '--yes')
Check "delete-stale again: nothing to do" ($r.Code -eq 0 -and $r.Out -match 'Nothing to do') $r.Out

# ---------------- real blueprints untouched ----------------
$same = $true; foreach ($k in $before.Keys) { if (-not (Test-Path $k) -or (Hash $k) -ne $before[$k]) { $same = $false; Write-Host "changed: $k" } }
Check "real source blueprints unchanged" $same
Check "no .history next to the real local" (-not (Test-Path "$env:APPDATA\SpaceEngineers\Blueprints\.history")) "a real .history exists (made by the app itself, not by this test?)"

Write-Host ""
Write-Host "$script:pass passed, $script:fail failed  (sandbox kept: $sb)"
exit $script:fail
