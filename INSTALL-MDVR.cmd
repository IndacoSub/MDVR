@echo off
setlocal DisableDelayedExpansion
set "mdvrPowerShell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%~dp0tools\Install-Mdvr.ps1" (
    echo Extract the entire MDVR archive into a writable folder, then open INSTALL-MDVR.cmd there.
    pause
    exit /b 1
)
if not exist "%mdvrPowerShell%" (
    echo Windows PowerShell 5.1 is required to run the MDVR installer.
    pause
    exit /b 1
)
"%mdvrPowerShell%" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Install-Mdvr.ps1" %*
set "mdvrExit=%errorlevel%"
echo(
pause
exit /b %mdvrExit%
