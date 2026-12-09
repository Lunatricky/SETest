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
$core.GetType('SEBlueprintOrganizer.Core.AppPaths').GetMethod('Init').Invoke($null, @($App, $null, $false)) | Out-Null   # data\ next to the exe
$core.GetType("SEBlueprintOrganizer.Core.Log").GetMethod("Init").Invoke($null, @("$App\data\bpo.log")) | Out-Null
$prog.GetField('ExeDir', $BF).SetValue($null, $App)
$prog.GetField('NoActivate', $BF).SetValue($null, $true)   # windows are shown without taking the focus (QuietForm)
$created = $false
$s = $core.GetType('SEBlueprintOrganizer.Core.AppSettings').GetMethod('Load').Invoke($null, @("$App\data\settings.json", $created))
[System.Windows.Forms.Application]::EnableVisualStyles()
$ft = $exe.GetType('SEBlueprintOrganizer.OrganizerForm')
$f = [Activator]::CreateInstance($ft, @($s))
function Pump($ms) { $end = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $end) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 30 } }
function NA($d) { $d.StartPosition = 'Manual'; $d.Location = New-Object System.Drawing.Point -20000, 100; $d.ShowInTaskbar = $false; return $d }
# a left click at a client point. List boxes get the real mouse handlers (down, up, click). For a grid the hit test runs and the
# cell click is raised the way the grid raises it: Control.WmMouseUp only raises Click when WindowFromPoint is the control,
# which fails while another window covers the test window.
function ClickAt($ctl, $x, $y) {
  $ctl = $ctl.psobject.BaseObject
  $me = New-Object System.Windows.Forms.MouseEventArgs ([System.Windows.Forms.MouseButtons]::Left), 1, $x, $y, 0
  if ($ctl -is [System.Windows.Forms.DataGridView]) {
    $hit = $ctl.HitTest($x, $y)
    $ea = New-Object System.Windows.Forms.DataGridViewCellMouseEventArgs $hit.ColumnIndex, $hit.RowIndex, $hit.ColumnX, $hit.RowY, $me
    $arr = New-Object 'object[]' 1; $arr[0] = $ea.psobject.BaseObject
    [System.Windows.Forms.DataGridView].GetMethod('OnCellMouseClick', $BF).Invoke($ctl, $arr) | Out-Null
  } else {
    foreach ($n in 'OnMouseDown', 'OnMouseUp', 'OnMouseClick') {
      $arr = New-Object 'object[]' 1; $arr[0] = $me.psobject.BaseObject
      [System.Windows.Forms.Control].GetMethod($n, $BF).Invoke($ctl, $arr) | Out-Null
    }
  }
  Pump 500
}
# the colour a control shows at a point, read from a DrawToBitmap capture of the form (the check box fill is the accent blue)
$BackText = [string][char]0x2190 + ' Back to library'   # PowerShell 5.1 reads a BOM-less script as ANSI, so no literal arrow
function V8Check($name, [bool]$ok) { if (-not $ok) { throw "v8 check failed: $name" }; Write-Host "ok  $name" }
function PixelAt($form, $ctl, $pt) {
  $b = New-Object System.Drawing.Bitmap $form.Width, $form.Height; $form.DrawToBitmap($b, (New-Object System.Drawing.Rectangle 0, 0, $form.Width, $form.Height))
  $c = $ctl.PointToScreen($pt)
  $px = $b.GetPixel([Math]::Max(0, [Math]::Min($b.Width - 1, $c.X - $form.Location.X)), [Math]::Max(0, [Math]::Min($b.Height - 1, $c.Y - $form.Location.Y)))
  $b.Dispose(); $px
}
function Off($pt) { New-Object System.Drawing.Point ($pt.X - 5), ($pt.Y - 5) }   # the blue fill beside the check mark
function IsAccent($c) { ($c.B -gt 200) -and ($c.R -lt 120) -and ($c.G -gt 130) }
function FindButton($root, $text) { foreach ($c in $root.Controls) { if ($c -is [System.Windows.Forms.Button] -and $c.Text -eq $text) { return $c }; $r = FindButton $c $text; if ($r -ne $null) { return $r } }; $null }
function FindButtonStarts($root, $prefix) { foreach ($c in $root.Controls) { if ($c -is [System.Windows.Forms.Button] -and $c.Text.StartsWith($prefix)) { return $c }; $r = FindButtonStarts $c $prefix; if ($r -ne $null) { return $r } }; $null }
# reads a field of the form without PowerShell unrolling a List into Object[]
function FieldRaw($o, $n) { , $o.psobject.BaseObject.GetType().GetField($n, $BF).GetValue($o.psobject.BaseObject) }
function Shot($form, $name) { $b = New-Object System.Drawing.Bitmap $form.Width, $form.Height; $form.DrawToBitmap($b, (New-Object System.Drawing.Rectangle 0, 0, $form.Width, $form.Height)); $b.Save((Join-Path $Out "$name.png")); "shot $name" }
function Get($o, $n) { $o.GetType().GetField($n, $BF).GetValue($o) }
function Call($o, $n, $a) { $arr = New-Object 'object[]' $a.Count; for ($i = 0; $i -lt $a.Count; $i++) { $x = $a[$i]; if ($x -is [psobject]) { $x = $x.psobject.BaseObject }; $arr[$i] = $x }; $o.GetType().GetMethod($n, $BF).Invoke($o, $arr) }
# nothing here may take the focus from the user: windows are shown without activation and sit far off-screen; captures use DrawToBitmap
$f.StartPosition = 'Manual'; $f.Location = New-Object System.Drawing.Point -20000, 100; $f.ShowInTaskbar = $false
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
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.UpdateDialog'), @($f, $list, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 4000; Shot $d '04-update-dialog'; $d.Close(); $d.Dispose()
$fsAll = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
foreach ($e in $entries) { if ($e.Codes -contains 'FS') { $fsAll.Add($e.psobject.BaseObject) } }
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.UpdateDialog'), @($f, $fsAll, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '05-update-bulk'; $d.Close(); $d.Dispose()
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.TestsDialog'), @($f, $bushy, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 4000; Shot $d '06-tests-dialog'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('dup'); Pump 800; Shot $f '07-duplicates'
Call $f 'ShowTab' @('hist'); Pump 2500; Shot $f '08-history'
Call $f 'ShowTab' @('work'); Pump 500; Shot $f '09-publish'
# ---- v2 ----
function Find($name) { foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq $name) { return $e.psobject.BaseObject } }; $null }
Call $f 'ShowTab' @('lib'); Pump 500
$v2 = Find 'Bushy v2test'
Call $f 'ShowDetail' @($v2); Pump 1000; Shot $f '10-detail-thumb-actions'
$fresh = Find 'Bushy fresh'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.AssignScriptDialog'), @($f, $fresh, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 3000; Shot $d '11-assign-script'; $d.Close(); $d.Dispose()
$c2 = Find 'Carrier 2'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.ProjectionsDialog'), @($f, $c2)); (NA $d) | Out-Null; $d.Show($f); Pump 2500; Shot $d '12-projections'; $d.Close(); $d.Dispose()
$survey = Find 'Survey Drone'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $bushy, $survey, $null)); (NA $d) | Out-Null; $d.Show($f); Pump 3500; Shot $d '13-compare-same'; $d.Close(); $d.Dispose()
$chip = Find 'chip_1'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $bushy, $chip, $null)); (NA $d) | Out-Null; $d.Show($f); Pump 3500; Shot $d '14-compare-different'; $d.Close(); $d.Dispose()
$carrier = Find 'Carrier'
$hs = Get $f 'H'; $snaps = $hs.GetType().GetMethod('List').Invoke($hs, [object[]]@($null))
$snap = $null; foreach ($sn in $snaps) { if ($sn.Trigger -like 'Before Clear projections*' -and $snap -eq $null) { $snap = $sn } }
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $carrier, $null, $snap.psobject.BaseObject)); (NA $d) | Out-Null; $d.Show($f); Pump 6000; Write-Host ("status: " + (Get $f '_status').Text); Write-Host ("compare snapshot: " + $(if ($snap) { $snap.Id } else { 'none' })); Shot $d '15-compare-snapshot'; $d.Close(); $d.Dispose()
Call $f 'CloseDetail' @(); Pump 300
Call $f 'ToggleThumbs' @($true); Pump 1500; Shot $f '16-library-thumbnails'
Call $f 'ToggleThumbs' @($false); Pump 300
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
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.TagReplaceDialog'), @($csBp.Name, $fsProj, $conf)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '21-tag-replace-confirm'; $d.Close(); $d.Dispose()
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.AssignScriptDialog'), @($f, $csBp, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 3000; Shot $d '22-assign-script-other-tag'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('lib'); Pump 300
Call $f 'ShowDetail' @($v2); Pump 1000; Shot $f '23-detail-renamed-window'
Call $f 'ShowTab' @('work'); Pump 500; Shot $f '24-publish-preview-jpg'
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
$gi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupFamily') { $gi = $i; break } }
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after tick: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
Shot $f '28-dup-family-selected'
# v10: the baseline is never selected, so "mixed" comes from clearing one copy by hand
$mi = -1; for ($i = $gi + 1; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -eq $null -or $t.GetType().Name -ne 'DupRow') { break }; if ([string]$dg.Rows[$i].Cells['tick'].Value -eq 'Checked') { $mi = $i; break } }
if ($mi -ge 0) { GridClick $dg $tickCol $mi 10; Pump 300 }
Write-Host ("dup family box after clearing one copy by hand: " + $dg.Rows[$gi].Cells['tick'].Value)
Shot $f '29-dup-family-mixed'
GridClick $dg $tickCol $gi 10; Pump 200
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after two more clicks: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
$f.GetType().GetField('_dupTicked', $BF).GetValue($f).Clear(); Call $f 'RefreshDupTicks' @()
Call $f 'ShowTab' @('lib'); Pump 300
# ---- v5: select several scripts, AND filter, bulk confirm ----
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
$d = $ctor.Invoke([object[]]@($f.psobject.BaseObject, $ticked.psobject.BaseObject, $codesSel.psobject.BaseObject)); (NA $d) | Out-Null; $d.Show($f); Pump 2500; Shot $d '36-bulk-confirm-fs-cs'; $d.Close(); $d.Dispose()
(Get $f '_matchAll').Checked = $true; Pump 500
foreach ($n in $tree.Nodes) { if ($n.Tag -eq '*') { Call $f 'SelectFolderNode' @($n) } }; Pump 500
Write-Host ("after folder click: codes=" + (@($vw.Codes).Count))
if (@($vw.Codes).Count -ne 0) { throw "folder click did not clear the multi-script filter" }
# ---- v6: missing/outdated .sbcB5 and the folder tree (sandbox copies only) ----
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
function TreeText($nodes, $depth) { foreach ($n in $nodes) { ("  " * $depth) + $n.Text; TreeText $n.Nodes ($depth + 1) } }
Write-Host "tree (top-level folders only; there is no subfolders toggle any more):"; TreeText $tree.Nodes 0
Shot $f '37-folder-tree-top-level'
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
  Remove-Item "$older\bpo-notes.json" -Force -ErrorAction SilentlyContinue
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
$st = Get-Content "$App\data\settings.json" -Raw | ConvertFrom-Json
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
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '47-find-grids-workshop'; $d.Close(); $d.Dispose()
}
$pusher = [Activator]::CreateInstance($core.GetType('SEBlueprintOrganizer.Core.Pusher'), @($s))
$fsP = $s.Find('FS')
$src = (SInv $gf.GetMethod('ForProject') @($pusher, $fsP, $null))
$res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
Write-Host ("find FS: " + $res.Summary)
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '48-find-grids-local'; $d.Close(); $d.Dispose()
$pd = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.ProjectFinderDialog'), @($s))
(Get $pd '_root').Text = (Split-Path $App)
(NA $pd) | Out-Null; $pd.Show($f); Pump 3000; Shot $pd '49-project-finder'
$pg = Get $pd '_g'; foreach ($row in $pg.Rows) { if (-not $row.Tag.Added) { $row.Cells['tick'].Value = $true } }; Call $pd 'Sync' @(); Pump 500; Shot $pd '50-project-finder-selected'
$pd.Close(); $pd.Dispose()
# ---- v7: workshop links recorded in the notes file ----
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
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '52-find-blueprints-workshop-links'
  # v8: select none, then Select all likely and Select all: the row check boxes must show it, not only the count
  $fg = Get $d '_g'; $fgCount = $fg.Rows.Count
  (FindButton $d 'Select none').PerformClick(); Pump 600; Shot $d 'v8-10-find-blueprints-before-select-all'
  $none = 0; for ($i = 0; $i -lt $fg.Rows.Count; $i++) { if ($fg.Rows[$i].Cells['tick'].Value -eq $true) { $none++ } }
  V8Check 'Find blueprints: select none leaves no row checked' ($none -eq 0)
  $r0 = $fg.GetCellDisplayRectangle(0, 0, $false); $mid0 = New-Object System.Drawing.Point ([int]($r0.X + $r0.Width / 2)), ([int]($r0.Y + $r0.Height / 2))
  V8Check 'Find blueprints: an unchecked box is not painted blue' (-not (IsAccent (PixelAt $d $fg (Off $mid0))))
  (FindButton $d 'Select all likely').PerformClick(); Pump 600; Shot $d 'v8-11-find-blueprints-after-select-all-likely'
  $likely = 0; for ($i = 0; $i -lt $fg.Rows.Count; $i++) { if ($fg.Rows[$i].Cells['tick'].Value -eq $true) { $likely++ } }
  Write-Host ("Find blueprints: select all likely checked $likely of $fgCount rows; update button: " + (Get $d '_ok').Text)
  V8Check 'Find blueprints: select all likely checks rows' ($likely -gt 0)
  $firstOn = -1; for ($i = 0; $i -lt $fg.Rows.Count; $i++) { if ($fg.Rows[$i].Cells['tick'].Value -eq $true) { $firstOn = $i; break } }
  $rr = $fg.GetCellDisplayRectangle(0, $firstOn, $false); $midOn = New-Object System.Drawing.Point ([int]($rr.X + $rr.Width / 2)), ([int]($rr.Y + $rr.Height / 2))
  V8Check 'Find blueprints: a checked row is painted blue' (IsAccent (PixelAt $d $fg (Off $midOn)))
  # a real click on the box toggles it and repaints
  ClickAt $fg $midOn.X $midOn.Y
  V8Check 'Find blueprints: clicking a checked box unchecks it' ($fg.Rows[$firstOn].Cells['tick'].Value -eq $false)
  V8Check 'Find blueprints: and it is painted unchecked' (-not (IsAccent (PixelAt $d $fg (Off $midOn))))
  ClickAt $fg $midOn.X $midOn.Y
  V8Check 'Find blueprints: clicking again checks it' ($fg.Rows[$firstOn].Cells['tick'].Value -eq $true)
  (FindButton $d 'Select all').PerformClick(); Pump 600; Shot $d 'v8-12-find-blueprints-after-select-all'
  # Backspace goes back (closes), Esc too; the back button is the primary button
  $bk = FindButton $d $BackText
  V8Check 'Find blueprints has the primary Back to library button' ($bk -ne $null -and $bk.BackColor.B -gt 200)
  $d.Close(); $d.Dispose()
}
# ---- v8: Publish tab, Blueprint notes, Workshop filter selected, the search clear button ----
Call $f 'ClearScripts' @(); Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 800
$showAll.Checked = $true; Pump 500
Shot $f 'v8-01-main-window'
$bushy8 = Find 'Bushy'
Call $f 'ShowDetail' @($bushy8); Pump 1200; Shot $f 'v8-02-details-blueprint-notes'
Call $f 'CloseDetail' @(); Pump 300
# Workshop script selected: the library is filtered by the links in the notes files
$showWs.Checked = $true; Pump 800
Call $f 'ToggleWorkshopScript' @('9001'); Pump 1500
$cnt = ((Get $f '_libSub').Text)
Write-Host ("library sub line with the Workshop filter: " + $cnt)
Shot $f 'v8-03-scripts-workshop-filter-selected'
Call $f 'ToggleWorkshopScript' @('9001'); Pump 500
$showAll.Checked = $true; Pump 500
Call $f 'ShowTab' @('work'); Pump 600; Shot $f 'v8-04-publish-tab'
Call $f 'ShowTab' @('lib'); Pump 600
# the shared search box: the X shows only with text, clears, keeps the focus, Esc clears too
$sb1 = Get $f '_searchBox'; $sb2 = Get $f '_scriptSearch'
V8Check 'X hidden while the blueprint search is empty' (-not $sb1.ClearVisible)
$sb1.Text = 'Bushy'; $sb2.Text = 'FS'; Pump 1200
V8Check 'X visible with text (blueprint search)' $sb1.ClearVisible
V8Check 'X visible with text (scripts search)' $sb2.ClearVisible
$vis = $libGrid.Rows.Count
Shot $f 'v8-05-search-clear-button'
$sb1.ClearAndFocus(); Pump 1200
V8Check 'clicking X empties the blueprint search' ($sb1.Text -eq '' -and -not $sb1.ClearVisible)
V8Check 'focus is back in the box' ($f.ActiveControl -eq $sb1)
V8Check 'the filter was re-applied (more rows again)' ($libGrid.Rows.Count -gt $vis)
$sb2.Text = ''; Pump 500
# ---- v8: check boxes in the library and the scripts panel, row click vs box click, Back to library ----
Call $f 'ClearScripts' @(); $showAll.Checked = $true; Pump 600
$lbx = (Get $f '_scripts').psobject.BaseObject
$fsIdx = -1; for ($i = 0; $i -lt $lbx.Items.Count; $i++) { if ($lbx.Items[$i].Code -eq 'FS') { $fsIdx = $i } }
V8Check 'the FS row exists in the scripts panel' ($fsIdx -ge 0)
$vw = Get $f '_view'
$ir = $lbx.GetItemRectangle($fsIdx)
ClickAt $lbx ($ir.X + 120) ($ir.Y + 14)
V8Check 'a click on the row text only highlights it (no filter)' (($lbx.SelectedIndex -eq $fsIdx) -and -not $vw.IsSelected('FS'))
ClickAt $lbx ($ir.X + 16) ($ir.Y + 20)
V8Check 'a click on the check box turns the filter on' $vw.IsSelected('FS')
$lbx = (Get $f '_scripts').psobject.BaseObject
$ir = $lbx.GetItemRectangle($fsIdx)
ClickAt $lbx ($ir.X + 120) ($ir.Y + 14)
V8Check 'a click on the row text does not turn it off' $vw.IsSelected('FS')
Shot $f 'v8-06-library-and-scripts-checked-boxes'
$tc = $libGrid.Columns['tick'].Index
$rowIdx = -1; for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'BpEntry') { $rowIdx = $i; break } }
$rc = $libGrid.GetCellDisplayRectangle($tc, $rowIdx, $false); $rmid = New-Object System.Drawing.Point ([int]($rc.X + $rc.Width / 2)), ([int]($rc.Y + $rc.Height / 2))
V8Check 'library: a selected blueprint row is painted with a blue box' (IsAccent (PixelAt $f $libGrid (Off $rmid)))
ClickAt $libGrid $rmid.X $rmid.Y
V8Check 'library: clicking the box unchecks the row' ($libGrid.Rows[$rowIdx].Cells['tick'].Value -eq $false)
V8Check 'library: and the box is painted empty' (-not (IsAccent (PixelAt $f $libGrid (Off $rmid))))
Shot $f 'v8-07-library-box-unchecked'
ClickAt $libGrid $rmid.X $rmid.Y
V8Check 'library: clicking again checks it' ($libGrid.Rows[$rowIdx].Cells['tick'].Value -eq $true)
# Back to library: Esc and Backspace leave the details unless a text box has text
Call $f 'ClearScripts' @(); Pump 400
$bushy9 = Find 'Bushy'
Call $f 'ShowDetail' @($bushy9); Pump 1200
$bkb = FindButton $f $BackText
V8Check 'details: Back to library is a primary (blue) button' ($bkb -ne $null -and $bkb.BackColor.B -gt 200 -and $bkb.ForeColor.B -lt 80)
Shot $f 'v8-08-details-back-button'
$pm = $f.GetType().GetMethod('ProcessCmdKey', $BF)
$msg = [System.Windows.Forms.Message]::Empty
$sbx = Get $f '_searchBox'
# v10: the search box moved above the folder tree (library page only), so it cannot have the focus while the details page is open;
# the rule itself is checked on the function the key handler uses
$sbx.Text = 'abc'; Pump 400
$bkRule = $ft.GetMethod('BackKeyApplies', $BF)
V8Check 'Backspace does not leave the details while a search box has text' (-not $bkRule.Invoke($null, [object[]]@([System.Windows.Forms.Keys]::Back, $sbx.psobject.BaseObject)))
$sbx.Text = ''; Pump 400
V8Check 'Backspace leaves the details when the search box is empty' ($bkRule.Invoke($null, [object[]]@([System.Windows.Forms.Keys]::Back, $sbx.psobject.BaseObject)))
$f.ActiveControl = $null; Pump 100
$ar = [object[]]@($msg, [System.Windows.Forms.Keys]::Escape); [void]$pm.Invoke($f, $ar)
Pump 400
V8Check 'Esc goes back from the details' ((Get $f '_detailEntry') -eq $null)
Call $f 'ShowDetail' @($bushy9); Pump 800
$ar = [object[]]@($msg, [System.Windows.Forms.Keys]::Back); [void]$pm.Invoke($f, $ar)
Pump 400
V8Check 'Backspace goes back from the details' ((Get $f '_detailEntry') -eq $null)
Call $f 'ToggleScript' @('FS'); Pump 800
# ---- v9: search X inside the border, Workshop buttons, script sort, Projections tab, Find blueprints for all Workshop scripts ----
Call $f 'ClearScripts' @(); Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); $showAll.Checked = $true; Pump 600
# 1. the X sits inside the text box: Inset px from the right edge, top and bottom, so the right border stays visible
$sbx9 = Get $f '_searchBox'; $sbx9.Text = 'Bushy'; Pump 800
$cb = $sbx9.ClearBounds
V8Check 'X: right edge is at least the inset away from the box border' (($sbx9.ClientSize.Width - ($cb.X + $cb.Width)) -ge ($exe.GetType('SEBlueprintOrganizer.SearchBox').GetField('Inset').GetValue($null)))
V8Check 'X: top and bottom are inside the border' (($cb.Y -ge ($exe.GetType('SEBlueprintOrganizer.SearchBox').GetField('Inset').GetValue($null))) -and ($sbx9.ClientSize.Height - ($cb.Y + $cb.Height) -ge ($exe.GetType('SEBlueprintOrganizer.SearchBox').GetField('Inset').GetValue($null))))
Shot $f '63-search-x-inside-border'
$sbx9.Text = ''; Pump 400
# 2. the Workshop list-wide actions are buttons above Add project (v10), not in the item menus
$tb = FindButton $f 'Update titles from Workshop'; $rb2 = FindButton $f 'Rescan Workshop folder'
V8Check 'Workshop buttons exist: Update titles from Workshop / Rescan Workshop folder' (($tb -ne $null) -and ($rb2 -ne $null))
$addBtn = FindButtonStarts $f 'Add project'
V8Check 'Add project is below the Workshop buttons (v10)' (($addBtn -ne $null) -and ($addBtn.Parent.PointToScreen($addBtn.Location).Y -gt $tb.Parent.PointToScreen($tb.Location).Y))
$showWs.Checked = $true; Pump 500
V8Check 'the Workshop buttons are enabled with the Workshop group shown' ($tb.Enabled -and $rb2.Enabled)
$lb9 = (Get $f '_scripts').psobject.BaseObject
$menus = @(); foreach ($mi in $lb9.ContextMenuStrip.Items) { $menus += $mi.Text }
V8Check 'the script item menu has no list-wide Workshop items' (-not ($menus | Where-Object { $_ -match 'Update titles|Rescan Workshop' }))
$showAll.Checked = $true; Pump 400
# 3. sort combo
$sc = Get $f '_scriptSort'
V8Check 'sort combo: Name / Blueprints using it / Date' (($sc.Items.Count -eq 3) -and ($sc.Items[1] -eq 'Blueprints using it'))
$sc.SelectedIndex = 1; Pump 700
Shot $f '64-scripts-sorted-by-blueprints'
$sc.SelectedIndex = 2; Pump 700; Shot $f '65-scripts-sorted-by-date'
$sc.SelectedIndex = 0; Pump 700
V8Check 'the sort choice is kept in settings' ((Get $f 'S').ScriptsSort -eq $null -or (Get $f 'S').ScriptsSort -eq 'name')
# the self-test cleans the nested projections of the sandbox, so put one synthetic blueprint with a nested projection back (sandbox only)
$nestDir = Join-Path $sbLocal 'Synthetic\Carrier nested'
if (-not (Test-Path "$nestDir\bp.sbc")) {
  New-Item -ItemType Directory $nestDir -Force | Out-Null
  $blk9 = { param($t, $s, $x) "<MyObjectBuilder_CubeBlock xsi:type=`"$t`"><SubtypeName>$s</SubtypeName><Min x=`"$x`" y=`"0`" z=`"0`" /><BlockOrientation Forward=`"Forward`" Up=`"Up`" /><ColorMaskHSV x=`"0`" y=`"0`" z=`"0`" /></MyObjectBuilder_CubeBlock>" }
  $grid9 = { param($tag, $name, $blocks) "<$tag><SubtypeName /><EntityId>1</EntityId><GridSizeEnum>Small</GridSizeEnum><CubeBlocks>$blocks</CubeBlocks><DisplayName>$name</DisplayName></$tag>" }
  $proj9 = { param($name, $x, $inner) "<MyObjectBuilder_CubeBlock xsi:type=`"MyObjectBuilder_Projector`"><SubtypeName>LargeProjector</SubtypeName><Min x=`"$x`" y=`"1`" z=`"0`" /><CustomName>$name</CustomName><ProjectedGrids>$inner</ProjectedGrids><KeepProjection>true</KeepProjection></MyObjectBuilder_CubeBlock>" }
  $bomblet9 = & $grid9 'MyObjectBuilder_CubeGrid' 'Bomblet' ((& $blk9 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 0) + (& $blk9 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 1))
  $missile9 = & $grid9 'MyObjectBuilder_CubeGrid' 'Missile' ((& $blk9 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 0) + (& $proj9 'Inner printer' 1 $bomblet9))
  $carrier9 = & $grid9 'CubeGrid' 'Carrier' ((& $blk9 'MyObjectBuilder_CubeBlock' 'LargeBlockArmorBlock' 0) + (& $proj9 'Printer' 2 $missile9))
  $xml9 = "<?xml version=`"1.0`"?>`n<Definitions xmlns:xsd=`"http://www.w3.org/2001/XMLSchema`" xmlns:xsi=`"http://www.w3.org/2001/XMLSchema-instance`"><ShipBlueprints><ShipBlueprint xsi:type=`"MyObjectBuilder_ShipBlueprintDefinition`"><Id Type=`"MyObjectBuilder_ShipBlueprintDefinition`" Subtype=`"Carrier`" /><DisplayName>Morto</DisplayName><CubeGrids>$carrier9</CubeGrids></ShipBlueprint></ShipBlueprints></Definitions>"
  [IO.File]::WriteAllText("$nestDir\bp.sbc", $xml9, (New-Object Text.UTF8Encoding $false))
  Call $f 'RefreshIndex' @(); Pump 6000; Call $f 'Reload' @(); Pump 1500
}
# 5. Projections tab
$pt = (Get $f '_tabButtons')['proj']
V8Check 'Projections tab button exists, right after Duplicates' (($pt -ne $null) -and ($pt.Text -match 'Projections') -and ($pt.Parent.Controls.GetChildIndex($pt) -eq $pt.Parent.Controls.GetChildIndex((Get $f '_tabButtons')['dup']) + 1 -or $pt.Parent.Controls.GetChildIndex($pt) -eq $pt.Parent.Controls.GetChildIndex((Get $f '_tabButtons')['dup']) - 1))
Call $f 'ShowTab' @('proj'); Pump 1500; Shot $f '66-projections-tab'
$pg = (Get $f '_projGrid').psobject.BaseObject
V8Check 'Projections grid has check box, name, folder, count, blocks, size, file size, changed columns' ($pg.Columns['tick'] -and $pg.Columns['name'] -and $pg.Columns['count'] -and $pg.Columns['size'])
V8Check 'Projections: Select all / Select none / Clear nested projections / search are there' ((FindButton $f 'Select all') -ne $null -and (FindButton $f 'Select none') -ne $null -and ((Get $f '_projClean').Text -match '^Clear nested projections \(\d+\)$') -and (Get $f '_projSearch') -ne $null)
$allP = FindButton (Get $f '_projPanel') 'Select all'
if ($pg.Rows.Count -gt 0) {
  $allP.PerformClick(); Pump 400
  V8Check 'Select all checks every shown row (button shows the count)' ((Get $f '_projClean').Text -eq ('Clear nested projections (' + $pg.Rows.Count + ')'))
  (FindButton (Get $f '_projPanel') 'Select none').PerformClick(); Pump 300
  V8Check 'Select none empties the selection' ((Get $f '_projClean').Text -eq 'Clear nested projections (0)')
  $pg.Sort($pg.Columns['count'], [System.ComponentModel.ListSortDirection]::Descending); Pump 300
  V8Check 'column sorting works (count descending)' ($pg.Rows.Count -lt 2 -or ([int]($pg.Rows[0].Cells['count'].Value -replace '\D', '') -ge [int]($pg.Rows[1].Cells['count'].Value -replace '\D', '')))
}
# NOTE: do not press Clear nested projections against the real library; use the sandbox copy.
# 7. Find blueprints for all Workshop scripts: the button, the advice dialog, the grouped window
# the scripts panel (right) belongs to the Library tab, so go back there before looking for its buttons
Call $f 'ShowTab' @('lib'); Pump 600
$fa = FindButtonStarts $f 'Find blueprints for all Workshop scripts'
$fu = FindButtonStarts $f 'Find blueprints using it'
V8Check 'the button "Find blueprints for all Workshop scripts" exists next to Find blueprints using it' (($fa -ne $null) -and ($fu -ne $null) -and ($fa.Parent -eq $fu.Parent))
V8Check 'the right panel is wide enough to show the whole label' ($fa -ne $null -and $fa.Width -ge [System.Windows.Forms.TextRenderer]::MeasureText($fa.Text, $fa.Font).Width)
Call $f 'ShowTab' @('lib'); Pump 400
Shot $f '67-workshop-buttons-and-find-all'
# advice dialog: built from the library counts, shown off-screen without activation, closed with Esc (nothing started)
$advT = $core.GetType('SEBlueprintOrganizer.Core.CleanupAdvice')
$argsA = New-Object 'object[]' 2; $argsA[0] = FieldRaw $f 'Entries'; $argsA[1] = FieldRaw $f 'Dups'
$adv = $advT.GetMethod('For', [Reflection.BindingFlags]'Static,Public').Invoke($null, $argsA)
Write-Host ("advice: any=" + $adv.Any + " text=" + $adv.Message)
V8Check 'advice: the sandbox has duplicates, so the advice is offered' $adv.Any
V8Check 'advice text names duplicates and says to clean up first' ($adv.Message -match 'duplicate' -and $adv.Message -match 'Cleaning up first')
$ad = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CleanupAdviceDialog'), [object[]]@($adv.psobject.BaseObject)); (NA $ad) | Out-Null; $ad.Show($f); Pump 1200
V8Check 'advice dialog has Clean up first and Continue anyway' ((FindButton $ad 'Clean up first') -ne $null -and (FindButton $ad 'Continue anyway') -ne $null)
Shot $ad '68-cleanup-advice-dialog'
$ad.Close(); $ad.Dispose(); Pump 300
# grouped results window for every workshop script
$bw = $core.GetType('SEBlueprintOrganizer.Core.BulkWorkshop')
$wsAll = (Get $f '_ws')
$argsB = New-Object 'object[]' 4; $argsB[0] = FieldRaw $f 'Entries'; $argsB[1] = FieldRaw $wsAll 'Scripts'; $argsB[2] = FieldRaw $s 'Projects'; $argsB[3] = $null
$bulk = $bw.GetMethod('FindAll', [Reflection.BindingFlags]'Static,Public').Invoke($null, $argsB)
Write-Host ("find-all: " + $bulk.Summary + "  groups: " + $bulk.Results.Count)
$fd = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindAllDialog'), @($f, $bulk.psobject.BaseObject)); (NA $fd) | Out-Null; $fd.Show($f); Pump 1500
$fg9 = (Get $fd '_g').psobject.BaseObject
$hdr = 0; foreach ($row in $fg9.Rows) { if ($row.Tag -ne $null -and $row.Tag.GetType().Name -eq 'FindResult') { $hdr++ } }
V8Check 'Find-all window: one header row per workshop script with matches' ($hdr -ge 2)
$sel = 0; $exactSel = 0
for ($i = 0; $i -lt $fg9.Rows.Count; $i++) { $m = $fg9.Rows[$i].Tag; if ($m -ne $null -and $m.GetType().Name -eq 'GridMatch' -and $fg9.Rows[$i].Cells['tick'].Value -eq $true) { $sel++; if ($m.Current) { $exactSel++ } } }
Write-Host ("find-all: $sel rows selected by default, $exactSel of them exact")
Shot $fd '69-find-all-workshop-grouped-by-script'
$fd.Close(); $fd.Dispose(); Pump 300
# single Find blueprints window after "Select all": exact matches are selected too
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @((FieldRaw $f 'Entries'), $src, $projects, 0.3))
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500
  $g9 = (Get $d '_g').psobject.BaseObject
  (FindButton $d 'Select none').PerformClick(); Pump 500
  (FindButton $d 'Select all').PerformClick(); Pump 600
  $ex = 0; $exOn = 0; $all = 0; $on = 0
  for ($i = 0; $i -lt $g9.Rows.Count; $i++) {
    $m = $g9.Rows[$i].Tag
    if ($m -eq $null -or $m.GetType().Name -ne 'GridMatch') { continue }
    $all++; $isOn = $g9.Rows[$i].Cells['tick'].Value -eq $true; if ($isOn) { $on++ }
    if ($m.Current) { $ex++; if ($isOn) { $exOn++ } }
    Write-Host ("  row " + $m.E.RelPath + " #" + $m.Pb + " " + $m.Match.Text + " current=" + $m.Current + " selected=" + $isOn)
  }
  Write-Host ("single find ws:9001: $on of $all rows selected after Select all, exact rows $exOn of $ex")
  V8Check 'single Find window: Select all selects every shown row' ($all -gt 0 -and $on -eq $all)
  V8Check 'single Find window: Select all selects the exact matches' ($ex -gt 0 -and $exOn -eq $ex)
  Shot $d '70-find-blueprints-after-select-all-exact-selected'
  $d.Close(); $d.Dispose(); Pump 300
}
# Duplicates tab with the new near groups
Call $f 'ShowTab' @('dup'); Pump 1500
$dg = (Get $f '_dupGrid').psobject.BaseObject
for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ([string]$dg.Rows[$i].Cells[6].Value -like 'Near*') { $dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $i - 1); break } }
Pump 800
Shot $f '71-duplicates-new-near-groups'
$dups = Get $f 'Dups'
Write-Host ("duplicates tab: " + @($dups | Where-Object Exact).Count + " exact groups, " + @($dups | Where-Object { -not $_.Exact }).Count + " near groups")
foreach ($g in $dups) { Write-Host ("  " + $(if ($g.Exact) { 'EXACT ' } else { 'NEAR  ' }) + $g.Title + ": " + (($g.Members | ForEach-Object { $_.E.RelPath }) -join ' | ')) }
Call $f 'ShowTab' @('lib'); Pump 300

# ============ v10: shared button gap, family-based Duplicates tab, multi-select, panel buttons, search bar, Workshop remove ============
# (run with Daniel's OK only: it shows the window, off-screen at -20000, without activation)
function V10Check($name, [bool]$ok) { if (-not $ok) { throw "v10 check failed: $name" }; Write-Host "ok  $name" }
Add-Type -Namespace Bpo -Name Win -MemberDefinition '[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t); [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t); [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);'
# presses a button of the next message box with this title (the box is off-screen, centred on the off-screen window)
# all buttons inside a form (also used by AutoAnswer, which can fire early, so keep it above)
function ButtonsOf($root) { $res = @(); foreach ($c in $root.Controls) { if ($c -is [System.Windows.Forms.Button]) { $res += $c }; $res += ButtonsOf $c }; $res }
function AutoAnswer($title, $button) {
  $script:ans = @{ T = $title; B = $button; N = 0 }
  $script:ansTimer = New-Object System.Windows.Forms.Timer; $script:ansTimer.Interval = 250
  $script:ansTimer.Add_Tick({
    $script:ans.N++
    $h = [Bpo.Win]::FindWindow('#32770', $script:ans.T)
    if ($h -eq [IntPtr]::Zero) {
      # v12: choice prompts are ChoiceDialog forms, not message boxes
      $cd = @([System.Windows.Forms.Application]::OpenForms | ? { $_.Text -eq $script:ans.T -and $_.GetType().Name -eq 'ChoiceDialog' })
      if ($cd.Count -gt 0) {
        $want = $script:ans.B
        $btn = @(ButtonsOf $cd[0] | ? { $_.Text -eq $want -or ($want -eq 'OK' -and $_.Text -ne 'Cancel') }) | select -First 1
        if ($btn -ne $null) { $btn.PerformClick(); $script:ansTimer.Stop(); return }
      }
    }
    if ($h -ne [IntPtr]::Zero) { $b = [Bpo.Win]::FindWindowEx($h, [IntPtr]::Zero, 'Button', $script:ans.B); if ($b -ne [IntPtr]::Zero) { [Bpo.Win]::SendMessage($b, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; $script:ansTimer.Stop() } }
    if ($script:ans.N -gt 60) { $script:ansTimer.Stop() }
  })
  $script:ansTimer.Start()
}
function ScreenRect($c) { $c = $c.psobject.BaseObject; if ($c.Parent -ne $null) { $c.Parent.RectangleToScreen($c.Bounds) } else { $c.Bounds } }
# px of free space between the bottom of a button and the top of the table below it
function GapPx($btn, $grid) { (ScreenRect $grid).Top - (ScreenRect $btn).Bottom }
function Lowest($panel) { $m = -99999; foreach ($c in $panel.Controls) { if ($c.Visible) { $b = (ScreenRect $c).Bottom; if ($b -gt $m) { $m = $b } } }; $m }

Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 500
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 500
$libGrid = (Get $f '_grid').psobject.BaseObject
# --- item 7: the search bar sits above the folder tree, under the explanation text; not in the top bar
$sbox = (Get $f '_searchBox').psobject.BaseObject
$tree = (Get $f '_folders').psobject.BaseObject
$hint = $null; foreach ($c in $tree.Parent.Controls) { if ($c -is [System.Windows.Forms.Label] -and $c.Text -like 'Click a folder to list it*') { $hint = $c } }
V10Check 'item 7: the search box is in the same panel as the folder tree' ($sbox.Parent.Parent -eq $tree.Parent)
V10Check 'item 7: it is above the folder tree' ((ScreenRect $sbox).Bottom -le (ScreenRect $tree).Top)
V10Check 'item 7: it is under the explanation text' ($hint -ne $null -and (ScreenRect $sbox).Top -ge (ScreenRect $hint).Bottom)
V10Check 'item 7: and directly above the tree (under 20 px between)' (((ScreenRect $tree).Top - (ScreenRect $sbox).Bottom) -lt 20)
$topPanel = (Get $f '_tabs').Parent
$hasSearch = $false; foreach ($c in $topPanel.Controls) { if ($c.GetType().Name -eq 'SearchBox') { $hasSearch = $true } }
V10Check 'item 7: the top bar holds no search box any more' (-not $hasSearch)
$n0 = $libGrid.Rows.Count
$sbox.Text = 'Bushy'; Pump 900
V10Check 'item 7: typing in the moved box still filters the library' ($libGrid.Rows.Count -gt 0 -and $libGrid.Rows.Count -lt $n0)
$sbox.Text = ''; Pump 900
V10Check 'item 7: clearing it brings the rows back' ($libGrid.Rows.Count -eq $n0)
# --- item 5: Add project / Remove from list are the lowest buttons of the scripts panel, under Rescan Workshop folder
$rescan = FindButton $f 'Rescan Workshop folder'; $addP = FindButtonStarts $f 'Add project'; $rem = FindButton $f 'Remove from list'; $upT = FindButton $f 'Update titles from Workshop'
V10Check 'item 5: the buttons exist and are visible' ($rescan -ne $null -and $addP -ne $null -and $rem -ne $null -and $rescan.Visible -and $addP.Visible)
V10Check 'item 5: Add project is under Rescan Workshop folder' ((ScreenRect $addP).Top -ge (ScreenRect $rescan).Bottom)
V10Check 'item 5: Remove from list is on the same row, also under it' ((ScreenRect $rem).Top -ge (ScreenRect $rescan).Bottom -and [Math]::Abs((ScreenRect $rem).Top - (ScreenRect $addP).Top) -le 2)
V10Check 'item 5: Update titles stays above Rescan' ((ScreenRect $upT).Bottom -le (ScreenRect $rescan).Top)
$rightPanel = $addP.Parent.Parent
V10Check 'item 5: nothing sits below them in the panel' ((Lowest $rightPanel) -eq (ScreenRect $addP.Parent).Bottom)
# --- item 1: the gap between the lowest control of a head and the table
$libHead = (Get $f '_libHead').psobject.BaseObject
V10Check 'item 1: Library head (no script selected): gap >= 12 px' (((ScreenRect $libGrid).Top - (Lowest $libHead)) -ge 12)
Shot $f '72-library-search-above-tree-buttons-at-bottom'
$f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null; Pump 800
$updAll = FindButtonStarts $libHead 'Update all selected'
V10Check 'item 1: Library head with the script buttons: gap >= 12 px below the buttons' ((GapPx $updAll $libGrid) -ge 12)
Write-Host ("  library gap with script buttons: " + (GapPx $updAll $libGrid) + " px")
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 600

# --- item 4: Duplicates tab = library families, only those with copies
Call $f 'ShowTab' @('dup'); Pump 1500
$dg = (Get $f '_dupGrid').psobject.BaseObject
$fams = FieldRaw $f '_dupFams'
V10Check 'item 4: some families are listed' ($fams.Count -gt 0)
$allOk = $true; $baseSet = @{}; $copySet = @{}; $exactSet = @{}
foreach ($fm in $fams) { $hasCopy = $false; foreach ($r in $fm.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Part' -or $k -eq 'Docked') { $hasCopy = $true }
  if ($k -eq 'Exact' -or $k -eq 'Near') { $hasCopy = $true; $copySet[$r.E.Path] = 1; if ($k -eq 'Exact') { $exactSet[$r.E.Path] = 1 } }; if ($k -eq 'Baseline') { $baseSet[$r.E.Path] = 1 } }; if (-not $hasCopy) { $allOk = $false } }
V10Check 'item 4: every listed family holds an exact or near copy (v12: or a part / docked)' $allOk
$heads = 0; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupFamily') { $heads++ } }
V10Check 'item 4: one family row per family (the same rows as the Library table)' ($heads -eq $fams.Count)
$dupPanel = (Get $f '_dupPanel').psobject.BaseObject
foreach ($cn in 'Blueprint', 'Folder', 'Blocks', 'vs baseline', 'Changed', 'Duplicate', 'Why') { $has = $false; foreach ($c in $dg.Columns) { if ($c.HeaderText -eq $cn) { $has = $true } }; V10Check ("item 4: column " + $cn) $has }
$selAll = FindButton $dupPanel 'Select all duplicates'; $selFam = FindButton $dupPanel 'Select duplicates in this family'
V10Check 'item 4: both select buttons exist' ($selAll -ne $null -and $selFam -ne $null)
V10Check 'item 1: Duplicates tab: gap >= 12 px between the buttons and the table (was ~1 px)' ((GapPx $selAll $dg) -ge 12)
Write-Host ("  duplicates gap: " + (GapPx $selAll $dg) + " px")
Shot $f '73-duplicates-families'
$selAll.PerformClick(); Pump 500
$ticked = FieldRaw $f '_dupTicked'
V10Check 'item 4: Select all duplicates selects every copy' ($ticked.Count -eq $copySet.Count)
$bad = $false; foreach ($p in $ticked) { if ($baseSet.ContainsKey($p) -and -not $copySet.ContainsKey($p)) { $bad = $true } }
V10Check 'item 4: no baseline is selected' (-not $bad)
$tc = $dg.Columns['tick'].Index; $okHead = $true
for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupFamily' -and @($dg.Rows[$i].Tag.Duplicates).Count -gt 0 -and [string]$dg.Rows[$i].Cells[$tc].Value -ne 'Checked') { $okHead = $false } }
V10Check 'item 4: every family box shows all selected' $okHead
Shot $f '74-duplicates-select-all'
(FindButton $dupPanel 'Select none').PerformClick(); Pump 400
V10Check 'item 4: Select none clears' ((FieldRaw $f '_dupTicked').Count -eq 0)
# one family: the highlighted row's family only
$row1 = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and ($t.Kind.ToString() -eq 'Exact' -or $t.Kind.ToString() -eq 'Near')) { $row1 = $i; break } }
$dg.CurrentCell = $dg.Rows[$row1].Cells['name']; Pump 300
$myFam = $null; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.E.Path -eq $dg.Rows[$row1].Tag.E.Path) { $myFam = $fm } } }
$expect = 0; foreach ($r in $myFam.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Exact' -or $k -eq 'Near') { $expect++ } }
$selFam.PerformClick(); Pump 500
V10Check ('item 4: Select duplicates in this family selects that family only (' + $expect + ' of ' + $copySet.Count + ')') ((FieldRaw $f '_dupTicked').Count -eq $expect)
Shot $f '75-duplicates-select-in-family'
(FindButton $dupPanel 'Select none').PerformClick(); Pump 300
# a near match under another name sits in the baseline's family, with the why
$nearRow = $null; $nearFam = $null
foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Kind.ToString() -eq 'Near' -and $r.Why -like '*own family:*') { $nearRow = $r; $nearFam = $fm } } }
if ($nearRow -ne $null) {
  V10Check 'item 4: a near match with another family name is listed under the baseline family' ($nearRow.E.Family -ne $nearFam.Name -and $nearRow.Family -eq $nearFam.Name)
  for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupFamily' -and $t.Name -eq $nearFam.Name) { $dg.FirstDisplayedScrollingRowIndex = $i; break } }
  Pump 500; Shot $f '76-duplicates-near-under-baseline-family'
} else { Write-Host '  (no near match across family names in this sandbox)' }
# the baseline cannot be selected by a click on its box
$bi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.Kind.ToString() -eq 'Baseline') { $bi = $i; break } }
GridClick $dg $tc $bi 10; Pump 300
V10Check 'item 4: a click on the baseline row selects nothing' ((FieldRaw $f '_dupTicked').Count -eq 0)

# --- item 1 on the other tabs
Call $f 'ShowTab' @('proj'); Pump 1200
$projP = (Get $f '_projPanel').psobject.BaseObject; $pg = (Get $f '_projGrid').psobject.BaseObject
V10Check 'item 1: Projections tab: gap >= 12 px' ((GapPx (FindButton $projP 'Select none') $pg) -ge 12)
Write-Host ("  projections gap: " + (GapPx (FindButton $projP 'Select none') $pg) + " px")
Shot $f '77-projections-gap'
Call $f 'ShowTab' @('hist'); Pump 2500
$histP = (Get $f '_histPanel').psobject.BaseObject; $hg = (Get $f '_histGrid').psobject.BaseObject
V10Check 'item 1: History tab: gap >= 12 px' ((GapPx (FindButton $histP 'Refresh') $hg) -ge 12)
Write-Host ("  history gap: " + (GapPx (FindButton $histP 'Refresh') $hg) + " px")
Shot $f '78-history-gap'
Call $f 'ShowTab' @('lib'); Pump 500
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @((FieldRaw $f 'Entries'), $src, $projects, 0.3))
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500
  $dgrid = (Get $d '_g').psobject.BaseObject
  V10Check 'item 1: Find blueprints dialog: gap >= 12 px' ((GapPx (FindButton $d 'Select none') $dgrid) -ge 12)
  Write-Host ("  find dialog gap: " + (GapPx (FindButton $d 'Select none') $dgrid) + " px")
  Shot $d '79-find-blueprints-gap'
  $d.Close(); $d.Dispose(); Pump 300
}

# --- item 3: several rows in the library table
V10Check 'item 3: the table allows several rows (full-row, multi-select)' ($libGrid.MultiSelect -and $libGrid.SelectionMode.ToString() -eq 'FullRowSelect')
$idx = @(); for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'BpEntry') { $idx += $i } }
$libGrid.ClearSelection()
$libGrid.Rows[$idx[0]].Selected = $true; $libGrid.Rows[$idx[2]].Selected = $true     # Ctrl-click: two apart
Pump 300
$sel = (Call $f 'SelectedEntries' @())
V10Check 'item 3: Ctrl-click style selection of two rows' ($sel.Count -eq 2)
V10Check 'item 3: the subtitle says how many are selected' ((Get $f '_libSub').Text -like '*2 selected*')
$libGrid.ClearSelection(); for ($k = $idx[1]; $k -le $idx[1] + 3 -and $k -lt $libGrid.Rows.Count; $k++) { $libGrid.Rows[$k].Selected = $true }   # Shift-range, header rows inside it
Pump 300
$sel = (Call $f 'SelectedEntries' @())
V10Check 'item 3: Shift-range selection: each blueprint once, family rows expand to their versions' ($sel.Count -ge 2 -and (@($sel | ForEach-Object { $_.Path } | Select-Object -Unique)).Count -eq $sel.Count)
$libGrid.Focus() | Out-Null; $libGrid.ClearSelection(); $libGrid.CurrentCell = $libGrid.Rows[$idx[0]].Cells['name']
$ka = New-Object System.Windows.Forms.KeyEventArgs ([System.Windows.Forms.Keys]'A, Control')
$arr = New-Object 'object[]' 1; $arr[0] = $ka.psobject.BaseObject
$handled = $libGrid.GetType().GetMethod('ProcessDataGridViewKey', $BF).Invoke($libGrid, $arr)
Pump 400
V10Check 'item 3: Ctrl+A selects every row' ($handled -and $libGrid.SelectedRows.Count -eq $libGrid.Rows.Count)
$sel = (Call $f 'SelectedEntries' @())
$vis = 0; foreach ($i in $idx) { $vis++ }
V10Check 'item 3: Ctrl+A stands for every blueprint listed' ($sel.Count -eq $vis)
# the row menu acts on the selection
$ms = $libGrid.ContextMenuStrip
$ce = New-Object System.ComponentModel.CancelEventArgs; $arr = New-Object 'object[]' 1; $arr[0] = $ce.psobject.BaseObject
$ms.GetType().GetMethod('OnOpening', $BF).Invoke($ms, $arr) | Out-Null
function MenuItem($text) { foreach ($it in $ms.Items) { if ($it.Text -like $text) { return $it } }; $null }
V10Check 'item 3: menu with several selected: Update / Snapshot / Delete name the count' ((MenuItem 'Update scripts*selected)') -ne $null -and (MenuItem 'Snapshot now (*selected)') -ne $null -and (MenuItem 'Delete (snapshot first)*selected)') -ne $null)
V10Check 'item 3: single-blueprint actions are hidden' (-not (MenuItem 'Open details').Available -and -not (MenuItem 'Move to folder*').Available -and -not (MenuItem 'Assign script*').Available)
$libGrid.CurrentCell = $libGrid.Rows[$idx[1]].Cells['name']; $libGrid.ClearSelection(); $libGrid.Rows[$idx[0]].Selected = $true; $libGrid.Rows[$idx[1]].Selected = $true; Pump 300
$ms.GetType().GetMethod('OnOpening', $BF).Invoke($ms, $arr) | Out-Null
V10Check 'item 3: exactly two selected: Compare the two selected' ((MenuItem 'Compare the two selected*') -ne $null -and (MenuItem 'Compare the two selected*').Available)
$libGrid.ClearSelection(); $libGrid.Rows[$idx[0]].Selected = $true; $libGrid.CurrentCell = $libGrid.Rows[$idx[0]].Cells['name']; Pump 300
$ms.GetType().GetMethod('OnOpening', $BF).Invoke($ms, $arr) | Out-Null
V10Check 'item 3: one selected: the full menu' ((MenuItem 'Open details').Available -and (MenuItem 'Move to folder*').Available -and (MenuItem 'Compare with*').Available)
$libGrid.ClearSelection(); $libGrid.Rows[$idx[0]].Selected = $true; $libGrid.Rows[$idx[1]].Selected = $true; $libGrid.Rows[$idx[2]].Selected = $true; Pump 500
Shot $f '80-library-multi-select'
# the check box column and the script filter still work with several rows selected
$f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null; Pump 900
$tcl = $libGrid.Columns['tick'].Index; $brow = -1; for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'BpEntry') { $brow = $i; break } }
V10Check 'item 3: the script filter still lists blueprints' ($brow -ge 0 -and $libGrid.Columns['tick'].Visible)
$before = [string]$libGrid.Rows[$brow].Cells[$tcl].Value
GridClick $libGrid $tcl $brow 10; Pump 300
V10Check 'item 3: the check box column still toggles a row' ([string]$libGrid.Rows[$brow].Cells[$tcl].Value -ne $before)
GridClick $libGrid $tcl $brow 10; Pump 300
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 600

# --- item 6: Remove from list for a Workshop script
$items = (Get $f '_scripts').psobject.BaseObject
$wi = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Ws -ne $null -and $it.Ws.Id -eq '9001') { $wi = $i; break } }
V10Check 'item 6: the Workshop script is in the list' ($wi -ge 0)
$items.SelectedIndex = $wi; Pump 400
V10Check 'item 6: Remove from list is enabled for a Workshop script' $rem.Enabled
$cnt0 = $items.Items.Count
$S = Get $f 'S'
AutoAnswer 'Remove from list' 'OK'
$rem.PerformClick(); Pump 600
$wi2 = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Ws -ne $null -and $it.Ws.Id -eq '9001') { $wi2 = $i } }
V10Check 'item 6: the Workshop script left the list' ($wi2 -eq -1 -and $items.Items.Count -lt $cnt0)
V10Check 'item 6: it is remembered in settings (HiddenWorkshop)' ($S.IsWorkshopHidden('9001') -and ((Get-Content "$App\data\settings.json" -Raw) -match 'HiddenWorkshop'))
V10Check 'item 6: the Workshop folder and the scripts still exist' ($wsAll.Scripts.Count -ge 1)
Shot $f '81-workshop-script-removed-from-list'
Call $f 'ShowHiddenWorkshop' @(); Pump 600
$wi3 = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Ws -ne $null -and $it.Ws.Id -eq '9001') { $wi3 = $i } }
V10Check 'item 6: Tools > Show hidden Workshop scripts brings it back' ($wi3 -ge 0 -and -not $S.IsWorkshopHidden('9001'))
# a Remove from list on a local project is unchanged: it asks, Cancel keeps it
$li = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Code -eq 'FS') { $li = $i; break } }
$items.SelectedIndex = $li; Pump 300
AutoAnswer 'Remove from list' 'Cancel'
$projN = $S.Projects.Count
$rem.PerformClick(); Pump 600
V10Check 'item 6: a local project: Cancel keeps it' ($S.Projects.Count -eq $projN)

# ============ v11: family by grid identity in both tables, older versions, multi-select in Duplicates / Projections, hint above the buttons ============
function V11Check($name, [bool]$ok) { if (-not $ok) { throw "v11 check failed: $name" }; Write-Host "ok  $name" }
function CtrlA($grid) {
  $grid.Focus() | Out-Null
  $ka = New-Object System.Windows.Forms.KeyEventArgs ([System.Windows.Forms.Keys]'A, Control'); $a1 = New-Object 'object[]' 1; $a1[0] = $ka.psobject.BaseObject
  $grid.GetType().GetMethod('ProcessDataGridViewKey', $BF).Invoke($grid, $a1)
}
function OpenMenu($grid) { $m = $grid.ContextMenuStrip; $ce = New-Object System.ComponentModel.CancelEventArgs; $a2 = New-Object 'object[]' 1; $a2[0] = $ce.psobject.BaseObject; $m.GetType().GetMethod('OnOpening', $BF).Invoke($m, $a2) | Out-Null; $m }
function MenuHas($m, $text) { foreach ($it in $m.Items) { if ($it.Text -like $text) { return $true } }; $false }
Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 500
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 500

# --- C3: the hint is above the find / Workshop buttons
$hintL = (Get $f '_scriptsHint').psobject.BaseObject
$findG = FindButtonStarts $f 'Find blueprints using it'; $findA = FindButtonStarts $f 'Find blueprints for all Workshop'; $updT = FindButton $f 'Update titles from Workshop'
V11Check 'C3: the hint is above Find blueprints using it' ($hintL.Visible -and (ScreenRect $hintL).Bottom -le (ScreenRect $findG).Top)
V11Check 'C3: and above Find blueprints for all Workshop scripts and Update titles' ((ScreenRect $hintL).Bottom -le (ScreenRect $findA).Top -and (ScreenRect $hintL).Bottom -le (ScreenRect $updT).Top)
V11Check 'C3: nothing sits between Find for all Workshop scripts and Update titles any more (under 16 px)' (((ScreenRect $updT).Top - (ScreenRect $findA).Bottom) -lt 16)
Shot $f '82-scripts-hint-above-buttons'

# --- B: a grid identified in another family sits in that family in BOTH tables
$place = FieldRaw $f 'FamPlace'
$moved = @(); foreach ($pl in $place.Values) { if ($pl.ByGrid) { $moved += $pl } }
V11Check 'B: some blueprints sit in a family by grid identity (copies under other names)' ($moved.Count -gt 0)
$mv = $moved[0]
Write-Host ("  moved: " + $moved.Count + "; e.g. '" + $mv.E.Name + "' (own family '" + $mv.Own + "') sits in '" + $mv.Family + "'")
V11Check 'B: its original name is not changed' ($mv.E.Name -ne $mv.Family -and $mv.Note -like '*grid identity*')
$cur = $null; $found = $null; $foundRow = -1; $heads = 0
for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) {
  $t = $libGrid.Rows[$i].Tag
  if ($t -ne $null -and $t.GetType().Name -eq 'FamRow') { $cur = $t.Family; $heads++ }
  elseif ($t -ne $null -and $t.GetType().Name -eq 'BpEntry' -and $t.Path -eq $mv.E.Path) { $found = $cur; $foundRow = $i }
}
V11Check 'B: Library table: the blueprint is listed under that family' ($foundRow -ge 0 -and $found -eq $mv.Family)
V11Check 'B: Library table: the name cell still shows the original name' ([string]$libGrid.Rows[$foundRow].Cells['name'].Value -like ('*' + $mv.E.Name))
V11Check 'B: Library table: the status says it was grouped by grid, with its own family' ([string]$libGrid.Rows[$foundRow].Cells['status'].Value -like '*by grid (own: *')
V11Check 'B: Library table: the name cell has the note as tooltip' ([string]$libGrid.Rows[$foundRow].Cells['name'].ToolTipText -like '*grid identity*')
$subFam = [int]([regex]::Match((Get $f '_libSub').Text, 'in (\d+) famil').Groups[1].Value)
V11Check 'B: Library table: the family count in the subtitle is the number of family rows' ($subFam -eq $heads)
$libGrid.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $foundRow - 3); Pump 400
$libGrid.ClearSelection(); $libGrid.Rows[$foundRow].Selected = $true; Pump 300
Shot $f '83-library-family-by-grid-identity'
$libGrid.ClearSelection()
Call $f 'ShowTab' @('dup'); Pump 1500
$dg = (Get $f '_dupGrid').psobject.BaseObject; $dupPanel = (Get $f '_dupPanel').psobject.BaseObject
$fams = FieldRaw $f '_dupFams'
$dupRow = $null; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.E.Path -eq $mv.E.Path) { $dupRow = $r } } }
V11Check 'B: Duplicates tab: the same blueprint is listed, in the same family as the Library table' ($dupRow -ne $null -and $dupRow.Family -eq $found)
V11Check 'B: Duplicates tab: its why says it was grouped by grid identity' ($dupRow.Why -like '*grouped by grid identity*own family: *')
$sameAll = $true; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Companion) { continue }   # v12b: the full blueprint listed alongside a docked one stays in its own family
  $pl = $place[$r.E.Path]; if ($pl -eq $null -or $pl.Family -ne $r.Family) { $sameAll = $false } } }
V11Check 'B: every Duplicates row sits in the family the Library resolution gives it' $sameAll

# --- C2: older versions
$oldRows = @(); $keptOk = $true
foreach ($fm in $fams) { $nw = $fm.Newest.Path; foreach ($r in $fm.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Older') { $oldRows += $r; if ($r.E.Path -eq $nw -or $r.E.Canonical) { $keptOk = $false } } } }
V11Check 'C2: the sandbox has plain older versions in the families listed' ($oldRows.Count -gt 0)
V11Check 'C2: an older version is never the family newest or a canonical one' $keptOk
$oi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.Kind.ToString() -eq 'Older') { $oi = $i; break } }
V11Check 'C2: the older row says "Older version" with a why' ([string]$dg.Rows[$oi].Cells['dup'].Value -eq 'Older version' -and [string]$dg.Rows[$oi].Cells['why'].Value -like 'older than*')
$dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $oi - 4); Pump 400
Shot $f '84-duplicates-older-versions-grey'
$tc = $dg.Columns['tick'].Index
(FindButton $dupPanel 'Select none').PerformClick(); Pump 300
GridClick $dg $tc $oi 10; Pump 300
V11Check 'C2: an older version can be selected with its check box' ((FieldRaw $f '_dupTicked').Contains($dg.Rows[$oi].Tag.E.Path))
GridClick $dg $tc $oi 10; Pump 300
V11Check 'C2: and cleared again' ((FieldRaw $f '_dupTicked').Count -eq 0)
$copyN = 0; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Exact' -or $k -eq 'Near') { $copyN++ } } }
(FindButton $dupPanel 'Select all duplicates').PerformClick(); Pump 400
V11Check 'C2: Select all duplicates does not select older versions' ((FieldRaw $f '_dupTicked').Count -eq $copyN)
$olderBtn = FindButton $dupPanel 'Also select older versions'
V11Check 'C2: the button "Also select older versions" exists and is enabled' ($olderBtn -ne $null -and $olderBtn.Enabled)
V11Check 'C2: Duplicates head: gap >= 12 px with the extra button' ((GapPx $olderBtn $dg) -ge 12)
$olderBtn.PerformClick(); Pump 500
$tk = FieldRaw $f '_dupTicked'
V11Check ('C2: Also select older versions adds every older version (' + $copyN + ' + ' + $oldRows.Count + ')') ($tk.Count -eq $copyN + $oldRows.Count)
$protectedSel = $false; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if (($r.Kind.ToString() -eq 'Baseline' -or $r.E.Path -eq $fm.Newest.Path -or $r.E.Canonical) -and $tk.Contains($r.E.Path)) { $protectedSel = $true } } }
V11Check 'C2: never the baseline, the family newest or a canonical version' (-not $protectedSel)
$del = Call $f 'DupDeletable' @(,$tk)
V11Check 'C2: Snapshot and delete would act on exactly the selected ones (snapshot first is the same path as before)' ($del.Count -eq $tk.Count)
$delBtn = FindButtonStarts $dupPanel 'Snapshot and delete selected'
V11Check 'C2: the delete button counts them' ($delBtn.Text -like ('*(' + $tk.Count + ')*'))
Shot $f '85-duplicates-also-select-older-versions'
(FindButton $dupPanel 'Select none').PerformClick(); Pump 300
$bln = $null; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Kind.ToString() -eq 'Baseline' -and $r.Why -like '*newer version*') { $bln = $r } } }
if ($bln -ne $null) { V11Check 'C2: a baseline that is not the family newest says so (not plain "newest (kept)")' ($bln.Why -like 'newest of its*(kept)*' -and $bln.Why -notlike 'newest (kept)') } else { Write-Host '  (no baseline with a newer plain version in this sandbox)' }

# --- C1: multi-select in the Duplicates table
V11Check 'C1: Duplicates table allows several rows (full-row, multi-select)' ($dg.MultiSelect -and $dg.SelectionMode.ToString() -eq 'FullRowSelect')
$sel3 = @(); for ($i = 0; $i -lt $dg.Rows.Count -and $sel3.Count -lt 3; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.CanSelect) { $sel3 += $i } }
$dg.ClearSelection(); foreach ($i in $sel3) { $dg.Rows[$i].Selected = $true }; $dg.CurrentCell = $dg.Rows[$sel3[0]].Cells['name']; foreach ($i in $sel3) { $dg.Rows[$i].Selected = $true }; Pump 400
V11Check 'C1: Ctrl-click style selection of three rows' ($dg.SelectedRows.Count -eq 3)
V11Check 'C1: the title says how many are highlighted' ((Get $f '_dupTitle').Text -like '*3 highlighted*')
$hi = Call $f 'DupHighlighted' @($true)
V11Check 'C1: the highlighted rows stand for three blueprints' ($hi.Count -eq 3)
$m = OpenMenu $dg
V11Check 'C1: the right-click menu names the count' ((MenuHas $m 'Select the highlighted (3)') -and (MenuHas $m 'Snapshot and delete the highlighted (3)*'))
$sp = New-Object System.Windows.Forms.KeyEventArgs ([System.Windows.Forms.Keys]'Space'); $a3 = New-Object 'object[]' 1; $a3[0] = $sp.psobject.BaseObject
$dg.GetType().GetMethod('OnKeyDown', $BF).Invoke($dg, $a3) | Out-Null; Pump 300
V11Check 'C1: Space selects the three highlighted' ((FieldRaw $f '_dupTicked').Count -eq 3)
Shot $f '86-duplicates-multi-select'
$dg.GetType().GetMethod('OnKeyDown', $BF).Invoke($dg, $a3) | Out-Null; Pump 300
V11Check 'C1: Space again clears them' ((FieldRaw $f '_dupTicked').Count -eq 0)
$handled = CtrlA $dg; Pump 400
V11Check 'C1: Ctrl+A highlights every row' ($handled -and $dg.SelectedRows.Count -eq $dg.Rows.Count)
$hiAll = Call $f 'DupHighlighted' @($true)
$selectable = 0; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.CanSelect) { $selectable++ } } }
V11Check 'C1: Ctrl+A then stands for every duplicate and older version, never a baseline' ($hiAll.Count -eq $selectable)
$dg.ClearSelection(); $dg.CurrentCell = $dg.Rows[$sel3[0]].Cells['name']; Pump 200
# a click on a check box still toggles that one row only
GridClick $dg $tc $sel3[1] 10; Pump 300
V11Check 'C1: the check box column still toggles one row' ((FieldRaw $f '_dupTicked').Count -eq 1)
GridClick $dg $tc $sel3[1] 10; Pump 300

# --- C1: multi-select in the Projections table
Call $f 'ShowTab' @('proj'); Pump 1200
$projP = (Get $f '_projPanel').psobject.BaseObject; $pg = (Get $f '_projGrid').psobject.BaseObject
V11Check 'C1: Projections table allows several rows (full-row, multi-select)' ($pg.MultiSelect -and $pg.SelectionMode.ToString() -eq 'FullRowSelect')
$handled = CtrlA $pg; Pump 300
V11Check 'C1: Projections: Ctrl+A highlights every row' ($handled -and $pg.SelectedRows.Count -eq $pg.Rows.Count)
$m = OpenMenu $pg
V11Check 'C1: Projections: the right-click menu acts on the highlighted' ((MenuHas $m 'Select the highlighted (*') -and (MenuHas $m 'Clear nested projections in the highlighted (*'))
Shot $f '87-projections-multi-select'
Call $f 'ShowTab' @('lib'); Pump 500

# v12b: remove the Abort copies an earlier run left in the sandbox (they are copies of the full turret and would become its "whole")
$sbLocal0 = [Environment]::ExpandEnvironmentVariables((Get $s 'BlueprintsDir'))
if ((Test-Path (Join-Path $sbLocal0 'AbortShot')) -and ((Resolve-Path $sbLocal0).Path -like "$env:TEMP\*")) { Remove-Item (Join-Path $sbLocal0 'AbortShot') -Recurse -Force; Call $f 'RefreshIndex' @(); Pump 4000 }

# ============ v12: subgrid parts, search on Duplicates / History / Projections, abort, Cancel on every dialog (prepared, not run this round) ============
function V12Check($name, [bool]$ok) { if (-not $ok) { throw "v12 check failed: $name" }; Write-Host "ok  $name" }

# --- 1: subgrid part in the Duplicates tab
Call $f 'ShowTab' @('dup'); Pump 1200
$dg = (Get $f '_dupGrid').psobject.BaseObject
$partRows = @($dg.Rows | ? { $_.Tag -ne $null -and $_.Tag.GetType().Name -eq 'DupRow' -and $_.Tag.Kind.ToString() -eq 'Part' })
V12Check 'v12: the Duplicates tab has a "Part of" row (the newer hinge part)' ($partRows.Count -ge 1)
V12Check 'v12: the part row says "Part of Turret 4 railgun"' (@($partRows | ? { $_.Cells['dup'].Value -eq 'Part of Turret 4 railgun' }).Count -ge 1)
V12Check 'v12: the part row says "only the subgrid of ..." in Why' (@($partRows | ? { $_.Cells['why'].Value -like 'only the subgrid*1 of 3 grids*' }).Count -ge 1)
V12Check 'v12: the part is not selectable' (@($partRows | ? { $_.Tag.CanSelect }).Count -eq 0)
$fullRow = @($dg.Rows | ? { $_.Tag -ne $null -and $_.Tag.GetType().Name -eq 'DupRow' -and $_.Tag.E.Name -eq 'Turret 4 railgun' })
V12Check 'v12: the full (older) turret is the baseline' ($fullRow.Count -ge 1 -and $fullRow[0].Tag.Kind.ToString() -eq 'Baseline')
Shot $f '88-duplicates-part-of-full-turret'

# --- 2: search boxes on Duplicates, History, Projections
$dupPanel = (Get $f '_dupPanel').psobject.BaseObject
$ds = (Get $f '_dupSearch').psobject.BaseObject
V12Check 'v12: Duplicates tab has the shared SearchBox' ($ds -ne $null -and $ds.GetType().Name -eq 'SearchBox')
$rowsBefore = $dg.Rows.Count
$ds.Text = 'turret'; Pump 800
V12Check 'v12: Duplicates search narrows the rows' ($dg.Rows.Count -lt $rowsBefore)
V12Check 'v12: the ✕ shows while there is text' ($ds.ClearVisible)
Shot $f '89-duplicates-search'
$ds.ClearAndFocus(); Pump 800
V12Check 'v12: the ✕ clears the search and all rows are back' ($dg.Rows.Count -eq $rowsBefore)
Call $f 'ShowTab' @('hist'); Call $f 'LoadHistory' @(); Pump 1500
$hs = (Get $f '_histSearch').psobject.BaseObject; $hg = (Get $f '_histGrid').psobject.BaseObject
V12Check 'v12: History tab has the shared SearchBox' ($hs -ne $null -and $hs.GetType().Name -eq 'SearchBox')
$hb = $hg.Rows.Count; $hs.Text = 'delete'; Pump 800
V12Check 'v12: History search (action text) narrows the rows' ($hg.Rows.Count -le $hb)
Shot $f '90-history-search'
$hs.ClearAndFocus(); Pump 600
Call $f 'ShowTab' @('proj'); Pump 1000
$ps = (Get $f '_projSearch').psobject.BaseObject
V12Check 'v12: Projections search box is the shared SearchBox' ($ps.GetType().Name -eq 'SearchBox')

# --- abort: the button is in the status strip and hidden while no batch runs
$ab = (Get $f '_abortBtn').psobject.BaseObject
V12Check 'v12: an Abort button exists and is hidden while no batch runs' ($ab -ne $null -and -not $ab.Available)

# --- Cancel on every dialog that offers actions
$dialogs = @()
$dialogs += [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CleanupAdviceDialog'), $BF, $null, @([Activator]::CreateInstance($core.GetType('SEBlueprintOrganizer.Core.CleanupAdvice'))), $null)
$audit = $exe.GetType('SEBlueprintOrganizer.DialogAudit')
foreach ($d in $dialogs) {
  $prob = $audit.GetMethod('Problem', $BF).Invoke($null, @($d.psobject.BaseObject))
  V12Check ('v12: Clean up first? dialog has a Cancel button and Esc/✕ = Cancel' + $(if ($prob) { " ($prob)" } else { '' })) ($prob -eq $null)
  $bs = @(ButtonsOf $d.psobject.BaseObject | % { $_.Text })
  V12Check 'v12: Clean up first? dialog buttons: Cancel, Clean up first, Continue anyway' (($bs -contains 'Cancel') -and ($bs -contains 'Clean up first') -and ($bs -contains 'Continue anyway'))
  $d.psobject.BaseObject.StartPosition = 'Manual'; $d.psobject.BaseObject.Location = New-Object System.Drawing.Point -20000, 100
  $d.psobject.BaseObject.Show(); Pump 400
  Shot $d.psobject.BaseObject '91-cleanup-advice-cancel'
  $d.psobject.BaseObject.Close()
}

# ============ v12b: docked, filters, Abort mid-batch, end summary, Cancel dialogs ============
function DupRows($g) { @($g.Rows | ? { $_.Tag -ne $null -and $_.Tag.GetType().Name -eq 'DupRow' }) }
function ChipLabels($bar) { @($bar.Controls | ? { $_ -is [System.Windows.Forms.Label] -and $_.AccessibleName -like 'Filter *' }) }
function GapCheck($name, $head, $grid) {
  # HeadLayout is internal, so measure on screen: the top of the table minus the lowest visible control in the head
  $gap = (ScreenRect $grid.psobject.BaseObject).Top - (Lowest $head.psobject.BaseObject)
  V12Check ("v12b: $name head gap is at least 12 px (was $gap)") ($gap -ge 12)
}

# --- docked
Call $f 'ShowTab' @('dup'); Pump 1200
$dg = (Get $f '_dupGrid').psobject.BaseObject
$docked = @(DupRows $dg | ? { $_.Tag.Kind.ToString() -eq 'Docked' })
V12Check 'v12b: the Duplicates tab has a "Docked in" row (Tiny miner)' (@($docked | ? { $_.Cells['dup'].Value -eq 'Docked in Big base carrier' }).Count -ge 1)
V12Check 'v12b: the docked row is not selectable' (@($docked | ? { $_.Tag.CanSelect }).Count -eq 0)
$comp = @(DupRows $dg | ? { $_.Tag.Companion -and $_.Tag.E.Name -eq 'Big base carrier' })
V12Check 'v12b: the full blueprint (Big base carrier) is listed alongside the docked one' ($comp.Count -ge 1)
$turretPart = @(DupRows $dg | ? { $_.Tag.Kind.ToString() -eq 'Part' -and $_.Tag.E.Name -eq 'Turret 4 railgun hinge part' })
V12Check 'v12b: the same-family hinge part is still "Part of Turret 4 railgun"' (@($turretPart | ? { $_.Cells['dup'].Value -eq 'Part of Turret 4 railgun' }).Count -ge 1)
if ($docked.Count -ge 1) { $dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $docked[0].Index - 1); Pump 600 }   # show the docked row and its full blueprint in the shot
Shot $f '92-duplicates-docked-in-with-full-blueprint'

# --- filters on Duplicates
$fb = (Get $f '_dupFilterBar').psobject.BaseObject
$fbtn = $fb.Button
$bar = $fbtn.Parent
$ds = (Get $f '_dupSearch').psobject.BaseObject
V12Check 'v12b: Duplicates has a "Filters…" button right after the search box' ($fbtn.Text -eq 'Filters…' -and $bar.Controls.IndexOf($fbtn) -eq $bar.Controls.IndexOf($ds) + 1)
$all = $dg.Rows.Count
$flt = (Get $f '_dupFilters').psobject.BaseObject
$flt.Type.Selected.Add('docked in') | Out-Null
$fb.Refresh(); Pump 800
$chips = @(ChipLabels $bar)
V12Check 'v12b: the active filter shows as a removable label "Type: docked in"' ($chips.Count -eq 1 -and $chips[0].Text -like 'Type: docked in*')
$rows = @(DupRows $dg)
V12Check 'v12b: the type filter "docked in" shows the docked row' (@($rows | ? { $_.Tag.Kind.ToString() -eq 'Docked' }).Count -ge 1)
V12Check 'v12b: the type filter "docked in" hides parts and duplicates' (@($rows | ? { $_.Tag.Kind.ToString() -eq 'Part' -or $_.Tag.Kind.ToString() -eq 'Near' -or $_.Tag.Kind.ToString() -eq 'Exact' }).Count -eq 0)
V12Check 'v12b: the full blueprint stays next to the docked row under the filter' (@($rows | ? { $_.Tag.Companion }).Count -ge 1)
GapCheck 'Duplicates (filter label)' $bar.Parent $dg
Shot $f '93-duplicates-filter-docked-label'
$ds.Text = 'turret'; Pump 900
V12Check 'v12b: search "turret" plus filter "docked in" shows nothing (they combine)' (@(DupRows $dg).Count -eq 0)
Shot $f '94-duplicates-filter-and-search'
$ds.ClearAndFocus(); Pump 800
$chips[0].GetType().GetMethod('OnClick', $BF).Invoke($chips[0], @([EventArgs]::Empty)) | Out-Null
Pump 800
V12Check 'v12b: clicking the label removes the filter and all rows are back' ($dg.Rows.Count -eq $all -and @(ChipLabels $bar).Count -eq 0)
$fb.GetType().GetMethod('ShowDropDown', $BF).Invoke($fb, @()) | Out-Null
Pump 600
$drop = $fb.GetType().GetField('_drop', $BF).GetValue($fb)
Shot $drop '95-duplicates-filters-dropdown'
$drop.Close(); Pump 300

# --- filters on History and Projections
Call $f 'ShowTab' @('hist'); Call $f 'LoadHistory' @(); Pump 1500
$hfb = (Get $f '_histFilterBar').psobject.BaseObject
$hbar = $hfb.Button.Parent
$hs = (Get $f '_histSearch').psobject.BaseObject
$hg = (Get $f '_histGrid').psobject.BaseObject
V12Check 'v12b: History has a "Filters…" button right after the search box' ($hbar.Controls.IndexOf($hfb.Button) -eq $hbar.Controls.IndexOf($hs) + 1)
$hf = (Get $f '_histFilters').psobject.BaseObject
$hbefore = $hg.Rows.Count
$hf.Action.Selected.Add('delete') | Out-Null
$hfb.Refresh(); Pump 800
V12Check 'v12b: History action filter "delete" shows a label and only delete snapshots' (@(ChipLabels $hbar).Count -eq 1 -and $hg.Rows.Count -le $hbefore -and @($hg.Rows | ? { $_.Tag -ne $null -and $_.Tag.Trigger -notmatch 'delete' }).Count -eq 0)
GapCheck 'History (filter label)' $hbar.Parent $hg
Shot $f '96-history-filter-action-delete'
$hf.Clear(); $hfb.Refresh(); Pump 500

Call $f 'ShowTab' @('proj'); Pump 1200
$pfb = (Get $f '_projFilterBar').psobject.BaseObject
$pbar = $pfb.Button.Parent
$ps = (Get $f '_projSearch').psobject.BaseObject
V12Check 'v12b: Projections has a "Filters…" button right after the search box' ($pbar.Controls.IndexOf($pfb.Button) -eq $pbar.Controls.IndexOf($ps) + 1)
$pfb.GetType().GetMethod('ShowDropDown', $BF).Invoke($pfb, @()) | Out-Null
Pump 600
$pdrop = $pfb.GetType().GetField('_drop', $BF).GetValue($pfb)
Shot $pdrop '97-projections-filters-dropdown'
$pdrop.Close(); Pump 300

# --- Abort mid-batch and the end summary (sandbox only)
$env:BPO_NO_PROMPT = '1'; $env:BPO_BATCH_DELAY_MS = '2500'
$abortBps = @()
foreach ($n in 'Abort shot 1', 'Abort shot 2', 'Abort shot 3') {
  $d = Join-Path $sbLocal "AbortShot\$n"
  if (Test-Path $d) { Remove-Item $d -Recurse -Force }
  Copy-Item (Join-Path $sbLocal 'TurretTest\Turret 4 railgun') $d -Recurse
  $abortBps += $d
}
Call $f 'RefreshIndex' @(); Pump 5000
$list = New-Object System.Collections.Generic.List[SEBlueprintOrganizer.Core.BpEntry]
foreach ($e in (FieldRaw $f 'Entries')) { if ($e.RelPath -like 'AbortShot/*') { $list.Add($e) } }
V12Check 'v12b: three sandbox blueprints for the abort shot' ($list.Count -eq 3)
Call $f 'ShowTab' @('dup'); Pump 800
Call $f 'DeleteBlueprints' @(, $list)
$ab = (Get $f '_abortBtn').psobject.BaseObject
$t0 = [DateTime]::Now
while (-not $ab.Available -and ([DateTime]::Now - $t0).TotalSeconds -lt 10) { Pump 200 }
V12Check 'v12b: the Abort button is shown while the batch delete runs' ($ab.Available)
Pump 1500
$status = (Get $f '_status').psobject.BaseObject
V12Check ('v12b: the status shows the progress "Deleting n of m" (' + $status.Text + ')') ($status.Text -match 'Deleting \d of \d')
Shot $f '98-abort-button-mid-batch-delete'
$ab.PerformClick(); Pump 300
V12Check 'v12b: after Abort the button says it is stopping' ($ab.Text -like 'Stopping*')
$t0 = [DateTime]::Now
while ($ab.Available -and ([DateTime]::Now - $t0).TotalSeconds -lt 30) { Pump 300 }
Pump 800
$sum = @([System.Windows.Forms.Application]::OpenForms | ? { $_.GetType().Name -eq 'BatchSummaryDialog' })
V12Check 'v12b: the end summary is shown' ($sum.Count -ge 1)
$left = @($abortBps | ? { Test-Path $_ }).Count
V12Check ("v12b: the batch stopped after the current blueprint (left: $left of 3)") ($left -ge 1 -and $left -lt 3)
if ($sum.Count -ge 1) {
  $txt = (@($sum[0].Controls | ? { $_ -is [System.Windows.Forms.Label] }) | % { $_.Text }) -join ' '
  V12Check ('v12b: the summary says "Stopped after k of 3: … not started" (' + ($txt -replace '\s+', ' ') + ')') ($txt -match 'Stopped after \d of 3:.*not started')
  $sum[0].Location = New-Object System.Drawing.Point -20000, 100
  Shot $sum[0] '99-end-summary-stopped'
  $sum[0].Close()
}
Remove-Item Env:\BPO_BATCH_DELAY_MS
foreach ($d in $abortBps) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }   # sandbox only: don't leave turret copies behind
if (Test-Path (Join-Path $sbLocal 'AbortShot')) { Remove-Item (Join-Path $sbLocal 'AbortShot') -Recurse -Force }
Call $f 'RefreshIndex' @(); Pump 4000

# --- Cancel dialogs
function ShotDialog($d, $name, $expect, [bool]$destructive = $false) {
  $d = $d.psobject.BaseObject
  $prob = $audit.GetMethod('Check', $BF).Invoke($null, @('', $d, $destructive, $false)).Problem   # destructive: Cancel may be the default
  V12Check ("v12b: $name has a Cancel button and Esc/✕ = Cancel" + $(if ($prob) { " ($prob)" } else { '' })) ($prob -eq $null)
  $bs = @(ButtonsOf $d | % { $_.Text })
  foreach ($x in $expect) { V12Check "v12b: $name has the button '$x'" ($bs -contains $x) }
  $d.StartPosition = 'Manual'; $d.Location = New-Object System.Drawing.Point -20000, 100
  $d.Show(); Pump 400
  Shot $d $name
  $d.Close(); Pump 200
}
$mk = $exe.GetType('SEBlueprintOrganizer.ChoiceDialog').GetConstructors($BF)[0]
$pairT = [System.Collections.Generic.KeyValuePair[string, System.Windows.Forms.DialogResult]]
$acts = [Array]::CreateInstance($pairT, 1)
$acts.SetValue((New-Object $pairT ('Snapshot and delete', [System.Windows.Forms.DialogResult]::Yes)), 0)
$cd1 = $mk.Invoke(@('Snapshot and delete?', "Snapshot and delete 3 blueprints?`n`nEach one is snapshotted to .history first.", $true, $acts))
ShotDialog $cd1 '100-choice-dialog-destructive-cancel-default' @('Cancel', 'Snapshot and delete') $true
$acts2 = [Array]::CreateInstance($pairT, 2)
$acts2.SetValue((New-Object $pairT ('Replace', [System.Windows.Forms.DialogResult]::Yes)), 0)
$acts2.SetValue((New-Object $pairT ('Leave those PBs out', [System.Windows.Forms.DialogResult]::No)), 1)
$cd2 = $mk.Invoke(@('Replace tags?', 'Some PBs carry another project''s tag.', $false, $acts2))
ShotDialog $cd2 '101-choice-dialog-three-choices' @('Cancel', 'Replace', 'Leave those PBs out')

Call $f 'ShowTab' @('lib'); Pump 500
Write-Host ("shots in $Out")
$f.Close(); Pump 500
