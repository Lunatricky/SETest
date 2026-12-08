# In-process window captures of the organizer for review, run against the bpo-selftest sandbox
# (run tools\bpo-selftest.ps1 first). Uses the sandbox settings only and never presses a button that writes.
# Expects a sandbox blueprint named Bushy carrying FS (the self-test creates it).
param([string]$App = "$env:TEMP\bpo-sandbox\app", [string]$Out = "$env:TEMP\bpo-shots")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$core = [Reflection.Assembly]::LoadFrom("$App\SEBlueprintOrganizer.Core.dll")
$exe = [Reflection.Assembly]::LoadFrom("$App\SEBlueprintOrganizer.exe")
$BF = [Reflection.BindingFlags]'Instance,Static,Public,NonPublic'
$prog = $exe.GetType('SEBlueprintOrganizer.Program')
$core.GetType("SEBlueprintOrganizer.Core.Log").GetMethod("Init").Invoke($null, @("$App\setest.log")) | Out-Null
$prog.GetField('ExeDir', $BF).SetValue($null, $App)
$created = $false
$s = $core.GetType('SEBlueprintOrganizer.Core.AppSettings').GetMethod('Load').Invoke($null, @("$App\settings.json", $created))
[System.Windows.Forms.Application]::EnableVisualStyles()
$ft = $exe.GetType('SEBlueprintOrganizer.OrganizerForm')
$f = [Activator]::CreateInstance($ft, @($s))
function Pump($ms) { $end = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $end) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 30 } }
function Shot($form, $name) { $b = New-Object System.Drawing.Bitmap $form.Width, $form.Height; $form.DrawToBitmap($b, (New-Object System.Drawing.Rectangle 0, 0, $form.Width, $form.Height)); $b.Save((Join-Path $Out "$name.png")); "shot $name" }
function Get($o, $n) { $o.GetType().GetField($n, $BF).GetValue($o) }
function Call($o, $n, $a) { $arr = New-Object 'object[]' $a.Count; for ($i = 0; $i -lt $a.Count; $i++) { $x = $a[$i]; if ($x -is [psobject]) { $x = $x.psobject.BaseObject }; $arr[$i] = $x }; $o.GetType().GetMethod($n, $BF).Invoke($o, $arr) }
$f.Show(); Pump 4000
Shot $f '01-library'
$lb = Get $f '_scripts'
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; $f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null
Pump 800; Shot $f '02-script-view'
$entries = Get $f 'Entries'
$bushy = $null; foreach ($e in $entries) { if ($e.Name -eq 'Bushy' -and $bushy -eq $null) { $bushy = $e } }; $bushy = $bushy.psobject.BaseObject
Call $f 'ShowDetail' @($bushy); Pump 800; Shot $f '03-detail'
$list = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
$list.Add($bushy)
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.UpdateDialog'), @($f, $list, 'FS')); $d.Show($f); Pump 4000; Shot $d '04-update-dialog'; $d.Close(); $d.Dispose()
$fsAll = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
foreach ($e in $entries) { if ($e.Codes -contains 'FS') { $fsAll.Add($e.psobject.BaseObject) } }
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.UpdateDialog'), @($f, $fsAll, 'FS')); $d.Show($f); Pump 1500; Shot $d '05-update-bulk'; $d.Close(); $d.Dispose()
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.TestsDialog'), @($f, $bushy, 'FS')); $d.Show($f); Pump 4000; Shot $d '06-tests-dialog'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('dup'); Pump 800; Shot $f '07-duplicates'
Call $f 'ShowTab' @('hist'); Pump 2500; Shot $f '08-history'
Call $f 'ShowTab' @('work'); Pump 500; Shot $f '09-workshop'
# ---- v2 ----
function Find($name) { foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq $name) { return $e.psobject.BaseObject } }; $null }
Call $f 'ShowTab' @('lib'); Pump 500
$v2 = Find 'Bushy v2test'
Call $f 'ShowDetail' @($v2); Pump 1000; Shot $f '10-detail-thumb-actions'
$fresh = Find 'Bushy fresh'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.AssignScriptDialog'), @($f, $fresh, 'FS')); $d.Show($f); Pump 3000; Shot $d '11-assign-script'; $d.Close(); $d.Dispose()
$c2 = Find 'Carrier 2'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.ProjectionsDialog'), @($f, $c2)); $d.Show($f); Pump 2500; Shot $d '12-projections'; $d.Close(); $d.Dispose()
$survey = Find 'Survey Drone'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $bushy, $survey, $null)); $d.Show($f); Pump 3500; Shot $d '13-compare-same'; $d.Close(); $d.Dispose()
$chip = Find 'chip_1'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $bushy, $chip, $null)); $d.Show($f); Pump 3500; Shot $d '14-compare-different'; $d.Close(); $d.Dispose()
$carrier = Find 'Carrier'
$hs = Get $f 'H'; $snaps = $hs.GetType().GetMethod('List').Invoke($hs, [object[]]@($null))
$snap = $null; foreach ($s in $snaps) { if ($s.Trigger -like 'Before Clear projections*' -and $snap -eq $null) { $snap = $s } }
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $carrier, $null, $snap.psobject.BaseObject)); $d.Show($f); Pump 6000; Write-Host ("status: " + (Get $f '_status').Text); Write-Host ("compare snapshot: " + $(if ($snap) { $snap.Id } else { 'none' })); Shot $d '15-compare-snapshot'; $d.Close(); $d.Dispose()
Call $f 'CloseDetail' @(); Pump 300
Call $f 'ToggleThumbs' @($true); Pump 1500; Shot $f '16-library-thumbnails'
Call $f 'ToggleThumbs' @($false); Pump 300
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.LegacyImportDialog'), @($f)); $d.Show($f); Pump 3000; Shot $d '17-legacy-import'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('hist'); Pump 2500; Shot $f '18-history-v2'
# ---- v3 ----
Call $f 'ShowTab' @('lib'); Pump 500
$gsType = $exe.GetType('SEBlueprintOrganizer.GridSort')
$libGrid = (Get $f '_grid').psobject.BaseObject
$gs = $gsType.GetMethod('Enable', [Reflection.BindingFlags]'Static,Public').Invoke($null, [object[]]@($libGrid, $null))
$gs.GetType().GetMethod('SortBy').Invoke($gs, [object[]]@('blocks', $false)) | Out-Null
Pump 800; Shot $f '19-library-sorted-blocks-desc'
$gs.GetType().GetMethod('SortBy').Invoke($gs, [object[]]@('name', $true)) | Out-Null
Call $f 'ShowTab' @('hist'); Pump 2000
$hg = (Get $f '_histGrid').psobject.BaseObject
$gs2 = $gsType.GetMethod('Enable', [Reflection.BindingFlags]'Static,Public').Invoke($null, [object[]]@($hg, $null))
$gs2.GetType().GetMethod('SortBy').Invoke($gs2, [object[]]@('family', $true)) | Out-Null
Pump 800; Shot $f '20-history-sorted-family'
$csBp = Find 'Bushy cs'
$coreTag = $core.GetType('SEBlueprintOrganizer.Core.PbTagging')
$S = Get $f 'S'; $projects = $S.Projects
$fsProj = $null; foreach ($p in $projects.psobject.BaseObject) { if ($p.Code -eq 'FS') { $fsProj = $p.psobject.BaseObject } }
$conf = $coreTag.GetMethod('Conflicts').Invoke($null, [object[]]@($csBp.Path, $fsProj, [int[]]@(0), $projects))
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.TagReplaceDialog'), @($csBp.Name, $fsProj, $conf)); $d.Show($f); Pump 1500; Shot $d '21-tag-replace-confirm'; $d.Close(); $d.Dispose()
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.AssignScriptDialog'), @($f, $csBp, 'FS')); $d.Show($f); Pump 3000; Shot $d '22-assign-script-other-tag'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('lib'); Pump 300
Call $f 'ShowDetail' @($v2); Pump 1000; Shot $f '23-detail-renamed-window'
Call $f 'ShowTab' @('work'); Pump 500; Shot $f '24-workshop-jpg'
# ---- v4: folder tree left, scripts right, header clicks, duplicates family box ----
function GetP($o, $n) { $o.GetType().GetProperty($n, $BF).GetValue($o, $null) }
function GridClick($grid, $col, $row, $x) {
  $me = New-Object System.Windows.Forms.MouseEventArgs ([System.Windows.Forms.MouseButtons]::Left), 1, $x, 8, 0
  $ea = New-Object System.Windows.Forms.DataGridViewCellMouseEventArgs $col, $row, $x, 8, $me
  $arr = New-Object 'object[]' 1; $arr[0] = $ea.psobject.BaseObject
  [System.Windows.Forms.DataGridView].GetMethod('OnCellMouseClick', $BF).Invoke($grid.psobject.BaseObject, $arr) | Out-Null
}
Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 300
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; $f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null
Pump 800; Shot $f '25-layout-script-selected'
Write-Host ("script selected: code=" + (GetP $f '_code') + " folder=" + (GetP $f '_folder'))
$tree = Get $f '_folders'
$target = $null
function Walk($nodes) { foreach ($n in $nodes) { if ($script:target -eq $null -and $n.Tag -ne '*' -and $n.Tag -ne '' -and $n.Tag -ne $null) { $script:target = $n }; Walk $n.Nodes } }
Walk $tree.Nodes
if ($target -eq $null) { foreach ($n in $tree.Nodes) { if ($n.Tag -eq '') { $target = $n } } }
Call $f 'SelectFolderNode' @($target); Pump 800
$codeAfter = GetP $f '_code'
Write-Host ("folder click while a script was selected: folder=" + (GetP $f '_folder') + " code=" + $(if ($codeAfter -eq $null) { '(none)' } else { $codeAfter }))
if ($codeAfter -ne $null) { throw "folder click did not clear the script filter" }
Shot $f '26-folder-click-navigates'
foreach ($n in $tree.Nodes) { if ($n.Tag -eq '*') { Call $f 'SelectFolderNode' @($n) } }; Pump 600
$famIdx = -1; for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'FamRow') { $famIdx = $i; break } }
$nameCol = $libGrid.Columns['name'].Index
$before = $libGrid.Rows.Count
GridClick $libGrid $nameCol $famIdx 150; Pump 300
$afterTitle = $libGrid.Rows.Count
Write-Host ("rows before=" + $before + " after title click=" + $afterTitle)
if ($afterTitle -ne $before) { throw "a click on a family title hid rows" }
GridClick $libGrid $nameCol $famIdx 8; Pump 300
$afterArrow = $libGrid.Rows.Count
Write-Host ("after arrow click=" + $afterArrow)
if ($afterArrow -ge $before) { throw "a click on the arrow did not collapse" }
$libGrid.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $famIdx - 2)
Pump 300; Shot $f '27-family-collapsed-by-arrow'
GridClick $libGrid $nameCol $famIdx 8; Pump 300
Write-Host ("after second arrow click=" + $libGrid.Rows.Count)
Call $f 'ShowTab' @('dup'); Pump 800
$dg = (Get $f '_dupGrid').psobject.BaseObject
$tickCol = $dg.Columns['tick'].Index
$gi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupGroup') { $gi = $i; break } }
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after tick: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
Shot $f '28-dup-family-ticked'
$mi = -1; for ($i = $gi + 1; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -eq $null -or $t.GetType().Name -ne 'DupMember') { break }; if ([string]$dg.Rows[$i].Cells['tick'].Value -eq 'Unchecked') { $mi = $i; break } }
if ($mi -ge 0) { GridClick $dg $tickCol $mi 10; Pump 300 }
Write-Host ("dup family box after ticking the newest by hand: " + $dg.Rows[$gi].Cells['tick'].Value)
Shot $f '29-dup-family-mixed'
GridClick $dg $tickCol $gi 10; Pump 200
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after two more clicks: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
$f.GetType().GetField('_dupTicked', $BF).GetValue($f).Clear(); Call $f 'RefreshDupTicks' @()
Call $f 'ShowTab' @('lib'); Pump 300
# ---- v5: tick several scripts, AND filter, bulk confirm ----
$vw = Get $f '_view'
$tg = $f.GetType().GetMethod('ToggleScript', $BF)
$cl = $f.GetType().GetMethod('ClearScripts', $BF)
$cl.Invoke($f, @()) | Out-Null
$tg.Invoke($f, [object[]]@('FS')) | Out-Null; Pump 400
Shot $f '33-multi-one-script'
$tg.Invoke($f, [object[]]@('CS')) | Out-Null; Pump 800
Write-Host ("multi: codes=" + ($vw.Codes -join ',') + " matchAll=" + $vw.MatchAll + " rows=" + $libGrid.Rows.Count + " title=" + (Get $f '_libTitle').Text)
Shot $f '34-multi-fs-and-cs'
(Get $f '_matchAny').Checked = $true; Pump 800
Write-Host ("multi any: rows=" + $libGrid.Rows.Count + " title=" + (Get $f '_libTitle').Text)
Shot $f '35-multi-fs-or-cs'
$ticked = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
foreach ($e in $f.GetType().GetMethod('Ticked', $BF).Invoke($f, @())) { $ticked.Add($e.psobject.BaseObject) }
Write-Host ("bulk confirm targets (any mode): " + $ticked.Count)
$codesSel = New-Object 'System.Collections.Generic.List[string]'; foreach ($c in $vw.Codes) { [void]$codesSel.Add($c) }
$ctor = $exe.GetType('SEBlueprintOrganizer.UpdateDialog').GetConstructors() | Where-Object { $_.GetParameters()[2].ParameterType.Name -like 'List*' } | Select-Object -First 1
$d = $ctor.Invoke([object[]]@($f.psobject.BaseObject, $ticked.psobject.BaseObject, $codesSel.psobject.BaseObject)); $d.Show($f); Pump 2500; Shot $d '36-bulk-confirm-fs-cs'; $d.Close(); $d.Dispose()
(Get $f '_matchAll').Checked = $true; Pump 500
foreach ($n in $tree.Nodes) { if ($n.Tag -eq '*') { Call $f 'SelectFolderNode' @($n) } }; Pump 500
Write-Host ("after folder click: codes=" + (@($vw.Codes).Count))
if (@($vw.Codes).Count -ne 0) { throw "folder click did not clear the multi-script filter" }
# ---- v6: missing/old bp.sbcB5 and the subfolders toggle (sandbox copies only) ----
$cl.Invoke($f, @()) | Out-Null
$sbLocal = [Environment]::ExpandEnvironmentVariables((Get $s 'BlueprintsDir'))
function CopyBp($from, $to) { if (Test-Path $to) { Remove-Item $to -Recurse -Force }; New-Item -ItemType Directory $to -Force | Out-Null; Copy-Item "$from\*" $to -Recurse -Force }
$src = "$sbLocal\Ships\Bushy"
$nob5 = "$sbLocal\Ships\Bushy no b5"; CopyBp $src $nob5; Remove-Item "$nob5\bp.sbcB5" -Force -ErrorAction SilentlyContinue
$oldb5 = "$sbLocal\Drones\Survey old b5"; CopyBp "$sbLocal\Drones\Survey Drone" $oldb5
if (Test-Path "$oldb5\bp.sbcB5") { (Get-Item "$oldb5\bp.sbcB5").LastWriteTimeUtc = (Get-Item "$oldb5\bp.sbc").LastWriteTimeUtc.AddHours(-3) } else { Set-Content "$oldb5\bp.sbcB5" 'x'; (Get-Item "$oldb5\bp.sbcB5").LastWriteTimeUtc = (Get-Item "$oldb5\bp.sbc").LastWriteTimeUtc.AddHours(-3) }
foreach ($sub in 'Ships\Old\Bushy old', 'Ships\Old\Deep\Bushy deep', 'Weapons\Classic\chip classic') { $d = Join-Path $sbLocal $sub; CopyBp $src $d }
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'Reload' @(); Pump 1500
$sub = Get $f '_subfolders'
Write-Host ("subfolders toggle default: " + $sub.Checked)
function TreeText($nodes, $depth) { foreach ($n in $nodes) { ("  " * $depth) + $n.Text; TreeText $n.Nodes ($depth + 1) } }
Write-Host "tree (off):"; TreeText $tree.Nodes 0
Shot $f '37-subfolders-off'
$sub.Checked = $true; Pump 1500
Write-Host "tree (on):"; TreeText $tree.Nodes 0
Shot $f '38-subfolders-on'
$sub.Checked = $false; Pump 800
$b5box = Get $f '_b5Only'
Write-Host ("B5 filter label: " + $b5box.Text)
$b5box.Checked = $true; Pump 1500
Shot $f '39-b5-filter'
$detNo = $null; $detOld = $null
foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq 'Bushy no b5') { $detNo = $e.psobject.BaseObject }; if ($e.Name -eq 'Survey old b5') { $detOld = $e.psobject.BaseObject } }
Call $f 'ShowDetail' @($detNo); Pump 1500; Shot $f '40-detail-no-b5'
Call $f 'ShowDetail' @($detOld); Pump 1500; Shot $f '41-detail-old-b5'
Call $f 'CloseDetail' @(); Pump 500
$b5box.Checked = $false; Pump 500
# ---- v6: workshop group, script filters and search, blueprint search, Find grids, project finder ----
$wsBp = "$sbLocal\Ws\Sorter ship"
if (Test-Path $wsBp) {
  $older = "$sbLocal\Ws\Sorter older"; CopyBp $wsBp $older
  $t = [IO.File]::ReadAllText("$older\bp.sbc"); [IO.File]::WriteAllText("$older\bp.sbc", $t.Replace('IsyCount', 'IsyCounter'))
  Remove-Item "$older\setest-bp.json" -Force -ErrorAction SilentlyContinue
}
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'Reload' @(); Pump 1500
Call $f 'ClearScripts' @(); Pump 500
Shot $f '42-scripts-all-with-workshop'
$showWs = Get $f '_showWs'; $showAll = Get $f '_showAll'; $showLocal = Get $f '_showLocal'
$showWs.Checked = $true; Pump 1000; Shot $f '43-scripts-workshop-only'
$showLocal.Checked = $true; Pump 1000; Shot $f '44-scripts-local-only'
$showAll.Checked = $true; Pump 500
$ss = Get $f '_scriptSearch'; $ss.Text = 'sort'; Pump 1200; Shot $f '45-scripts-search'
$ss.Text = ''; Pump 800
$bs = Get $f '_searchBox'; $bs.Text = 'Sorter'; Pump 1500; Shot $f '46-blueprint-search'
$bs.Text = ''; Pump 1000
$wsType = $core.GetType('SEBlueprintOrganizer.Core.WorkshopScripts')
$st = Get-Content "$App\settings.json" -Raw | ConvertFrom-Json
$dirs = [Collections.Generic.List[string]]@($st.WorkshopContentDirs)
$scan = $wsType.GetMethod('Scan').Invoke($null, @($null, $dirs, $null))
$w9001 = $null; foreach ($w in $scan.Scripts) { if ($w.Id -eq '9001') { $w9001 = $w } }
$gf = $core.GetType('SEBlueprintOrganizer.Core.GridFinder')
$projects = $s.GetType().GetField('Projects').GetValue($s)
$entries = $f.GetType().GetField('Entries', $BF).GetValue($f)
function SInv($mi, $a) { $arr = New-Object 'object[]' $a.Count; for ($i = 0; $i -lt $a.Count; $i++) { $x = $a[$i]; if ($x -is [psobject]) { $x = $x.psobject.BaseObject }; $arr[$i] = $x }; $mi.Invoke($null, $arr) }
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
  Write-Host ("find ws:9001: " + $res.Summary)
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); $d.Show($f); Pump 1500; Shot $d '47-find-grids-workshop'; $d.Close(); $d.Dispose()
}
$pusher = [Activator]::CreateInstance($core.GetType('SEBlueprintOrganizer.Core.Pusher'), @($s))
$fsP = $s.Find('FS')
$src = (SInv $gf.GetMethod('ForProject') @($pusher, $fsP, $null))
$res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
Write-Host ("find FS: " + $res.Summary)
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); $d.Show($f); Pump 1500; Shot $d '48-find-grids-local'; $d.Close(); $d.Dispose()
$pd = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.ProjectFinderDialog'), @($s))
(Get $pd '_root').Text = (Split-Path $App)
$pd.Show($f); Pump 3000; Shot $pd '49-project-finder'
$pg = Get $pd '_g'; foreach ($row in $pg.Rows) { if (-not $row.Tag.Added) { $row.Cells['tick'].Value = $true } }; Call $pd 'Sync' @(); Pump 500; Shot $pd '50-project-finder-ticked'
$pd.Close(); $pd.Dispose()
# ---- v7: workshop links recorded in the sidecar ----
$wl = $core.GetType('SEBlueprintOrganizer.Core.WorkshopLinks')
$marked = "$sbLocal\Ws\Sorter marked"
if ((Test-Path $marked) -and $w9001 -ne $null) {
  $r = (SInv $wl.GetMethod('Link') @($marked, '9001', $w9001.Title, [int[]]@(0), 'marked', $false, $null))
  Write-Host ("mark Sorter marked: " + $r)
  $older = "$sbLocal\Ws\Sorter older"
  if (Test-Path $older) {
    $r = (SInv $wl.GetMethod('Link') @($older, '9001', $w9001.Title, [int[]]@(0), 'marked', $false, $null))
    Write-Host ("mark Sorter older: " + $r)
    $t = [IO.File]::ReadAllText("$older\bp.sbc"); [IO.File]::WriteAllText("$older\bp.sbc", $t.Replace('Isy sorting part', 'Isy sorted part'))
  }
}
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'Reload' @(); Pump 1500
$showWs.Checked = $true; Pump 1000
Shot $f '51-scripts-workshop-linked-count'
$showAll.Checked = $true; Pump 800
$entries = $f.GetType().GetField('Entries', $BF).GetValue($f)
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
  Write-Host ("find ws:9001 with links: " + $res.Summary)
  foreach ($mm in $res.Matches) { Write-Host ("  " + $mm.E.RelPath + " #" + $mm.Pb + " " + $mm.Match.Text + " | " + $(if ($mm.Linked -ne $null) { $mm.Linked.StateText } else { "-" })) }
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); $d.Show($f); Pump 1500; Shot $d '52-find-grids-workshop-links'; $d.Close(); $d.Dispose()
}
$m = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.MainForm'), @($s)); $m.Show(); Pump 2500; Shot $m '30-legacy-no-groups'; $m.Close(); $m.Dispose()
$f.Close(); Pump 500
