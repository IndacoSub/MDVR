param(
    [string]$GameRoot,
    [ValidateSet('Install', 'Restore')][string]$Operation,
    [switch]$ContinueAfterRecovery
)

$ErrorActionPreference = 'Stop'

function Add-InstallFile($Plan, [string]$Relative, [string]$Source, [switch]$ModFile, [string]$AllowedOldHash, [string]$ExpectedHash) {
    if (-not [IO.File]::Exists($Source)) { throw "Required file missing. $Source" }
    $Plan[$Relative] = [pscustomobject]@{
        Source = $Source
        ModFile = [bool]$ModFile
        AllowedOldHash = $AllowedOldHash
        ExpectedHash = $ExpectedHash
    }
}

function Add-InstallDirectory($Plan, [string]$Prefix, [string]$Source, [switch]$ModFile, [string]$AllowedOldHash) {
    foreach ($file in [IO.Directory]::EnumerateFiles($Source, '*', 'AllDirectories')) {
        $relative = $file.Substring($Source.Length + 1).Replace('\', '/')
        Add-InstallFile $Plan "$Prefix/$relative" $file -ModFile:$ModFile -AllowedOldHash $AllowedOldHash
    }
}

function New-InstallPlan([string]$Stage, [string]$Local, [hashtable]$BuildProfile) {
    $id = [IO.File]::ReadAllText((Join-Path $Local 'active-build.txt')).Trim()
    if ($id -cnotmatch '^[a-f0-9]{32}$') { throw 'The build receipt is invalid. Run BUILD-MDVR.cmd again.' }
    $output = Join-Path $Local "builds/$id/output"
    $shader = Get-MdvrShaderPath $BuildProfile
    $shaderHash = Get-OrMigrateShaderHash $shader $Local
    if (-not $shaderHash) {
        throw "Run BUILD-MDVR-SHADER.cmd to import or build a verified shader. Expected $shader"
    }

    $plan = [ordered]@{}
    $plugin = 'BepInEx/plugins/UUVR'
    $patcher = 'BepInEx/patchers/UUVR'
    Add-InstallFile $plan "$plugin/Uuvr.dll" (Join-Path $output 'plugins/Uuvr.dll') -ModFile
    Add-InstallFile $plan "$patcher/Uuvr.Patcher.dll" (Join-Path $output 'patchers/Uuvr.Patcher.dll') -ModFile
    Add-InstallFile $plan "$patcher/AssetsTools.NET.dll" (Join-Path $output 'patchers/AssetsTools.NET.dll') -ModFile
    Add-InstallFile $plan "$plugin/mdvr-uberpost-alpha.bundle" $shader -ModFile -ExpectedHash $shaderHash
    $xr = Join-Path $output 'patchers/CopyToGame'
    foreach ($name in @('openvr_api.dll', 'XRSDKOpenVR.dll')) {
        Add-InstallFile $plan "$patcher/CopyToGame/Plugins/x64/$name" (Join-Path $xr "Plugins/x64/$name")
    }
    Add-InstallDirectory $plan "$patcher/CopyToGame/Data/StreamingAssets/SteamVR" (Join-Path $xr 'Data/StreamingAssets/SteamVR')
    $manifest = 'Data/UnitySubsystems/XRSDKOpenVR/UnitySubsystemsManifest.json'
    Add-InstallFile $plan "$patcher/CopyToGame/$manifest" (Join-Path $xr $manifest)

    foreach ($name in @('mdvr-effect-projection-native.enabled', 'mdvr-activation-depth.enabled')) {
        $flag = Join-Path $Stage $name
        [IO.File]::WriteAllBytes($flag, [byte[]]@())
        Add-InstallFile $plan "$plugin/$name" $flag -ModFile
    }

    $cache = Join-Path $Local 'downloads'
    $mono = Join-Path $Stage 'ygomaster-mono'
    Expand-VerifiedArchive (Get-VerifiedArchive $BuildProfile.YgoMasterMono $cache) $mono
    Add-InstallDirectory $plan 'YgoMaster/mono' (Join-Path $mono 'YgoMaster/mono') -AllowedOldHash (Get-BytesHash ([byte[]]@()))

    $loader = Join-Path $Stage 'loader'
    Expand-VerifiedArchive (Get-VerifiedArchive $BuildProfile.Loader $cache) $loader
    foreach ($name in @('doorstop_config.ini', '.doorstop_version')) {
        Add-InstallFile $plan $name (Join-Path $loader $name)
    }
    Add-InstallDirectory $plan 'BepInEx/core' (Join-Path $loader 'BepInEx/core')
    Add-InstallDirectory $plan 'dotnet' (Join-Path $loader 'dotnet')
    foreach ($dependency in $BuildProfile.CorePackages) {
        $package = Join-Path $Stage $dependency.Name
        Expand-VerifiedArchive (Get-VerifiedArchive $dependency $cache) $package
        $name = [IO.Path]::GetFileName($dependency.Entry)
        $relative = "BepInEx/core/$name"
        $old = if ($plan.Contains($relative)) { Get-ExistingHash $plan[$relative].Source } else { '' }
        Add-InstallFile $plan $relative (Join-Path $package $dependency.Entry) -AllowedOldHash $old
    }

    $unityLibs = Join-Path $Stage 'unity-libs'
    Expand-VerifiedArchive (Get-VerifiedArchive $BuildProfile.UnityLibraries $cache) $unityLibs
    Add-InstallDirectory $plan 'BepInEx/unity-libs' $unityLibs
    # Put the loader in place only after all of its inputs have been written.
    Add-InstallFile $plan 'winhttp.dll' (Join-Path $loader 'winhttp.dll')
    $plan
}

function Assert-InstallPath([string]$Relative) {
    if ($Relative -notin @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version') -and
        $Relative -notmatch '^(dotnet/|YgoMaster/mono/|BepInEx/(core/|unity-libs/|plugins/UUVR/|patchers/UUVR/))') {
        throw "Unexpected path in the installer record. $Relative"
    }
}

function Get-InstallJournal([IO.DirectoryInfo]$Backup, [string]$Name) {
    $path = Get-OfflinePath $Backup $Name
    if ([IO.Directory]::Exists($path)) { throw "Expected an installation journal file at $path. Keep the backup for review." }
    if ([IO.File]::Exists($path)) { $path }
}

function Restore-Install([IO.DirectoryInfo]$Game, [string]$Journal) {
    $backup = Split-Path -Parent $Journal
    Assert-NoLink (Get-Item -LiteralPath $Journal -Force)
    $backupRoot = Get-Item -LiteralPath $backup -Force
    $pending = Get-OfflinePath $backupRoot 'pending.json'
    if ((Get-InstallJournal $backupRoot 'restored.json') -or
        ($Journal -eq $pending -and (Get-InstallJournal $backupRoot 'installed.json'))) {
        throw "Conflicting restore journal. Review the files in $backup before retrying."
    }
    try { $entries = @([IO.File]::ReadAllText($Journal) | ConvertFrom-Json) }
    catch { throw "Invalid installation journal. Check the backup at $backup. $($_.Exception.Message)" }
    $checked = @{}
    if ($entries.Count -eq 0) { throw 'The installation journal is empty.' }
    foreach ($entry in $entries) {
        if ($entry.Path -isnot [string] -or $entry.Before -isnot [string] -or $entry.After -isnot [string] -or
            $checked.ContainsKey($entry.Path) -or $entry.Before -notmatch '^(?:[0-9a-f]{64})?$' -or
            $entry.After -notmatch '^[0-9a-f]{64}$') { throw "Invalid installation journal. $Journal" }
        Assert-InstallPath $entry.Path
        $checked[$entry.Path] = $true
        $destination = Get-OfflinePath $Game $entry.Path
        $current = Get-ExistingHash $destination
        if ($current -notin @($entry.Before, $entry.After)) {
            throw "This file changed after installation. Review the backup at $backup. File $($entry.Path)"
        }
        if ($entry.Before -and (Get-ExistingHash (Get-OfflinePath $backupRoot "original/$($entry.Path)")) -ne $entry.Before) {
            throw "Backup verification failed for $($entry.Path)."
        }
    }

    Assert-GameClosed
    if ($Journal -ne $pending) { [IO.File]::Move($Journal, $pending) }
    Write-Host "Restoring $($entries.Count) tracked files from $backup"
    # Deactivate a newly installed loader before removing files it needs.
    foreach ($entry in ($entries | Sort-Object { $_.Path -ne 'winhttp.dll' })) {
        $destination = Get-OfflinePath $Game $entry.Path
        $current = Get-ExistingHash $destination
        if ($current -eq $entry.Before) { continue }
        if ($current -ne $entry.After) { throw "The file changed during rollback. $($entry.Path)" }
        if ($entry.Before) {
            $bytes = [IO.File]::ReadAllBytes((Get-OfflinePath $backupRoot "original/$($entry.Path)"))
            Write-VerifiedFile $destination $bytes $entry.Before $current
        } else { [IO.File]::Delete($destination) }
    }
    [IO.File]::Move($pending, (Get-OfflinePath $backupRoot 'restored.json'))
    Write-Host "Restored the previous files. Backup $backup"
}

function Install-Plan([IO.DirectoryInfo]$Game, $Plan, [string]$History) {
    $changes = @(foreach ($relative in $Plan.Keys) {
        Assert-InstallPath $relative
        $asset = $Plan[$relative]
        $destination = Get-OfflinePath $Game $relative
        $before = Get-ExistingHash $destination
        $after = Get-ExistingHash $asset.Source
        if (-not $after) { throw "The installation source disappeared. $($asset.Source)" }
        if ($asset.ExpectedHash -and $after -ne $asset.ExpectedHash) {
            throw 'The shader bundle changed during the install. Wait for Unity to finish its build and retry.'
        }
        if ($before -eq $after) { continue }
        # Older Windows copies of these OpenVR configuration files used CRLF.
        if ($before -and $relative -like 'BepInEx/patchers/UUVR/CopyToGame/Data/*' -and
            [IO.Path]::GetExtension($relative) -in @('.json', '.asset')) {
            $installed = [IO.File]::ReadAllText($destination).Replace("`r`n", "`n")
            $packaged = [IO.File]::ReadAllText($asset.Source).Replace("`r`n", "`n")
            if ($installed -ceq $packaged) { continue }
        }
        if ($before -and -not $asset.ModFile -and $before -ne $asset.AllowedOldHash) {
            throw "Found a different runtime file at $relative. Use a fresh offline copy for this version."
        }
        [pscustomobject]@{ Path = $relative; Before = $before; After = $after }
    })
    if ($changes.Count -eq 0) { Write-Host 'The offline copy already has this build.'; return }

    $name = '{0:o}-{1}' -f [DateTime]::UtcNow, [Guid]::NewGuid().ToString('N')
    $backup = [IO.Directory]::CreateDirectory((Join-Path $History ($name.Replace(':', ''))))
    foreach ($entry in $changes) {
        if (-not $entry.Before) { continue }
        $original = Get-OfflinePath $backup "original/$($entry.Path)"
        $bytes = [IO.File]::ReadAllBytes((Get-OfflinePath $Game $entry.Path))
        Write-VerifiedFile $original $bytes $entry.Before ''
    }
    Assert-GameClosed
    $pending = Join-Path $backup.FullName 'pending.json'
    $journal = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $changes -Depth 3))
    Write-VerifiedFile $pending $journal (Get-BytesHash $journal) ''
    try {
        Write-Host "Installing $($changes.Count) files. Recovery files are in $($backup.FullName)"
        foreach ($entry in $changes) {
            $bytes = [IO.File]::ReadAllBytes($Plan[$entry.Path].Source)
            Write-VerifiedFile (Get-OfflinePath $Game $entry.Path) $bytes $entry.After $entry.Before
        }
        [IO.File]::Move($pending, (Join-Path $backup.FullName 'installed.json'))
    } catch {
        $installationError = $_.Exception
        try { Restore-Install $Game $pending }
        catch { throw "Installation failed. $($installationError.Message) Rollback needs attention. $($_.Exception.Message)" }
        throw $installationError
    }
    Write-Host "Installed $($changes.Count) files. Backup $($backup.FullName)"
}

$lock = $null
try {
    foreach ($helperName in @('Offline.ps1', 'ShaderCache.ps1', 'VerifiedDownloads.ps1')) {
        $helper = Join-Path $PSScriptRoot $helperName
        if (-not [IO.File]::Exists($helper)) {
            throw 'Extract the entire MDVR archive into a writable folder, then open INSTALL-MDVR.cmd there.'
        }
        . $helper
    }
    $repo = Split-Path -Parent $PSScriptRoot
    $local = Join-Path $repo '.local'
    $game = Select-InstallGame $GameRoot $repo
    if (-not $game) { exit 0 }
    Write-Host "Offline target $($game.FullName)"
    while (-not $Operation) {
        switch (([string](Read-Host '[1] Install or update   [2] Restore last installation   [Enter] Exit')).Trim()) {
            '1' { $Operation = 'Install' }
            '2' { $Operation = 'Restore' }
            '' { exit 0 }
            default { Write-Warning 'Choose 1 or 2, or press Enter to exit.' }
        }
    }

    Assert-GameClosed
    [void][IO.Directory]::CreateDirectory((Get-OfflinePath $game 'MDVR'))
    $lockPath = Get-OfflinePath $game 'MDVR/installer.lock'
    try { $lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None') }
    catch { throw "Could not lock this offline copy. Close any running installer or second launcher and check that the folder is writable. $($_.Exception.Message)" }
    $history = [IO.Directory]::CreateDirectory((Get-OfflinePath $game 'MDVR/Installations')).FullName
    $prior = @(Get-ChildItem -LiteralPath $history -Directory -Force | Sort-Object Name -Descending)
    foreach ($entry in $prior) { Assert-NoLink $entry }
    $pending = @(foreach ($entry in $prior) { Get-InstallJournal $entry 'pending.json' })
    if ($pending.Count -gt 1) { throw "Multiple interrupted operations were found. Keep the backups at $history and review them before retrying." }
    if ($pending.Count -eq 1) {
        Restore-Install $game $pending[0]
        if ($Operation -ne 'Install' -or -not $ContinueAfterRecovery) {
            Write-Host 'Recovered the interrupted operation. Run INSTALL-MDVR.cmd again to install, update, or roll back an earlier install.'
            exit 0
        }
        Write-Host 'Recovered the interrupted operation. Continuing setup.'
    }
    if ($Operation -eq 'Restore') {
        $last = $prior | ForEach-Object { Get-InstallJournal $_ 'installed.json' } | Select-Object -First 1
        if (-not $last) { throw 'There is no installation to restore in this folder.' }
        Restore-Install $game $last
        exit 0
    }

    $buildProfile = Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'Profile.psd1')
    Assert-MdvrInstallPrerequisites $game $buildProfile
    if (-not [IO.File]::Exists((Join-Path $local 'active-build.txt'))) { throw 'Run BUILD-MDVR.cmd first.' }
    $stage = Join-Path $local "install-stage-$([Guid]::NewGuid().ToString('N'))"
    [void][IO.Directory]::CreateDirectory($stage)
    try {
        $plan = New-InstallPlan $stage $local $buildProfile
        Install-Plan $game $plan $history
    } finally {
        try { Remove-Item -LiteralPath $stage -Recurse -Force }
        catch { Write-Warning "Temporary installation files remain at $stage" }
    }
    try { Save-RememberedOfflineGame $game }
    catch { Write-Warning "The next launcher will ask for the offline folder. $($_.Exception.Message)" }
    Write-Host 'Open LAUNCH-MDVR.cmd and start the offline game once in Off mode to generate the local interop assemblies.'
} catch {
    Write-Error $_.Exception.Message -ErrorAction Continue
    exit 1
} finally {
    if ($lock) { $lock.Dispose() }
}
