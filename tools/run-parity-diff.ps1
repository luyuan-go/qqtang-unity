<#
Differential check of the client battle core against the reference engine in server/ (server/ stays read-only).
Full description: docs/HANDOFF_CLAUDE_CODE.md, section "两端对照工具".

  powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1
      Quick check: one batch with the default seed (600 random walks and the scripted cases).

  powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Batches 1667 -Scale 100 -Jobs 16
      Large run: 1667 batches of 60,000 random walks each, 16 batches compared at the same time.

How it works: server/ is copied to a temp folder and the dump tests from tools/parity-diff are added to the copy.
For every batch the reference engine runs seeded random inputs (seed = -Seed + batch number) and pipes inputs and
results into tools/parity-diff/harness, which replays the same inputs through client/Assets/Scripts/Core and
compares every case. Nothing but a small record per finished batch is written to disk.
A batch with a difference stops the run and makes the exit code 1. Records are kept per build of the two sides in
local-runtime/parity-diff (not in the temp folder, which a restart can empty), so a stopped run can be started again
with the same arguments and only the missing batches are done.
Do not start a second run while one is still going: both use the same work folder.
#>
param(
    [int]$Seed = 20261218,    # seed of the first batch
    [int]$Batches = 1,        # how many batches (seeds) to compare
    [int]$Scale = 1,          # random walks per batch = Scale x 600 (also 600 packet walks and 500 receive streams per unit)
    [int]$Jobs = 1,           # batches compared at the same time
    [int]$WorkerIndex = -1    # internal: set when the script starts itself as a worker
)

$ErrorActionPreference = "Stop"
if ($Batches -lt 1 -or $Scale -lt 1 -or $Jobs -lt 1 -or $Seed -lt 0) { throw "-Batches, -Scale and -Jobs must be at least 1, -Seed at least 0" }

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolDir = Join-Path $PSScriptRoot "parity-diff"
$work = Join-Path ([System.IO.Path]::GetTempPath()) "qqtang-parity-diff"
$serverCopy = Join-Path $work "server"
$binDir = Join-Path $work "bin"
$binaries = "battleengine.test.exe", "probe.test.exe", "ParityHarness.dll" | ForEach-Object { Join-Path $binDir $_ }

function Assert-Native([string]$what) {
    if ($LASTEXITCODE -ne 0) { throw "$what failed with exit code $LASTEXITCODE" }
}

if ($WorkerIndex -lt 0) {
    # The copy is deleted and rebuilt on every run, so it must never be the repository's own server/.
    if ($work.StartsWith($repoRoot, [System.StringComparison]::OrdinalIgnoreCase)) { throw "Work folder $work is inside the repository" }
    Write-Host "[prepare] Copying server/ and building both sides in $work"
    New-Item -ItemType Directory -Force -Path $binDir | Out-Null
    if (Test-Path $serverCopy) { Remove-Item -Recurse -Force $serverCopy }
    Copy-Item -Recurse (Join-Path $repoRoot "server") $serverCopy
    Copy-Item (Join-Path $toolDir "battleengine\*.go") (Join-Path $serverCopy "internal\game\battleengine")
    Copy-Item (Join-Path $toolDir "probe\*.go") (Join-Path $serverCopy "internal\server\probe")
    Push-Location $serverCopy
    try {
        go test -c -o $binaries[0] ./internal/game/battleengine
        Assert-Native "Building the reference engine dump"
        go test -c -o $binaries[1] ./internal/server/probe
        Assert-Native "Building the reference movement-packet dump"
    } finally { Pop-Location }
    dotnet build (Join-Path $toolDir "harness\ParityHarness.csproj") -c Release -o $binDir -nologo -v q -clp:NoSummary --no-incremental   # else a file put back from a backup, with its old date, is left out
    Assert-Native "Building the client harness"
}

# Records of finished batches are only valid for exactly these builds of the reference and of the client core.
$fingerprint = ($binaries | ForEach-Object { (Get-FileHash $_ -Algorithm SHA256).Hash.Substring(0, 8) }) -join "-"
$doneDir = Join-Path $repoRoot "local-runtime\parity-diff\$fingerprint\scale-$Scale"
New-Item -ItemType Directory -Force -Path $doneDir | Out-Null

# Compares the batches whose number modulo $Jobs is $index. Returns $false at the first batch that is not identical.
function Invoke-Batches([int]$index) {
    Push-Location $binDir
    try {
        for ($i = $index; $i -lt $Batches; $i += $Jobs) {
            $batchSeed = $Seed + $i
            $record = Join-Path $doneDir "$batchSeed.txt"
            if (Test-Path $record) { continue }
            $env:PARITY_SEED = "$batchSeed"
            $env:PARITY_SCALE = "$Scale"
            # cmd joins the programs with plain byte pipes: both dumps, one after the other, feed the harness.
            # The .\ is needed: cmd does not look in the current folder when NoDefaultCurrentDirectoryInExePath is set.
            $report = cmd /c "(.\battleengine.test.exe -test.run=TestZZDump -test.timeout=0 & .\probe.test.exe -test.run=TestZZDump -test.timeout=0) | dotnet ParityHarness.dll"
            if ($LASTEXITCODE -ne 0) {
                $report | ForEach-Object { Write-Host $_ }
                Write-Host "FAILED: batch with seed $batchSeed (scale $Scale); harness exit code $LASTEXITCODE (1 = a difference, 2 = batch unusable)."
                Write-Host "To see it again: tools/run-parity-diff.ps1 -Seed $batchSeed -Scale $Scale"
                return $false
            }
            # Written under another name first, so a record that exists is always complete.
            $report | Set-Content -Encoding UTF8 "$record.tmp"
            Move-Item -Force "$record.tmp" $record
        }
        return $true
    } finally { Pop-Location }
}

function Get-Records {
    Get-ChildItem $doneDir -Filter *.txt | Where-Object { $n = 0; [int]::TryParse($_.BaseName, [ref]$n) -and $n -ge $Seed -and $n -lt $Seed + $Batches }
}

if ($WorkerIndex -ge 0) {
    if (Invoke-Batches $WorkerIndex) { exit 0 }
    exit 1
}

$started = Get-Date
# A record cut short by a crash or power loss does not count: remove it so that its batch is compared again.
foreach ($record in @(Get-Records)) {
    if (-not (Select-String -Path $record.FullName -Pattern "^RESULT: client core is identical" -Quiet)) {
        Write-Host "[resume] Removing the incomplete record $($record.Name)"
        Remove-Item $record.FullName
    }
}
$already = @(Get-Records).Count
if ($already -gt 0) { Write-Host "[resume] $already of $Batches batches were already compared with these builds; they are skipped" }
$ok = $true
if ($Jobs -eq 1) {
    $ok = Invoke-Batches 0
} else {
    $shell = (Get-Process -Id $PID).Path
    $workers = @()
    try {
        for ($k = 0; $k -lt $Jobs; $k++) {
            $log = Join-Path $work "worker-$k.log"
            $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Seed $Seed -Batches $Batches -Scale $Scale -Jobs $Jobs -WorkerIndex $k"
            $process = Start-Process -FilePath $shell -ArgumentList $arguments -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
            $null = $process.Handle   # Windows PowerShell only reports ExitCode if the handle was taken while the process ran
            $workers += $process
        }
        $shown = -1
        $shownAt = Get-Date
        while ($true) {
            $failed = @($workers | Where-Object { $_.HasExited -and $_.ExitCode -ne 0 })
            $running = @($workers | Where-Object { -not $_.HasExited })
            $count = @(Get-Records).Count
            $finished = $failed.Count -gt 0 -or $running.Count -eq 0
            if ($count -ne $shown -and ($finished -or $shown -lt 0 -or ((Get-Date) - $shownAt).TotalSeconds -ge 60)) {
                Write-Host ("[{0:MM-dd HH:mm:ss}] {1} of {2} batches identical" -f (Get-Date), $count, $Batches)
                $shown = $count
                $shownAt = Get-Date
            }
            if ($finished) { break }
            Start-Sleep -Seconds 2
        }
        foreach ($worker in $failed) {
            $ok = $false
            $k = [array]::IndexOf($workers, $worker)
            Write-Host "---- worker $k stopped with exit code $($worker.ExitCode); end of its log ----"
            Get-Content (Join-Path $work "worker-$k.log"), (Join-Path $work "worker-$k.log.err") -Tail 60 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_ }
        }
    } finally {
        # Also reached on Ctrl+C. Stops only what this run started: each worker with the programs of its current batch,
        # then the dump programs a batch left behind (twice: the second dump of a batch starts when the first ends).
        # Only programs from this run's own folder: "go test" elsewhere uses the same program names.
        $alive = @($workers | Where-Object { -not $_.HasExited })
        if ($alive.Count -gt 0 -or -not $ok) {
            $alive | ForEach-Object { cmd /c "taskkill /PID $($_.Id) /T /F >nul 2>&1" }
            foreach ($pass in 1, 2) {
                Get-Process "battleengine.test", "probe.test" -ErrorAction SilentlyContinue |
                    Where-Object { $_.Path -and $_.Path.StartsWith($binDir, [System.StringComparison]::OrdinalIgnoreCase) } |
                    Stop-Process -Force -ErrorAction SilentlyContinue
                Start-Sleep -Seconds 2
            }
        }
    }
}

$records = @(Get-Records)
if ($ok -and $records.Count -eq $Batches) {
    if ($Batches -eq 1) {
        Get-Content $records[0].FullName | Where-Object { -not $_.StartsWith("TOTALS") } | ForEach-Object { Write-Host $_ }
    } else {
        $sum = [ordered]@{}
        foreach ($record in $records) {
            $totals = Get-Content $record.FullName | Where-Object { $_.StartsWith("TOTALS`t") } | Select-Object -Last 1
            if (-not $totals) { throw "The record $($record.FullName) has no TOTALS line" }
            foreach ($pair in ($totals.Split("`t") | Select-Object -Skip 1)) {
                $name, $value = $pair.Split("=", 2)
                $sum[$name] = [long]$sum[$name] + [long]$value
            }
        }
        Write-Host "RESULT: all $Batches batches identical (seeds $Seed..$($Seed + $Batches - 1), scale $Scale). Cases compared in total:"
        foreach ($name in $sum.Keys) { Write-Host ("    {0,18:N0}  {1}" -f $sum[$name], $name) }
    }
    Write-Host ("[done] {0:N0} s for this run; records in {1}" -f ((Get-Date) - $started).TotalSeconds, $doneDir)
    exit 0
}
Write-Host "RESULT: NOT identical or not finished: $($records.Count) of $Batches batches have a record. See the output above."
exit 1
