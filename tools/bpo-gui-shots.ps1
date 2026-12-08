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
for ($i = 0; $i -lt $lb.Items.Count; $i++) { $it = $lb.Items[$i]; if ($it.GetType().GetField('Code', $BF).GetValue($it) -eq 'FS') { $lb.SelectedIndex = $i } }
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
$f.Close(); Pump 500
