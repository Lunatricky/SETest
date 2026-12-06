<#
  SETest self-test. Never touches a real blueprint or a real setest.json:
   - Sandbox: copies SETest.exe to %TEMP%\setest-selftest with its own settings.json, project manifests, blueprints, backups and deploy folder.
   - Real-folder check: copies one small real blueprint to Blueprints\local\TEST-FS-SetestSelftest, pushes to the copy with the real settings and
     real FS manifest, verifies, then deletes the copy and its backups.
  Usage: powershell -ExecutionPolicy Bypass -File tools\selftest.ps1 [-Exe ...\SETest.exe] [-Source "Bushy nuke trigger script"] [-KeepRealCopy]
#>
param(
  [string]$Exe = "$env:USERPROFILE\Tools\SETest\SETest.exe",
  [string]$Source = "Bushy nuke trigger script",
  [string]$CdSource = "(Millitary) Drive Controller Module Krab Driveyards",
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
if (-not (Test-Path $Exe)) { throw "SETest.exe not found: $Exe" }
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
$x = "$sb\app\SETest.exe"
$name = 'TEST-FS-SetestSelftest'
$dir = "$sb\bp\$name"; $sbc = "$dir\bp.sbc"
Copy-Item "$realBp\$Source" $dir -Recurse
if (-not (Test-Path "$sbc`B5")) { Copy-Item $sbc "$sbc`B5" }
Write-Host "Sandbox: $sb (source blueprint: $Source)"

$sha = (git -C $fsRepo rev-parse --short HEAD).Trim(); $branch = (git -C $fsRepo rev-parse --abbrev-ref HEAD).Trim()
$dirty = [bool](git -C $fsRepo status --porcelain | Where-Object { $_ -notmatch '^\?\? .*setest\.json"?$' })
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
$r = Run "$app2\SETest.exe" @('project', 'list')
$mj = Get-Content "$app2\settings.json" -Raw
Check "old settings.json migrates: ProjectFolders added, script map dropped" ($mj -match 'ProjectFolders' -and $mj -notmatch '"Scripts"' -and $r.Out -match '(?m)^FS ')
Remove-Item $app2 -Recurse -Force

# 10. blueprint index cache (bpindex.json): keyed by path + mtime + size; only changed blueprints are re-parsed
$app3 = "$sb\app3"; New-Item -ItemType Directory $app3, "$sb\bp3" | Out-Null
Copy-Item (Join-Path (Split-Path $x) '*') $app3 -Exclude settings.json, setest.log
$s3 = [ordered]@{}; foreach ($pr in (Get-Content "$sb\app\settings.json" -Raw | ConvertFrom-Json).PSObject.Properties) { $s3[$pr.Name] = $pr.Value }
$s3.BlueprintsDir = "$sb\bp3"; $s3.ProjectFolders = @("$sb\proj\FS")
WriteJson $s3 "$app3\settings.json"
$x3 = "$app3\SETest.exe"; $bi = "$app3\bpindex.json"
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
Check "copy without args -> exit 1 and a usage line" ($r.Code -eq 1 -and $r.Out -match 'Usage: setest copy')
$r = Run $x @('copy', 'CrawlerSrc', '--setup', 'DockShip')
Check "copy without --code -> exit 1" ($r.Code -eq 1)
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'FS', '--setup', 'DockShip')
Check "copy of a missing source -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'not found')
$r = Run $x @('copy', 'CrawlerSrc', '--code', 'NOPE', '--setup', 'DockShip')
Check "copy of an unknown code -> exit 1" ($r.Code -eq 1 -and $r.Out -match 'Unknown script code')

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

# ---------------- real blueprint folder (copy only) ----------------
$realName = 'TEST-FS-SetestSelftest'
$realDir = "$realBp\$realName"
if (Test-Path $realDir) { throw "$realDir already exists; not touching it" }
Copy-Item "$realBp\$Source" $realDir -Recurse
$srcHash = Hash "$realBp\$Source\bp.sbc"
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
