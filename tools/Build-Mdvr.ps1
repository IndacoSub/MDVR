param([switch]$IfNeeded)

$ErrorActionPreference = 'Stop'
$buildLock = $null
$build = $null
$published = $false

function Get-BuildFileManifest([string]$Root, [IO.FileInfo[]]$Files) {
    $prefix = $Root.TrimEnd([char[]]'/\') + [IO.Path]::DirectorySeparatorChar
    $entries = foreach ($file in $Files | Sort-Object FullName) {
        $relative = $file.FullName.Substring($prefix.Length).Replace('\', '/')
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        "$hash  $relative"
    }
    $entries -join "`n"
}

function Get-BuildInputManifest([string]$Repo, [string]$Source) {
    $inputs = @(
        Get-ChildItem -LiteralPath $Source -File -Recurse -Force
        foreach ($relative in @('nuget.config', 'tools/Profile.psd1', 'tools/Build-Mdvr.ps1', 'tools/VerifiedDownloads.ps1')) {
            Get-Item -LiteralPath (Join-Path $Repo $relative) -Force
        }
    )
    Get-BuildFileManifest $Repo $inputs
}

try {
    . (Join-Path $PSScriptRoot 'VerifiedDownloads.ps1')
    $buildProfile = Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'Profile.psd1')
    $repo = Split-Path -Parent $PSScriptRoot
    $local = Join-Path $repo '.local'
    $source = Join-Path $repo 'source'
    $projects = @('Uuvr/Uuvr.csproj', 'Uuvr.Patcher/Uuvr.Patcher.csproj')
    foreach ($project in $projects) {
        if (-not [IO.File]::Exists((Join-Path $source $project))) {
            throw 'The source files are missing. Extract the entire MDVR ZIP before running BUILD-MDVR.cmd.'
        }
    }

    [void][IO.Directory]::CreateDirectory($local)
    try { $buildLock = [IO.File]::Open((Join-Path $local 'build.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] { throw "Could not lock the build folder. Close any other build windows and retry. $($_.Exception.Message)" }

    $receipt = Join-Path $local 'active-build.txt'
    $inputManifest = Get-BuildInputManifest $repo $source
    if ($IfNeeded -and [IO.File]::Exists($receipt)) {
        $cachedId = [IO.File]::ReadAllText($receipt).Trim()
        if ($cachedId -cmatch '^[a-f0-9]{32}$') {
            $cachedBuild = Join-Path $local "builds/$cachedId"
            $cachedInputs = Join-Path $cachedBuild 'inputs.sha256'
            $cachedOutputs = Join-Path $cachedBuild 'outputs.sha256'
            $cachedOutput = Join-Path $cachedBuild 'output'
            if ([IO.File]::Exists($cachedInputs) -and [IO.File]::Exists($cachedOutputs) -and
                [IO.Directory]::Exists($cachedOutput) -and [IO.File]::ReadAllText($cachedInputs) -ceq $inputManifest) {
                $files = @(Get-ChildItem -LiteralPath $cachedOutput -File -Recurse -Force)
                $outputManifest = Get-BuildFileManifest $cachedOutput $files
                if ($outputManifest -and $outputManifest -ceq [IO.File]::ReadAllText($cachedOutputs)) {
                    Write-Host 'Plugin and patcher already built. Source and output checksums match.'
                    return
                }
            }
        }
    }

    $dotnetCandidates = @(Get-Command dotnet -All -CommandType Application -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source)
    foreach ($programFiles in @($env:ProgramW6432, $env:ProgramFiles)) {
        if ($programFiles) { $dotnetCandidates += Join-Path $programFiles 'dotnet/dotnet.exe' }
    }
    $dotnetCandidates = @($dotnetCandidates | Where-Object { [IO.File]::Exists($_) } | Select-Object -Unique)
    $dotnet = $null
    foreach ($candidate in $dotnetCandidates) {
        try { $sdks = & $candidate --list-sdks }
        catch {
            Write-Warning "Could not check installed SDKs using $candidate. $($_.Exception.Message)"
            continue
        }
        if ($LASTEXITCODE -eq 0 -and $sdks -match '^(?:[89]|[1-9][0-9]+)\.[0-9]+\.[0-9]+\s+\[') {
            $dotnet = $candidate
            break
        }
    }
    if (-not $dotnet) {
        $reason = if ($dotnetCandidates.Count) {
            'dotnet is present, but no usable .NET SDK 8 or later was found.'
        } else {
            'dotnet was not found on PATH or in the standard installation folders.'
        }
        throw @"
$reason
Download the .NET 8 SDK Windows x64 installer from https://dotnet.microsoft.com/en-us/download/dotnet/8.0
Run the SDK installer, then reopen BUILD-MDVR.cmd. This build requires the SDK.
"@
    }
    Write-Host "Using .NET SDK from $dotnet"

    $id = [Guid]::NewGuid().ToString('N')
    $build = Join-Path $local "builds/$id"
    [void][IO.Directory]::CreateDirectory($build)
    $archive = Get-VerifiedArchive $buildProfile.Source (Join-Path $local 'downloads')
    Expand-VerifiedArchive $archive $build
    $upstream = Join-Path $build "uuvr-standalone-$($buildProfile.UpstreamCommit)"
    $output = Join-Path $build 'output'

    foreach ($directory in @('Uuvr', 'Uuvr.Patcher')) {
        foreach ($entry in Get-ChildItem -LiteralPath (Join-Path $source $directory)) {
            Copy-Item -LiteralPath $entry.FullName -Destination (Join-Path $upstream $directory) -Recurse -Force
        }
    }
    Copy-Item -LiteralPath (Join-Path $repo 'nuget.config') -Destination $upstream -Force

    Push-Location -LiteralPath $upstream
    try {
        foreach ($project in $projects) {
            Write-Host "Restoring packages and building $project"
            & $dotnet build $project -c legacy-il2cpp --no-incremental "-p:UuvrOutputRoot=$output"
            if ($LASTEXITCODE -ne 0) { throw "Build failed for $project (exit $LASTEXITCODE). Check the first build error above." }
        }
    } finally { Pop-Location }

    $requiredOutput = @(
        'plugins/Uuvr.dll'
        'patchers/Uuvr.Patcher.dll'
        'patchers/AssetsTools.NET.dll'
        'patchers/CopyToGame/Plugins/x64/openvr_api.dll'
        'patchers/CopyToGame/Plugins/x64/XRSDKOpenVR.dll'
        'patchers/CopyToGame/Data/StreamingAssets/SteamVR/actions.json'
        'patchers/CopyToGame/Data/UnitySubsystems/XRSDKOpenVR/UnitySubsystemsManifest.json'
    )
    foreach ($relative in $requiredOutput) {
        $file = [IO.FileInfo]::new((Join-Path $output $relative))
        if (-not $file.Exists -or $file.Length -eq 0) { throw "The build output is missing or empty. $relative" }
    }
    if ((Get-BuildInputManifest $repo $source) -cne $inputManifest) {
        throw 'The build inputs changed during compilation. Run the build again.'
    }
    $builtFiles = @(Get-ChildItem -LiteralPath $output -File -Recurse -Force)
    [IO.File]::WriteAllText((Join-Path $build 'inputs.sha256'), $inputManifest)
    [IO.File]::WriteAllText((Join-Path $build 'outputs.sha256'), (Get-BuildFileManifest $output $builtFiles))
    $temporary = Join-Path $local "active-build-$id.tmp"
    try {
        [IO.File]::WriteAllText($temporary, $id)
        if ([IO.File]::Exists($receipt)) { [IO.File]::Replace($temporary, $receipt, [NullString]::Value) }
        else { [IO.File]::Move($temporary, $receipt) }
        $published = $true
    } finally { [IO.File]::Delete($temporary) }
    Write-Host "Plugin and patcher built in $output"
    Write-Host 'With the Unity shader bundle built, open INSTALL-MDVR.cmd.'
} catch {
    Write-Error $_.Exception.Message -ErrorAction Continue
    if ($local -and [IO.File]::Exists((Join-Path $local 'active-build.txt'))) {
        Write-Host 'The installer still points to the last successful DLL build.'
    }
    exit 1
} finally {
    if ($build -and -not $published -and [IO.Directory]::Exists($build)) {
        try { Remove-Item -LiteralPath $build -Recurse -Force -ErrorAction Stop }
        catch { Write-Warning "Temporary build files remain in $build" }
    }
    if ($buildLock) { $buildLock.Dispose() }
}
