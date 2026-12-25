<#
Everything that can be checked without a screen about "all players see the same, and it feels like the original".
What each part checks, how to read the result and what to do with it: docs/SYNC_CONSISTENCY_TEST.md.

  powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1
      After every change. About five minutes. Keep the PC otherwise idle for the first two: the live tests run in real time.

  powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1 -Status
      Has the present code been tested, by whom and with what result? Runs nothing.

  powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1 -Seed 20261218 -Batches 1667 -Scale 100 -Rounds 100000
      The large run: 100 million random walks and 100,000 rounds of four players, most of a day. If it was stopped, start it
      again with the same numbers: the walks already compared are skipped.

Writes local-runtime/sync-checks/<time>/report.md with the logs beside it and adds one line to the table at the end of the
document. Exit code 0 only if every part passed and the code did not change meanwhile.
#>
param(
    [int]$Seed = (Get-Random -Maximum 100000000),     # other walks and rounds every time; the report says which
    [ValidateRange(1, 100000)][int]$Batches = 16,     # two engines: batches of random walks ...
    [ValidateRange(1, 1000)][int]$Scale = 10,         # ... of Scale x 600 walks each
    [ValidateRange(1, 10000000)][int]$Rounds = 5000,  # rounds of four players over bad networks
    [string]$By = "Gemini",    # who ran it, for the table
    [switch]$Status
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$document = Join-Path $repoRoot "docs\SYNC_CONSISTENCY_TEST.md"
$reports = Join-Path $repoRoot "local-runtime\sync-checks"
$utf8 = New-Object System.Text.UTF8Encoding $false
$OutputEncoding = $utf8
try { [Console]::OutputEncoding = $utf8 } catch { }   # what the programs started here print; there may be no console

# All that can change how a round feels or what the players see, and the tests themselves. Panels and the shop cannot.
$tested = "client/Assets/Scripts/Core/Battle", "client/Assets/Scripts/Core/Network", "client/Assets/Scripts/Core/Protocol",
    "client/Assets/Scripts/Core/State", "client/Assets/Scripts/Unity/QqtangGameApp.cs", "client/Assets/Scripts/Unity/BattleArena3DView.cs",
    "client/Assets/Scripts/Unity/UI/BattleTouchControlsView.cs", "client/CoreTests", "server", "tools/parity-diff",
    "tools/run-parity-diff.ps1", "tools/review-round", "tools/run-sync-checks.ps1", "tools/sync-breakages.py"

# One number for the tested code as it lies there now, committed or not (git's own content hashes, so line endings do not matter).
function Get-Fingerprint {
    Push-Location $repoRoot
    try {
        $sorted = New-Object 'System.Collections.Generic.SortedSet[string]' ([StringComparer]::Ordinal)   # Sort-Object differs between PowerShells
        git -c core.quotepath=off ls-files -c -o --exclude-standard -- $tested | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { $null = $sorted.Add($_) }
        $files = @($sorted)
        $names = [System.IO.Path]::GetTempFileName()   # not a pipe: Windows PowerShell puts a byte order mark before the first name
        [System.IO.File]::WriteAllLines($names, [string[]]$files, $utf8)
        $hashes = cmd /c "git hash-object --stdin-paths < `"$names`""
        $good = $LASTEXITCODE -eq 0 -and @($hashes).Count -eq $files.Count
        Remove-Item $names
        if (-not $good) { throw "git could not hash the tested files" }
        $list = (0..($files.Count - 1) | ForEach-Object { "$($hashes[$_]) $($files[$_])" }) -join "`n"
        $sha = [System.Security.Cryptography.SHA256]::Create()
        return ([BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($list))) -replace "-", "").Substring(0, 12).ToLower()
    } finally { Pop-Location }
}

$code = Get-Fingerprint
$changed = @(git -C $repoRoot -c core.fscache=false status --porcelain -- $tested)
$commit = "$(git -C $repoRoot rev-parse --short HEAD)$(if ($changed.Count) { ' + changes' })"

if ($Status) {
    Write-Host "Present code: $code ($commit)"
    $runs = @(Get-ChildItem $reports -Filter report.md -Recurse -ErrorAction SilentlyContinue | Where-Object { Select-String -Path $_.FullName -Pattern "^Code: $code " -Quiet })
    foreach ($run in $runs) {
        Write-Host "  $((Select-String -Path $run.FullName -Pattern '^(Result|Run by): ' -CaseSensitive).Line -join '. ')"
        Write-Host "      $(if (Test-Path (Join-Path $run.DirectoryName 'screen.md')) { 'In the game: see screen.md' } else { 'NOT LOOKED AT IN THE GAME, no screen.md' }) beside $($run.FullName)"
    }
    if (-not $runs.Count) { Write-Host "  NOT TESTED since it was last changed" }
    exit 0
}

$out = Join-Path $reports (Get-Date -Format "yyyyMMdd-HHmmss")
$bin = Join-Path $out "bin\tests"    # five folders below the repository, like bin\Release\net10.0: the tests find it by that
New-Item -ItemType Directory -Force -Path $bin | Out-Null
$started = Get-Date
Write-Host "[$($started.ToString('HH:mm:ss'))] Code $code ($commit), seed $Seed. Building the tests"
dotnet build (Join-Path $repoRoot "client\CoreTests\Qqtang.Core.Tests.csproj") -c Release -o $bin -nologo -v q -clp:NoSummary --no-incremental   # else a file put back from a backup, with its old date, is left out
if ($LASTEXITCODE -ne 0) { throw "The tests do not compile" }

$shell = (Get-Process -Id $PID).Path
$tests = "`"$(Join-Path $bin 'Qqtang.Core.Tests.dll')`""
$jobs = [Math]::Max(1, [Math]::Min($Batches, [int]([Environment]::ProcessorCount / 2)))
$server = Join-Path $repoRoot "server"
$parts = [ordered]@{
    live   = @("dotnet", "$tests --live-only", $repoRoot)
    unit   = @("dotnet", "$tests --unit-only", $repoRoot)
    server = @("cmd", "/c go vet ./... && go test -count=1 -json ./internal/...", $server)   # -count=1: or Go repeats an earlier result without running
    walks  = @($shell, "-NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $PSScriptRoot 'run-parity-diff.ps1')`" -Seed $Seed -Batches $Batches -Scale $Scale -Jobs $jobs", $repoRoot)
    rounds = @("dotnet", "$tests --judged-soak $Rounds $Seed", $repoRoot)
}
$exit = @{}
$seconds = @{}

# Starts these parts at the same time and waits for all of them. Two runs of this script take turns.
function Invoke-Parts([string[]]$names) {
    $running = @{}
    $turn = $null
    try {
        for ($i = 0; -not $turn; $i++) {
            try { $turn = [System.IO.File]::Open((Join-Path $reports "running"), "OpenOrCreate", "ReadWrite", "None") }
            catch { if ($i -eq 0) { Write-Host "Another run is going on, waiting for it" }; Start-Sleep -Seconds 5 }
        }
        foreach ($name in $names) {
            $program, $arguments, $folder = $parts[$name]
            Write-Host "[$(Get-Date -Format 'HH:mm:ss')] $name ..."
            $process = Start-Process -FilePath $program -ArgumentList $arguments -WorkingDirectory $folder -PassThru -NoNewWindow `
                -RedirectStandardOutput (Join-Path $out "$name.txt") -RedirectStandardError (Join-Path $out "$name.err.txt")
            $null = $process.Handle   # Windows PowerShell only reports ExitCode if the handle was taken while the process ran
            $running[$name] = $process
        }
        while ($running.Count) {
            Start-Sleep -Milliseconds 500
            foreach ($name in @($running.Keys)) {
                if (-not $running[$name].HasExited) { continue }
                $exit[$name] = $running[$name].ExitCode
                $seconds[$name] = [int]($running[$name].ExitTime - $running[$name].StartTime).TotalSeconds
                Write-Host "[$(Get-Date -Format 'HH:mm:ss')] $name finished with exit code $($exit[$name]) after $($seconds[$name]) s"
                $running.Remove($name)
            }
        }
    } finally {
        # Also reached on Ctrl+C: stops only what was started here.
        foreach ($process in $running.Values) { cmd /c "taskkill /PID $($process.Id) /T /F >nul 2>&1" }
        if ($turn) { $turn.Dispose() }
    }
}

Start-Sleep -Seconds 3
$load = [int](Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
Invoke-Parts "live"
Invoke-Parts "unit", "server", "walks", "rounds"

function Get-Log([string]$name) { @(Get-Content (Join-Path $out "$name.txt") -Encoding UTF8 -ErrorAction SilentlyContinue) }
function Get-Count([string]$name, [string]$pattern) { @(Get-Log $name | Where-Object { $_ -match $pattern }).Count }
$numbers = [ordered]@{
    live   = "$(Get-Count live '^\[PASS\]') checks"
    unit   = "$(Get-Count unit '^\[PASS\]') checks"
    server = "$(Get-Count server '"Action":"pass".*"Test":') passed, $(Get-Count server '"Action":"skip".*"Test":') skipped, $(Get-Count server '"Action":"fail".*"Test":') failed"
    walks  = "$(($Batches * $Scale * 600).ToString('N0', [Globalization.CultureInfo]::InvariantCulture)) walks"
    rounds = "$($Rounds.ToString('N0', [Globalization.CultureInfo]::InvariantCulture)) rounds"
}
$codeAfter = Get-Fingerprint
$failed = @($parts.Keys | Where-Object { $exit[$_] -ne 0 })
$result = if ($failed.Count) { "FAIL ($($failed -join ', '))" } elseif ($codeAfter -ne $code) { "VOID (the code was changed during the run)" }
    elseif ($Batches * $Scale -lt 160 -or $Rounds -lt 5000) { "PASS, but smaller than a regular run" } else { "PASS" }

$report = New-Object System.Collections.Generic.List[string]
$report.Add("# Sync checks $($started.ToString('yyyy-MM-dd HH:mm'))")
$report.Add("")
$report.Add("Result: $result")
$report.Add("Code: $code ($commit)")
$report.Add("Run by: $By, seed $Seed, $([int]((Get-Date) - $started).TotalSeconds) s, processor load before the live tests $load %")
$report.Add("")
$report.Add("| part | result | numbers | seconds |")
$report.Add("|---|---|---|---|")
foreach ($name in $parts.Keys) { $report.Add("| $name | $(if ($exit[$name] -eq 0) { 'PASS' } else { "FAIL, exit code $($exit[$name])" }) | $($numbers[$name]) | $($seconds[$name]) |") }
if ($changed.Count) {
    $report.Add("")
    $report.Add("Not committed at the start:")
    foreach ($line in $changed) { $report.Add("    $line") }
}
foreach ($name in $parts.Keys) {
    $report.Add("")
    $report.Add("## $name")
    $report.Add('```')
    $log = Get-Log $name
    if ($name -eq "server") {
        $failures = @($log | Where-Object { $_ -match '"Action":"fail"' })
        if ($failures.Count) { $failures | ForEach-Object { $report.Add($_) } } else { $report.Add($numbers.server) }
    } else {
        $log | Select-Object -Last $(if ($exit[$name] -eq 0) { 45 } else { 80 }) | ForEach-Object { $report.Add($_) }
    }
    Get-Content (Join-Path $out "$name.err.txt") -Encoding UTF8 -Tail 20 -ErrorAction SilentlyContinue | ForEach-Object { $report.Add($_) }
    $report.Add('```')
}
$file = Join-Path $out "report.md"
[System.IO.File]::WriteAllLines($file, $report, $utf8)
Remove-Item -Recurse -Force (Join-Path $out "bin")
if ((Test-Path $document) -and $result -notlike "PASS,*") {   # a small trial that passes proves too little for the table
    $cells = foreach ($name in $parts.Keys) { if ($exit[$name] -eq 0) { $numbers[$name] -replace ' (checks|walks|rounds|passed.*)$' } else { "FAIL" } }
    [System.IO.File]::AppendAllText($document, "| $($started.ToString('yyyy-MM-dd HH:mm')) | $code | $commit | $($cells -join ' | ') | $Seed | $result | $By | |`n", $utf8)
}

Write-Host ""
Write-Host "RESULT: $result"
foreach ($name in $parts.Keys) { Write-Host ("    {0,-7} {1,-5} {2}" -f $name, $(if ($exit[$name] -eq 0) { "PASS" } else { "FAIL" }), $numbers[$name]) }
Write-Host "Report: $file"
if ($result -eq "PASS") { Write-Host "Still to do if Unity/ or Core/Battle/ was changed or Unity updated: look at the game, section 3 of docs/SYNC_CONSISTENCY_TEST.md, and write screen.md beside the report" }
if ($result -like "PASS*") { exit 0 }
exit 1
