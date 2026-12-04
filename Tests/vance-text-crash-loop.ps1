<#
.SYNOPSIS
  Repeats the motel Vance run (motel-vance.py) on fresh game starts and reports per start whether the game lived
  through Mr. Vance's first text, the step that died natively in coreclr (0x1d4089) under
  MSGConversation.SendMessage -> MessagesApp.CreateConversationUI.
.DESCRIPTION
  Each cycle restarts the slot with session.ps1 (fresh save 5), starts `baseddiag gcprobe watch` (every 0.5 s it
  checks every NPC conversation's name string and logs a broken one), runs motel-vance.py, then reads the cycle's
  MelonLoader log and the Application log. Prints PASS/FAIL per cycle and a total.
.EXAMPLE
  $env:MapExpansionsProject = 'F:\Projects\Mods\Schedule1\_wt-MapExpansions-holes\MapExpansions.csproj'
  pwsh -File _wt-Based-vancecrash/tests/vance-text-crash-loop.ps1 -Cycles 5 -Build _wt-MapExpansions-holes,_wt-Based-vancecrash
#>
param(
    [int]$Cycles = 5,
    [string[]]$Build = @(),
    [string]$Slot = 'mptest',
    [ValidateSet('stack', 'main')][string]$Profile = 'stack',
    [string]$Out = ''
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$s1 = Join-Path $root 'Workspace\tools\bridge\s1.py'
$test = Join-Path $PSScriptRoot 'motel-vance.py'
if (-not $Out) { $Out = Join-Path $env:TEMP "vance-crash-loop-$(Get-Date -Format yyyyMMdd-HHmmss)" }
New-Item -ItemType Directory -Force $Out | Out-Null
$failed = 0
$env:BASED_GCPROBE = '1'

for ($cycle = 1; $cycle -le $Cycles; $cycle++) {
    $sessionLog = Join-Path $Out "session-$cycle.log"
    $sessionArgs = @('-File', (Join-Path $root 'Workspace\tools\session\session.ps1'), '-Slot', $Slot, '-NoApp', '-Purpose', 'vance-crash-loop', '-Profile', $Profile)
    if ($Build.Count -gt 0) { $sessionArgs += @('-Build', ($Build -join ',')) }
    & pwsh @sessionArgs *> $sessionLog
    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAIL cycle $cycle start | session.ps1 exit $LASTEXITCODE, see $sessionLog"
        $failed++
        continue
    }
    $started = Get-Date
    $gamePid = (Get-Process 'Schedule I' -ErrorAction SilentlyContinue |
                Where-Object { $_.Path -like "*\_MPTest$(if ($Slot -ne 'mptest') { $Slot.Substring(6) })\*" } |
                Select-Object -First 1).Id
    # The watch starts with the mod when BASED_GCPROBE=1 reached the game; the command covers a game without it.
    & python $s1 --slot $Slot console 'baseddiag gcprobe watch' *> $null
    $testLog = Join-Path $Out "motel-vance-$cycle.txt"
    & python $test --slot $Slot *> $testLog
    $alive = $gamePid -and (Get-Process -Id $gamePid -ErrorAction SilentlyContinue)
    # MelonLoader's rotation deletes by file name, so a December log goes before a September one; keep a copy.
    Copy-Item (Join-Path $root "_MPTest$(if ($Slot -ne 'mptest') { $Slot.Substring(6) })\Schedule I\MelonLoader\Latest.log") (Join-Path $Out "melon-$cycle.log") -Force
    $melon = Get-Item (Join-Path $Out "melon-$cycle.log")
    $probe = @(Select-String -Path $melon.FullName -Pattern 'gc probe:' | ForEach-Object { $_.Line })
    $broken = @($probe | Where-Object { $_ -match 'no string|no MSGConversation|instead of|has length|lost its name' -and $_ -notmatch ', name ''[^'']*'' at ' })
    $opened = Select-String -Path $melon.FullName -Pattern "Mr\. Vance's trade opened" -Quiet
    $crash = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Id = 1000; StartTime = $started } -ErrorAction SilentlyContinue |
             Where-Object { "$($_.Properties[8].Value)" -eq "$gamePid" } | Select-Object -First 1
    $site = if ($crash) { "$($crash.Properties[3].Value)+0x$(([string]$crash.Properties[7].Value).TrimStart('0'))" } else { '' }
    $fails = (Select-String -Path $testLog -Pattern '^FAIL' | Measure-Object).Count
    foreach ($line in $probe) { Write-Host "info cycle $cycle $line" }
    $ok = $alive -and $opened -and $broken.Count -eq 0
    if ($ok) { Write-Host "PASS cycle $cycle game lived through Vance's first text (motel-vance: $fails failed)" }
    else {
        $failed++
        Write-Host ("FAIL cycle $cycle alive=$([bool]$alive) textSent=$opened brokenNames=$($broken.Count) crash=$site | log $($melon.FullName) | test $testLog")
    }
}
Write-Host "RESULT $failed of $Cycles cycles failed (logs in $Out)"
exit ([int]($failed -gt 0))
