@echo off
setlocal DisableDelayedExpansion
set "mdvrPowerShell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%~dp0tools\Setup-Mdvr.ps1" (
    echo Extract the entire MDVR archive into a writable folder, then open SETUP-MDVR.cmd there.
    pause
    exit /b 1
)
if not exist "%mdvrPowerShell%" (
    echo Windows PowerShell is required to set up MDVR.
    pause
    exit /b 1
)
"%mdvrPowerShell%" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Setup-Mdvr.ps1" %*
set "mdvrExit=%errorlevel%"
if not "%mdvrExit%"=="0" (
    echo(
    pause
)
exit /b %mdvrExit%
