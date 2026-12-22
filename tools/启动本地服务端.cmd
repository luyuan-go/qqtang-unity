@echo off
chcp 65001 >nul
setlocal
set "REPO_ROOT=%~dp0.."
set "SERVER_EXE=%REPO_ROOT%\local-runtime\qqt-server.exe"
set "SERVER_CFG=%REPO_ROOT%\local-runtime\server-unity-local.json"
set "LEGACY_CLIENT=%REPO_ROOT%\local-runtime\legacy-client"
rem Links in it may lead to files that are gone; start-local-server.ps1 then builds the server's data from local copies.
if not exist "%LEGACY_CLIENT%\map\mapDesc.py" set "LEGACY_CLIENT="

if exist "%SERVER_EXE%" if exist "%SERVER_CFG%" if defined LEGACY_CLIENT (
    echo [QQTang] Starting local server on 127.0.0.1:18000 ^(Game^) / 18001 ^(Shop^) / 18100 ^(GM^)...
    echo [QQTang] Default test accounts: 1000001 / 123456 and 1000002 / 123456
    echo [QQTang] Press Ctrl+C to stop.
    "%SERVER_EXE%" -config "%SERVER_CFG%"
    goto :end
)

echo [QQTang] Local server binary or config not found yet, running start-local-server.ps1...
if defined LEGACY_CLIENT (
    powershell -ExecutionPolicy Bypass -File "%~dp0start-local-server.ps1" -ClientRoot "%LEGACY_CLIENT%"
) else (
    powershell -ExecutionPolicy Bypass -File "%~dp0start-local-server.ps1"
)

:end
pause
