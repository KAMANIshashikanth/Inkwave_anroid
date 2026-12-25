# Menu walk runner (Task 14): the Windows player boots into the menus, visits every screen, plays a short match through
# pause and results, and writes Builds/MenuWalk/<tag>/ (one PNG per screen + summary.txt). -Expect checks that the
# settings saved by the previous walk survived the relaunch (step 5). Pass: "<tag> exit 0 PASS".
param([string]$Tag = 'walk', [int]$Match = 12, [string]$Expect = '', [int]$W = 1280, [int]$H = 720)
$proj = 'D:\color_splash\Inkwave_anroid'
$exe = "$proj\Builds\Windows\ColorSplash.exe"
$out = "$proj\Builds\MenuWalk\$Tag"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
$a = @('-menuwalk', '-menuwalk-out', $out, '-menuwalk-match', "$Match", '-screen-width', "$W", '-screen-height', "$H",
       '-screen-fullscreen', '0', '-logFile', "$out\player.log")
if ($Expect) { $a += @('-menuwalk-expect-sens', $Expect) }
$p = Start-Process -FilePath $exe -ArgumentList $a -PassThru
if (-not $p.WaitForExit(420000)) { $p.Kill(); "$Tag TIMEOUT"; exit 1 }
$sum = "$out\summary.txt"
$verdict = if (Test-Path $sum) { (Get-Content $sum | Select-String -Pattern '^(PASS|FAIL)' | Select-Object -Last 1).Line } else { 'NO SUMMARY' }
"$Tag exit $($p.ExitCode) $verdict"
