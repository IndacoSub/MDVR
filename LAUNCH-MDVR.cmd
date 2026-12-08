@echo off
setlocal DisableDelayedExpansion
set "mdvrPowerShell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%~dp0tools\Launch-Mdvr.ps1" (
    echo Launcher script missing. Extract the full MDVR source folder, then open LAUNCH-MDVR.cmd.
    pause
    exit /b 1
)
if not exist "%mdvrPowerShell%" (
    echo Windows PowerShell is required to open the MDVR launcher.
    pause
    exit /b 1
)
set "MDVR_LAUNCHER_GAME_ROOT=%~1"
start "" "%mdvrPowerShell%" -NoLogo -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0tools\Launch-Mdvr.ps1"
if errorlevel 1 (
    echo Could not start the MDVR launcher. Check that Windows PowerShell opens and try again.
    pause
    exit /b 1
)
