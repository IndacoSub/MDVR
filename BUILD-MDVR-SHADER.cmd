@echo off
setlocal DisableDelayedExpansion
if not exist "%~dp0tools\Build-MdvrShader.ps1" (
    echo Extract the entire MDVR ZIP into a folder, then run BUILD-MDVR-SHADER.cmd there.
    pause
    exit /b 1
)
set "mdvrPowerShell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%mdvrPowerShell%" (
    echo Windows PowerShell was not found. This command requires Windows PowerShell 5.1.
    pause
    exit /b 1
)
"%mdvrPowerShell%" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0tools\Build-MdvrShader.ps1" %*
set "mdvrExit=%errorlevel%"
echo(
pause
exit /b %mdvrExit%
