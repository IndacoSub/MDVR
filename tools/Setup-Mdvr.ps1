[CmdletBinding(DefaultParameterSetName = 'Automatic')]
param(
    [string]$GameRoot,
    [Parameter(Mandatory, ParameterSetName = 'Import')][string]$ExistingBundle,
    [Parameter(Mandatory, ParameterSetName = 'Editor')][string]$UnityEditor,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'

function Invoke-SetupStep([string]$Name, [string]$Script, [string[]]$Arguments) {
    & $shell @childOptions -File (Join-Path $PSScriptRoot $Script) @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed (exit code $LASTEXITCODE). Check the first error above, then run SETUP-MDVR.cmd again."
    }
}

try {
    $required = @('Offline.ps1', 'Profile.psd1', 'Build-Mdvr.ps1', 'Build-MdvrShader.ps1', 'Install-Mdvr.ps1', 'ShaderCache.ps1', 'VerifiedDownloads.ps1')
    if (-not $NoLaunch) { $required += @('Launch-Mdvr.ps1', 'MdvrMonitor.ps1') }
    foreach ($file in $required) {
        if (-not [IO.File]::Exists((Join-Path $PSScriptRoot $file))) {
            throw 'Extract the entire MDVR archive into a writable folder, then open SETUP-MDVR.cmd there.'
        }
    }
    if (-not $NoLaunch -and $env:OS -ne 'Windows_NT') { throw 'The MDVR launcher requires Windows.' }
    . (Join-Path $PSScriptRoot 'Offline.ps1')
    $repo = Split-Path -Parent $PSScriptRoot
    $game = Select-InstallGame $GameRoot $repo
    if (-not $game) { exit 0 }
    Write-Host "Offline target $($game.FullName)"
    Assert-GameClosed
    $buildProfile = Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'Profile.psd1')
    Assert-MdvrInstallPrerequisites $game $buildProfile

    $shellName = if ($PSVersionTable.PSEdition -eq 'Desktop') { 'powershell.exe' }
    elseif ($env:OS -eq 'Windows_NT') { 'pwsh.exe' }
    else { 'pwsh' }
    $shell = Join-Path $PSHOME $shellName
    $childOptions = @('-NoLogo', '-NoProfile', '-NonInteractive')
    if ($env:OS -eq 'Windows_NT') { $childOptions += @('-ExecutionPolicy', 'Bypass') }

    Write-Host "`n[1/3] Prepare mod DLLs"
    Invoke-SetupStep 'DLL build' 'Build-Mdvr.ps1' @('-IfNeeded')

    Write-Host "`n[2/3] Prepare shader bundle"
    $shaderArgs = @()
    if ($ExistingBundle) { $shaderArgs = @('-ExistingBundle', $ExistingBundle) }
    elseif ($UnityEditor) { $shaderArgs = @('-UnityEditor', $UnityEditor) }
    else {
        & $shell @childOptions -File (Join-Path $PSScriptRoot 'Build-MdvrShader.ps1') -CheckOnly
        switch ($LASTEXITCODE) {
            0 { } # The shader command will reuse or migrate the verified bundle.
            2 {
                $installed = $null
                try {
                    Assert-NoPendingInstallation $game
                    $candidate = [IO.FileInfo]::new((Get-OfflinePath $game 'BepInEx/plugins/UUVR/mdvr-uberpost-alpha.bundle'))
                    if ($candidate.Exists -and $candidate.Length -gt 0) { $installed = $candidate.FullName }
                } catch { Write-Warning "Could not offer the shader from the selected copy. $($_.Exception.Message)" }

                if ($installed) {
                    Write-Host "Found a shader in this offline copy at $installed"
                    $choice = ([string](Read-Host 'Press Enter to reuse it if it already worked, B to build in Unity, Q to exit, or paste a known-good MDVR bundle path')).Trim()
                } else {
                    $choice = ([string](Read-Host 'Paste a known-good MDVR bundle path, or press Enter to build it in Unity (Q to exit)')).Trim()
                }
                if ($choice -eq 'Q') { exit 0 }
                if (-not $choice -and $installed) { $shaderArgs = @('-ExistingBundle', $installed) }
                elseif ($choice -and $choice -ne 'B') { $shaderArgs = @('-ExistingBundle', $choice) }
            }
            default { throw 'Could not check the local shader cache. Check the first error above, then run SETUP-MDVR.cmd again.' }
        }
    }
    Invoke-SetupStep 'Shader preparation' 'Build-MdvrShader.ps1' $shaderArgs

    Write-Host "`n[3/3] Install or update MDVR"
    Invoke-SetupStep 'Installation' 'Install-Mdvr.ps1' @('-GameRoot', $game.FullName, '-Operation', 'Install', '-ContinueAfterRecovery')
    Assert-NoPendingInstallation $game
    Write-Host "Setup complete for $($game.FullName)"
    if (-not $NoLaunch) {
        $launcher = Join-Path $PSScriptRoot 'Launch-Mdvr.ps1'
        $launcherShell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
        $previousGameRoot = $env:MDVR_LAUNCHER_GAME_ROOT
        try {
            $env:MDVR_LAUNCHER_GAME_ROOT = $game.FullName
            Start-Process -FilePath $launcherShell -ArgumentList "-NoLogo -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$launcher`""
        } finally { $env:MDVR_LAUNCHER_GAME_ROOT = $previousGameRoot }
    }
} catch {
    Write-Error $_.Exception.Message -ErrorAction Continue
    exit 1
}
