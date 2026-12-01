<#
.SYNOPSIS
Headless Windows 64-bit Unity client builder (ZERO visible GUI windows).
Prepares local StreamingAssets ArtCache/Audio/Catalogs (if not already present) and builds
local-runtime/build/QqtangDaoistClient.exe using Unity 7.0 Alpha (7000.*) in -batchmode -nographics mode.
#>
param(
    [string]$UnityPath = "",
    [switch]$SkipArtPrepare
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ClientDir = Join-Path $RepoRoot "client"
$LogDir = Join-Path $RepoRoot "local-runtime\logs"
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogFile = Join-Path $LogDir "unity-build.log"

if ([string]::IsNullOrWhiteSpace($UnityPath) -and -not [string]::IsNullOrWhiteSpace($env:UNITY_EDITOR_EXE) -and (Test-Path $env:UNITY_EDITOR_EXE)) {
    $UnityPath = $env:UNITY_EDITOR_EXE
}

if ([string]::IsNullOrWhiteSpace($UnityPath)) {
    $searchRoots = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($env:UNITY_HUB_EDITORS_DIR)) {
        $searchRoots.Add($env:UNITY_HUB_EDITORS_DIR)
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        $searchRoots.Add((Join-Path $env:ProgramFiles "Unity\Hub\Editor"))
    }
    foreach ($drive in (Get-PSDrive -PSProvider FileSystem -ErrorAction SilentlyContinue)) {
        if ([string]::IsNullOrWhiteSpace($drive.Root) -or $drive.Root.Length -gt 3) { continue }
        $searchRoots.Add((Join-Path $drive.Root "u3d"))
        $searchRoots.Add((Join-Path $drive.Root "Unity\Hub\Editor"))
    }
    $foundUnity7 = @()
    $foundUnity6 = @()
    foreach ($root in ($searchRoots | Select-Object -Unique)) {
        if (-not (Test-Path $root)) { continue }
        foreach ($dir in (Get-ChildItem -Path $root -Directory -ErrorAction SilentlyContinue)) {
            $exe = Join-Path $dir.FullName "Editor\Unity.exe"
            if (-not (Test-Path $exe)) { continue }
            if ($dir.Name -like "7000.*") { $foundUnity7 += $exe }
            elseif ($dir.Name -like "6000.*") { $foundUnity6 += $exe }
        }
    }
    if ($foundUnity7.Count -gt 0) {
        $UnityPath = ($foundUnity7 | Sort-Object -Descending | Select-Object -First 1)
    } elseif ($foundUnity6.Count -gt 0) {
        $UnityPath = ($foundUnity6 | Sort-Object -Descending | Select-Object -First 1)
    }
}

if ([string]::IsNullOrWhiteSpace($UnityPath) -or -not (Test-Path $UnityPath)) {
    throw "Unity Editor not found at '$UnityPath'. Pass -UnityPath <path-to-Unity.exe>."
}
Write-Host "[build] Using Unity Editor: $UnityPath"

if (-not $SkipArtPrepare) {
    $Manifest = Join-Path $ClientDir "Assets\StreamingAssets\ArtCache\manifest.json"
    if (-not (Test-Path $Manifest)) {
        Write-Host "[build] Populating local StreamingAssets ArtCache/Audio/Catalogs..."
        python (Join-Path $PSScriptRoot "prepare-art-cache.py")
    }
}

# Clean stale Mono2x output when building with Unity 7 (CoreCLR) to avoid backend mismatch errors.
$BuildDir = Join-Path $RepoRoot "local-runtime\build"
if ($UnityPath -like "*7000.*" -and (Test-Path (Join-Path $BuildDir "MonoBleedingEdge"))) {
    Write-Host "[build] Removing stale Mono2x build output in $BuildDir for Unity 7 CoreCLR..."
    Remove-Item -Path $BuildDir -Recurse -Force
}

Write-Host "[build] Running Unity headless StandaloneWindows64 build..."
$proc = Start-Process -FilePath $UnityPath -ArgumentList @(
    "-batchmode",
    "-nographics",
    "-quit",
    "-projectPath", $ClientDir,
    "-executeMethod", "Qqtang.UnityClient.Editor.HeadlessBuilder.BuildWindows64",
    "-logFile", $LogFile
) -NoNewWindow -Wait -PassThru

Write-Host "[build] Unity exited with code $($proc.ExitCode). Log: $LogFile"
if ($proc.ExitCode -ne 0) {
    Select-String -Path $LogFile -Pattern "error CS|BuildFailed|Result=Failed|Exception" | Select-Object -First 30
    exit $proc.ExitCode
}

$ExePath = Join-Path $RepoRoot "local-runtime\build\QqtangDaoistClient.exe"
if (-not (Test-Path $ExePath)) {
    throw "Build reported success but $ExePath was not found."
}
Write-Host "[build] SUCCESS! Standalone client ready at: $ExePath"
