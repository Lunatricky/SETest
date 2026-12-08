<#
  SEBlueprintOrganizer self-test. Never touches a real blueprint or a real setest.json:
   - Sandbox: copies SEBlueprintOrganizer.exe to %TEMP%\setest-selftest with its own settings.json, project manifests, blueprints, backups and deploy folder.
   - Real-folder check: copies one small real blueprint to Blueprints\local\TEST-FS-SetestSelftest, pushes to the copy with the real settings and
     real FS manifest, verifies, then deletes the copy and its backups.
  Usage: powershell -ExecutionPolicy Bypass -File tools\selftest.ps1 [-Exe ...\SEBlueprintOrganizer.exe] [-Source "Bushy nuke trigger script"] [-KeepRealCopy]
#>
param(
  [string]$Exe = "$env:USERPROFILE\Tools\SETest\SEBlueprintOrganizer.exe",
  [string]$Source = "Bushy nuke trigger script",
  [string]$CdSource = "(Millitary) Drive Controller Module Krab Driveyards",
  [string]$ProjSource = "H2 Missile_1",
  [switch]$KeepRealCopy
)
$ErrorActionPreference = 'Stop'
$script:fail = 0; $script:pass = 0
function Check($name, [bool]$cond, $detail = '') {
  if ($cond) { $script:pass++; Write-Host "PASS  $name" -ForegroundColor Green }
  else { $script:fail++; Write-Host "FAIL  $name $detail" -ForegroundColor Red }
}
function Norm([string]$s) { if ($s.Length -gt 0 -and $s[0] -eq [char]0xFEFF) { $s = $s.Substring(1) }; $s.Replace("`r`n", "`n").Replace("`r", "`n") }
function Hash($f) { (Get-FileHash $f -Algorithm SHA256).Hash }
function Run([string]$exe, [string[]]$a) { $ErrorActionPreference = 'Continue'; $o = & $exe @a 2>&1 | ForEach-Object { "$_" } | Out-String; @{ Code = $LASTEXITCODE; Out = $o } }
$XSI = 'http://www.w3.org/2001/XMLSchema-instance'
function NsDoc($sbc) {
  $d = New-Object Xml.XmlDocument; $d.PreserveWhitespace = $true; $d.Load($sbc)
  $ns = New-Object Xml.XmlNamespaceManager $d.NameTable; $ns.AddNamespace('xsi', $XSI)
  ,@($d, $ns)
}
function Pbs($sbc) {
  [xml]$x = [IO.File]::ReadAllText($sbc)
  $ns = New-Object Xml.XmlNamespaceManager $x.NameTable; $ns.AddNamespace('xsi', $XSI)
  ,@($x.SelectNodes("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $ns))
}
$CdKey = '74de02b3-27f9-4960-b1c4-27351f2b06d1'
function CdValues($sbc) {   # Custom Data text of every PB, in file order
  $r = @(); foreach ($pb in (Pbs $sbc)) { $v = $pb.SelectSingleNode(".//item[Key='$CdKey']/Value"); $r += , $(if ($v) { [string]$v.InnerText } else { $null }) }
  , $r
}
function SaveNoNl($doc, $path) {   # keeps LF inside text (XmlDocument.Save would turn it into CRLF)
  $ws = New-Object Xml.XmlWriterSettings; $ws.Encoding = New-Object Text.UTF8Encoding $false; $ws.NewLineHandling = 'None'; $ws.Indent = $false
  $w = [Xml.XmlWriter]::Create($path, $ws); $doc.Save($w); $w.Close()
}
function WriteJson($obj, $path) { ($obj | ConvertTo-Json -Depth 6) | Set-Content $path -Encoding UTF8 }

$realBp = "$env:APPDATA\SpaceEngineers\Blueprints\local"
$fsDeploy = "$env:APPDATA\SpaceEngineers\IngameScripts\local\Flight Systems\script.cs"
$fsRepo = "$env:USERPROFILE\source\repos\FlightSystems"
$csRepo = "$env:USERPROFILE\source\repos\Combat Systems"
if (-not (Test-Path $Exe)) { throw "SEBlueprintOrganizer.exe not found: $Exe" }
foreach ($b in $Source, $CdSource) { if (-not (Test-Path "$realBp\$b\bp.sbc")) { throw "source blueprint not found: $b" } }

# ---------------- sandbox ----------------
$sb = Join-Path $env:TEMP 'setest-selftest'
if (Test-Path $sb) { Remove-Item $sb -Recurse -Force }
New-Item -ItemType Directory "$sb\app", "$sb\bp", "$sb\backup", "$sb\scripts\Flight Systems", "$sb\scripts\Combat Systems", "$sb\owner", "$sb\proj\FS", "$sb\proj\CS", "$sb\proj\OW", "$sb\proj\Missing", "$sb\proj\NoManifest" | Out-Null
Copy-Item (Join-Path (Split-Path $Exe) '*') "$sb\app" -Exclude settings.json, setest.log
Copy-Item $fsDeploy "$sb\scripts\Flight Systems\script.cs"
Set-Content "$sb\scripts\Combat Systems\script.cs" "// fake CS script`r`nvoid Main(){}" -Encoding UTF8
Set-Content "$sb\owner\script.cs" "// fake OW script`r`nvoid Main(){}" -Encoding UTF8
Set-Content "$sb\proj\NoManifest\Zed.csproj" "<Project/>" -Encoding UTF8
Remove-Item "$sb\proj\Missing" -Recurse -Force   # listed in settings but gone
WriteJson ([ordered]@{ code = 'FS'; name = 'Flight Systems'; pbTag = '[FS]'; deploy = 'Flight Systems'; repo = $fsRepo; customData = @('Flight Systems', 'Toggles', 'Params', 'FS_*'); ownsWholePbCustomData = $false }) "$sb\proj\FS\setest.json"
WriteJson ([ordered]@{ code = 'CS'; name = 'Combat Systems'; pbTag = '[CS]'; deploy = 'Combat Systems'; repo = $csRepo; customData = @('Combat*'); ownsWholePbCustomData = $false }) "$sb\proj\CS\setest.json"
WriteJson ([ordered]@{ code = 'OW'; name = 'Owner'; pbTag = '[OW]'; deploy = "$sb\owner\script.cs"; repo = $fsRepo; customData = @(); ownsWholePbCustomData = $true }) "$sb\proj\OW\setest.json"
$settings = [ordered]@{
  BlueprintsDir = "$sb\bp"; BackupDir = "$sb\backup"; IngameScriptsDir = "$sb\scripts"; TestPrefix = 'TEST-'; StableMs = 800; MaxScriptChars = 100000
  WatcherCustomData = 'none'; GitExe = 'git'; WatcherOnWithWindow = $true
  ProjectFolders = @("$sb\proj\FS", "$sb\proj\CS", "$sb\proj\OW", "$sb\proj\Missing")
}
WriteJson $settings "$sb\app\settings.json"
$x = "$sb\app\SEBlueprintOrganizer.exe"
$name = 'TEST-FS-SetestSelftest'
$dir = "$sb\bp\$name"; $sbc = "$dir\bp.sbc"
Copy-Item "$realBp\$Source" $dir -Recurse
if (-not (Test-Path "$sbc`B5")) { Copy-Item $sbc "$sbc`B5" }
Write-Host "Sandbox: $sb (source blueprint: $Source)"

$sha = (git -C $fsRepo rev-parse --short HEAD).Trim(); $branch = (git -C $fsRepo rev-parse --abbrev-ref HEAD).Trim()
$dirty = [bool](git -C $fsRepo status --porcelain | Where-Object { $_ -notmatch '^\?\? .*(setest|recipe)\.json"?$' })
$stamp = "// FS $sha $branch" + $(if ($dirty) { ' +dirty' } else { '' })
$expected = $stamp + "`n" + (Norm ([IO.File]::ReadAllText("$sb\scripts\Flight Systems\script.cs")))

# ---- projects / manifests ----
$r = Run $x @('project', 'list')
Check "project list -> exit 0, shows FS, CS, OW" ($r.Code -eq 0 -and $r.Out -match '(?m)^FS ' -and $r.Out -match '(?m)^CS ' -and $r.Out -match '(?m)^OW ') $r.Out
Check "project list shows the sections each script owns" ($r.Out -match '\[Flight Systems\], \[Toggles\], \[Params\], \[FS_\*\]' -and $r.Out -match 'owns the whole PB Custom Data')
Check "project list reports the missing folder, not a crash" ($r.Out -match '\(not loaded\).*Missing')
$r = Run $x @('project', 'add', "$sb\proj\NoManifest")
Check "project add without setest.json -> exit 1 with a --create hint" ($r.Code -eq 1 -and $r.Out -match '--create')
$r = Run $x @('project', 'add', "$sb\proj\NoManifest", '--create', '--code', 'ZZ', '--name', 'Zed', '--deploy', 'Zed', '--sections', 'Zed*;Other')
Check "project add --create -> exit 0" ($r.Code -eq 0) $r.Out
$zm = Get-Content "$sb\proj\NoManifest\setest.json" -Raw | ConvertFrom-Json
Check "created setest.json has code, pbTag, deploy and sections" ($zm.code -eq 'ZZ' -and $zm.pbTag -eq '[ZZ]' -and $zm.deploy -eq 'Zed' -and ($zm.customData -join '|') -eq 'Zed*|Other')
Check "created project is in settings.json" ((Get-Content "$sb\app\settings.json" -Raw) -match 'NoManifest')
$r = Run $x @('project', 'add', "$sb\proj\NoManifest")
Check "adding the same project again does not duplicate it" (([regex]::Matches((Get-Content "$sb\app\settings.json" -Raw), 'NoManifest')).Count -eq 1)
$dup = "$sb\proj\Dup"; New-Item -ItemType Directory $dup | Out-Null
WriteJson ([ordered]@{ code = 'FS'; name = 'Other FS'; deploy = 'x'; customData = @() }) "$dup\setest.json"
$r = Run $x @('project', 'add', $dup)
Check "project add with a code already in use -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'already used')
$r = Run $x @('project', 'remove', 'ZZ')
Check "project remove -> exit 0" ($r.Code -eq 0)
Check "project remove deleted no files" (Test-Path "$sb\proj\NoManifest\setest.json")
Check "removed project is gone from settings.json" (-not ((Get-Content "$sb\app\settings.json" -Raw) -match 'NoManifest'))
$r = Run $x @('project', 'remove', 'OW'); $r2 = Run $x @('project', 'add', "$sb\proj\OW")
Check "remove then re-add OW keeps its manifest" ($r.Code -eq 0 -and $r2.Code -eq 0 -and (Test-Path "$sb\proj\OW\setest.json"))
$r = Run $x @('push', 'ZZ')
Check "push for a closed project -> exit 1 naming the open ones" ($r.Code -eq 1 -and $r.Out -match 'Unknown script code')

# 0. read-only roundtrip of the untouched copy
$r = Run $x @('roundtrip', '--blueprint', $name)
Check "untouched copy re-serialises byte-identical" ($r.Code -eq 0) $r.Out

# 1. untagged: CLI must stop with exit 2 and change nothing
$h0 = Hash $sbc
$r = Run $x @('push', 'FS')
Check "untagged blueprint -> exit 2 (needs --pick)" ($r.Code -eq 2) "exit $($r.Code) $($r.Out)"
Check "untagged blueprint -> file unchanged" ((Hash $sbc) -eq $h0)
Check "untagged blueprint -> block list printed" ($r.Out -match '#0')

# 2. pick (tag comes from the manifest)
$r = Run $x @('push', 'FS', '--pick', '#0', '--clear-customdata')
Check "push --pick #0 -> exit 0" ($r.Code -eq 0) $r.Out
$parsedOk = $true; try { [xml]$null = [IO.File]::ReadAllText($sbc) } catch { $parsedOk = $false }
Check "bp.sbc parses as XML" $parsedOk
$pb = (Pbs $sbc)[0]
Check "Program round-trips exactly (stamp + deploy script)" ((Norm $pb.Program) -eq $expected) "len $((Norm $pb.Program).Length) vs $($expected.Length)"
Check "tag appended to CustomName" ($pb.CustomName -like '* `[FS`]') "name '$($pb.CustomName)'"
$r = Run $x @('list', '--blueprint', $name)
Check "list after push uses the light reader and shows the stamp" ($r.Code -eq 0 -and $r.Out -match [regex]::Escape($sha) -and $r.Out -match '\[FS\]') $r.Out
Check "CustomName placed before ShowOnHUD" ($pb.SelectSingleNode('CustomName/following-sibling::*[1]').Name -eq 'ShowOnHUD')
$bk = Get-ChildItem "$sb\backup\$name" -Directory | Select-Object -First 1
Check "backup folder exists" ($null -ne $bk)
Check "backup holds original bp.sbc" ($bk -and (Hash "$($bk.FullName)\bp.sbc") -eq $h0)
Check "backup holds bp.sbcB5" ($bk -and (Test-Path "$($bk.FullName)\bp.sbcB5"))
Check "bp.sbcB5 deleted" (-not (Test-Path "$sbc`B5"))
Check "only the PB element changed outside <Program>/<CustomName>" (& {
  $a = [IO.File]::ReadAllText("$($bk.FullName)\bp.sbc"); $b = [IO.File]::ReadAllText($sbc)
  $strip = { param($t) ($t -replace '(?s)<Program>.*?</Program>', '<Program/>' -replace '\s*<CustomName>[^<]*</CustomName>', '') }
  (& $strip $a) -eq (& $strip $b) })

# 3. second push finds the tag by itself and does not double-tag
Start-Sleep -Milliseconds 1100
$r = Run $x @('push', 'FS')
Check "second push (tag found) -> exit 0" ($r.Code -eq 0) $r.Out
$pb = (Pbs $sbc)[0]
Check "tag not doubled" (([regex]::Matches($pb.CustomName, '\[FS\]')).Count -eq 1) $pb.CustomName

# 4. another code's stamp needs --force
$h1 = Hash $sbc
$r = Run $x @('push', 'CS', '--blueprint', $name, '--pick', '#0')
Check "CS into FS-stamped block -> exit 2 without --force" ($r.Code -eq 2) "exit $($r.Code) $($r.Out)"
Check "CS overwrite warning names the FS stamp" ($r.Out -match 'holds a FS script')
Check "refused overwrite -> file unchanged" ((Hash $sbc) -eq $h1)

# 5. XML escaping stress via --script
$nasty = "// <tag> & 'quotes' `"dq`" ]]> &amp; already-escaped`r`nvar s = `"a<b && c>d`"; // ünïcødé ✓ 漢字`r`n`tstring cdata = `"<![CDATA[x]]>`";`r`nlast line no newline"
$nf = "$sb\nasty.cs"; [IO.File]::WriteAllText($nf, $nasty, (New-Object Text.UTF8Encoding $false))
$r = Run $x @('push', 'FS', '--script', $nf)
Check "push escaping stress script -> exit 0" ($r.Code -eq 0) $r.Out
$pb = (Pbs $sbc)[0]
Check "escaping stress: Program round-trips exactly" ((Norm $pb.Program) -eq ($stamp + "`n" + (Norm $nasty)))
Check "escaping stress: raw file has &lt; and &amp;" (([IO.File]::ReadAllText($sbc)).Contains('// &lt;tag&gt; &amp; '))

# 6. several tagged blocks: needs --all
$dir2 = "$sb\bp\TEST-FS-SetestSelftest2"; Copy-Item $dir $dir2 -Recurse
$nd = NsDoc "$dir2\bp.sbc"; $d2 = $nd[0]; $ns2 = $nd[1]
$p1 = $d2.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $ns2)
$p2 = $p1.CloneNode($true); $p2.SelectSingleNode('EntityId').InnerText = '111111111111111111'; $p2.SelectSingleNode('CustomName').InnerText = 'Second PB [FS]'
$p1.ParentNode.InsertAfter($p2, $p1) | Out-Null
SaveNoNl $d2 "$dir2\bp.sbc"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-SetestSelftest2')
Check "two tagged blocks -> exit 2 without --all" ($r.Code -eq 2) "exit $($r.Code)"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-SetestSelftest2', '--all')
Check "two tagged blocks --all -> exit 0" ($r.Code -eq 0) $r.Out
$both = Pbs "$dir2\bp.sbc"
Check "--all updated both blocks" ((Norm $both[0].Program) -eq $expected -and (Norm $both[1].Program) -eq $expected)

# 6b. pick several untagged blocks: comma list, repeated --pick, one overwrite confirm, tag once
function ClonePb($doc, $ns, $after, $entityId, $name) {
  $n = $after.CloneNode($true)
  $n.SelectSingleNode('EntityId').InnerText = $entityId
  $cn = $n.SelectSingleNode('CustomName')
  if ($cn) { $cn.InnerText = $name } else {
    $cn = $doc.CreateElement('CustomName', $after.NamespaceURI); $cn.InnerText = $name
    $hud = $n.SelectSingleNode('ShowOnHUD'); $n.InsertBefore($cn, $hud) | Out-Null
  }
  $prog = $n.SelectSingleNode('Program'); if ($prog) { $prog.InnerText = '// leftover in ' + $name }
  $after.ParentNode.InsertAfter($n, $after) | Out-Null
  return $n
}
$dirM = "$sb\bp\TEST-FS-MultiPick"; Copy-Item "$realBp\$Source" $dirM -Recurse
$nd = NsDoc "$dirM\bp.sbc"; $dm = $nd[0]; $nsm = $nd[1]
$p0 = $dm.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $nsm)
$orig0 = [string]$p0.SelectSingleNode('Program').InnerText
$p1n = ClonePb $dm $nsm $p0 '111111111111111101' 'Second PB'
$p2n = ClonePb $dm $nsm $p1n '111111111111111102' 'Third PB'
SaveNoNl $dm "$dirM\bp.sbc"
$hM = Hash "$dirM\bp.sbc"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiPick')
Check "multi-pick: untagged with three PBs -> exit 2, lists #0 #1 #2" ($r.Code -eq 2 -and $r.Out -match '#0' -and $r.Out -match '#1' -and $r.Out -match '#2') $r.Out
Check "multi-pick: refused pick leaves the file unchanged" ((Hash "$dirM\bp.sbc") -eq $hM)
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiPick', '--pick', '#0,#2')
Check "multi-pick: --pick #0,#2 -> exit 0" ($r.Code -eq 0) $r.Out
$mp = Pbs "$dirM\bp.sbc"
Check "multi-pick: #0 and #2 received the script and [FS] tag" ((Norm $mp[0].Program) -eq $expected -and (Norm $mp[2].Program) -eq $expected -and $mp[0].CustomName -like '* `[FS`]' -and $mp[2].CustomName -like '* `[FS`]')
Check "multi-pick: #1 (not picked) is unchanged" ((Norm $mp[1].Program) -eq (Norm '// leftover in Second PB') -and $mp[1].CustomName -notlike '* `[FS`]')
Check "multi-pick: tag appended once on each chosen block" (([regex]::Matches($mp[0].CustomName, '\[FS\]')).Count -eq 1 -and ([regex]::Matches($mp[2].CustomName, '\[FS\]')).Count -eq 1)
# already-tagged #0 and #2: --pick #0,#2 should update both without --all (subset of tagged)
Start-Sleep -Milliseconds 1100
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiPick', '--pick', '#0,#2')
Check "multi-pick: second --pick #0,#2 on already-tagged blocks -> exit 0, no --all needed" ($r.Code -eq 0) $r.Out
$mp = Pbs "$dirM\bp.sbc"
Check "multi-pick: already-tagged names are not double-tagged" (([regex]::Matches($mp[0].CustomName, '\[FS\]')).Count -eq 1 -and ([regex]::Matches($mp[2].CustomName, '\[FS\]')).Count -eq 1)

$dirR = "$sb\bp\TEST-FS-MultiRepeat"; Copy-Item "$dirM" $dirR -Recurse
# rebuild a fresh untagged trio for repeated --pick and for a bad index
$dirN = "$sb\bp\TEST-FS-MultiFresh"; Copy-Item "$realBp\$Source" $dirN -Recurse
$nd = NsDoc "$dirN\bp.sbc"; $dn = $nd[0]; $nsn = $nd[1]
$q0 = $dn.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $nsn)
$q1 = ClonePb $dn $nsn $q0 '111111111111111201' 'Second PB'
$q2 = ClonePb $dn $nsn $q1 '111111111111111202' 'Third PB'
SaveNoNl $dn "$dirN\bp.sbc"
$hN = Hash "$dirN\bp.sbc"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiFresh', '--pick', '#0', '--pick', '#1')
Check "multi-pick: repeated --pick #0 --pick #1 -> exit 0" ($r.Code -eq 0) $r.Out
$np = Pbs "$dirN\bp.sbc"
Check "multi-pick: repeated flags tagged #0 and #1, left #2 alone" ((Norm $np[0].Program) -eq $expected -and (Norm $np[1].Program) -eq $expected -and $np[0].CustomName -like '* `[FS`]' -and $np[1].CustomName -like '* `[FS`]' -and $np[2].CustomName -notlike '* `[FS`]' -and (Norm $np[2].Program) -eq (Norm '// leftover in Third PB'))
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiFresh', '--pick', '#99')
Check "multi-pick: --pick #99 on a tagged-and-untagged mix is not among the tagged set -> exit 2" ($r.Code -eq 2) $r.Out
# actually #0 and #1 are now tagged, so this goes to ChooseAmongTagged and #99 isn't in the tagged list.
# For a truly unknown index on an untagged blueprint, use a new copy:
$dirB = "$sb\bp\TEST-FS-MultiBad"; Copy-Item "$realBp\$Source" $dirB -Recurse
$nd = NsDoc "$dirB\bp.sbc"; $db = $nd[0]; $nsb = $nd[1]
$b0 = $db.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $nsb)
ClonePb $db $nsb $b0 '111111111111111301' 'Second PB' | Out-Null
SaveNoNl $db "$dirB\bp.sbc"
$hB = Hash "$dirB\bp.sbc"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiBad', '--pick', '#0,#99')
Check "multi-pick: --pick #0,#99 -> exit 2, file unchanged" ($r.Code -eq 2 -and (Hash "$dirB\bp.sbc") -eq $hB) $r.Out

# two blocks already holding CS: one confirm (lists both), --force overwrites both
$dirO = "$sb\bp\TEST-FS-MultiOver"; Copy-Item "$realBp\$Source" $dirO -Recurse
$nd = NsDoc "$dirO\bp.sbc"; $do = $nd[0]; $nso = $nd[1]
$o0 = $do.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $nso)
ClonePb $do $nso $o0 '111111111111111401' 'Other PB' | Out-Null
SaveNoNl $do "$dirO\bp.sbc"
$r = Run $x @('push', 'CS', '--blueprint', 'TEST-FS-MultiOver', '--pick', '#0,#1')
Check "multi-pick: seed CS into two untagged PBs -> exit 0" ($r.Code -eq 0) $r.Out
$hO = Hash "$dirO\bp.sbc"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiOver', '--pick', '#0,#1')
Check "multi-pick: FS into two CS-stamped blocks without --force -> exit 2" ($r.Code -eq 2) $r.Out
Check "multi-pick: one message lists both CS blocks" (($r.Out -split 'holds a CS script').Count -eq 3 -and $r.Out -match 'Re-run with --force') $r.Out
Check "multi-pick: refused overwrite of two blocks leaves the file unchanged" ((Hash "$dirO\bp.sbc") -eq $hO)
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-MultiOver', '--pick', '#0,#1', '--force')
Check "multi-pick: --force overwrites both CS blocks with FS" ($r.Code -eq 0) $r.Out
$op = Pbs "$dirO\bp.sbc"
Check "multi-pick: both blocks now have the FS script and [FS] tag (once)" ((Norm $op[0].Program) -eq $expected -and (Norm $op[1].Program) -eq $expected -and ([regex]::Matches($op[0].CustomName, '\[FS\]')).Count -eq 1 -and ([regex]::Matches($op[1].CustomName, '\[FS\]')).Count -eq 1)

# 7. Custom Data: only the pushed script's own sections go
$cdBase = "$sb\cdbase"; Copy-Item "$realBp\$CdSource" $cdBase -Recurse
$t1 = "# preamble note`n[Flight Systems]`nLcd1=1`n`n[Combat Aim]`nGain=2.5`nMode=Auto`n`n[Toggles]`nFlight Systems=True`n`n[Other Script]`nKey=Val`n"
$t2 = "[FS_home]`n[Params]`nMax Speed=100`n`n[Combat Aim]`nGain=9`n"
$t3 = "[Flight Systems]`nA=1`n`n[Params]`nB=2`n"
function MakeCd($bpName, $text1, $text2) {
  $d = "$sb\bp\$bpName"; Copy-Item $cdBase $d -Recurse
  $nd = NsDoc "$d\bp.sbc"; $doc = $nd[0]; $ns = $nd[1]
  $pb1 = $doc.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $ns)
  $pb2 = $pb1.CloneNode($true); $pb2.SelectSingleNode('EntityId').InnerText = '222222222222222222'
  $cn = $pb2.SelectSingleNode('CustomName'); if ($cn) { $cn.InnerText = 'Other PB' }
  $pb1.ParentNode.InsertAfter($pb2, $pb1) | Out-Null
  $i = 0
  foreach ($pb in @($pb1, $pb2)) { $v = $pb.SelectSingleNode(".//item[Key='$CdKey']/Value"); $v.InnerText = @($text1, $text2)[$i]; $i++ }
  SaveNoNl $doc "$d\bp.sbc"
  "$d\bp.sbc"
}
function RawHas($file, $text) { ([IO.File]::ReadAllText($file)).Contains("<Value>" + $text + "</Value>") }

$f = MakeCd 'TEST-FS-CdA' $t1 $t2
Check "custom data test blueprint has both entries as written" ((CdValues $f)[0] -ceq $t1 -and (CdValues $f)[1] -ceq $t2) 
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-CdA', '--pick', '#0', '--clear-customdata')
Check "FS --clear-customdata -> exit 0" ($r.Code -eq 0) $r.Out
$exp1 = "# preamble note`n[Combat Aim]`nGain=2.5`nMode=Auto`n`n[Other Script]`nKey=Val`n"
$exp2 = "[Combat Aim]`nGain=9`n"
$cv = CdValues $f
Check "FS sections removed from the target PB, preamble + CS + other sections kept exactly" ($cv[0] -ceq $exp1) "got: $($cv[0])"
Check "FS sections removed from a non-target PB too, CS section kept exactly" ($cv[1] -ceq $exp2) "got: $($cv[1])"
Check "raw file holds the kept text byte for byte" ((RawHas $f $exp1) -and (RawHas $f $exp2))
Check "non-target PB program untouched" ((Pbs $f)[1].Program -notlike '// FS*')

$f = MakeCd 'TEST-FS-CdB' $t1 $t2
$r = Run $x @('push', 'CS', '--blueprint', 'TEST-FS-CdB', '--pick', '#0', '--clear-customdata')
$cv = CdValues $f
$expCs1 = "# preamble note`n[Flight Systems]`nLcd1=1`n`n[Toggles]`nFlight Systems=True`n`n[Other Script]`nKey=Val`n"
Check "CS --clear-customdata removes the Combat section and leaves the FS sections byte for byte" ($r.Code -eq 0 -and $cv[0] -ceq $expCs1 -and (RawHas $f $expCs1)) "exit $($r.Code) got: $($cv[0])"
Check "CS clear: other PB loses only its Combat section" ($cv[1] -ceq "[FS_home]`n[Params]`nMax Speed=100`n`n")

$f = MakeCd 'TEST-FS-CdC' $t3 $t3
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-CdC', '--pick', '#0', '--clear-customdata')
$cv = CdValues $f
Check "nothing left after removing the script's sections -> the entry is emptied" ($r.Code -eq 0 -and $cv[0] -ceq '' -and $cv[1] -ceq '')

$f = MakeCd 'TEST-FS-CdD' $t1 $t2
$r = Run $x @('push', 'OW', '--blueprint', 'TEST-FS-CdD', '--pick', '#0', '--clear-customdata')
$cv = CdValues $f
Check "ownsWholePbCustomData empties the target PB" ($r.Code -eq 0 -and $cv[0] -ceq '') $r.Out
Check "ownsWholePbCustomData leaves the other PB byte for byte" ($cv[1] -ceq $t2 -and (RawHas $f $t2))

$f = MakeCd 'TEST-FS-CdE' $t1 $t2; $hE = Hash $f
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-CdE', '--pick', '#0', '--clear-customdata', 'all')
Check "old '--clear-customdata all' is refused (exit 1), file unchanged" ($r.Code -eq 1 -and $r.Out -match 'wipe-all-customdata' -and (Hash $f) -eq $hE) $r.Out

$f = MakeCd 'TEST-FS-CdF' $t1 $t2
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-CdF', '--pick', '#0', '--wipe-all-customdata')
$cv = CdValues $f
Check "--wipe-all-customdata empties every block" ($r.Code -eq 0 -and $cv[0] -ceq '' -and $cv[1] -ceq '') $r.Out
Check "--wipe-all-customdata logs a warning per block" ($r.Out -match 'wiped all Custom Data')

$f = MakeCd 'TEST-FS-CdG' $t1 $t2
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-CdG', '--pick', '#0')
$cv = CdValues $f
Check "no clear flag keeps all Custom Data untouched" ($r.Code -eq 0 -and $cv[0] -ceq $t1 -and $cv[1] -ceq $t2 -and (RawHas $f $t1))

$r = Run $x @('watch', '--wipe-all-customdata')
Check "watch refuses --wipe-all-customdata" ($r.Code -eq 1)

# 8. watcher: a new deploy is pushed automatically to the tagged blueprint and skips untagged ones
$dir4 = "$sb\bp\TEST-FS-SetestSelftestUntagged"; Copy-Item "$realBp\$Source" $dir4 -Recurse
$h4 = Hash "$dir4\bp.sbc"
$wlog = "$sb\watch.out"
$w = Start-Process $x -ArgumentList 'watch' -PassThru -WindowStyle Hidden -RedirectStandardOutput $wlog -RedirectStandardError "$sb\watch.err"
Start-Sleep -Seconds 2
$newBody = (Norm ([IO.File]::ReadAllText("$sb\scripts\Flight Systems\script.cs"))) + "`n// watcher test $(Get-Date -Format o)"
[IO.File]::WriteAllText("$sb\scripts\Flight Systems\script.cs", $newBody.Replace("`n", "`r`n"))
$deadline = (Get-Date).AddSeconds(20); $ok = $false
while ((Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500; if ((Norm (Pbs $sbc)[0].Program) -eq ($stamp + "`n" + $newBody)) { $ok = $true; break } }
# also a full-path deploy outside the scripts folder (OW)
[IO.File]::WriteAllText("$sb\owner\script.cs", "// fake OW script 2`r`nvoid Main(){}")
# let the watcher finish the whole batch (it also visits the untagged blueprint) before stopping it
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline -and -not (("" + (Get-Content "$sb\watch.err" -Raw -ErrorAction SilentlyContinue)) -match 'SelftestUntagged: SKIPPED')) { Start-Sleep -Milliseconds 300 }
Start-Sleep -Seconds 3
Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
Check "watcher pushed the new deploy to the tagged blueprint" $ok
Check "watcher left the untagged blueprint alone" ((Hash "$dir4\bp.sbc") -eq $h4)
$wout = "" + (Get-Content "$sb\watch.err" -Raw) + (Get-Content $wlog -Raw)
Check "watcher logged the skip" ($wout -match 'SelftestUntagged: SKIPPED')
Check "watcher logged the deploy" ($wout -match 'MDK deploy detected')
Check "watcher saw the full-path (outside the scripts folder) deploy of OW" ($wout -match 'TEST-OW-')

# 9. settings.json from stage 1 (script map inside) migrates to the project list
$app2 = "$sb\app2"; New-Item -ItemType Directory $app2 | Out-Null
Copy-Item (Join-Path (Split-Path $x) '*') $app2 -Exclude settings.json, setest.log
Set-Content "$app2\settings.json" '{ "TestPrefix": "TEST-", "StableMs": 1500, "Scripts": [ { "Code": "FS", "Name": "Flight Systems", "Repo": "x", "Project": "x", "Deploy": "y" } ] }' -Encoding UTF8
$r = Run "$app2\SEBlueprintOrganizer.exe" @('project', 'list')
$mj = Get-Content "$app2\settings.json" -Raw
Check "old settings.json migrates: ProjectFolders added, script map dropped" ($mj -match 'ProjectFolders' -and $mj -notmatch '"Scripts"' -and $r.Out -match '(?m)^FS ')
Remove-Item $app2 -Recurse -Force

# 10. blueprint index cache (bpindex.json): keyed by path + mtime + size; only changed blueprints are re-parsed
$app3 = "$sb\app3"; New-Item -ItemType Directory $app3, "$sb\bp3" | Out-Null
Copy-Item (Join-Path (Split-Path $x) '*') $app3 -Exclude settings.json, setest.log
$s3 = [ordered]@{}; foreach ($pr in (Get-Content "$sb\app\settings.json" -Raw | ConvertFrom-Json).PSObject.Properties) { $s3[$pr.Name] = $pr.Value }
$s3.BlueprintsDir = "$sb\bp3"; $s3.ProjectFolders = @("$sb\proj\FS")
WriteJson $s3 "$app3\settings.json"
$x3 = "$app3\SEBlueprintOrganizer.exe"; $bi = "$app3\bpindex.json"
Copy-Item "$realBp\$Source" "$sb\bp3\Alpha one" -Recurse
Copy-Item "$realBp\$CdSource" "$sb\bp3\Beta two" -Recurse
Copy-Item "$realBp\$Source" "$sb\bp3\Gamma gz" -Recurse
$gzSrc = "$sb\bp3\Gamma gz\bp.sbc"; $raw = [IO.File]::ReadAllBytes($gzSrc)
$fs = [IO.File]::Create($gzSrc); $gz = New-Object IO.Compression.GZipStream($fs, [IO.Compression.CompressionMode]::Compress); $gz.Write($raw, 0, $raw.Length); $gz.Close(); $fs.Close()
Remove-Item "$sb\bp3\Gamma gz\bp.sbcB5" -ErrorAction SilentlyContinue
(Get-Item "$sb\bp3\Beta two\bp.sbc").LastWriteTime = [datetime]'2020-01-01 12:00'
(Get-Item "$sb\bp3\Gamma gz\bp.sbc").LastWriteTime = [datetime]'2020-06-01 12:00'
(Get-Item "$sb\bp3\Alpha one\bp.sbc").LastWriteTime = [datetime]'2021-03-01 12:00'
function IdxStats($o) { $m = [regex]::Match($o, '(\d+) blueprints: (\d+) from cache, (\d+) re-parsed, (\d+) gone'); @{ Total = [int]$m.Groups[1].Value; Cache = [int]$m.Groups[2].Value; Parsed = [int]$m.Groups[3].Value; Gone = [int]$m.Groups[4].Value; Ok = $m.Success } }
function IdxEntry($n) { (Get-Content $bi -Raw | ConvertFrom-Json).Entries | Where-Object { $_.Name -eq $n } }
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: first run parses all 3 and writes bpindex.json next to the exe" ($r.Code -eq 0 -and $st.Ok -and $st.Total -eq 3 -and $st.Parsed -eq 3 -and $st.Cache -eq 0 -and (Test-Path $bi)) $r.Out
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: second run re-parses nothing (all from cache)" ($st.Ok -and $st.Cache -eq 3 -and $st.Parsed -eq 0) $r.Out
$d = NsDoc "$sb\bp3\Alpha one\bp.sbc"
$nGrids = $d[0].SelectNodes('//CubeGrid').Count; $nBlocks = $d[0].SelectNodes('//CubeBlocks/*').Count
$nPbs = $d[0].SelectNodes("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $d[1]).Count
$sizes = @($d[0].SelectNodes('//GridSizeEnum') | ForEach-Object { $_.InnerText } | Sort-Object -Unique)
$expSize = if ($sizes.Count -gt 1) { 'Mixed' } else { [string]$sizes[0] }
$ea = IdxEntry 'Alpha one'
Check "index: grids, blocks, PB count and grid size match the XML" ($ea.Grids -eq $nGrids -and $ea.Blocks -eq $nBlocks -and @($ea.Pbs).Count -eq $nPbs -and $ea.GridSize -eq $expSize) "idx: $($ea.Grids)/$($ea.Blocks)/$(@($ea.Pbs).Count)/$($ea.GridSize) xml: $nGrids/$nBlocks/$nPbs/$expSize"
$eg = IdxEntry 'Gamma gz'
Check "index: a gzip-compressed bp.sbc parses to the same counts" ($eg.Grids -eq $nGrids -and $eg.Blocks -eq $nBlocks -and @($eg.Pbs).Count -eq $nPbs -and -not $eg.Error)
Check "index: size on disk covers the whole folder" ($ea.FolderBytes -eq (Get-ChildItem "$sb\bp3\Alpha one" -Recurse -File | Measure-Object Length -Sum).Sum)
$r = Run $x3 @('push', 'FS', '--blueprint', 'Alpha one', '--pick', '#0'); $pushOk = ($r.Code -eq 0)
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: after a push only that blueprint is re-parsed (mtime/size changed)" ($pushOk -and $st.Ok -and $st.Parsed -eq 1 -and $st.Cache -eq 2) $r.Out
$ea = IdxEntry 'Alpha one'
$tg = @($ea.Pbs | Where-Object { $_.Name -like '*`[FS`]*' })
Check "index: the pushed PB shows its stamp code and sha" ($tg.Count -ge 1 -and $tg[0].Code -eq 'FS' -and $tg[0].Sha -eq $sha) ($ea.Pbs | ConvertTo-Json -Compress)
$r = Run $x3 @('list', '--tagged', '--no-refresh')
Check "list --tagged: only the blueprint with an [FS] PB, with 'FS <sha>' in Scripts" ($r.Out -match 'Alpha one' -and $r.Out -notmatch 'Beta two' -and $r.Out -match "FS $sha" -and $r.Out -match '1 of 3') $r.Out
$r = Run $x3 @('list', '--name', 'BETA', '--no-refresh')
Check "list --name is a case-insensitive substring filter" ($r.Out -match 'Beta two' -and $r.Out -notmatch 'Alpha one' -and $r.Out -match '1 of 3') $r.Out
$r = Run $x3 @('list', '--since', '1d', '--no-refresh')
Check "list --since 1d keeps only the blueprint changed in the last day" ($r.Out -match 'Alpha one' -and $r.Out -notmatch 'Beta two' -and $r.Out -notmatch 'Gamma' -and $r.Out -match '1 of 3') $r.Out
$r = Run $x3 @('list', '--since', '2020-03-01', '--sort', 'name', '--no-refresh')
Check "list --since DATE --sort name: Alpha, Gamma (Beta is older)" ($r.Out -match '2 of 3' -and $r.Out.IndexOf('Alpha one') -ge 0 -and $r.Out.IndexOf('Alpha one') -lt $r.Out.IndexOf('Gamma gz') -and $r.Out -notmatch 'Beta two') $r.Out
$r = Run $x3 @('list', '--sort', 'changed', '--no-refresh'); $o = $r.Out
Check "list --sort changed: newest first" ($o.IndexOf('Alpha one') -lt $o.IndexOf('Gamma gz') -and $o.IndexOf('Gamma gz') -lt $o.IndexOf('Beta two')) $o
$r = Run $x3 @('list', '--sort', 'changed', '--reverse', '--no-refresh'); $o = $r.Out
Check "list --reverse flips the order" ($o.IndexOf('Beta two') -lt $o.IndexOf('Gamma gz') -and $o.IndexOf('Gamma gz') -lt $o.IndexOf('Alpha one')) $o
$r = Run $x3 @('list', '--sort', 'bogus', '--no-refresh'); $r2 = Run $x3 @('list', '--since', 'garbage', '--no-refresh')
Check "list rejects a bad --sort and a bad --since (exit 1)" ($r.Code -eq 1 -and $r2.Code -eq 1)
Copy-Item "$sb\bp3\Beta two" "$sb\bp3\Delta new" -Recurse
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: a new blueprint folder is parsed, the rest come from cache" ($st.Total -eq 4 -and $st.Parsed -eq 1 -and $st.Cache -eq 3) $r.Out
Remove-Item "$sb\bp3\Gamma gz" -Recurse -Force
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: a deleted blueprint folder is dropped from the cache" ($st.Total -eq 3 -and $st.Gone -eq 1 -and $st.Parsed -eq 0 -and -not ((Get-Content $bi -Raw) -match 'Gamma gz')) $r.Out
$bf = Get-Item "$sb\bp3\Beta two\bp.sbc"; $keepTime = $bf.LastWriteTime
[IO.File]::AppendAllText($bf.FullName, "`r`n"); $bf.LastWriteTime = $keepTime
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: same mtime but different size -> re-parsed (size is part of the key)" ($st.Parsed -eq 1 -and $st.Cache -eq 2) $r.Out
$bf.LastWriteTime = [datetime]'2020-02-02 02:02'
$r = Run $x3 @('index'); $st = IdxStats $r.Out
Check "index: same size but different mtime -> re-parsed (mtime is part of the key)" ($st.Parsed -eq 1 -and $st.Cache -eq 2) $r.Out
Set-Content $bi 'this is { not json' -Encoding UTF8
$r = Run $x3 @('index'); $st = IdxStats $r.Out
$okJson = $true; try { $null = Get-Content $bi -Raw | ConvertFrom-Json } catch { $okJson = $false }
Check "index: a corrupt bpindex.json is ignored and rebuilt (no crash)" ($r.Code -eq 0 -and $st.Parsed -eq 3 -and $okJson) $r.Out
Set-Content "$sb\bp3\Delta new\bp.sbc" '<not valid xml' -Encoding UTF8
$r = Run $x3 @('index'); $st = IdxStats $r.Out; $r2 = Run $x3 @('list', '--no-refresh')
Check "index: one unreadable blueprint is reported, the others still index" ($r.Code -eq 0 -and $st.Total -eq 3 -and $r.Out -match '1 unreadable' -and $r2.Out -match 'Delta new\s.*ERROR' -and $r2.Out -match 'Alpha one') ($r.Out + $r2.Out)
$r = Run $x3 @('index', '--rebuild'); $st = IdxStats $r.Out
Check "index --rebuild discards the cache and parses everything" ($st.Parsed -eq 3 -and $st.Cache -eq 0) $r.Out
$big = $x3; $sw = [Diagnostics.Stopwatch]::StartNew(); $null = Run $x3 @('list', '--no-refresh'); $sw.Stop()
Check "list --no-refresh answers from the cache without parsing (under 3 s including process start)" ($sw.Elapsed.TotalSeconds -lt 3) ([string]$sw.Elapsed.TotalSeconds)
Remove-Item $app3 -Recurse -Force

# 11. Make test copy: folder copy, identity rewrite, gzip, source unchanged, --force backup
function IsGzip($f) { $b = [IO.File]::ReadAllBytes($f); $b.Length -ge 2 -and $b[0] -eq 0x1F -and $b[1] -eq 0x8B }
function GunzipText($f) {
  $fs = [IO.File]::OpenRead($f); $gz = New-Object IO.Compression.GZipStream($fs, [IO.Compression.CompressionMode]::Decompress)
  $sr = New-Object IO.StreamReader($gz, [Text.Encoding]::UTF8); $t = $sr.ReadToEnd(); $sr.Close(); $t
}
function ShipHead($sbc) {
  $txt = if (IsGzip $sbc) { GunzipText $sbc } else { [IO.File]::ReadAllText($sbc) }
  $m = [regex]::Match($txt, '(?s)<ShipBlueprint\b.*?(?=<CubeGrids>)')
  @{ Subtype = [regex]::Match($m.Value, 'Subtype="([^"]*)"').Groups[1].Value; DisplayName = [regex]::Match($m.Value, '<DisplayName>([^<]*)</DisplayName>').Groups[1].Value; Head = $m.Value }
}
function TreeHash($dir) {
  $h = @{}; Get-ChildItem $dir -Recurse -File | ForEach-Object { $rel = $_.FullName.Substring($dir.Length).TrimStart('\'); $h[$rel] = (Get-FileHash $_.FullName -Algorithm SHA256).Hash }
  $h
}
function SameTree($a, $b) {
  $keys = @($a.Keys + $b.Keys | Select-Object -Unique)
  foreach ($k in $keys) { if (-not $a.ContainsKey($k) -or -not $b.ContainsKey($k) -or $a[$k] -ne $b[$k]) { return $false } }
  $true
}

# ValidSetupName via CLI rejection (and a few accepted copies later)
foreach ($bad in @('Dock Ship','Dock_Ship','Dock.Ship','../x','Dock--Ship','-Dock','Dock-','Dock/Ship')) {
  $r = Run $x @('copy', 'no-such', '--code', 'FS', '--setup', $bad)
  Check "copy rejects setup '$bad'" ($r.Code -eq 1 -and $r.Out -match 'letters, digits and dashes') $r.Out
}
$r = Run $x @('copy')
Check "copy without args -> exit 1 and a usage line" ($r.Code -eq 1 -and $r.Out -match 'Usage: bpo copy')
$r = Run $x @('copy', 'CrawlerSrc', '--setup', 'DockShip')
Check "copy without --code -> exit 1" ($r.Code -eq 1)
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'FS', '--setup', 'DockShip')
Check "copy of a missing source -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'not found')
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'NOPE', '--setup', 'DockShip')
Check "copy of an unknown code -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'Unknown script (or group )?code')

# Plain source with thumb.png + bp.sbcB5 (Crawler)
$srcPlain = "$sb\bp\CrawlerSrc"
Copy-Item "$realBp\Crawler" $srcPlain -Recurse
Check "copy test: Crawler source has thumb.png and bp.sbcB5" ((Test-Path "$srcPlain\thumb.png") -and (Test-Path "$srcPlain\bp.sbcB5"))
$hPlain = TreeHash $srcPlain
$head0 = ShipHead "$srcPlain\bp.sbc"
Check "copy test: Crawler DisplayName is the author, not the folder name" ($head0.DisplayName -ne 'CrawlerSrc' -and $head0.DisplayName -match 'Lunatricky') $head0.DisplayName
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'FS', '--setup', 'CopyPlain')
Check "copy plain -> exit 0, names TEST-FS-CopyPlain" ($r.Code -eq 0 -and $r.Out -match 'TEST-FS-CopyPlain') $r.Out
$dstP = "$sb\bp\TEST-FS-CopyPlain"
Check "copy plain: dest folder exists with thumb.png" ((Test-Path "$dstP\bp.sbc") -and (Test-Path "$dstP\thumb.png"))
Check "copy plain: bp.sbcB5 was not copied" (-not (Test-Path "$dstP\bp.sbcB5"))
Check "copy plain: source tree is byte-identical (hash)" (SameTree $hPlain (TreeHash $srcPlain))
$headP = ShipHead "$dstP\bp.sbc"
Check "copy plain: ShipBlueprint Subtype rewritten to TEST-FS-CopyPlain" ($headP.Subtype -eq 'TEST-FS-CopyPlain') $headP.Subtype
Check "copy plain: DisplayName (author) is unchanged" ($headP.DisplayName -eq $head0.DisplayName) $headP.DisplayName
Check "copy plain: dest is not gzip" (-not (IsGzip "$dstP\bp.sbc"))

# already exists without --force
$hDst = Hash "$dstP\bp.sbc"
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'FS', '--setup', 'CopyPlain')
Check "copy existing without --force -> exit 2, dest and source unchanged" ($r.Code -eq 2 -and $r.Out -match 'Already exists' -and (Hash "$dstP\bp.sbc") -eq $hDst -and (SameTree $hPlain (TreeHash $srcPlain))) $r.Out

# --force replaces, backs up the existing copy, source still unchanged
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'FS', '--setup', 'CopyPlain', '--force')
Check "copy --force existing -> exit 0" ($r.Code -eq 0) $r.Out
$bk = Get-ChildItem "$sb\backup\TEST-FS-CopyPlain" -Directory -ErrorAction SilentlyContinue | Select-Object -First 1
Check "copy --force: backup of the existing copy exists (with its rewritten Subtype)" ($null -ne $bk -and (Test-Path "$($bk.FullName)\bp.sbc") -and ((ShipHead "$($bk.FullName)\bp.sbc").Subtype -eq 'TEST-FS-CopyPlain'))
Check "copy --force: source still byte-identical" (SameTree $hPlain (TreeHash $srcPlain))
Check "copy --force: dest still has no bp.sbcB5 and still has thumb.png" ((-not (Test-Path "$dstP\bp.sbcB5")) -and (Test-Path "$dstP\thumb.png"))

# Gzip source (Crawler large grid — the only gzip blueprint in the real folder)
$srcGz = "$sb\bp\GzipSrc"
Copy-Item "$realBp\Crawler large grid" $srcGz -Recurse
Check "copy test: gzip source bp.sbc really is gzip" (IsGzip "$srcGz\bp.sbc")
$hGz = TreeHash $srcGz
$headG0 = ShipHead "$srcGz\bp.sbc"
$r = Run $x @('copy', 'GzipSrc', '--code', 'FS', '--setup', 'GzipCopy')
Check "copy gzip -> exit 0" ($r.Code -eq 0) $r.Out
$dstG = "$sb\bp\TEST-FS-GzipCopy"
Check "copy gzip: dest bp.sbc is still gzip" (IsGzip "$dstG\bp.sbc")
Check "copy gzip: source tree is byte-identical (hash, including the gzip bytes)" (SameTree $hGz (TreeHash $srcGz))
$headG = ShipHead "$dstG\bp.sbc"
Check "copy gzip: Subtype rewritten to TEST-FS-GzipCopy" ($headG.Subtype -eq 'TEST-FS-GzipCopy') $headG.Subtype
Check "copy gzip: DisplayName (author) is unchanged" ($headG.DisplayName -eq $headG0.DisplayName) $headG.DisplayName
Check "copy gzip: dest has no bp.sbcB5" (-not (Test-Path "$dstG\bp.sbcB5"))
# accepted setup forms
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'CS', '--setup', 'Hangar-Bay-2')
Check "copy accepts dashed setup Hangar-Bay-2 (TEST-CS-Hangar-Bay-2)" ($r.Code -eq 0 -and (Test-Path "$sb\bp\TEST-CS-Hangar-Bay-2\bp.sbc")) $r.Out
# dest does not live in the real blueprints folder
Check "copy test: no TEST-FS-CopyPlain / GzipCopy / Hangar-Bay-2 was written to the real blueprints folder" (
  -not (Test-Path "$realBp\TEST-FS-CopyPlain") -and -not (Test-Path "$realBp\TEST-FS-GzipCopy") -and -not (Test-Path "$realBp\TEST-CS-Hangar-Bay-2") -and -not (Test-Path "$realBp\CrawlerSrc") -and -not (Test-Path "$realBp\GzipSrc"))

# 12. groups: group add/list/remove, group push to each member's tagged PBs, copy with a group code
$csSha = (git -C $csRepo rev-parse --short HEAD).Trim(); $csBranch = (git -C $csRepo rev-parse --abbrev-ref HEAD).Trim()
$csDirty = [bool](git -C $csRepo status --porcelain | Where-Object { $_ -notmatch '^\?\? .*(setest|recipe)\.json"?$' })
$r = Run $x @('group', 'add', 'FSC', '--name', 'Flight and Combat', '--members', 'FS,CS')
Check "group add FSC = FS + CS -> exit 0" ($r.Code -eq 0) $r.Out
$sj = Get-Content "$sb\app\settings.json" -Raw | ConvertFrom-Json
$gdef = @($sj.Groups) | Where-Object { $_.code -eq 'FSC' }
Check "group is saved in settings.json with its members" ($null -ne $gdef -and (@($gdef.members) -join ',') -eq 'FS,CS' -and $gdef.name -eq 'Flight and Combat')
$r = Run $x @('group', 'add', 'FS', '--members', 'FS,CS')
Check "group code that is a project code -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'already a project code') $r.Out
$r = Run $x @('group', 'add', 'ONE', '--members', 'FS')
Check "group with one member -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'at least two') $r.Out
$r = Run $x @('group', 'add', 'TMP', '--members', 'FS,OW'); $r2 = Run $x @('group', 'remove', 'TMP')
Check "group add + remove TMP -> both exit 0, gone from settings.json" ($r.Code -eq 0 -and $r2.Code -eq 0 -and -not ((Get-Content "$sb\app\settings.json" -Raw) -match '"TMP"'))
$r = Run $x @('group', 'list')
Check "group list shows FSC with its members" ($r.Code -eq 0 -and $r.Out -match 'FSC' -and $r.Out -match 'members: FS, CS') $r.Out

$fd = MakeCd 'TEST-FSC-Duo' $t1 $t2
$r = Run $x @('push', 'FSC', '--blueprint', 'TEST-FSC-Duo')
Check "group push into a blueprint with no tagged PBs -> exit 0, each member skipped" ($r.Code -eq 0 -and $r.Out -match 'no PB tagged \[FS\]' -and $r.Out -match 'no PB tagged \[CS\]') $r.Out
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FSC-Duo', '--pick', '#0'); $r2 = Run $x @('push', 'CS', '--blueprint', 'TEST-FSC-Duo', '--pick', '#1')
Check "tag FS on #0 and CS on #1 of TEST-FSC-Duo" ($r.Code -eq 0 -and $r2.Code -eq 0) ($r.Out + $r2.Out)
$h = Hash $fd
$r = Run $x @('push', 'FSC')
$fsExp = $(if ($dirty) { 'pushed' } else { 'current' }); $csExp = $(if ($csDirty) { 'pushed' } else { 'current' })
# exit 2 is expected here: TEST-FS-MultiOver (from an earlier test) has PBs tagged [CS] that hold the FS script, so CS asks before overwriting
Check "group push FSC -> exit 0/2; FS $fsExp, CS $csExp in TEST-FSC-Duo (clean commits already in place are skipped)" ($r.Code -in 0, 2 -and $r.Out -match "(?m)^\s+FS\s+$fsExp" -and $r.Out -match "(?m)^\s+CS\s+$csExp") $r.Out
Check "group push also visits the members' own TEST-<code>-* blueprints" ($r.Out -match '(?m)^TEST-FS-SetestSelftest\r?$' -and $r.Out -match '(?m)^TEST-FSC-Duo\r?$') $r.Out
$r = Run $x @('push', 'FSC', '--blueprint', 'TEST-FSC-Duo', '--again')
$pbsDuo = Pbs $fd
Check "group push --again -> exit 0, pushes both members" ($r.Code -eq 0 -and $r.Out -match '(?m)^\s+FS\s+pushed' -and $r.Out -match '(?m)^\s+CS\s+pushed') $r.Out
Check "group push wrote FS into #0 and CS into #1 only" ((Norm $pbsDuo[0].Program).StartsWith("// FS $sha") -and (Norm $pbsDuo[1].Program).StartsWith("// CS $csSha") -and -not ([string]$pbsDuo[2].Program).StartsWith('// '))
Check "group push kept Custom Data (no clear asked)" ((CdValues $fd)[0] -ceq $t1 -and (CdValues $fd)[1] -ceq $t2)
$scDuo = Get-Content "$sb\bp\TEST-FSC-Duo\setest-bp.json" -Raw | ConvertFrom-Json
Check "group push recorded both members in the sidecar" ($scDuo.lastPushed.FS.sha -eq $sha -and $scDuo.lastPushed.CS.sha -eq $csSha -and (@($scDuo.scripts) -contains 'FS') -and (@($scDuo.scripts) -contains 'CS'))
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'FSC', '--setup', 'Launch')
$scL = Get-Content "$sb\bp\TEST-FSC-Launch\setest-bp.json" -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
Check "copy with a group code -> TEST-FSC-Launch with a sidecar: scripts FS+CS, source CrawlerSrc" ($r.Code -eq 0 -and $null -ne $scL -and (@($scL.scripts) -join ',') -eq 'FS,CS' -and $scL.source -eq 'CrawlerSrc' -and $scL.family -eq 'CrawlerSrc' -and -not $scL.canonical) $r.Out
Check "copy with a group code: source still byte-identical" (SameTree $hPlain (TreeHash $srcPlain))

# 13. sidecar setest-bp.json: created on push, records sha/branch/dirty/time, tested, tags, notes, backups, missing + restore
$scPath = "$dir\setest-bp.json"
$sc = Get-Content $scPath -Raw | ConvertFrom-Json
Check "push created setest-bp.json next to bp.sbc" (Test-Path $scPath)
Check "sidecar: lastPushed.FS has this sha, branch, dirty flag and tested = null" ($sc.lastPushed.FS.sha -eq $sha -and $sc.lastPushed.FS.branch -eq $branch -and $sc.lastPushed.FS.dirty -eq $dirty -and $null -eq $sc.lastPushed.FS.tested -and $sc.lastPushed.FS.pushedAt -match '^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$') ($sc | ConvertTo-Json -Depth 5)
Check "sidecar: family from the name, scripts [FS], version set" ($sc.family -eq 'TEST-FS-SetestSelftest' -and (@($sc.scripts) -join ',') -eq 'FS' -and $sc.version -match '^\d{4}-\d\d-\d\d-[a-z]$')
$bkSc = @(Get-ChildItem "$sb\backup\$name" -Filter 'setest-bp-*.json' -ErrorAction SilentlyContinue)
Check "sidecar: every rewrite backed up the old one (setest-bp-<time>.json)" ($bkSc.Count -ge 1)
$lastBk = Get-ChildItem "$sb\backup\$name" -Directory | Sort-Object Name | Select-Object -Last 1
Check "push backup folder holds the sidecar as it was" (Test-Path "$($lastBk.FullName)\setest-bp.json")
$hb = Hash $sbc
$r = Run $x @('sidecar', 'set', $name, '--add-tag', 'test,dock', '--notes', 'hello there', '--tested', 'FS=true')
$sc = Get-Content $scPath -Raw | ConvertFrom-Json
Check "sidecar set: tags, notes, tested=true saved; bp.sbc untouched" ($r.Code -eq 0 -and (@($sc.tags) -join ',') -eq 'test,dock' -and $sc.notes -eq 'hello there' -and $sc.lastPushed.FS.tested -eq $true -and (Hash $sbc) -eq $hb) $r.Out
$r = Run $x @('sidecar', 'set', $name, '--remove-tag', 'dock', '--tested', 'NOPE=true')
Check "sidecar set --tested for a code never pushed -> exit 1" ($r.Code -eq 1) $r.Out
$r = Run $x @('sidecar', 'show', $name)
Check "sidecar show prints family, tags and the FS push" ($r.Code -eq 0 -and $r.Out -match 'family:\s+TEST-FS-SetestSelftest' -and $r.Out -match "pushed FS\s+$sha" -and $r.Out -match 'tested: true') $r.Out
$r = Run $x @('push', 'FS', '--blueprint', $name)
$sc = Get-Content $scPath -Raw | ConvertFrom-Json
Check "a new push resets tested to null and keeps tags/notes" ($r.Code -eq 0 -and $null -eq $sc.lastPushed.FS.tested -and (@($sc.tags) -join ',') -eq 'test,dock' -and $sc.notes -eq 'hello there')
$r = Run $x @('index')
$scText = [IO.File]::ReadAllText($scPath)
Remove-Item $scPath
$r = Run $x @('sidecar', 'missing')
Check "sidecar missing lists a blueprint whose sidecar disappeared" ($r.Code -eq 0 -and $r.Out -match [regex]::Escape($name)) $r.Out
$r = Run $x @('list', '--name', 'SetestSelftest', '--detail')
Check "list --detail flags the missing sidecar" ($r.Out -match 'SIDECAR MISSING') $r.Out
$r = Run $x @('sidecar', 'restore', $name)
Check "sidecar restore writes back the last content seen (from the index)" ($r.Code -eq 0 -and (Test-Path $scPath) -and ([IO.File]::ReadAllText($scPath)) -ceq $scText -and $r.Out -match 'from index') $r.Out
$r = Run $x @('sidecar', 'missing')
Check "after restore nothing is missing" ($r.Out -match 'No missing sidecars') $r.Out
$r = Run $x @('sidecar', 'restore', $name)
Check "restore over an existing sidecar -> exit 1, file unchanged" ($r.Code -eq 1 -and ([IO.File]::ReadAllText($scPath)) -ceq $scText)
Remove-Item $scPath; $r0 = Run $x @('index'); $r = Run $x @('sidecar', 'forget', $name); $r2 = Run $x @('sidecar', 'restore', $name)
Check "after forget, restore falls back to the newest backup copy" ($r.Code -eq 0 -and $r2.Code -eq 0 -and (Test-Path $scPath) -and $r2.Out -notmatch 'from index') $r2.Out

# 14. families: names and sidecars, canonical, keep newest / delete older with zipped backups, restore, purge
$app5 = "$sb\app5"; New-Item -ItemType Directory $app5, "$sb\bp5" | Out-Null
Copy-Item (Join-Path (Split-Path $x) '*') $app5 -Exclude settings.json, setest.log, bpindex.json
$s5 = [ordered]@{}; foreach ($pr in (Get-Content "$sb\app\settings.json" -Raw | ConvertFrom-Json).PSObject.Properties) { $s5[$pr.Name] = $pr.Value }
$s5.BlueprintsDir = "$sb\bp5"
WriteJson $s5 "$app5\settings.json"
$x5 = "$app5\SEBlueprintOrganizer.exe"
foreach ($n in 'Nau', 'Nau_5', 'Nau_6', 'IFV_4', 'IFV_4_1', 'IFV_4_2', 'Ship', 'Ship - Copy', 'Lone_2') { Copy-Item "$realBp\$Source" "$sb\bp5\$n" -Recurse; Remove-Item "$sb\bp5\$n\bp.sbcB5" -ErrorAction SilentlyContinue }
(Get-Item "$sb\bp5\Nau\bp.sbc").LastWriteTime = [datetime]'2026-01-01 10:00'
(Get-Item "$sb\bp5\Nau_5\bp.sbc").LastWriteTime = [datetime]'2026-02-01 10:00'
(Get-Item "$sb\bp5\Nau_6\bp.sbc").LastWriteTime = [datetime]'2026-03-01 10:00'
$r = Run $x5 @('family', 'list')
Check "family list: Nau, Nau_5, Nau_6 -> family Nau (3)" ($r.Code -eq 0 -and $r.Out -match '(?m)^Nau\s+3\s') $r.Out
Check "family list: IFV_4, IFV_4_1, IFV_4_2 -> family IFV_4 (3); Ship + 'Ship - Copy' -> Ship (2); Lone_2 stays itself" ($r.Out -match '(?m)^IFV_4\s+3\s' -and $r.Out -match '(?m)^Ship\s+2\s' -and $r.Out -match '(?m)^Lone_2\s+1\s') $r.Out
$r = Run $x5 @('family', 'list', '--multi')
Check "family list --multi hides single-version families" ($r.Out -notmatch '(?m)^Lone_2\s' -and $r.Out -match '(?m)^Nau\s') $r.Out
$r = Run $x5 @('family', 'canonical', 'Nau_5'); $r2 = Run $x5 @('family', 'canonical', 'Nau_6')
$c5 = Get-Content "$sb\bp5\Nau_5\setest-bp.json" -Raw | ConvertFrom-Json; $c6 = Get-Content "$sb\bp5\Nau_6\setest-bp.json" -Raw | ConvertFrom-Json
Check "family canonical: Nau_6 is canonical, Nau_5 lost the star; both sidecars say family Nau" ($r.Code -eq 0 -and $r2.Code -eq 0 -and $c6.canonical -and -not $c5.canonical -and $c5.family -eq 'Nau' -and $c6.family -eq 'Nau') ($r.Out + $r2.Out)
$r = Run $x5 @('copy', 'Nau_5', '--code', 'FS', '--setup', 'NauCopy')
$cc = Get-Content "$sb\bp5\TEST-FS-NauCopy\setest-bp.json" -Raw | ConvertFrom-Json
Check "a test copy joins the source's family and names its source" ($r.Code -eq 0 -and $cc.family -eq 'Nau' -and $cc.source -eq 'Nau_5') $r.Out
$hNau = Hash "$sb\bp5\Nau\bp.sbc"; $sizeNau = (Get-Item "$sb\bp5\Nau\bp.sbc").Length
$r = Run $x5 @('family', 'keep-newest', 'Nau')
Check "keep-newest without --yes -> exit 2, prints the plan, deletes nothing" ($r.Code -eq 2 -and $r.Out -match '(?m)^\s+delete\s+Nau\s' -and (Test-Path "$sb\bp5\Nau\bp.sbc")) $r.Out
Check "plan keeps the canonical one and the source of a test copy" ($r.Out -match 'keep\s+Nau_6' -and $r.Out -match 'Nau_5 is kept: source of TEST-FS-NauCopy' -and $r.Out -match 'backup zip about') $r.Out
$r = Run $x5 @('family', 'keep-newest', 'Nau', '--yes')
$cat = Get-Content "$sb\backup\_deleted\deleted.json" -Raw | ConvertFrom-Json
$rec = @($cat.deleted) | Where-Object { $_.name -eq 'Nau' } | Select-Object -Last 1
Check "keep-newest --yes deletes only Nau" ($r.Code -eq 0 -and -not (Test-Path "$sb\bp5\Nau") -and (Test-Path "$sb\bp5\Nau_5") -and (Test-Path "$sb\bp5\Nau_6") -and (Test-Path "$sb\bp5\TEST-FS-NauCopy")) $r.Out
Check "deleted folder was zipped to BackupDir\_deleted and catalogued" ($null -ne $rec -and (Test-Path $rec.zip) -and $rec.zip -like "$sb\backup\_deleted\Nau-*.zip")
$days = ([datetime]::Parse($rec.expiresAt).ToUniversalTime() - [datetime]::Parse($rec.deletedAt).ToUniversalTime()).TotalDays
Check "backup kept 30 days by default" ([math]::Round($days) -eq 30) "$days"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::OpenRead($rec.zip); $ze = $z.Entries | Where-Object { $_.FullName -eq 'bp.sbc' }; $zlen = $ze.Length; $z.Dispose()
Check "zip holds bp.sbc at full size" ($zlen -eq $sizeNau)
$r = Run $x5 @('deleted', 'list')
Check "deleted list shows Nau and its expiry" ($r.Code -eq 0 -and $r.Out -match '(?m)^Nau\s+deleted' -and $r.Out -match 'expires') $r.Out
$r = Run $x5 @('deleted', 'restore', 'Nau')
$cat = Get-Content "$sb\backup\_deleted\deleted.json" -Raw | ConvertFrom-Json
Check "deleted restore brings Nau back byte for byte and drops the zip" ($r.Code -eq 0 -and (Hash "$sb\bp5\Nau\bp.sbc") -eq $hNau -and -not (Test-Path $rec.zip) -and -not (@($cat.deleted) | Where-Object { $_.name -eq 'Nau' })) $r.Out
$r = Run $x5 @('deleted', 'restore', 'Nau')
Check "restore of a name with no backup -> exit 1" ($r.Code -eq 1)
(Get-Item "$sb\bp5\Nau\bp.sbc").LastWriteTime = [datetime]'2026-01-01 10:00'
$r = Run $x5 @('family', 'delete-older', 'Nau', '--before', '2026-01-15', '--yes')
Check "delete-older --before deletes only versions older than the date" ($r.Code -eq 0 -and -not (Test-Path "$sb\bp5\Nau") -and (Test-Path "$sb\bp5\Nau_5")) $r.Out
$catPath = "$sb\backup\_deleted\deleted.json"; $cat = Get-Content $catPath -Raw | ConvertFrom-Json
$rec = @($cat.deleted) | Where-Object { $_.name -eq 'Nau' } | Select-Object -Last 1
foreach ($d0 in @($cat.deleted)) { $d0.expiresAt = '2000-01-01T00:00:00Z' }
($cat | ConvertTo-Json -Depth 5) | Set-Content $catPath -Encoding UTF8
$r = Run $x5 @('deleted', 'purge')
Check "deleted purge without --yes -> exit 2, lists the expired zip, keeps it" ($r.Code -eq 2 -and $r.Out -match 'expired Nau' -and (Test-Path $rec.zip)) $r.Out
$r = Run $x5 @('deleted', 'purge', '--yes')
Check "deleted purge --yes removes expired zips and their records" ($r.Code -eq 0 -and -not (Test-Path $rec.zip) -and -not ((Get-Content $catPath -Raw) -match '"Nau"')) $r.Out
$r = Run $x5 @('family', 'tag', 'Nau', '--add-tag', 'ship')
$r2 = Run $x5 @('list', '--tag', 'ship')
Check "family tag adds a tag to every version; list --tag finds them" ($r.Code -eq 0 -and $r.Out -match '3 sidecar' -and $r2.Out -match '(?m)^3 of ') ($r.Out + $r2.Out)
$r = Run $x5 @('family', 'keep', 'Nau', '--keep', 'TEST-FS-NauCopy')
Check "family keep never plans to delete the canonical one or a copy's source" ($r.Code -eq 0 -and $r.Out -match 'Nau_6 is kept: canonical' -and $r.Out -match 'Nau_5 is kept: source' -and $r.Out -match 'nothing to delete') $r.Out
$r = Run $x5 @('family', 'show', 'Nau')
Check "family show marks the canonical version with a star" ($r.Code -eq 0 -and $r.Out -match '★ Nau_6') $r.Out

# 15. recipes: check-setup (read-only) and apply-setup (PB tags, owned Custom Data sections, sidecar; never blocks)
$grid0 = '(Millitary) Drive Controller Module Krab Driveyards'
$recipeFs = @'
{
  "code": "FS",
  "setups": {
    "Rcp": {
      "description": "selftest recipe",
      "grids": [ { "name": "GRIDNAME" } ],
      "blocks": [
        { "type": "PB", "tag": "[FS]" },
        { "type": "Battery", "count": 2 },
        { "type": "Timer" },
        { "type": "LCD" },
        { "type": "Connector", "name": "Nope Connector", "note": "build it in game" },
        { "type": "Cockpit", "required": false }
      ],
      "groups": [ { "name": "No Such Group", "required": false } ],
      "pbTags": [ { "pbName": "PB Drive Controller KD" } ],
      "customData": [
        { "section": "Params", "text": "Max Speed=100\nMin=1" },
        { "section": "FS_home", "text": "" },
        { "section": "Toggles", "blockName": "PB Subsec Timer KD", "text": "Flight Systems=True" }
      ],
      "absentSections": [ { "section": "GPS Library", "required": false } ],
      "sidecar": { "family": "RecipeFam", "tags": [ "recipe" ] }
    },
    "Bad": { "customData": [ { "section": "Combat Aim", "text": "x=1" } ] },
    "Duo": { "pbTags": [ { } ], "customData": [ { "section": "Params", "text": "Duo=1" } ] },
    "Proj": { "blocks": [ { "type": "PB", "count": 2, "inProjection": true } ], "pbTags": [ { } ], "customData": [ { "section": "Params", "text": "Proj=1" } ] },
    "ProjLive": { "blocks": [ { "type": "PB", "count": 2 } ] }
  }
}
'@
Set-Content "$sb\proj\FS\recipe.json" $recipeFs.Replace('GRIDNAME', $grid0) -Encoding UTF8
Set-Content "$sb\proj\CS\recipe.json" '{ "code": "CS", "setups": { "Duo": { "pbTags": [ { } ], "customData": [ { "section": "Combat Aim", "text": "Gain=1" } ] } } }' -Encoding UTF8
$tr0 = "[Params]`nMax Speed=50`n`n[Other Script]`nKey=Val`n"
$fr = MakeCd 'TEST-FS-Rcp' $tr0 ''
Copy-Item $fr "$fr`B5"
$hr = Hash $fr
$r = Run $x @('check-setup', 'TEST-FS-Rcp')
Check "check-setup -> exit 2 (a required block is missing), file untouched" ($r.Code -eq 2 -and (Hash $fr) -eq $hr) $r.Out
Check "check-setup finds the grid, PB tag plan, 2 batteries, timer, LCD" ($r.Out -match 'OK\s+\[FS\] Grid' -and $r.Out -match 'WRITE\s+\[FS\] PB tagged \[FS\] — will tag PB Drive Controller KD' -and $r.Out -match 'OK\s+\[FS\] 2 × Battery' -and $r.Out -match 'OK\s+\[FS\] Timer' -and $r.Out -match 'OK\s+\[FS\] LCD') $r.Out
Check "check-setup reports the missing connector (required) and cockpit/group (optional)" ($r.Out -match 'MISSING\s+\[FS\] Connector “Nope Connector”' -and $r.Out -match 'optional\s+\[FS\] Cockpit' -and $r.Out -match 'optional\s+\[FS\] Group No Such Group') $r.Out
Check "check-setup plans the Custom Data writes (add keys / add section) and the sidecar" ($r.Out -match '\[Params\] in PB Drive Controller KD.*add keys Min' -and $r.Out -match '\[FS_home\] in PB Drive Controller KD.*add section' -and $r.Out -match '\[Toggles\] in PB Subsec Timer KD.*add section' -and $r.Out -match 'family RecipeFam') $r.Out
$r = Run $x @('check-setup', 'TEST-FS-Rcp', '--setup', 'Bad')
Check "a recipe may not write a section the script does not own" ($r.Out -match 'does not own Custom Data section \[Combat Aim\]' -and (Hash $fr) -eq $hr) $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-Rcp', '--dry-run')
Check "apply-setup --dry-run writes nothing" ($r.Code -eq 2 -and (Hash $fr) -eq $hr -and -not (Test-Path "$sb\bp\TEST-FS-Rcp\setest-bp.json")) $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-Rcp')
$pr = Pbs $fr; $cr = CdValues $fr
Check "apply-setup -> exit 2 (connector still missing), wrote tag + Custom Data + sidecar" ($r.Code -eq 2 -and $r.Out -match 'Wrote:' -and $r.Out -match 'Backup:') $r.Out
Check "apply: PB #0 tagged [FS] by the recipe's pbName" ($pr[0].CustomName -eq 'PB Drive Controller KD [FS]') $pr[0].CustomName
Check "apply: existing [Params] key kept, missing key added, [FS_home] added, other script's section byte for byte" ($cr[0] -ceq "[Params]`nMax Speed=50`nMin=1`n`n[Other Script]`nKey=Val`n`n[FS_home]`n") "got: $($cr[0])"
Check "apply: PB with no Custom Data storage got one ([Toggles] written)" ($cr[2] -ceq "[Toggles]`nFlight Systems=True`n") "got: $($cr[2])"
Check "apply: the new storage is the game's ModStorage component with the Custom Data key" ($pr[2].SelectSingleNode("ComponentContainer/Components/ComponentData[TypeId='MyModStorageComponent']/Component/Storage/dictionary/item[Key='$CdKey']/Value") -ne $null)
Check "apply: PB #1 untouched" ($cr[1] -ceq '' -and $pr[1].CustomName -eq 'Other PB')
$scR = Get-Content "$sb\bp\TEST-FS-Rcp\setest-bp.json" -Raw | ConvertFrom-Json
Check "apply: sidecar has family RecipeFam, tag recipe, scripts FS" ($scR.family -eq 'RecipeFam' -and (@($scR.tags) -join ',') -eq 'recipe' -and (@($scR.scripts) -join ',') -eq 'FS')
Check "apply: backup made, bp.sbcB5 deleted" ((Test-Path "$sb\backup\TEST-FS-Rcp") -and -not (Test-Path "$fr`B5"))
$r = Run $x @('roundtrip', '--blueprint', 'TEST-FS-Rcp')
Check "apply: blueprint re-saves byte-identical (well-formed XML)" ($r.Code -eq 0 -and $r.Out -match 'identical') $r.Out
$h2 = Hash $fr
$r = Run $x @('apply-setup', 'TEST-FS-Rcp')
Check "apply again: nothing to write, file unchanged" ($r.Out -match 'Nothing to write' -and (Hash $fr) -eq $h2) $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-Rcp', '--replace-customdata')
Check "apply --replace-customdata swaps the whole [Params] section only" ((CdValues $fr)[0] -ceq "[Params]`nMax Speed=100`nMin=1`n`n[Other Script]`nKey=Val`n`n[FS_home]`n") "got: $((CdValues $fr)[0])"
# a PB with no ComponentContainer at all
$fn = MakeCd 'TEST-FS-RcpNoCc' $tr0 ''
$nd = NsDoc $fn; $dn = $nd[0]; $nsn = $nd[1]
$pbn = @($dn.SelectNodes("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $nsn))[2]
$ccn = $pbn.SelectSingleNode('ComponentContainer'); $pv = $ccn.PreviousSibling; if ($pv -and $pv.NodeType -eq 'Whitespace') { $pbn.RemoveChild($pv) | Out-Null }; $pbn.RemoveChild($ccn) | Out-Null
SaveNoNl $dn $fn
$r = Run $x @('apply-setup', 'TEST-FS-RcpNoCc', '--setup', 'Rcp')
$pn = (Pbs $fn)[2]
Check "apply into a PB without ComponentContainer creates it before CustomName" ((CdValues $fn)[2] -ceq "[Toggles]`nFlight Systems=True`n" -and $pn.SelectSingleNode('ComponentContainer/following-sibling::*[1]').Name -eq 'CustomName') $r.Out
$r = Run $x @('roundtrip', '--blueprint', 'TEST-FS-RcpNoCc')
Check "created ComponentContainer re-saves byte-identical" ($r.Code -eq 0 -and $r.Out -match 'identical') $r.Out
$raw = [IO.File]::ReadAllText($fn)
$ix = $raw.IndexOf('<ComponentContainer>', $raw.IndexOf('PB Subsec Timer KD') - 3000)
$lineStart = $raw.LastIndexOf("`n", $ix) + 1; $indentCc = $raw.Substring($lineStart, $ix - $lineStart)
$ixCn = $raw.IndexOf('<CustomName>PB Subsec Timer KD'); $lsCn = $raw.LastIndexOf("`n", $ixCn) + 1; $indentCn = $raw.Substring($lsCn, $ixCn - $lsCn)
Check "created ComponentContainer is indented like its sibling elements" ($indentCc -eq $indentCn -and $indentCc.Trim().Length -eq 0) "'$indentCc' vs '$indentCn'"
# --tag picks a PB when the recipe does not say which
$ft = MakeCd 'TEST-FS-RcpPick' $tr0 ''
$nd = NsDoc $ft; $dt = $nd[0]; $nst = $nd[1]
@($dt.SelectNodes("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $nst))[0].SelectSingleNode('CustomName').InnerText = 'Renamed PB'
SaveNoNl $dt $ft
$r = Run $x @('check-setup', 'TEST-FS-RcpPick', '--setup', 'Rcp')
Check "no PB matches pbName -> check-setup says to choose one with --tag" ($r.Out -match 'no PB carries \[FS\]; choose one \(--tag FS=#N') $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-RcpPick', '--setup', 'Rcp', '--tag', 'FS=#1')
Check "apply-setup --tag FS=#1 tags that PB and writes FS Custom Data into it" ((Pbs $ft)[1].CustomName -eq 'Other PB [FS]' -and (CdValues $ft)[1] -match '\[Params\]' -and (CdValues $ft)[0] -ceq $tr0) $r.Out
# group recipe: the members' setups with the same name are combined
$hd = Hash $fd
$r = Run $x @('check-setup', 'TEST-FSC-Duo')
Check "group check-setup combines FS and CS recipe.json (setup from the name)" ($r.Code -eq 0 -and $r.Out -match 'group FSC' -and $r.Out -match 'proj\\FS\\recipe.json' -and $r.Out -match 'proj\\CS\\recipe.json' -and (Hash $fd) -eq $hd) $r.Out
$r = Run $x @('apply-setup', 'TEST-FSC-Duo')
$cd2 = CdValues $fd
Check "group apply: FS section into the [FS] PB, CS key already there left as is" ($r.Code -eq 0 -and $cd2[0] -ceq ($t1 + "`n[Params]`nDuo=1`n") -and $cd2[1] -ceq $t2) "got: $($cd2[0])"
$r = Run $x @('list', '--family', 'RecipeFam')
Check "list --family finds the blueprints by their sidecar family (the three Rcp setups applied it)" ($r.Out -match 'TEST-FS-Rcp\s' -and $r.Out -match 'TEST-FS-RcpPick' -and $r.Out -match '(?m)^3 of ') $r.Out

# 16. watcher + group: a member's deploy also goes into the group's blueprints (only PBs tagged for it)
$wlog2 = "$sb\watch2.out"
$w = Start-Process $x -ArgumentList 'watch' -PassThru -WindowStyle Hidden -RedirectStandardOutput $wlog2 -RedirectStandardError "$sb\watch2.err"
Start-Sleep -Seconds 2
$csMark = "// watcher group test $(Get-Date -Format o)"
[IO.File]::WriteAllText("$sb\scripts\Combat Systems\script.cs", "// fake CS script`r`nvoid Main(){}`r`n$csMark")
$deadline = (Get-Date).AddSeconds(20); $ok = $false
while ((Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500; try { if ((Norm (Pbs $fd)[1].Program).Contains($csMark)) { $ok = $true; break } } catch { } }
Start-Sleep -Seconds 2
Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
$pd = Pbs $fd
Check "watcher pushed the CS deploy into TEST-FSC-Duo's [CS] PB" $ok
Check "watcher left the [FS] PB of the group blueprint alone" (-not (Norm $pd[0].Program).Contains($csMark))
$wout2 = "" + (Get-Content "$sb\watch2.err" -Raw -ErrorAction SilentlyContinue) + (Get-Content $wlog2 -Raw -ErrorAction SilentlyContinue)
Check "watcher startup names the group" ($wout2 -match 'groups FSC') $wout2

# 17. projectors: PBs stored inside a projector's projection (a printed missile) are found, listed with their location,
#     pushed with the live PB, cleaned, set up, and nested projections work; the rest of the file stays as it was
if (Test-Path "$realBp\$ProjSource\bp.sbc") {
  function StripPbs($file) {
    $d = New-Object Xml.XmlDocument; $d.PreserveWhitespace = $true; $d.Load($file)
    $n2 = New-Object Xml.XmlNamespaceManager $d.NameTable; $n2.AddNamespace('xsi', $XSI)
    foreach ($p in @($d.SelectNodes("//*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $n2))) { $p.RemoveAll() }
    $d.OuterXml
  }
  $pdir = "$sb\bp\TEST-FS-Proj"; Copy-Item "$realBp\$ProjSource" $pdir -Recurse
  $pf = "$pdir\bp.sbc"
  if (IsGzip $pf) { Write-Host "SKIP  projector tests: $ProjSource is gzip" -ForegroundColor Yellow } else {
  $pcd = "[Params]`nMax Speed=1`n`n[Keep Me]`nA=1`n"
  $pr = NsDoc $pf; $pdoc = $pr[0]; $pns = $pr[1]
  $ppbs = @($pdoc.SelectNodes("//*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $pns))
  foreach ($p in $ppbs) { $v = $p.SelectSingleNode(".//item[Key='$CdKey']/Value"); if ($v) { $v.InnerText = $pcd } }
  $projName = $pdoc.SelectSingleNode("//*[@xsi:type='MyObjectBuilder_Projector'][ProjectedGrids//*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']]", $pns).CustomName
  SaveNoNl $pdoc $pf
  $pBefore = StripPbs $pf
  $inProj = @($ppbs | Where-Object { $_.SelectSingleNode('ancestor::ProjectedGrids') -ne $null }).Count
  Check "projector test blueprint: one PB live and one inside the projection" ($ppbs.Count -eq 2 -and $inProj -eq 1) "pbs=$($ppbs.Count) projected=$inProj"
  $r = Run $x @('list', '--blueprint', 'TEST-FS-Proj')
  Check "list shows the projected PB with its location (Projector > grid)" ($r.Code -eq 0 -and $r.Out -match '2 programmable block' -and $r.Out -match [regex]::Escape("in: Projector `"$projName`" > grid ") -and $r.Out -match '(?m)#1 .* grid: ') $r.Out
  $r = Run $x @('list', '--name', 'TEST-FS-Proj', '--detail')
  Check "index lists the projected PB with its location" ($r.Out -match [regex]::Escape("[in Projector `"$projName`" > grid ")) $r.Out
  $live = [array]::IndexOf(@((Pbs $pf) | ForEach-Object { $_.SelectSingleNode('ancestor::ProjectedGrids') -eq $null }), $true)
  $r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-Proj', '--pick', "#$live", '--clear-customdata')
  $pp = Pbs $pf; $pcv = CdValues $pf
  Check "push to the live PB -> exit 0 and the result names the projected copy" ($r.Code -eq 0 -and $r.Out -match [regex]::Escape("in Projector `"$projName`"")) $r.Out
  Check "live PB and its projected copy both run the FS script" (@($pp | Where-Object { (Norm $_.Program).StartsWith('// FS') }).Count -eq 2)
  Check "live PB and its projected copy are both tagged [FS]" (@($pp | Where-Object { $_.CustomName -like '*[FS]*' }).Count -eq 2)
  Check "--clear-customdata removed [Params] from the projected copy too, other sections kept exactly" ($pcv[0] -ceq "[Keep Me]`nA=1`n" -and $pcv[1] -ceq "[Keep Me]`nA=1`n") "got: $($pcv -join ' | ')"
  Check "everything outside the PBs is unchanged after the push" ((StripPbs $pf) -ceq $pBefore)
  Check "the projector block's own Custom Data is not confused with the PB inside its projection" ($r.Out -notmatch [regex]::Escape("'$projName': removed")) $r.Out
  $h0 = Hash $pf
  $r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-Proj')
  Check "second push (1 live + 1 projected tagged) needs no choice -> exit 0, both updated" ($r.Code -eq 0 -and $r.Out -notmatch 'choose' -and @((Pbs $pf) | Where-Object { (Norm $_.Program).StartsWith('// FS') }).Count -eq 2) $r.Out
  $r = Run $x @('check-setup', 'TEST-FS-Proj', '--setup', 'ProjLive')
  Check "check-setup counts only built blocks by default (projected PB not counted) -> exit 2" ($r.Code -eq 2 -and $r.Out -match 'only 1 of 2') $r.Out
  $r = Run $x @('apply-setup', 'TEST-FS-Proj', '--setup', 'Proj')
  $pcv = CdValues $pf
  Check "apply-setup (inProjection block count ok) writes [Params] into the live PB and the projected copy" ($r.Code -eq 0 -and $pcv[0] -match '\[Params\]\nProj=1' -and $pcv[1] -match '\[Params\]\nProj=1') ($r.Out + ($pcv -join ' | '))
  Check "everything outside the PBs is still unchanged after apply-setup" ((StripPbs $pf) -ceq $pBefore)

  # nested: a projector inside the projected grid that projects the same grid again
  $ndir = "$sb\bp\TEST-FS-ProjNest"; Copy-Item "$realBp\$ProjSource" $ndir -Recurse
  $nf = "$ndir\bp.sbc"; $nr = NsDoc $nf; $ndoc = $nr[0]; $nns = $nr[1]
  $pj = $ndoc.SelectSingleNode("//*[@xsi:type='MyObjectBuilder_Projector'][ProjectedGrids//*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']]", $nns)
  $inner = $pj.SelectSingleNode('ProjectedGrids/*/CubeBlocks')
  $clone = $pj.CloneNode($true); $clone.SelectSingleNode('CustomName').InnerText = 'Inner Printer'
  $inner.AppendChild($clone) | Out-Null
  SaveNoNl $ndoc $nf
  $nBefore = StripPbs $nf
  $r = Run $x @('list', '--blueprint', 'TEST-FS-ProjNest')
  Check "nested projection: 3 PBs, the deepest listed as Projector > grid > Projector > grid" ($r.Code -eq 0 -and $r.Out -match '3 programmable block' -and $r.Out -match [regex]::Escape("Projector `"$projName`" > grid ") -and $r.Out -match [regex]::Escape(' > Projector "Inner Printer" > grid ')) $r.Out
  $nlive = [array]::IndexOf(@((Pbs $nf) | ForEach-Object { $_.SelectSingleNode('ancestor::ProjectedGrids') -eq $null }), $true)
  $r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-ProjNest', '--pick', "#$nlive")
  Check "nested projection: push to the live PB updates all 3 copies" ($r.Code -eq 0 -and @((Pbs $nf) | Where-Object { (Norm $_.Program).StartsWith('// FS') }).Count -eq 3) $r.Out
  Check "nested projection: everything outside the PBs unchanged" ((StripPbs $nf) -ceq $nBefore)
  }
} else { Write-Host "SKIP  projector tests: $ProjSource not found" -ForegroundColor Yellow }

# 18. recipe tag locations (tagIn: name | customData | either | both): check says which place is missing, apply writes only that place
#     (name appended / Custom Data line appended, nothing else touched), idempotent, never creates blocks, works inside projections
function BlkNodes($sbc, $type) { $nd = NsDoc $sbc; ,@($nd[0].SelectNodes("//*[@xsi:type='MyObjectBuilder_$type']", $nd[1])) }
function BlkCd($n) { $v = $n.SelectSingleNode(".//item[Key='$CdKey']/Value"); if ($v) { [string]$v.InnerText } else { $null } }
function SetBlkCd($n, [string]$text) {
  $v = $n.SelectSingleNode(".//item[Key='$CdKey']/Value")
  if (-not $v) {
    $frag = "<ComponentData><TypeId>MyModStorageComponent</TypeId><Component xsi:type=`"MyObjectBuilder_ModStorageComponent`"><Storage><dictionary><item><Key>$CdKey</Key><Value></Value></item></dictionary></Storage></Component></ComponentData>"
    $comps = $n.SelectSingleNode('ComponentContainer/Components')
    if ($comps) { $comps.InnerXml = $comps.InnerXml + $frag } else { $n.InnerXml = $n.InnerXml + "<ComponentContainer><Components>$frag</Components></ComponentContainer>" }
    $v = $n.SelectSingleNode(".//item[Key='$CdKey']/Value")
  }
  $v.InnerText = $text
}
function TgCopy($name, [scriptblock]$edit) {   # MakeCd copy (3 PBs, 2 timers, 2 batteries, 1 LCD), then optional edits through the XML
  $f = MakeCd $name "[Params]`nA=1`n" ''
  if ($edit) { $nd = NsDoc $f; & $edit $nd[0] $nd[1]; SaveNoNl $nd[0] $f }
  $f
}
$tgJson = '{ "code": "FS", "setups": {
  "TgCd":     { "blocks": [ { "type": "Timer", "name": "TB Pulsar Clock KD Adv", "tag": "[T1]", "tagIn": "customData" } ] },
  "TgName":   { "blocks": [ { "type": "Timer", "name": "TB Subsec Program Pulse", "tag": "[T2]", "tagIn": "name" } ] },
  "TgDef":    { "blocks": [ { "type": "Timer", "name": "TB Subsec Program Pulse", "tag": "[T2d]" } ] },
  "TgBoth":   { "blocks": [ { "type": "LCD", "name": "LCD Panel Instructions", "tag": "[T3]", "tagIn": "both" } ] },
  "TgEither": { "blocks": [
      { "type": "PB", "name": "Other PB", "tag": "[T5]", "tagIn": "either" },
      { "type": "PB", "name": "PB Subsec Timer KD", "tag": "[T6]", "tagIn": "either", "tagPrefer": "customData" },
      { "type": "Timer", "name": "TB Subsec Program Pulse", "tag": "[T7]", "tagIn": "either" },
      { "type": "Battery", "count": 2, "tag": "[T4]", "tagIn": "either" } ] },
  "TgNoName": { "blocks": [ { "type": "Battery", "count": 2, "tag": "[T4n]", "tagIn": "name" } ] },
  "TgLine":   { "blocks": [
      { "type": "Timer", "name": "TB Subsec Program Pulse", "tag": "[T8]", "tagIn": "customData" },
      { "type": "Timer", "name": "TB Pulsar Clock KD Adv", "tag": "[T9]", "tagIn": "customData", "cdMatch": "contains" },
      { "type": "LCD", "tag": "[T10]", "tagIn": "customData" } ] },
  "TgAmb":    { "blocks": [ { "type": "Timer", "tag": "[T11]", "tagIn": "customData" } ] },
  "TgOpt":    { "blocks": [ { "type": "Timer", "name": "TB Pulsar Clock KD Adv", "tag": "[T12]", "tagIn": "customData", "required": false } ] },
  "TgBad":    { "blocks": [ { "type": "Timer", "tag": "[T13]", "tagIn": "sideways" } ] },
  "TgProj":   { "blocks": [
      { "type": "Remote", "count": 2, "tag": "[T20]", "tagIn": "customData", "inProjection": true },
      { "type": "ShipConnector", "name": "Small Connector - Missile Bay", "count": 2, "tag": "[T21]", "tagIn": "name", "inProjection": true } ] },
  "TgProjLive": { "blocks": [ { "type": "Remote", "tag": "[T22]", "tagIn": "customData" } ] }
} }'
Set-Content "$sb\proj\FS\recipe.json" $tgJson -Encoding UTF8

# customData only: the tag is a line in the Custom Data of a block that has none yet
$f = TgCopy 'TEST-FS-TgCd'; $h = Hash $f
$r = Run $x @('check-setup', 'TEST-FS-TgCd')
Check "tagIn customData: check-setup reports the missing Custom Data line and plans the write" ($r.Code -eq 0 -and $r.Out -match 'WRITE\s+\[FS\] Timer “TB Pulsar Clock KD Adv” tagged \[T1\] \(in Custom Data\)' -and $r.Out -match 'line in Custom Data: no' -and $r.Out -match 'tag \[T1\] into the Custom Data line of TB Pulsar Clock KD Adv' -and (Hash $f) -eq $h) $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-TgCd')
$tm = BlkNodes $f 'TimerBlock'
Check "tagIn customData: apply wrote the tag line into the timer's new Custom Data, name untouched, other timer untouched" ($r.Code -eq 0 -and (BlkCd $tm[1]) -ceq '[T1]' -and $tm[1].CustomName -eq 'TB Pulsar Clock KD Adv' -and (BlkCd $tm[0]) -eq $null) "$($r.Out) cd=$(BlkCd $tm[1])"
$r2 = Run $x @('roundtrip', '--blueprint', 'TEST-FS-TgCd')
Check "tagIn customData: the file still re-saves byte-identical" ($r2.Code -eq 0 -and $r2.Out -match 'identical') $r2.Out
$h = Hash $f
$r = Run $x @('apply-setup', 'TEST-FS-TgCd')
Check "tagIn customData: second apply is idempotent (nothing to write, file unchanged), check says OK" ($r.Out -match 'Nothing to write' -and (Hash $f) -eq $h -and (Run $x @('check-setup', 'TEST-FS-TgCd')).Out -match 'OK\s+\[FS\] Timer “TB Pulsar Clock KD Adv” tagged \[T1\]') $r.Out

# name only (explicit) appends to the name; without tagIn nothing is ever written to a block
$f = TgCopy 'TEST-FS-TgName'
$r = Run $x @('apply-setup', 'TEST-FS-TgName')
$tm = BlkNodes $f 'TimerBlock'
Check "tagIn name: apply appended the tag to the name only, no Custom Data created" ($r.Code -eq 0 -and $tm[0].CustomName -ceq 'TB Subsec Program Pulse [T2]' -and (BlkCd $tm[0]) -eq $null -and $tm[1].CustomName -eq 'TB Pulsar Clock KD Adv') $r.Out
$h = Hash $f; $r = Run $x @('apply-setup', 'TEST-FS-TgName')
Check "tagIn name: second apply leaves the name alone (no double tag)" ($r.Out -match 'Nothing to write' -and (Hash $f) -eq $h)
$f = TgCopy 'TEST-FS-TgDef'; $h = Hash $f
$r = Run $x @('check-setup', 'TEST-FS-TgDef')
Check "no tagIn = name only: a missing name tag is MISSING (exit 2), as before" ($r.Code -eq 2 -and $r.Out -match 'MISSING\s+\[FS\] Timer “TB Subsec Program Pulse” tagged \[T2d\]') $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-TgDef')
Check "no tagIn: apply does not touch any block (bp.sbc byte for byte)" ((Hash $f) -eq $h) $r.Out

# both: the report says which place is missing, apply writes only that place, existing Custom Data (CRLF, no trailing newline) kept
$f = TgCopy 'TEST-FS-TgBoth' { param($d, $n) $l = $d.SelectSingleNode("//*[@xsi:type='MyObjectBuilder_TextPanel']", $n); $l.SelectSingleNode('CustomName').InnerText = 'LCD Panel Instructions [T3]'; SetBlkCd $l "Line A`r`nLine B" }
$r = Run $x @('check-setup', 'TEST-FS-TgBoth')
Check "tagIn both: name has the tag, Custom Data does not -> report names exactly the missing place" ($r.Out -match 'tagged \[T3\] \(in name and Custom Data\)' -and $r.Out -match 'tag in name: yes; line in Custom Data: no' -and $r.Out -match 'tag \[T3\] into the Custom Data line of LCD Panel Instructions \[T3\]') $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-TgBoth')
$raw = [IO.File]::ReadAllText($f); $lc = (BlkNodes $f 'TextPanel')[0]
Check "tagIn both: apply appended the line, kept the CRLF text byte for byte, name not touched again" ($r.Code -eq 0 -and $raw.Contains("<Value>Line A`r`nLine B`n[T3]</Value>") -and $lc.CustomName -ceq 'LCD Panel Instructions [T3]') "$($r.Out)"
$f2 = TgCopy 'TEST-FS-TgBoth2' { param($d, $n) $l = $d.SelectSingleNode("//*[@xsi:type='MyObjectBuilder_TextPanel']", $n); SetBlkCd $l "Keep=1`n" }
$r = Run $x @('check-setup', 'TEST-FS-TgBoth2', '--setup', 'TgBoth')
Check "tagIn both, neither place has it: report says both are missing" ($r.Out -match 'tag in name: no; line in Custom Data: no' -and $r.Out -match 'name \+ Custom Data line') $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-TgBoth2', '--setup', 'TgBoth'); $lc = (BlkNodes $f2 'TextPanel')[0]
Check "tagIn both: apply wrote both (name appended, Custom Data line after the existing text)" ($r.Code -eq 0 -and $lc.CustomName -ceq 'LCD Panel Instructions [T3]' -and (BlkCd $lc) -ceq "Keep=1`n[T3]") "$($r.Out) cd=$(BlkCd $lc)"
$h = Hash $f2; $r = Run $x @('apply-setup', 'TEST-FS-TgBoth2', '--setup', 'TgBoth')
Check "tagIn both: second apply idempotent" ($r.Out -match 'Nothing to write' -and (Hash $f2) -eq $h)

# either: one place is enough; the write goes to the preferred place (default: the name), falls back when that place cannot take it
$f = TgCopy 'TEST-FS-TgEither' { param($d, $n) $t = @($d.SelectNodes("//*[@xsi:type='MyObjectBuilder_TimerBlock']", $n))[0]; SetBlkCd $t "x`n[T7]`ny" }
$r = Run $x @('check-setup', 'TEST-FS-TgEither')
Check "tagIn either: a tag already in the Custom Data passes (no write planned for it)" ($r.Code -eq 0 -and $r.Out -match 'OK\s+\[FS\] Timer “TB Subsec Program Pulse” tagged \[T7\] \(in name or Custom Data\)' -and $r.Out -notmatch 'tag \[T7\]') $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-TgEither')
$pb = Pbs $f; $cdp = CdValues $f; $tm = BlkNodes $f 'TimerBlock'; $bt = BlkNodes $f 'BatteryBlock'
Check "tagIn either: default preference is the name (Other PB renamed, its Custom Data untouched)" ($r.Code -eq 0 -and $pb[1].CustomName -ceq 'Other PB [T5]' -and $cdp[1] -ceq '') $r.Out
Check "tagIn either + tagPrefer customData: the line went into the Custom Data, name untouched" ($cdp[2] -ceq "[T6]`n" -or $cdp[2] -ceq '[T6]') "got '$($cdp[2])' name '$($pb[2].CustomName)'"
Check "tagIn either + tagPrefer customData: PB name unchanged" ($pb[2].CustomName -ceq 'PB Subsec Timer KD')
Check "tagIn either: the timer that already had the line in Custom Data is byte for byte as it was" ((BlkCd $tm[0]) -ceq "x`n[T7]`ny" -and $tm[0].CustomName -ceq 'TB Subsec Program Pulse')
Check "tagIn either: unnamed batteries (no custom name) fall back to the Custom Data line; both written" ((BlkCd $bt[0]) -ceq '[T4]' -and (BlkCd $bt[1]) -ceq '[T4]' -and -not $bt[0].SelectSingleNode('CustomName')) "$(BlkCd $bt[0]) / $(BlkCd $bt[1])"
$r2 = Run $x @('roundtrip', '--blueprint', 'TEST-FS-TgEither')
Check "tagIn either: file re-saves byte-identical after the writes" ($r2.Code -eq 0 -and $r2.Out -match 'identical') $r2.Out
$h = Hash $f; $r = Run $x @('apply-setup', 'TEST-FS-TgEither')
Check "tagIn either: second apply idempotent" ($r.Out -match 'Nothing to write' -and (Hash $f) -eq $h) $r.Out

# a name tag cannot go on a block that has no custom name; blocks are never created
$f = TgCopy 'TEST-FS-TgNoName'; $h = Hash $f
$r = Run $x @('check-setup', 'TEST-FS-TgNoName')
Check "tagIn name on unnamed blocks: MISSING, says why it cannot write (no custom name)" ($r.Code -eq 2 -and $r.Out -match 'MISSING\s+\[FS\] 2 × Battery' -and $r.Out -match 'cannot write: .* has no custom name') $r.Out
$null = Run $x @('apply-setup', 'TEST-FS-TgNoName')
Check "unwritable tag: apply leaves the blueprint byte for byte" ((Hash $f) -eq $h)

# line semantics = FS HasExactLine (whole line, CR dropped, case/space exact); cdMatch contains = string.Contains
$f = TgCopy 'TEST-FS-TgLine' { param($d, $n)
  $t = @($d.SelectNodes("//*[@xsi:type='MyObjectBuilder_TimerBlock']", $n)); SetBlkCd $t[0] 'pre [T8] post'; SetBlkCd $t[1] 'pre [T9] post'
  $l = $d.SelectSingleNode("//*[@xsi:type='MyObjectBuilder_TextPanel']", $n); SetBlkCd $l "[T10]`r`nz" }
$r = Run $x @('check-setup', 'TEST-FS-TgLine')
Check "line match: '[T8]' inside a longer line is NOT the tag line (planned write); cdMatch contains and a CRLF-terminated line pass" ($r.Out -match 'WRITE\s+\[FS\] Timer “TB Subsec Program Pulse” tagged \[T8\]' -and $r.Out -match 'OK\s+\[FS\] Timer “TB Pulsar Clock KD Adv” tagged \[T9\]' -and $r.Out -match 'OK\s+\[FS\] LCD tagged \[T10\]') $r.Out
$r = Run $x @('apply-setup', 'TEST-FS-TgLine'); $tm = BlkNodes $f 'TimerBlock'
Check "line match: apply appended the exact line after the existing text; the passing blocks are unchanged" ((BlkCd $tm[0]) -ceq "pre [T8] post`n[T8]" -and (BlkCd $tm[1]) -ceq 'pre [T9] post') "$(BlkCd $tm[0]) | $(BlkCd $tm[1])"

# ambiguity, optional, bad value
$f = TgCopy 'TEST-FS-TgAmb'; $h = Hash $f
$r = Run $x @('check-setup', 'TEST-FS-TgAmb')
Check "two timers could take the tag: SEBlueprintOrganizer will not guess (MISSING, exit 2), says to narrow the item" ($r.Code -eq 2 -and $r.Out -match 'MISSING\s+\[FS\] Timer tagged \[T11\]' -and $r.Out -match 'will not guess') $r.Out
$null = Run $x @('apply-setup', 'TEST-FS-TgAmb')
Check "ambiguous tag: apply writes nothing to blocks" ((Hash $f) -eq $h)
$f = TgCopy 'TEST-FS-TgOpt'; $h = Hash $f
$r = Run $x @('apply-setup', 'TEST-FS-TgOpt')
Check "optional item with tagIn is reported but never written" ($r.Out -match 'optional\s+\[FS\] Timer “TB Pulsar Clock KD Adv” tagged \[T12\]' -and (Hash $f) -eq $h) $r.Out
$f = TgCopy 'TEST-FS-TgBad'
$r = Run $x @('check-setup', 'TEST-FS-TgBad')
Check "unknown tagIn value is a recipe problem and the item fails" ($r.Code -eq 2 -and $r.Out -match 'recipe problem: FS: tagIn “sideways” is not one of name, customData, either, both') $r.Out

# projections: blocks inside a projector's projection get the tag too; blocks outside it are found by their position, the rest stays as it was
if ((Test-Path "$realBp\$ProjSource\bp.sbc") -and -not (IsGzip "$realBp\$ProjSource\bp.sbc")) {
  function StripTypes($file) {
    $d = New-Object Xml.XmlDocument; $d.PreserveWhitespace = $true; $d.Load($file)
    $n2 = New-Object Xml.XmlNamespaceManager $d.NameTable; $n2.AddNamespace('xsi', $XSI)
    foreach ($p in @($d.SelectNodes("//*[@xsi:type='MyObjectBuilder_RemoteControl' or @xsi:type='MyObjectBuilder_ShipConnector']", $n2))) { $p.RemoveAll() }
    $d.OuterXml
  }
  $pd = "$sb\bp\TEST-FS-TgProj"; Copy-Item "$realBp\$ProjSource" $pd -Recurse; $pf = "$pd\bp.sbc"
  $before = StripTypes $pf; $hp = Hash $pf
  $r = Run $x @('check-setup', 'TEST-FS-TgProj')
  Check "projection: check-setup sees the tag missing on the live block and the one inside the projection (inProjection)" ($r.Code -eq 0 -and $r.Out -match 'WRITE\s+\[FS\] 2 × Remote tagged \[T20\]' -and $r.Out -match 'Projector "' -and $r.Out -match 'WRITE\s+\[FS\] 2 × ShipConnector “Small Connector - Missile Bay” tagged \[T21\]' -and (Hash $pf) -eq $hp) $r.Out
  $r = Run $x @('apply-setup', 'TEST-FS-TgProj')
  $rcs = BlkNodes $pf 'RemoteControl'; $scs = @((BlkNodes $pf 'ShipConnector') | Where-Object { $_.SelectSingleNode('CustomName') -and $_.CustomName -like 'Small Connector - Missile Bay*' })
  $inP = @($rcs | Where-Object { $_.SelectSingleNode('ancestor::ProjectedGrids') -ne $null }).Count
  Check "projection: both Remote Controls (live + inside the projection) got the exact line [T20] as last Custom Data line" ($r.Code -eq 0 -and $rcs.Count -eq 2 -and $inP -eq 1 -and @($rcs | Where-Object { (BlkCd $_) -cmatch '(^|\n)\[T20\]$' }).Count -eq 2) "$($r.Out)"
  Check "projection: both 'Small Connector - Missile Bay' connectors renamed, once each" ($scs.Count -eq 2 -and @($scs | Where-Object { $_.CustomName -ceq 'Small Connector - Missile Bay [T21]' }).Count -eq 2) (($scs | ForEach-Object { $_.CustomName }) -join ' | ')
  Check "projection: apply output says which were inside a projection" ($r.Out -match 'inside a projection')
  Check "projection: everything except those blocks is unchanged" ((StripTypes $pf) -ceq $before)
  $r2 = Run $x @('roundtrip', '--blueprint', 'TEST-FS-TgProj')
  Check "projection: file re-saves byte-identical after the writes" ($r2.Code -eq 0 -and $r2.Out -match 'identical') $r2.Out
  $h = Hash $pf; $r = Run $x @('apply-setup', 'TEST-FS-TgProj')
  Check "projection: second apply idempotent" ($r.Out -match 'Nothing to write' -and (Hash $pf) -eq $h) $r.Out
  $pd2 = "$sb\bp\TEST-FS-TgProjLive"; Copy-Item "$realBp\$ProjSource" $pd2 -Recurse; $pf2 = "$pd2\bp.sbc"
  $r = Run $x @('apply-setup', 'TEST-FS-TgProjLive'); $rc2 = BlkNodes $pf2 'RemoteControl'
  Check "projection: without inProjection only the live block is tagged, the projected copy is left alone" ($r.Code -eq 0 -and @($rc2 | Where-Object { (BlkCd $_) -cmatch '(^|\n)\[T22\]$' }).Count -eq 1 -and (@($rc2 | Where-Object { $_.SelectSingleNode('ancestor::ProjectedGrids') -ne $null } | Where-Object { (BlkCd $_) -match 'T22' }).Count -eq 0)) $r.Out
} else { Write-Host "SKIP  projection tag tests: $ProjSource not found or gzip" -ForegroundColor Yellow }

# ---------------- real blueprint folder (copy only) ----------------
$realName = 'TEST-FS-SetestSelftest'
$realDir = "$realBp\$realName"
if (Test-Path $realDir) { throw "$realDir already exists; not touching it" }
Copy-Item "$realBp\$Source" $realDir -Recurse
$srcHash = Hash "$realBp\$Source\bp.sbc"
$srcHadSc = Test-Path "$realBp\$Source\setest-bp.json"
$r = Run $Exe @('push', 'FS', '--blueprint', $realName, '--pick', '#0', '--clear-customdata')
Check "real folder: push to the copy (real settings + real FS manifest) -> exit 0" ($r.Code -eq 0) $r.Out
$pb = (Pbs "$realDir\bp.sbc")[0]
$expReal = $stamp + "`n" + (Norm ([IO.File]::ReadAllText($fsDeploy)))
Check "real folder: Program round-trips exactly" ((Norm $pb.Program) -eq $expReal)
Check "real folder: tag appended" ($pb.CustomName -like '* `[FS`]')
$realBk = "$env:APPDATA\SpaceEngineers\Blueprints\_setest-backup\$realName"
Check "real folder: backup exists" (Test-Path $realBk)
Check "real folder: bp.sbcB5 deleted" (-not (Test-Path "$realDir\bp.sbcB5"))
Check "real folder: source blueprint untouched" ((Hash "$realBp\$Source\bp.sbc") -eq $srcHash)
$rsc = Get-Content "$realDir\setest-bp.json" -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
Check "real folder: push wrote a sidecar with this FS commit" ($null -ne $rsc -and $rsc.lastPushed.FS.sha -eq $sha)
Check "real folder: source blueprint got no sidecar" (-not (Test-Path "$realBp\$Source\setest-bp.json") -or $srcHadSc)
if (-not $KeepRealCopy) {
  Remove-Item $realDir -Recurse -Force
  Remove-Item $realBk -Recurse -Force
  $bkRoot = "$env:APPDATA\SpaceEngineers\Blueprints\_setest-backup"
  if ((Test-Path $bkRoot) -and -not (Get-ChildItem $bkRoot -Force)) { Remove-Item $bkRoot -Force }
  Write-Host "Removed $realDir and its backup"
}

Write-Host ""
Write-Host "Self-test: $script:pass passed, $script:fail failed. Sandbox left at $sb for inspection."
exit $script:fail
