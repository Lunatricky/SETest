<#
  SETest self-test. Never touches a real blueprint:
   - Sandbox: copies SETest.exe to %TEMP%\setest-selftest with its own settings.json, blueprints, backups and deploy folder.
   - Real-folder check: copies one small real blueprint to Blueprints\local\TEST-FS-SetestSelftest, pushes to the copy, verifies, then deletes the copy and its backups.
  Usage: powershell -ExecutionPolicy Bypass -File tools\selftest.ps1 [-Exe ...\SETest.exe] [-Source "Bushy nuke trigger script"] [-KeepRealCopy]
#>
param(
  [string]$Exe = "$env:USERPROFILE\Tools\SETest\SETest.exe",
  [string]$Source = "Bushy nuke trigger script",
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
function Pbs($sbc) {
  [xml]$x = [IO.File]::ReadAllText($sbc)
  $ns = New-Object Xml.XmlNamespaceManager $x.NameTable; $ns.AddNamespace('xsi', 'http://www.w3.org/2001/XMLSchema-instance')
  ,@($x.SelectNodes("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $ns))
}
function CdValue($pb) { $v = $pb.SelectSingleNode(".//item[Key='74de02b3-27f9-4960-b1c4-27351f2b06d1']/Value"); if ($v) { $v.InnerText } else { $null } }

$realBp = "$env:APPDATA\SpaceEngineers\Blueprints\local"
$fsDeploy = "$env:APPDATA\SpaceEngineers\IngameScripts\local\Flight Systems\script.cs"
$fsRepo = "$env:USERPROFILE\source\repos\FlightSystems"
if (-not (Test-Path $Exe)) { throw "SETest.exe not found: $Exe" }
if (-not (Test-Path "$realBp\$Source\bp.sbc")) { throw "source blueprint not found: $Source" }

# ---------------- sandbox ----------------
$sb = Join-Path $env:TEMP 'setest-selftest'
if (Test-Path $sb) { Remove-Item $sb -Recurse -Force }
New-Item -ItemType Directory "$sb\app", "$sb\bp", "$sb\backup", "$sb\scripts\Flight Systems", "$sb\scripts\Combat Systems" | Out-Null
Copy-Item (Join-Path (Split-Path $Exe) '*') "$sb\app" -Exclude settings.json, setest.log
Copy-Item $fsDeploy "$sb\scripts\Flight Systems\script.cs"
Set-Content "$sb\scripts\Combat Systems\script.cs" "// fake CS script`r`nvoid Main(){}" -Encoding UTF8
$settings = [ordered]@{
  BlueprintsDir = "$sb\bp"; BackupDir = "$sb\backup"; IngameScriptsDir = "$sb\scripts"; TestPrefix = 'TEST-'; StableMs = 800; MaxScriptChars = 100000
  WatcherCustomData = 'none'; GitExe = 'git'
  Scripts = @(
    [ordered]@{ Code = 'FS'; Name = 'Flight Systems'; Repo = $fsRepo; Project = 'Flight Systems'; Deploy = "$sb\scripts\Flight Systems\script.cs" },
    [ordered]@{ Code = 'CS'; Name = 'Combat Systems'; Repo = "$env:USERPROFILE\source\repos\Combat Systems"; Project = 'Combat Systems'; Deploy = "$sb\scripts\Combat Systems\script.cs" }
  )
}
$settings | ConvertTo-Json -Depth 5 | Set-Content "$sb\app\settings.json" -Encoding UTF8
$x = "$sb\app\SETest.exe"
$name = 'TEST-FS-SetestSelftest'
$dir = "$sb\bp\$name"; $sbc = "$dir\bp.sbc"
Copy-Item "$realBp\$Source" $dir -Recurse
if (-not (Test-Path "$sbc`B5")) { Copy-Item $sbc "$sbc`B5" }
Write-Host "Sandbox: $sb (source blueprint: $Source)"

$sha = (git -C $fsRepo rev-parse --short HEAD).Trim(); $branch = (git -C $fsRepo rev-parse --abbrev-ref HEAD).Trim()
$dirty = [bool](git -C $fsRepo status --porcelain)
$stamp = "// FS $sha $branch" + $(if ($dirty) { ' +dirty' } else { '' })
$expected = $stamp + "`n" + (Norm ([IO.File]::ReadAllText("$sb\scripts\Flight Systems\script.cs")))

# 0. read-only roundtrip of the untouched copy
$r = Run $x @('roundtrip', '--blueprint', $name)
Check "untouched copy re-serialises byte-identical" ($r.Code -eq 0) $r.Out

# 1. untagged: CLI must stop with exit 2 and change nothing
$h0 = Hash $sbc
$r = Run $x @('push', 'FS')
Check "untagged blueprint -> exit 2 (needs --pick)" ($r.Code -eq 2) "exit $($r.Code) $($r.Out)"
Check "untagged blueprint -> file unchanged" ((Hash $sbc) -eq $h0)
Check "untagged blueprint -> block list printed" ($r.Out -match '#0')

# 2. pick + clear custom data on targets
$r = Run $x @('push', 'FS', '--pick', '#0', '--clear-customdata')
Check "push --pick #0 -> exit 0" ($r.Code -eq 0) $r.Out
$parsedOk = $true; try { [xml]$null = [IO.File]::ReadAllText($sbc) } catch { $parsedOk = $false }
Check "bp.sbc parses as XML" $parsedOk
$pb = (Pbs $sbc)[0]
Check "Program round-trips exactly (stamp + deploy script)" ((Norm $pb.Program) -eq $expected) "len $((Norm $pb.Program).Length) vs $($expected.Length)"
Check "tag appended to CustomName" ($pb.CustomName -like '* `[FS`]') "name '$($pb.CustomName)'"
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
$d2 = New-Object Xml.XmlDocument; $d2.PreserveWhitespace = $true; $d2.Load("$dir2\bp.sbc")
$ns = New-Object Xml.XmlNamespaceManager $d2.NameTable; $ns.AddNamespace('xsi', 'http://www.w3.org/2001/XMLSchema-instance')
$p1 = $d2.SelectSingleNode("//CubeBlocks/*[@xsi:type='MyObjectBuilder_MyProgrammableBlock']", $ns)
$p2 = $p1.CloneNode($true); $p2.SelectSingleNode('EntityId').InnerText = '111111111111111111'; $p2.SelectSingleNode('CustomName').InnerText = 'Second PB [FS]'
$p1.ParentNode.InsertAfter($p2, $p1) | Out-Null
$d2.Save("$dir2\bp.sbc")
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-SetestSelftest2')
Check "two tagged blocks -> exit 2 without --all" ($r.Code -eq 2) "exit $($r.Code)"
$r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-SetestSelftest2', '--all')
Check "two tagged blocks --all -> exit 0" ($r.Code -eq 0) $r.Out
$both = Pbs "$dir2\bp.sbc"
Check "--all updated both blocks" ((Norm $both[0].Program) -eq $expected -and (Norm $both[1].Program) -eq $expected)

# 7. custom data clearing (all blocks) on a blueprint that has custom data
$cdSrc = Get-ChildItem $realBp -Directory | Select-Object -First 300 | ForEach-Object { "$($_.FullName)\bp.sbc" } |
  Where-Object { (Test-Path $_) -and (Get-Item $_).Length -lt 400KB -and (Select-String -Path $_ -Pattern '74de02b3' -Quiet) -and (Select-String -Path $_ -Pattern 'MyObjectBuilder_MyProgrammableBlock' -SimpleMatch -Quiet) } | Select-Object -First 1
if ($cdSrc) {
  $dir3 = "$sb\bp\TEST-FS-SetestSelftest3"; Copy-Item (Split-Path $cdSrc) $dir3 -Recurse
  $before = ([regex]::Matches([IO.File]::ReadAllText("$dir3\bp.sbc"), '<Key>74de02b3-27f9-4960-b1c4-27351f2b06d1</Key>\s*<Value>[^<]')).Count
  $r = Run $x @('push', 'FS', '--blueprint', 'TEST-FS-SetestSelftest3', '--pick', '#0', '--force', '--clear-customdata', 'all')
  $after = ([regex]::Matches([IO.File]::ReadAllText("$dir3\bp.sbc"), '<Key>74de02b3-27f9-4960-b1c4-27351f2b06d1</Key>\s*<Value>[^<]')).Count
  Check "--clear-customdata all: $before block(s) with Custom Data -> $after (copy of '$(Split-Path (Split-Path $cdSrc) -Leaf)')" ($r.Code -eq 0 -and $before -gt 0 -and $after -eq 0) $r.Out
} else { Write-Host "SKIP  custom data clear test (no small blueprint with custom data found)" }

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
# let the watcher finish the whole batch (it also visits the untagged blueprint) before stopping it
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline -and -not (("" + (Get-Content "$sb\watch.err" -Raw -ErrorAction SilentlyContinue)) -match 'SelftestUntagged: SKIPPED')) { Start-Sleep -Milliseconds 300 }
Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
Check "watcher pushed the new deploy to the tagged blueprint" $ok
Check "watcher left the untagged blueprint alone" ((Hash "$dir4\bp.sbc") -eq $h4)
$wout = "" + (Get-Content "$sb\watch.err" -Raw) + (Get-Content $wlog -Raw)
Check "watcher logged the skip" ($wout -match 'SelftestUntagged: SKIPPED')
Check "watcher logged the deploy" ($wout -match 'MDK deploy detected')

# ---------------- real blueprint folder (copy only) ----------------
$realName = 'TEST-FS-SetestSelftest'
$realDir = "$realBp\$realName"
if (Test-Path $realDir) { throw "$realDir already exists; not touching it" }
Copy-Item "$realBp\$Source" $realDir -Recurse
$srcHash = Hash "$realBp\$Source\bp.sbc"
$r = Run $Exe @('push', 'FS', '--blueprint', $realName, '--pick', '#0')
Check "real folder: push to the copy -> exit 0" ($r.Code -eq 0) $r.Out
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
