param([switch]$ReuseInventory, [string[]]$Modes = @('pages','media','full','pages'))
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    if (Get-Process MonoTube -ErrorAction SilentlyContinue) { throw 'Close MonoTube before testing.' }
    dotnet build app -c Release -p:UiTest=true -p:RestoreLockedMode=true
    if ($LASTEXITCODE) { throw 'Test build failed' }
    $exe = Resolve-Path 'app/bin/Release/net10.0-windows10.0.19041.0/win-x64/MonoTube.exe'
    if (!$ReuseInventory) { $Modes = @('inventory') + $Modes }
    $failed = @()
    foreach ($mode in $Modes) {
        if ($mode -notmatch '^(pages|switch|read-history|history-check|media|inventory|smoke|full|scroll-(native|smooth)-after)$') { throw "Invalid mode $mode" }
        $report = ".tools/verification/$mode/report.txt"
        $crash = Join-Path $env:LOCALAPPDATA 'MonoTube-v2/logs/crash.log'
        $before = if (Test-Path $crash) { (Get-Item $crash).Length } else { 0 }
        if (Test-Path $report) { Clear-Content -LiteralPath $report }
        $p = Start-Process $exe -ArgumentList $mode -WindowStyle Hidden -PassThru
        $hangs = 0
        while (!$p.WaitForExit(2000)) {
            $p.Refresh()
            if ($p.Responding) { $hangs = 0 } else { $hangs++ }
            if ($hangs -ge 3 -or ((Get-Date) - $p.StartTime).TotalMinutes -gt 40) {
                $p.Kill()
                throw "UI watchdog timeout in $mode"
            }
        }
        $after = if (Test-Path $crash) { (Get-Item $crash).Length } else { 0 }
        if ($after -ne $before -or $p.ExitCode -or !(Test-Path $report) -or (Get-Content $report -Tail 1) -ne 'PASS') {
            $failed += $mode
            Write-Output "FAILED $mode"
            if ($mode -eq 'inventory') { break }
        } else { Write-Output "PASS $mode" }
    }
    if ($failed.Count) { throw "Failed: $failed" }
} finally { Pop-Location }
