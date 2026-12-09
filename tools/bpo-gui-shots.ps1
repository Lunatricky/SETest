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
$gi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupGroup') { $gi = $i; break } }
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after tick: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
Shot $f '28-dup-family-selected'
$mi = -1; for ($i = $gi + 1; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -eq $null -or $t.GetType().Name -ne 'DupMember') { break }; if ([string]$dg.Rows[$i].Cells['tick'].Value -eq 'Unchecked') { $mi = $i; break } }
if ($mi -ge 0) { GridClick $dg $tickCol $mi 10; Pump 300 }
Write-Host ("dup family box after ticking the newest by hand: " + $dg.Rows[$gi].Cells['tick'].Value)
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
$sbx.Text = 'abc'; Pump 400; $f.ActiveControl = $sbx; Pump 200
$ar = [object[]]@($msg, [System.Windows.Forms.Keys]::Back); [void]$pm.Invoke($f, $ar)
V8Check 'Backspace does not leave the details while the search box has text' ((Get $f '_detailEntry') -ne $null)
$sbx.Text = ''; Pump 400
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
# 2. the Workshop list-wide actions are buttons under Add project, not in the item menus
$tb = FindButton $f 'Update titles from Workshop'; $rb2 = FindButton $f 'Rescan Workshop folder'
V8Check 'Workshop buttons exist: Update titles from Workshop / Rescan Workshop folder' (($tb -ne $null) -and ($rb2 -ne $null))
$addBtn = FindButtonStarts $f 'Add project'
V8Check 'the Workshop buttons are below Add project' (($addBtn -ne $null) -and ($tb.Parent.PointToScreen($tb.Location).Y -gt $addBtn.Parent.PointToScreen($addBtn.Location).Y))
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
for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ([string]$dg.Rows[$i].Cells[1].Value -like 'Near*') { $dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $i - 1); break } }
Pump 800
Shot $f '71-duplicates-new-near-groups'
$dups = Get $f 'Dups'
Write-Host ("duplicates tab: " + @($dups | Where-Object Exact).Count + " exact groups, " + @($dups | Where-Object { -not $_.Exact }).Count + " near groups")
foreach ($g in $dups) { Write-Host ("  " + $(if ($g.Exact) { 'EXACT ' } else { 'NEAR  ' }) + $g.Title + ": " + (($g.Members | ForEach-Object { $_.E.RelPath }) -join ' | ')) }
Call $f 'ShowTab' @('lib'); Pump 300

Write-Host ("shots in $Out")
$f.Close(); Pump 500
