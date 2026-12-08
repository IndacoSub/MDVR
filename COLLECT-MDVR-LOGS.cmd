@echo off
setlocal DisableDelayedExpansion
set "mdvrPowerShell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%~dp0tools\Collect-MdvrLogs.ps1" (
    echo Extract the entire MDVR ZIP into a folder, then run COLLECT-MDVR-LOGS.cmd there.
    pause
    exit /b 1
)
if not exist "%mdvrPowerShell%" (
    echo Windows PowerShell 5.1 is required to collect an MDVR report.
    pause
    exit /b 1
)
"%mdvrPowerShell%" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Collect-MdvrLogs.ps1" %*
set "mdvrExit=%errorlevel%"
echo(
pause
exit /b %mdvrExit%
