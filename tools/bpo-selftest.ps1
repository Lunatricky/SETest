<#
  SE Blueprint Organizer sandbox self-test (CLI). Never writes a real blueprint, manifest or recipe:
   - copies the built exe to %TEMP%\bpo-sandbox\app with its own data\settings.json (BlueprintsDir = sandbox\Blueprints\local,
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
# v12: a source blueprint that is no longer in the real library (H2 Missile_1 was deleted there) is taken from a saved fixture copy instead
$fixtureBp = Join-Path $env:TEMP 'bpo-fixtures'
$srcOf = @{}
foreach ($b in $sources) {
  if (Test-Path "$realBp\$b\bp.sbc") { $srcOf[$b] = "$realBp\$b" }
  elseif (Test-Path "$fixtureBp\$b\bp.sbc") { $srcOf[$b] = "$fixtureBp\$b"; Write-Host "note: '$b' is not in the real library any more; using the fixture copy $fixtureBp\$b" }
  else { throw "source blueprint not found: $b" }
}
$realHist = "$env:APPDATA\SpaceEngineers\Blueprints\.history"
$histBefore = if (Test-Path $realHist) { (Get-ChildItem $realHist -Recurse -File | ForEach-Object { $_.FullName + '|' + $_.Length }) -join "`n" } else { '' }
$before = @{}; foreach ($b in $sources) { Get-ChildItem $srcOf[$b] -File | ForEach-Object { $before[$_.FullName] = Hash $_.FullName } }

# ---------------- sandbox ----------------
$sb = Join-Path $env:TEMP 'bpo-sandbox'
if (Test-Path $sb) { Remove-Item $sb -Recurse -Force }
$local = "$sb\Blueprints\local"; $hist = "$sb\Blueprints\.history"
New-Item -ItemType Directory "$sb\app", "$sb\app\data", $local, "$sb\scripts\Flight Systems", "$sb\scripts\GM", "$sb\scripts\CS", "$sb\proj\FS", "$sb\proj\GM", "$sb\proj\CS" | Out-Null
Copy-Item (Join-Path (Split-Path $Exe) '*') "$sb\app" -Exclude settings.json, setest.log, bpo.log, bpindex.json*, workshop-titles.json, data, setest.exe
Copy-Item $fsDeploy "$sb\scripts\Flight Systems\script.cs"
Set-Content "$sb\scripts\GM\script.cs" "// fake GPS Manager`r`nvoid Main(){}" -Encoding UTF8
Set-Content "$sb\scripts\CS\script.cs" "// fake Combat Systems`r`nvoid Main(){}" -Encoding UTF8
# FS: the real manifest and recipe, copied (the manifest is blueprint-organizer.json, or still setest.json before `bpo migrate` ran on the real repo);
# repo points at the real FS repo for the git stamp (read-only)
$fsmSrc = if (Test-Path "$fsProj\blueprint-organizer.json") { "$fsProj\blueprint-organizer.json" } else { "$fsProj\setest.json" }
$fsm = Get-Content $fsmSrc -Raw | ConvertFrom-Json
$fsm | Add-Member -NotePropertyName repo -NotePropertyValue "$env:USERPROFILE\source\repos\FlightSystems" -Force
WriteJson $fsm "$sb\proj\FS\blueprint-organizer.json"
Copy-Item "$fsProj\recipe.json" "$sb\proj\FS\recipe.json"
# GM: new manifest name, no recipe.json (recipe steps must be skipped, not errors)
WriteJson ([ordered]@{ code = 'GM'; name = 'GPS Manager'; pbTag = '[GM]'; deploy = 'GM'; repo = "$env:USERPROFILE\source\repos\FlightSystems"; customData = @('GPS Manager'); ownsWholePbCustomData = $false }) "$sb\proj\GM\blueprint-organizer.json"
WriteJson ([ordered]@{ code = 'CS'; name = 'Combat Systems'; pbTag = '[CS]'; deploy = 'CS'; repo = "$env:USERPROFILE\source\repos\FlightSystems"; customData = @('Combat*'); ownsWholePbCustomData = $false }) "$sb\proj\CS\blueprint-organizer.json"
WriteJson ([ordered]@{
  BlueprintsDir = $local; IngameScriptsDir = "$sb\scripts"; TestPrefix = 'TEST-'; StableMs = 800; MaxScriptChars = 100000
  WatcherCustomData = 'none'; GitExe = 'git'; WatcherOnWithWindow = $false; SnapshotsPerFamily = 2; SnapshotFormat = $Format
  ProjectFolders = @("$sb\proj\FS", "$sb\proj\GM", "$sb\proj\CS")
}) "$sb\app\data\settings.json"
$x = "$sb\app\SEBlueprintOrganizer.exe"
New-Item -ItemType Directory "$local\Ships", "$local\Drones", "$local\Missiles", "$local\Weapons\Old" -Force | Out-Null
Copy-Item "$($srcOf['Bushy nuke trigger script'])" "$local\Ships\Bushy" -Recurse
Copy-Item "$($srcOf['Bushy nuke trigger script'])" "$local\Drones\Survey Drone" -Recurse
Copy-Item $srcOf['H2 Missile_1'] "$local\Missiles\H2 Missile_1" -Recurse
Copy-Item "$($srcOf['chip'])" "$local\Weapons\chip" -Recurse
Copy-Item "$($srcOf['chip_1'])" "$local\Weapons\chip_1" -Recurse
Copy-Item "$($srcOf['chip'])" "$local\Weapons\Old\chip copy" -Recurse
Write-Host "Sandbox: $sb  (format $Format)"

# ---------------- library ----------------
$r = Run @('lib')
Check "lib runs" ($r.Code -eq 0) $r.Out
Check "lib lists nested folders" ($r.Out -match 'Ships/Bushy' -and $r.Out -match 'Weapons/Old/chip copy' -and $r.Out -match 'Missiles/H2 Missile_1') $r.Out
Check "lib counts 6 blueprints" ($r.Out -match '6 blueprints') $r.Out

$r = Run @('dupes')
Check "dupes: exact chip / chip copy" ($r.Out -match 'EXACT chip' -and $r.Out -match 'Weapons/Old/chip copy') $r.Out
Check "dupes: Bushy and Survey Drone are exact (same grid, different names)" ($r.Out -match '(?s)EXACT (Bushy|Survey Drone).*(Drones/Survey Drone|Ships/Bushy)') $r.Out
Write-Host $r.Out

# ---------------- tag PBs (push --pick; it snapshots to .history) ----------------
$r = Run @('push', 'FS', '--blueprint', "$local\Ships\Bushy", '--pick', '#0')
Check "push tags Bushy PB with [FS]" ($r.Code -eq 0) $r.Out
Check "push snapshotted to .history (no _setest-backup folder)" ((Test-Path $hist) -and -not (Test-Path "$sb\Blueprints\_setest-backup")) $r.Out
$r = Run @('push', 'FS', '--blueprint', "$local\Missiles\H2 Missile_1", '--pick', '#0')
Check "push tags H2 Missile_1 PB with [FS]" ($r.Code -eq 0) $r.Out
$r = Run @('push', 'GM', '--blueprint', "$local\Drones\Survey Drone", '--pick', '#0')
Check "push tags Survey Drone PB with [GM]" ($r.Code -eq 0) $r.Out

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
$sc = Get-Content "$local\Ships\Bushy\bpo-notes.json" -Raw | ConvertFrom-Json
Check "notes file records FS push with fresh sections" ($sc.lastPushed.FS.sha -and @($sc.lastPushed.FS.freshSections).Count -ge 2) ($sc | ConvertTo-Json -Depth 5)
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
$sc = Get-Content "$local\Ships\Bushy\bpo-notes.json" -Raw | ConvertFrom-Json
Check "not a fresh install the second time" (-not $sc.lastPushed.FS.freshSections) ($sc.lastPushed.FS | ConvertTo-Json)

# ---------------- Static test (read-only) ----------------
$h1 = Hash $sbc; $sch = Hash "$local\Ships\Bushy\bpo-notes.json"
$r = Run @('static-test', 'Ships/Bushy')
Check "static test runs" ($r.Code -eq 0 -or $r.Code -eq 2) $r.Out
Check "static: tagged PB holds the FS script" ($r.Out -match '\[FS\] Tagged PBs contain a script: [^\r\n]*\([0-9a-f]{7}') $r.Out
Check "static: foreign section flagged for review" ($r.Out -match 'Combat Systems\], owned by CS') $r.Out
Check "static: INI defaults skipped (not a fresh install)" ($r.Out -match 'INI default validation: skipped: not a fresh install') $r.Out
Check "static test wrote nothing" ((Hash $sbc) -eq $h1 -and (Hash "$local\Ships\Bushy\bpo-notes.json") -eq $sch)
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

# ---------------- notes-file-only writes are snapshotted first ----------------
function SnapIds { @(Get-ChildItem $hist -Recurse -File -Include *.zip, *.7z -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) }
function NewSnaps($before) { @(SnapIds | Where-Object { $before -notcontains $_ }) }
function SnapTriggers($files) { @($files | Where-Object { $_ } | ForEach-Object { $j = [IO.Path]::ChangeExtension($_, '.json'); if (Test-Path $j) { (Get-Content $j -Raw | ConvertFrom-Json).trigger } }) -join ' | ' }
$b0 = SnapIds
$r = Run @('notes', 'set', 'Ships/Bushy', '--notes', 'snapshot check')
$new = NewSnaps $b0
Check "notes set: one snapshot before the notes file is written" ($r.Code -eq 0 -and $new.Count -eq 1 -and (SnapTriggers $new) -match 'Before saving notes') ((SnapTriggers $new) + ' ' + $r.Out)
$b1 = SnapIds
$r = Run @('notes', 'set', 'Ships/Bushy', '--notes', 'snapshot check')
Check "notes set with the same content: no new snapshot" ($r.Code -eq 0 -and (NewSnaps $b1).Count -eq 0) ((NewSnaps $b1).Count)
$b2 = SnapIds
$r = Run @('workshop', 'link', 'ws:9001', 'Ships/Bushy#0')
$new = NewSnaps $b2
Check "workshop link (notes file only): snapshot first" ($r.Code -eq 0 -and $new.Count -eq 1 -and (SnapTriggers $new) -match 'Before recording a workshop link') ((SnapTriggers $new) + ' ' + $r.Out)
$r = Run @('workshop', 'unlink', 'ws:9001', 'Ships/Bushy#0', '--yes')
$perFam = Get-ChildItem $hist -Directory | ForEach-Object { @(Get-ChildItem $_.FullName -Include *.zip, *.7z -Recurse).Count }
Check "retention after notes writes: at most 2 per family" (($perFam | Measure-Object -Maximum).Maximum -le 2) ($perFam -join ',')

# ---------------- move keeps source paths, delete snapshots first ----------------
WriteJson ([ordered]@{ family = 'chip'; source = 'Weapons/chip'; scripts = @(); tags = @() }) "$local\Weapons\chip_1\bpo-notes.json"
$r = Run @('move', 'Weapons/chip', 'Archive')
Check "move" ($r.Code -eq 0 -and (Test-Path "$local\Archive\chip\bp.sbc") -and $r.Out -match '1 source path') $r.Out
Check "source path follows the move" ((Get-Content "$local\Weapons\chip_1\bpo-notes.json" -Raw) -match 'Archive/chip')
$r = Run @('delete', 'Weapons/Old/chip copy')
Check "delete without --yes only plans" ($r.Code -eq 2 -and (Test-Path "$local\Weapons\Old\chip copy")) $r.Out
$r = Run @('delete', 'Weapons/Old/chip copy', '--yes')
Check "delete with snapshot" ($r.Code -eq 0 -and -not (Test-Path "$local\Weapons\Old\chip copy") -and $r.Out -match 'snapshot') $r.Out

# ---------------- v2: Assign script (untagged PBs) ----------------
Copy-Item "$($srcOf['Bushy nuke trigger script'])" "$local\Ships\Bushy v2test" -Recurse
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
Check "projections lists the nested projector" ($r.Code -eq 0 -and $r.Out -match '2 projectors, 2 holding a projection, 1 nested') $r.Out
$hc = Hash "$local\Synthetic\Carrier\bp.sbc"
$r = Run @('clean-projections', 'Synthetic/Carrier', '--dry-run')
Check "clean-projections --dry-run writes nothing" ($r.Code -eq 0 -and $r.Out -match 'PREVIEW' -and (Hash "$local\Synthetic\Carrier\bp.sbc") -eq $hc) $r.Out
$r = Run @('clean-projections', 'Synthetic/Carrier')
Check "nested projection cleared with a snapshot" ($r.Code -eq 0 -and $r.Out -match 'WRITTEN' -and $r.Out -match 'snapshot') $r.Out
$r = Run @('projections', 'Synthetic/Carrier')
Check "outer projection kept, nested gone" ($r.Out -match '2 projectors, 1 holding a projection, 0 nested') $r.Out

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
$bw = SnapIds
$r = Run @('thumb', 'Ships/Bushy v2test', '--workshop-jpg')
$new = NewSnaps $bw
Check "thumb --workshop-jpg into the blueprint folder: snapshot first" ($new.Count -eq 1 -and (SnapTriggers $new) -match 'Before preview JPG') ("new snapshots: " + $new.Count + " " + (SnapTriggers $new))
$jb = if (Test-Path $wj) { [IO.File]::ReadAllBytes($wj) } else { @() }
Check "thumb --workshop-jpg writes a JPG under 2 MB" ($r.Code -eq 0 -and $jb.Length -gt 3 -and $jb[0] -eq 0xFF -and $jb[1] -eq 0xD8 -and $jb.Length -lt 2MB -and $r.Out -match 'quality 90') $r.Out
Check "thumb --workshop-jpg leaves thumb.png as it is" ((Hash "$local\Ships\Bushy v2test\thumb.png") -eq (Hash $png))
$r = Run @('thumb', 'Synthetic/Carrier', '--workshop-jpg')
Check "workshop jpg without thumb.png: exit 2" ($r.Code -eq 2 -and $r.Out -match 'no thumb.png') $r.Out

# ---------------- v3: rename ----------------
$bin = Split-Path $Exe
Check "build makes SEBlueprintOrganizer.exe and bpo.exe; the csproj has no setest.exe alias" ((Test-Path "$bin\SEBlueprintOrganizer.exe") -and (Test-Path "$bin\bpo.exe") -and -not (Select-String -Path "$PSScriptRoot\..\src\SEBlueprintOrganizer\SEBlueprintOrganizer.csproj" -Pattern 'setest' -Quiet))
$o = & "$sb\app\bpo.exe" help 2>&1 | Out-String
Check "bpo.exe runs and shows the bpo command line" ($LASTEXITCODE -eq 0 -and $o -match 'SE Blueprint Organizer \(bpo\)' -and $o -match 'bpo tag') $o
Check "help names no setest file" ($o -notmatch '(?i)setest') $o
Check "help and CLI output never say sidecar" ($o -notmatch '(?i)sidecar') $o

# ---------------- v8: legacy import, groups and the setest.exe alias are gone ----------------
foreach ($gone in 'legacy', 'group') {
  $r = Run @($gone)
  Check "bpo $gone is not a command any more" ($r.Code -eq 1 -and $r.Out -match 'Unknown command') $r.Out
}
$r = Run @('deleted')
Check "deleted lists the .history delete snapshots only (no legacy archive)" ($r.Code -eq 0 -and $r.Out -notmatch '(?i)legacy|_setest-backup|ARCHIVE MISSING') $r.Out
Check "no _setest-backup folder was created" (-not (Test-Path "$sb\Blueprints\_setest-backup"))
# left untagged for the GUI shots (Assign script dialog)
Copy-Item "$($srcOf['Bushy nuke trigger script'])" "$local\Ships\Bushy fresh" -Recurse
# carries CS, for the GUI shots (tag-replace confirmation when assigning FS)
Copy-Item "$($srcOf['Bushy nuke trigger script'])" "$local\Ships\Bushy cs" -Recurse
$r = Run @('tag', 'Ships/Bushy cs', '--code', 'CS', '--pb', '#0')
Check "setup: Bushy cs tagged [CS]" ($r.Code -eq 0 -and ([IO.File]::ReadAllText("$local\Ships\Bushy cs\bp.sbc") -match '<CustomName>Programmable Block \[CS\]</CustomName>')) $r.Out

# ---------------- v5: several scripts at once (FS + CS) ----------------
# the duplicated PB still holds the FS program, so --force is needed for the CS script to overwrite it (the normal guard)
$two = "$local\Ships\Bushy two"
Copy-Item "$local\Ships\Bushy v2test" $two -Recurse
Remove-Item "$two\bpo-notes.json" -Force -ErrorAction SilentlyContinue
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
$snapBefore = SnapIds
$r = Run @('update', '--all-with', 'FS,CS', '--force')
$snapAfter = NewSnaps $snapBefore
$t2 = [IO.File]::ReadAllText("$two\bp.sbc")
Check "multi-script update: one grid, both scripts stamped" ($r.Code -eq 0 -and $r.Out -match 'Ships/Bushy two: UPDATED' -and $t2 -match '// FS [0-9a-f]{7}' -and $t2 -match '// CS [0-9a-f]{7}' -and $r.Out -match '1 updated') $r.Out
Check "exactly one snapshot for the two scripts" ($snapAfter.Count -eq 1) ("new snapshots: " + $snapAfter.Count + " " + (SnapTriggers $snapAfter))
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
$snapB = SnapIds
$r = Run @('b5', 'delete-stale', 'B5Test/OldB5', '--yes')
$snapA = NewSnaps $snapB
Check "delete-stale --yes removes the stale B5 only" ($r.Code -eq 0 -and -not (Test-Path "$b5root\OldB5\bp.sbcB5") -and (Test-Path "$b5root\OkB5\bp.sbcB5") -and $r.Out -match 'WRITTEN') $r.Out
Check "delete-stale leaves bp.sbc unchanged and takes one snapshot" ((Hash "$b5root\OldB5\bp.sbc") -eq $h0 -and $snapA.Count -eq 1) "new snapshots: $($snapA.Count)"
$r = Run @('b5', 'check')
Check "after delete-stale: OldB5 is listed as missing" ($r.Out -match 'missing\s+B5Test/OldB5') $r.Out
$r = Run @('b5', 'delete-stale', 'B5Test/OldB5', '--yes')
Check "delete-stale again: nothing to do" ($r.Code -eq 0 -and $r.Out -match 'Nothing to do') $r.Out

# ---------------- v6: workshop scripts, project finder, find grids ----------------
function XmlEsc($t) { [Security.SecurityElement]::Escape($t) }
# puts a program (and a name) into the first PB of a blueprint copy (sandbox only)
function SetPb0($dir, $program, $name) {
  $t = [IO.File]::ReadAllText("$dir\bp.sbc")
  $m = [regex]::Match($t, '<MyObjectBuilder_CubeBlock xsi:type="MyObjectBuilder_MyProgrammableBlock"[^>]*>.*?</MyObjectBuilder_CubeBlock>', 'Singleline')
  if (-not $m.Success) { throw "no PB in $dir" }
  $b = [regex]::Replace($m.Value, '<Program>.*?</Program>|<Program />', '', 'Singleline')
  if ($b -match '<CustomName>') { $b = [regex]::Replace($b, '<CustomName>.*?</CustomName>', "<CustomName>$name</CustomName>", 'Singleline') }
  else { $b = $b.Replace('</SubtypeName>', "</SubtypeName><CustomName>$name</CustomName>") }
  $b = $b.Replace('</MyObjectBuilder_CubeBlock>', '<Program>' + (XmlEsc $program) + '</Program></MyObjectBuilder_CubeBlock>')
  [IO.File]::WriteAllText("$dir\bp.sbc", $t.Replace($m.Value, $b))
  Remove-Item "$dir\bpo-notes.json" -Force -ErrorAction SilentlyContinue
}
function FakeWs($prefix, $parts, $v) {
  $sb2 = New-Object Text.StringBuilder
  [void]$sb2.Append("// $prefix Inventory Sorter`n// by Someone`n")
  for ($i = 0; $i -lt $parts; $i++) {
    [void]$sb2.Append("int ${prefix}Count$i = $($i * $v);`nvoid ${prefix}SortCargo$i(IMyCargoContainer box) {`n  Echo(""$prefix sorting part $i of the cargo"");`n  if (${prefix}Count$i > $i) ${prefix}Count$i--; else Me.CustomData = ""$prefix done $i"";`n}`n")
  }
  [void]$sb2.Append("void Main(string arg) { Echo(""$prefix running""); }`n")
  $sb2.ToString()
}
$wsLib = "$sb\steamlib"; $wsContent = "$wsLib\steamapps\workshop\content\244850"
New-Item -ItemType Directory "$wsContent\9001", "$wsContent\9002", "$wsContent\9003", "$wsContent\9004" -Force | Out-Null
$wsText = FakeWs 'Isy' 30 1
[IO.File]::WriteAllText("$wsContent\9001\Script.cs", $wsText.Replace("`n", "`r`n"))
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::Open("$wsContent\9002\123_legacy.bin", 'Create')
$w = New-Object IO.StreamWriter(($z.CreateEntry('Script.cs')).Open()); $w.Write("// Zipped Old Script`r`nvoid Main(){}`r`n"); $w.Close(); $z.Dispose()
Set-Content "$wsContent\9003\bp.sbc" '<Definitions />'
Set-Content "$wsContent\9004\Script.cs" '// Unsubscribed leftover'
Set-Content "$wsLib\steamapps\workshop\appworkshop_244850.acf" "`"AppWorkshop`"`n{`n`t`"WorkshopItemsInstalled`"`n`t{`n`t`t`"9001`"`n`t`t{`n`t`t}`n`t`t`"9002`"`n`t`t{`n`t`t}`n`t`t`"9003`"`n`t`t{`n`t`t}`n`t}`n}"
$st = Get-Content "$sb\app\data\settings.json" -Raw | ConvertFrom-Json
$st | Add-Member -NotePropertyName WorkshopContentDirs -NotePropertyValue @($wsContent) -Force
WriteJson $st "$sb\app\data\settings.json"
$r = Run @('workshop')
Check "workshop: the two subscribed scripts, titles from the header" ($r.Code -eq 0 -and $r.Out -match '9001\s+Isy Inventory Sorter\s+header' -and $r.Out -match '9002\s+Zipped Old Script\s+header.*\(zip\)' -and $r.Out -notmatch '9004' -and $r.Out -notmatch '9003') $r.Out
Check "workshop: summary counts" ($r.Out -match '2 workshop script') $r.Out

# a grid with an older copy of the workshop script, one with an older FS build, untagged
$wsBp = "$local\Ws\Sorter ship"; $oldFs = "$local\Ships\Old FS"
Copy-Item "$($srcOf['Bushy nuke trigger script'])" $wsBp -Recurse
Copy-Item "$($srcOf['Bushy nuke trigger script'])" $oldFs -Recurse
SetPb0 $wsBp (FakeWs 'Isy' 24 3) 'Sorter'
$fsText = [IO.File]::ReadAllText("$sb\scripts\Flight Systems\script.cs")
SetPb0 $oldFs ($fsText.Substring(0, [int]($fsText.Length * 0.8))) 'Flight PB'
Set-Content "$wsBp\bp.sbcB5" 'binary'; Set-Content "$oldFs\bp.sbcB5" 'binary'

$r = Run @('find-grids', 'ws:9001')
Check "find-grids ws:9001: the older copy is a ticked likely match, nothing else" ($r.Code -eq 0 -and $r.Out -match '\[x\]\s+Ws/Sorter ship\s+#0 Sorter\s+likely' -and $r.Out -notmatch 'Ships/Bushy\s') $r.Out
Write-Host $r.Out
$hws = Hash "$wsBp\bp.sbc"
$r = Run @('find-grids', 'ws:9001', '--update', '--all', '--dry-run')
Check "find-grids --update --dry-run writes nothing" ($r.Code -eq 0 -and $r.Out -match 'Would update 1 PB' -and (Hash "$wsBp\bp.sbc") -eq $hws -and (Test-Path "$wsBp\bp.sbcB5")) $r.Out
$r = Run @('find-grids', 'ws:9001', '--update', '--all')
Check "find-grids --update without --yes refuses (no prompt in tests)" ($r.Code -eq 2 -and (Hash "$wsBp\bp.sbc") -eq $hws) $r.Out
$snapB = SnapIds
$r = Run @('find-grids', 'ws:9001', '--update', '--all', '--yes')
$snapA = NewSnaps $snapB
$t = [IO.File]::ReadAllText("$wsBp\bp.sbc")
Check "workshop update: the current script written" ($r.Code -eq 0 -and $r.Out -match '1 of 1 blueprint' -and $t.Contains('IsySortCargo29')) $r.Out
Check "workshop update: name kept, snapshot, B5 gone" ($t -match '<CustomName>Sorter</CustomName>' -and $snapA.Count -eq 1 -and -not (Test-Path "$wsBp\bp.sbcB5")) "new snapshots: $($snapA.Count)"
$r = Run @('find-grids', 'ws:9001')
Check "after the update the copy is exact and current" ($r.Out -match '\[ \]\s+Ws/Sorter ship.*exact.*current') $r.Out
$r = Run @('find-grids', 'ws:9001', '--update', '--all', '--yes')
Check "second update: nothing to update" ($r.Code -eq 0 -and $r.Out -match 'Nothing to update') $r.Out

$r = Run @('find-grids', 'FS')
Check "find-grids FS: the older untagged build is ticked" ($r.Code -eq 0 -and $r.Out -match '\[x\]\s+Ships/Old FS\s+#0 Flight PB\s+likely') $r.Out
Check "find-grids FS: the tagged FS grids are listed" ($r.Out -match '(?m)^\[.\]\s+Ships/Bushy.*tagged') $r.Out
Write-Host $r.Out
$snapB = SnapIds
$r = Run @('find-grids', 'FS', '--update', '--pick', 'Ships/Old FS#0', '--yes')
$snapA = NewSnaps $snapB
$t = [IO.File]::ReadAllText("$oldFs\bp.sbc")
Check "local update with tagging: PB renamed with [FS] and stamped" ($r.Code -eq 0 -and $t -match '<CustomName>Programmable Block \[FS\]</CustomName>' -and $t -match '// FS [0-9a-f]{7}') $r.Out
Check "local update: one snapshot, B5 deleted" ($snapA.Count -eq 1 -and -not (Test-Path "$oldFs\bp.sbcB5")) "new snapshots: $($snapA.Count)"
$csOld = "$local\Ships\Cs old"
Copy-Item "$($srcOf['Bushy nuke trigger script'])" $csOld -Recurse
SetPb0 $csOld ($fsText.Substring(0, [int]($fsText.Length * 0.8))) 'Gunner [CS]'
$hcs = Hash "$csOld\bp.sbc"
$r = Run @('find-grids', 'FS')
Check "find-grids FS: a copy under the CS tag is listed with that tag, not ticked" ($r.Out -match '\[ \]\s+Ships/Cs old\s+#0 Gunner \[CS\].*tag CS') $r.Out
$r = Run @('find-grids', 'FS', '--update', '--pick', 'Ships/Cs old#0', '--yes')
Check "a PB tagged for another project needs --replace-tags; nothing written" ($r.Code -eq 2 -and $r.Out -match 'replace-tags' -and (Hash "$csOld\bp.sbc") -eq $hcs) $r.Out
$r = Run @('find-grids', 'FS', '--update', '--pick', 'Ships/Cs old#0', '--replace-tags', '--yes')
$t = [IO.File]::ReadAllText("$csOld\bp.sbc")
Check "--replace-tags: CS tag replaced by FS" ($r.Code -eq 0 -and $t -match '<CustomName>Programmable Block \[FS\]</CustomName>' -and $t -notmatch 'Gunner \[CS\]') $r.Out

New-Item -ItemType Directory "$sb\repos\NewRepo\Thing", "$sb\repos\NewRepo\Thing\bin\Debug\Copy", "$sb\repos\Lib" -Force | Out-Null
$mdk2 = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Mal.Mdk2.PbPackager" Version="2.3.3" /></ItemGroup></Project>'
Set-Content "$sb\repos\NewRepo\Thing\Thing.csproj" $mdk2
Set-Content "$sb\repos\NewRepo\Thing\bin\Debug\Copy\Copy.csproj" $mdk2
Set-Content "$sb\repos\Lib\Lib.csproj" '<Project Sdk="Microsoft.NET.Sdk"></Project>'
Set-Content "$sb\proj\FS\FS.csproj" $mdk2
$r = Run @('project', 'find', "$sb\repos")
Check "project find: one MDK project, build output and plain libraries skipped" ($r.Code -eq 0 -and $r.Out -match 'NewRepo\\Thing' -and $r.Out -notmatch 'Copy' -and $r.Out -notmatch 'Lib\b' -and $r.Out -match '1 project, 0 already open') $r.Out
$r = Run @('project', 'find', "$sb\proj")
Check "project find: an open project is marked open" ($r.Out -match 'open\s+FS\s+yes') $r.Out

# ---------------- v7: workshop links in the notes file ----------------
$scPath = "$wsBp\bpo-notes.json"
Check "v7: the workshop update recorded the link in bpo-notes.json" ((Test-Path $scPath) -and ([IO.File]::ReadAllText($scPath) -match '"workshopLinks"' ) -and ([IO.File]::ReadAllText($scPath) -match '"workshopId":\s*"9001"') -and ([IO.File]::ReadAllText($scPath) -match '"how":\s*"updated"')) $(if (Test-Path $scPath) { [IO.File]::ReadAllText($scPath) } else { 'no sidecar' })
$r = Run @('find-grids', 'ws:9001')
Check "v7: find-grids shows the linked PB as linked and up to date" ($r.Out -match 'Ws/Sorter ship.*linked . up to date' -and $r.Out -match '1 linked') $r.Out
$r = Run @('workshop', 'links')
Check "v7: workshop links lists it" ($r.Code -eq 0 -and $r.Out -match 'Isy Inventory Sorter \(workshop 9001\): 1 linked PB' -and $r.Out -match 'Ws/Sorter ship\s+#0 Sorter\s+linked . up to date') $r.Out

# mark only: another grid with an older copy, notes file only
$wsMark = "$local\Ws\Sorter marked"
Copy-Item "$($srcOf['Bushy nuke trigger script'])" $wsMark -Recurse
SetPb0 $wsMark (FakeWs 'Isy' 22 4) 'Cargo sorter'
$hm = Hash "$wsMark\bp.sbc"
$snapB = SnapIds
$r = Run @('workshop', 'link', 'ws:9001', 'Ws/Sorter marked#0', '--dry-run')
Check "v7: workshop link --dry-run records nothing" ($r.Code -eq 0 -and $r.Out -match 'would record' -and -not (Test-Path "$wsMark\bpo-notes.json")) $r.Out
$r = Run @('find-grids', 'ws:9001', '--mark', '--pick', 'Ws/Sorter marked#0')
$snapA = NewSnaps $snapB
Check "v7: find-grids --mark records the link, bp.sbc unchanged, one snapshot first" ($r.Code -eq 0 -and (Test-Path "$wsMark\bpo-notes.json") -and ([IO.File]::ReadAllText("$wsMark\bpo-notes.json") -match '"how":\s*"marked"') -and (Hash "$wsMark\bp.sbc") -eq $hm -and $snapA.Count -eq 1) $r.Out
$r = Run @('find-grids', 'ws:9001')
Check "v7: find-grids lists both linked PBs (the marked older copy: workshop script updated) and ticks only that one" ($r.Out -match '\[x\]\s+Ws/Sorter marked.*linked . workshop script updated' -and $r.Out -match '\[ \]\s+Ws/Sorter ship.*linked . up to date' -and $r.Out -match '2 linked') $r.Out
Write-Host $r.Out

# the workshop script gets a new version on Steam
$wsText2 = (FakeWs 'Isy' 30 1) + "void IsyNewFeature() { Echo(`"Isy new feature`"); }`n"
[IO.File]::WriteAllText("$wsContent\9001\Script.cs", $wsText2.Replace("`n", "`r`n"))
$hs = Hash "$wsBp\bp.sbc"; $hm = Hash "$wsMark\bp.sbc"
$r = Run @('workshop', 'update-linked', '9001', '--dry-run')
Check "v7: update-linked --dry-run lists the 2 linked PBs to update and writes nothing" ($r.Code -eq 0 -and $r.Out -match '2 linked PBs: 2 to update' -and (Hash "$wsBp\bp.sbc") -eq $hs -and (Hash "$wsMark\bp.sbc") -eq $hm) $r.Out
$snapB = SnapIds
$r = Run @('workshop', 'update-linked', 'ws:9001', '--yes')
$snapA = NewSnaps $snapB
$t1 = [IO.File]::ReadAllText("$wsBp\bp.sbc"); $t2 = [IO.File]::ReadAllText("$wsMark\bp.sbc")
Check "v7: update-linked writes the new Script.cs into both linked PBs, names kept" ($r.Code -eq 0 -and $t1.Contains('IsyNewFeature') -and $t2.Contains('IsyNewFeature') -and $t1 -match '<CustomName>Sorter</CustomName>' -and $t2 -match '<CustomName>Cargo sorter</CustomName>') $r.Out
Check "v7: update-linked: one snapshot per blueprint" ($snapA.Count -eq 2) "new snapshots: $($snapA.Count)"
$r = Run @('workshop', 'links', 'ws:9001')
Check "v7: after update-linked both links are up to date" ($r.Out -match '2 linked PBs in 2 blueprints' -and ([regex]::Matches($r.Out, 'linked . up to date')).Count -eq 2) $r.Out

# code changed after linking (edited in game)
$t = [IO.File]::ReadAllText("$wsMark\bp.sbc"); [IO.File]::WriteAllText("$wsMark\bp.sbc", $t.Replace('IsyNewFeature', 'IsyEditedFeature'))
$r = Run @('workshop', 'links', 'ws:9001')
Check "v7: a linked PB whose code changed still shows: linked . code changed" ($r.Out -match 'Ws/Sorter marked\s+#0 Cargo sorter\s+linked . code changed') $r.Out
$hm = Hash "$wsMark\bp.sbc"
$r = Run @('workshop', 'update-linked', 'ws:9001', '--yes')
Check "v7: update-linked leaves a changed code alone" ($r.Code -eq 0 -and $r.Out -match '1 code changed \(left alone' -and (Hash "$wsMark\bp.sbc") -eq $hm) $r.Out

# unlink
$r = Run @('workshop', 'unlink', 'ws:9001', 'Ws/Sorter marked')
Check "v7: unlink without --yes refuses" ($r.Code -eq 2 -and ([IO.File]::ReadAllText("$wsMark\bpo-notes.json") -match '"workshopLinks"')) $r.Out
$hm = Hash "$wsMark\bp.sbc"
$snapB = SnapIds
$r = Run @('workshop', 'unlink', 'ws:9001', 'Ws/Sorter marked#0', '--yes')
$snapA = NewSnaps $snapB
Check "v7: unlink removes the link from the notes file only (one snapshot first, bp.sbc unchanged)" ($r.Code -eq 0 -and $r.Out -match 'Unlinked' -and ([IO.File]::ReadAllText("$wsMark\bpo-notes.json") -notmatch '"workshopLinks"') -and (Hash "$wsMark\bp.sbc") -eq $hm -and $snapA.Count -eq 1) $r.Out
$r = Run @('workshop', 'links')
Check "v7: one link left" ($r.Out -match '1 recorded link for 1 workshop script') $r.Out

# ---------------- v8: data\ layout, migrate, wording ----------------
$top = @(Get-ChildItem "$sb\app" -File | ForEach-Object Name)
Check "everything the app wrote is in data\ (no settings, index, titles or log next to the exe)" (-not ($top | Where-Object { $_ -in 'settings.json', 'bpindex.json', 'workshop-titles.json', 'bpo.log', 'setest.log' })) ($top -join ', ')
Check "data\ holds settings.json, the index and bpo.log" ((Test-Path "$sb\app\data\settings.json") -and (Test-Path "$sb\app\data\bpindex.json") -and (Test-Path "$sb\app\data\bpo.log")) ((Get-ChildItem "$sb\app\data" | ForEach-Object Name) -join ', ')
$r = Run @('config')
Check "config shows the data folder" ($r.Code -eq 0 -and $r.Out -match [regex]::Escape("$sb\app\data")) $r.Out

# first-run move: files next to the exe go into data\ (own copy of the exe)
$fr = "$sb\firstrun"; New-Item -ItemType Directory $fr | Out-Null
Copy-Item (Join-Path "$sb\app" '*') $fr -Exclude data -Recurse
Copy-Item "$sb\app\data\settings.json" "$fr\settings.json"
$o = & "$fr\bpo.exe" config 2>&1 | Out-String
Check "first run moves settings.json from next to the exe into data\" ((Test-Path "$fr\data\settings.json") -and -not (Test-Path "$fr\settings.json") -and $o -match 'data:') $o

# old-named data: a blueprint with setest-bp.json, a project with setest.json, an old app folder with settings.json, bpindex.json and setest.log
$oldBp = "$local\Ships\OldNotes"; Copy-Item "$($srcOf['chip'])" $oldBp -Recurse
Remove-Item "$oldBp\bpo-notes.json" -Force -ErrorAction SilentlyContinue
WriteJson ([ordered]@{ family = 'OldNotes'; notes = 'from the old file name' }) "$oldBp\setest-bp.json"
$oldPrj = "$sb\proj\OM"; New-Item -ItemType Directory $oldPrj | Out-Null
WriteJson ([ordered]@{ code = 'OM'; name = 'Old manifest'; pbTag = '[OM]'; deploy = 'OM'; customData = @('Old manifest'); ownsWholePbCustomData = $false }) "$oldPrj\setest.json"
$stg = Get-Content "$sb\app\data\settings.json" -Raw | ConvertFrom-Json
$stg.ProjectFolders = @($stg.ProjectFolders) + $oldPrj
WriteJson $stg "$sb\app\data\settings.json"
$oldApp = "$sb\oldapp"; New-Item -ItemType Directory $oldApp | Out-Null
Set-Content "$oldApp\settings.json" '{}' -Encoding ASCII; Set-Content "$oldApp\bpindex.json" '{}' -Encoding ASCII; Set-Content "$oldApp\setest.log" "old log line" -Encoding ASCII; Set-Content "$oldApp\SEBlueprintOrganizer.exe" 'x'
$snapTree = { (Get-ChildItem $sb -Recurse -File | Where-Object { $_.FullName -notlike "$sb\app\data\bpo.log" -and $_.FullName -notlike "$sb\app\data\bpindex.json*" } | Sort-Object FullName | ForEach-Object { $_.FullName + '|' + $_.Length }) -join "`n" }
$t0 = & $snapTree
$dry = Run @('migrate', '--dry-run', '--app-folder', $oldApp)
function Counts($out) { @{ notes = [int]([regex]::Match($out, '(?m)^notes files:\s+(\d+)').Groups[1].Value); manifests = [int]([regex]::Match($out, '(?m)^project manifests:\s+(\d+)').Groups[1].Value); files = [int]([regex]::Match($out, '(?m)^other data files:\s+(\d+)').Groups[1].Value) } }
$cd = Counts $dry.Out
Check "migrate --dry-run counts 1 notes file, 1 manifest, 3 other files" ($dry.Code -eq 0 -and $cd.notes -eq 1 -and $cd.manifests -eq 1 -and $cd.files -eq 3) $dry.Out
Check "migrate --dry-run renames nothing" ((& $snapTree) -eq $t0 -and (Test-Path "$oldBp\setest-bp.json") -and (Test-Path "$oldPrj\setest.json") -and (Test-Path "$oldApp\setest.log"))
$real = Run @('migrate', '--app-folder', $oldApp)
$cr = Counts $real.Out
Check "migrate real run: the counts match the dry run" ($real.Code -eq 0 -and $cr.notes -eq $cd.notes -and $cr.manifests -eq $cd.manifests -and $cr.files -eq $cd.files) $real.Out
Check "migrate renamed the notes file (content kept)" ((Test-Path "$oldBp\bpo-notes.json") -and -not (Test-Path "$oldBp\setest-bp.json") -and ([IO.File]::ReadAllText("$oldBp\bpo-notes.json") -match 'from the old file name'))
Check "migrate renamed the manifest on disk only" ((Test-Path "$oldPrj\blueprint-organizer.json") -and -not (Test-Path "$oldPrj\setest.json"))
Check "migrate moved the old app folder's files into data\ (log renamed bpo.log)" ((Test-Path "$oldApp\data\settings.json") -and (Test-Path "$oldApp\data\bpindex.json") -and (Test-Path "$oldApp\data\bpo.log") -and -not (Test-Path "$oldApp\setest.log") -and ([IO.File]::ReadAllText("$oldApp\data\bpo.log") -match 'old log line'))
$r = Run @('lib')
Check "after migrate the library has no missing notes file and OldNotes keeps its notes" ($r.Code -eq 0 -and $r.Out -match 'Ships/OldNotes' -and $r.Out -notmatch '(?i)notes file missing') $r.Out
$again = Run @('migrate', '--dry-run', '--app-folder', $oldApp); $ca = Counts $again.Out
Check "migrate a second time: nothing left" ($again.Code -eq 0 -and $ca.notes -eq 0 -and $ca.manifests -eq 0 -and $ca.files -eq 0) $again.Out

# the CLI never says sidecar or setest (output of a few commands)
$bad = @()
foreach ($cmd in @(@('lib'), @('index'), @('history'), @('notes', 'Ships/Bushy'), @('config'), @('workshop', 'links'), @('find-blueprints', 'FS'), @('dupes'))) {
  $o = (Run $cmd).Out
  if ($o -match '(?i)sidecar|setest') { $bad += ($cmd -join ' ') }
}
Check "CLI output never says sidecar or setest" ($bad.Count -eq 0) ($bad -join ', ')

# ---------------- v9: near duplicates by EntityId, Projections tab CLI, all workshop scripts ----------------
$bk9 = { param($id, $x) "<MyObjectBuilder_CubeBlock xsi:type=`"MyObjectBuilder_CubeBlock`"><SubtypeName>LargeBlockArmorBlock</SubtypeName><EntityId>$id</EntityId><Min x=`"$x`" y=`"0`" z=`"0`" /><BlockOrientation Forward=`"Forward`" Up=`"Up`" /><ColorMaskHSV x=`"0`" y=`"0`" z=`"0`" /></MyObjectBuilder_CubeBlock>" }
function WriteBp9($dir, $gridId, $ids) {
  New-Item -ItemType Directory $dir -Force | Out-Null
  $blocks = ($ids | ForEach-Object { & $bk9 $_ $_ }) -join ''
  $g = "<CubeGrid><SubtypeName /><EntityId>$gridId</EntityId><GridSizeEnum>Large</GridSizeEnum><CubeBlocks>$blocks</CubeBlocks><DisplayName>g</DisplayName></CubeGrid>"
  $name = Split-Path $dir -Leaf
  $x9 = "<?xml version=`"1.0`"?>`n<Definitions xmlns:xsd=`"http://www.w3.org/2001/XMLSchema`" xmlns:xsi=`"http://www.w3.org/2001/XMLSchema-instance`"><ShipBlueprints><ShipBlueprint xsi:type=`"MyObjectBuilder_ShipBlueprintDefinition`"><Id Type=`"MyObjectBuilder_ShipBlueprintDefinition`" Subtype=`"$name`" /><DisplayName>Morto</DisplayName><CubeGrids>$g</CubeGrids></ShipBlueprint></ShipBlueprints></Definitions>"
  [IO.File]::WriteAllText("$dir\bp.sbc", $x9, (New-Object Text.UTF8Encoding $false))
}
WriteBp9 "$local\Near\Frigate" 7001 (5001..5010)
WriteBp9 "$local\Near\Totally different name" 7002 ((5001..5006) + (6001..6004))   # 60 % of the block ids, other grid id, other name
WriteBp9 "$local\Near\Frigate V2" 7003 (8001..8010)                              # similar name, nothing shared
WriteBp9 "$local\Near\Other" 7004 (9001..9010)
WriteBp9 "$local\Near\Frigate part" 7005 (5001..5004)                                     # all its ids are in Frigate, but 4 of 10 blocks: under the half-size cut
# v11: a family with plain older versions: Rover_4 is the baseline of a near pair (with Rover_3), Rover_5 is the family's newest (plain), Rover and Rover_2 are older versions
WriteBp9 "$local\Near\Rover" 7101 (2001..2010); Start-Sleep -Milliseconds 30
WriteBp9 "$local\Near\Rover_2" 7102 (2101..2110); Start-Sleep -Milliseconds 30
WriteBp9 "$local\Near\Rover_3" 7103 (3001..3008); Start-Sleep -Milliseconds 30
WriteBp9 "$local\Near\Rover_4" 7104 (3001..3010); Start-Sleep -Milliseconds 30
WriteBp9 "$local\Near\Rover_5" 7105 (4001..4010)
$r = Run @('dupes')
Check "v9 dupes: shared block ids make a near group whatever the names" ($r.Code -eq 0 -and $r.Out -match '(?s)NEAR\s+(Frigate|Totally different name).*Near/Frigate.*Near/Totally different name|NEAR\s+(Frigate|Totally different name).*Near/Totally different name.*Near/Frigate') $r.Out
Check "v9 dupes: similar name without shared ids is not a near duplicate" ($r.Out -notmatch 'Near/Frigate V2') $r.Out
Check "v9 dupes: the rule is named in the summary" ($r.Out -match 'rule: shared EntityIds') $r.Out
Check "v9 dupes: half-size cut, a small part inside a bigger blueprint is not near" ($r.Out -notmatch 'Near/Frigate part') $r.Out
$r = Run @('dupes', '--compare-old')
Check "v9 dupes --compare-old: old and new rule side by side (read-only)" ($r.Code -eq 0 -and $r.Out -match 'OLD rule' -and $r.Out -match 'NEW rule' -and $r.Out -match 'Found by the new rule, missed by the old' -and $r.Out -match 'Totally different name') $r.Out
Check "v9: the near-duplicate checks left the library alone" ((Test-Path "$local\Near\Frigate\bp.sbc") -and (Test-Path "$local\Near\Frigate V2\bp.sbc"))

# Projections tab CLI (Synthetic/Carrier was cleaned above; Carrier 2 still has its nested projection)
$r = Run @('projections', '--library')
Check "v9 projections --library lists the blueprint with nested projections" ($r.Code -eq 0 -and $r.Out -match 'Synthetic/Carrier 2' -and $r.Out -notmatch 'Synthetic/Carrier\s+1 nested' -and $r.Out -match '1 blueprint with nested projections') $r.Out
$h2 = Hash "$local\Synthetic\Carrier 2\bp.sbc"
$r = Run @('clean-projections', '--library', '--dry-run')
Check "v9 clean-projections --library --dry-run writes nothing" ($r.Code -eq 0 -and $r.Out -match 'PREVIEW' -and (Hash "$local\Synthetic\Carrier 2\bp.sbc") -eq $h2) $r.Out
$r = Run @('clean-projections', '--library')
Check "v9 clean-projections --library without --yes refuses (no prompt in the sandbox)" ($r.Code -eq 2 -and (Hash "$local\Synthetic\Carrier 2\bp.sbc") -eq $h2) $r.Out
$snapB = SnapIds
$r = Run @('clean-projections', '--library', '--yes')
$snapA = NewSnaps $snapB
Check "v9 clean-projections --library --yes: cleared, one snapshot per blueprint" ($r.Code -eq 0 -and $r.Out -match 'WRITTEN' -and $snapA.Count -eq 1 -and (SnapTriggers $snapA) -match 'Before Clear projections \(nested\)') ($r.Out + ' ' + (SnapTriggers $snapA))
$r = Run @('projections', '--library')
Check "v9 projections --library: none left" ($r.Code -eq 0 -and $r.Out -match '0 blueprints with nested projections') $r.Out

# every blueprint against every workshop script
$hb = Hash "$wsBp\bp.sbc"
$r = Run @('find-blueprints', '--all-workshop')
Check "v9 find-blueprints --all-workshop: grouped by script, read-only" ($r.Code -eq 0 -and $r.Out -match 'Isy Inventory Sorter\s+\(workshop 9001\)' -and $r.Out -match 'workshop script' -and (Hash "$wsBp\bp.sbc") -eq $hb) $r.Out
Check "v9 find-blueprints --all-workshop: advice about copies shown first" ($r.Out -match 'NOTE: .*duplicate.*Cleaning up first means fewer blueprints to link') $r.Out
$r = Run @('find-blueprints', '--all-workshop', '--mark', '--dry-run')
Check "v9 find-blueprints --all-workshop --mark --dry-run records nothing" ($r.Code -eq 0 -and ($r.Out -match 'Would record' -or $r.Out -match 'Nothing to link')) $r.Out

# ---------------- v10: the Duplicates tab as text (families like the Library) ----------------
$near = Hash "$local\Near\Frigate\bp.sbc"
$r = Run @('dupes', '--families')
Check "v10 dupes --families: runs, read-only" ($r.Code -eq 0 -and $r.Out -match 'family|families' -and (Hash "$local\Near\Frigate\bp.sbc") -eq $near) $r.Out
Check "v10 dupes --families: one baseline (keep) per group and copies marked EXACT / NEAR" ($r.Out -match '(?m)^\s+keep\s' -and $r.Out -match '(?m)^\s+EXACT\s' -and $r.Out -match '(?m)^\s+NEAR\s') $r.Out
Check "v10 dupes --families: a near match under another name says which family it came from" ($r.Out -match 'own family: ') $r.Out
Check "v10 dupes --families: the near match with another name is listed under the baseline's family, and says where it came from" ($r.Out -match '(?s)\nTotally different name\s+\(2 versions.*?keep\s+Near/Totally different name.*?NEAR\s+Near/Frigate\s.*?own family: Frigate') $r.Out
Check "v10 dupes --families: a similar name without shared ids is never marked as a copy" ($r.Out -notmatch '(EXACT|NEAR)\s+Near/Frigate V2') $r.Out
Check "v10 dupes --families: summary says baselines are never selected" ($r.Out -match 'baselines are never selected') $r.Out
$sel = [int]([regex]::Match($r.Out, '(\d+) duplicates? to select').Groups[1].Value)
$nearC = ([regex]::Matches($r.Out, '(?m)^\s+(EXACT|NEAR)\s')).Count
Check "v10 dupes --families: the number to select = the EXACT + NEAR rows listed" ($sel -gt 0 -and $sel -eq $nearC) "$sel vs $nearC"
$plain = Run @('dupes')
Check "v10 dupes (plain) is unchanged by --families" ($plain.Code -eq 0 -and $plain.Out -match 'rule: shared EntityIds' -and $plain.Out -notmatch 'baselines are never selected') $plain.Out
Check "v10: the families check left the library alone" ((Hash "$local\Near\Frigate\bp.sbc") -eq $near)

# ---------------- v11: families by grid identity (dry run) and older versions ----------------
$near = Hash "$local\Near\Frigate\bp.sbc"
$r = Run @('dupes', '--family-counts', '--no-refresh')
Check "v11 dupes --family-counts: runs, read-only" ($r.Code -eq 0 -and $r.Out -match 'Families by name only' -and $r.Out -match 'Families by grid identity' -and (Hash "$local\Near\Frigate\bp.sbc") -eq $near) $r.Out
$byName = [int]([regex]::Match($r.Out, 'Families by name only \(v10\):\s+(\d+)').Groups[1].Value)
$byGrid = [int]([regex]::Match($r.Out, 'Families by grid identity \(v11\):\s+(\d+)').Groups[1].Value)
$moved = [int]([regex]::Match($r.Out, 'moved family:\s+(\d+)').Groups[1].Value)
Check "v11 family counts: grid identity never makes more families than names" ($byName -gt 0 -and $byGrid -gt 0 -and $byGrid -le $byName) "$byGrid vs $byName"
Check "v11 family counts: something moved in the sandbox (copies under other names), and the moves are listed" ($moved -gt 0 -and $r.Out -match 'Moves \(own family -> family it sits in\)' -and $r.Out -match '<-') $r.Out
Check "v11 family counts: the Duplicates tab line is there" ($r.Out -match 'Duplicates tab: \d+ families, \d+ exact, \d+ near, \d+ older versions') $r.Out
$r = Run @('dupes', '--families', '--no-refresh')
Check "v11 dupes --families: names the older versions the new button selects" ($r.Out -match 'older version(s)? more with "Also select older versions"') $r.Out
$r = Run @('dupes', '--families', '--no-refresh')
Check "v11 dupes --families: Rover family: baseline Rover_4 says the family has a newer version, Rover_5 is kept, two older versions" ($r.Out -match '(?s)\nRover\s+\(\d+ versions.*?keep\s+Near/Rover_4.*?the family has a newer version: Rover_5') $r.Out
Check "v11 dupes --families: Rover and Rover_2 are older versions" ($r.Out -match 'older\s+Near/Rover\s.*older than "Rover_5"' -and $r.Out -match 'older\s+Near/Rover_2\s') $r.Out
Check "v11 dupes --families: the family's newest (Rover_5) is not offered" ($r.Out -notmatch 'older\s+Near/Rover_5' -and $r.Out -match 'Near/Rover_5\s.*newest version of the family \(kept\)') $r.Out
Check "v11: the family dry run left the library alone" ((Hash "$local\Near\Frigate\bp.sbc") -eq $near)

# ---------------- v12: subgrid / part of a fuller blueprint ----------------
function WriteBpMulti($dir, $grids) {   # $grids: list of @(gridId, ids)
  New-Item -ItemType Directory $dir -Force | Out-Null
  $gs = ($grids | ForEach-Object { $blocks = ($_[1] | ForEach-Object { & $bk9 $_ $_ }) -join ''; "<CubeGrid><SubtypeName /><EntityId>$($_[0])</EntityId><GridSizeEnum>Large</GridSizeEnum><CubeBlocks>$blocks</CubeBlocks><DisplayName>g</DisplayName></CubeGrid>" }) -join ''
  $name = Split-Path $dir -Leaf
  $x9 = "<?xml version=`"1.0`"?>`n<Definitions xmlns:xsd=`"http://www.w3.org/2001/XMLSchema`" xmlns:xsi=`"http://www.w3.org/2001/XMLSchema-instance`"><ShipBlueprints><ShipBlueprint xsi:type=`"MyObjectBuilder_ShipBlueprintDefinition`"><Id Type=`"MyObjectBuilder_ShipBlueprintDefinition`" Subtype=`"$name`" /><DisplayName>Morto</DisplayName><CubeGrids>$gs</CubeGrids></ShipBlueprint></ShipBlueprints></Definitions>"
  [IO.File]::WriteAllText("$dir\bp.sbc", $x9, (New-Object Text.UTF8Encoding $false))
}
# like Daniel's Turret 4 railgun: the full turret has 3 grids, the newer "hinge part" is only the top subgrid
WriteBpMulti "$local\TurretTest\Turret 4 railgun" @(@(8101, (9001..9006)), @(8102, (9101..9102)), @(8103, (9201..9245)))
Start-Sleep -Milliseconds 40
WriteBp9 "$local\TurretTest\Turret 4 railgun hinge part" 8103 (9201..9245)
$r = Run @('dupes', '--families')
Check "v12 subgrid: the full turret is kept (baseline) although it is older" ($r.Out -match '(?s)\nTurret 4 railgun\s+\(\d+ versions.*?keep\s+TurretTest/Turret 4 railgun\s') $r.Out
Check "v12 subgrid: the newer hinge part is 'PART', not a near duplicate" ($r.Out -match 'PART\s+TurretTest/Turret 4 railgun hinge part') $r.Out
Check "v12 subgrid: the why says only the subgrid of the full turret (1 of 3 grids)" ($r.Out -match 'only the subgrid of "Turret 4 railgun" \(1 of 3 grids\)') $r.Out
$r = Run @('dupes', '--parts', '--no-refresh')
Check "v12 dupes --parts: lists the hinge part with the full turret as the full blueprint" ($r.Code -eq 0 -and $r.Out -match '(?s)part\s+TurretTest/Turret 4 railgun hinge part.*?full\s+TurretTest/Turret 4 railgun\s') $r.Out
Check "v12 dupes --parts: says the part is newer and the full one is the baseline" ($r.Out -match 'the part is newer' -and $r.Out -match 'full = Baseline \(kept\)') $r.Out

# ---- v12b: "Docked in X" (a part inside a much bigger build of another family) and the full blueprint listed alongside ----
WriteBpMulti "$local\DockTest\Big base carrier" @(@(8301, (9301..9330)), @(8302, (9331..9360)), @(8303, (9361..9390)), @(8304, (9391..9420)))
Start-Sleep -Milliseconds 40
WriteBp9 "$local\DockTest\Tiny miner" 8303 (9361..9370)
$r = Run @('dupes', '--families')
Check "v12b docked: a part in a different family is 'DOCK', not 'PART'" ($r.Out -match 'DOCK\s+DockTest/Tiny miner') $r.Out
Check "v12b docked: the full blueprint (Big base carrier) is listed alongside it" ($r.Out -match '(?s)DockTest/Big base carrier\s+\d+ blocks\s+the full blueprint \(kept\): Tiny miner is docked in it') $r.Out
Check "v12b docked: the same-family hinge part stays 'PART'" ($r.Out -match 'PART\s+TurretTest/Turret 4 railgun hinge part') $r.Out
$r = Run @('dupes', '--parts', '--no-refresh')
Check "v12b dupes --parts: counts same family (Part of) and different family (Docked in)" ($r.Out -match 'same family \("Part of"\): 1\s+different family \("Docked in"\): 1') $r.Out

# ---- v12: every dialog has a Cancel button; Esc / ✕ = Cancel; Cancel is not the default unless destructive ----
$r = Run @('dialog-audit')
Check "v12 dialogs: dialog-audit passes (every dialog has Cancel, Esc/✕ = Cancel)" ($r.Code -eq 0 -and $r.Out -match '0 break the Cancel rule') $r.Out
Check "v12c head rows: buttons in a head row share Top and Height, the search box and filter labels are centred (Duplicates, History, Projections)" ($r.Code -eq 0 -and $r.Out -match '6 head rows checked, 0 break the head-row rule') $r.Out
Check "v12 dialogs: 'Clean up first?' has Cancel next to Clean up first and Continue anyway" ($r.Out -match 'Clean up first\? \(CleanupAdviceDialog\).*\r?\n\s+buttons:.*Cancel') $r.Out
$srcDir = Join-Path $PSScriptRoot '..\src\SEBlueprintOrganizer'
if (Test-Path $srcDir) {
  $choiceMb = @(Get-ChildItem $srcDir -Recurse -Filter *.cs | Select-String -Pattern 'MessageBoxButtons\.(YesNo|OKCancel|YesNoCancel|RetryCancel|AbortRetryIgnore)')
  Check "v12 dialogs: no Yes/No, OK/Cancel or Yes/No/Cancel message boxes left (all use ChoiceDialog)" ($choiceMb.Count -eq 0) (($choiceMb | ForEach-Object { $_.Path + ':' + $_.LineNumber }) -join ', ')
}

# ---------------- real blueprints untouched ----------------
$same = $true; foreach ($k in $before.Keys) { if (-not (Test-Path $k) -or (Hash $k) -ne $before[$k]) { $same = $false; Write-Host "changed: $k" } }
Check "real source blueprints unchanged" $same
$histAfter = if (Test-Path $realHist) { (Get-ChildItem $realHist -Recurse -File | ForEach-Object { $_.FullName + '|' + $_.Length }) -join "`n" } else { '' }
Check "the real .history next to the real local is unchanged by this test" ($histAfter -eq $histBefore) "the real snapshot store changed during the test"

Write-Host ""
Write-Host "$script:pass passed, $script:fail failed  (sandbox kept: $sb)"
exit $script:fail
