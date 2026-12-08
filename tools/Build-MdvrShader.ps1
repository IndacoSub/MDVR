[CmdletBinding(DefaultParameterSetName = 'Build')]
param(
    [Parameter(ParameterSetName = 'Build')][string]$UnityEditor,
    [Parameter(Mandatory, ParameterSetName = 'Import')][string]$ExistingBundle,
    [Parameter(Mandatory, ParameterSetName = 'Check')][switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'

function Get-LocalFile([string]$Path) {
    $expanded = [Environment]::ExpandEnvironmentVariables((Remove-PathQuotes $Path))
    $file = Get-Item -LiteralPath $expanded
    if ($file -isnot [IO.FileInfo]) { throw "Choose a file. $expanded" }
    $file
}

function Get-UnityEditorVersion([string]$Editor) {
    $versionPattern = '^\s*(?:Unity(?: Editor)? version:\s*)?([0-9]+\.[0-9]+\.[0-9]+[abfp][0-9]+)(?:\s|$)'
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($Editor).ProductVersion
    if ($productVersion -match $versionPattern) { return $Matches[1] }
    # Unity's version command exits without opening a project or starting the Editor.
    $reported = @(& $Editor -version -logFile - | Select-String -Pattern $versionPattern)
    if ($LASTEXITCODE -eq 0 -and $reported.Count) { $reported[0].Matches[0].Groups[1].Value }
}

function Find-UnityEditor([string]$Requested, [string]$Version) {
    if ($Requested) {
        $editor = Get-LocalFile $Requested
        if ($editor.Name -ne 'Unity.exe') { throw 'Provide the path to the Unity Editor executable (Unity.exe).' }
        if ((Get-UnityEditorVersion $editor.FullName) -ne $Version) {
            throw "The selected Unity.exe could not be verified as Editor $Version. Choose the exact Editor version."
        }
        return $editor.FullName
    }

    foreach ($programFiles in @($env:ProgramW6432, $env:ProgramFiles) | Select-Object -Unique) {
        if (-not $programFiles) { continue }
        foreach ($relative in @("Unity/Hub/Editor/$Version/Editor/Unity.exe", "Unity $Version/Editor/Unity.exe", 'Unity/Editor/Unity.exe')) {
            $candidate = Join-Path $programFiles $relative
            if ([IO.File]::Exists($candidate) -and (Get-UnityEditorVersion $candidate) -eq $Version) { return $candidate }
        }
    }
    throw "Unity Editor $Version was not found. Install and activate that version in Unity Hub, or run BUILD-MDVR-SHADER.cmd -UnityEditor with its full Unity.exe path."
}

$repo = Split-Path -Parent $PSScriptRoot
$local = Join-Path $repo '.local'
$log = Join-Path $repo 'mdvr-shader-build.log'
$buildLock = $null
try {
    . (Join-Path $PSScriptRoot 'Offline.ps1')
    . (Join-Path $PSScriptRoot 'ShaderCache.ps1')
    $buildProfile = Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'Profile.psd1')
    $bundle = Get-MdvrShaderPath $buildProfile
    if ($PSCmdlet.ParameterSetName -eq 'Check') {
        if ((Get-VerifiedShaderHash $bundle) -or (Get-VerifiedShaderHash (Get-LegacyMdvrShaderPath $local))) { exit 0 }
        exit 2
    }
    if (-not $ExistingBundle -and (Get-OrMigrateShaderHash $bundle $local)) {
        Write-Host "Shader bundle already built and verified. $bundle"
        exit 0
    }

    $directory = [IO.Directory]::CreateDirectory((Split-Path -Parent $bundle)).FullName
    try { $buildLock = [IO.File]::Open((Join-Path $directory 'build.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] { throw 'The shader cache could not be locked. Close any other shader build or import and retry.' }

    if ($ExistingBundle) {
        [void](Import-ShaderBundle (Get-LocalFile $ExistingBundle).FullName $bundle)
        Write-Host "Shader bundle imported and verified. $bundle"
        exit 0
    }
    if (Get-OrMigrateShaderHash $bundle $local) {
        Write-Host "Shader bundle already built and verified. $bundle"
        exit 0
    }

    $version = $buildProfile.Unity
    $project = Join-Path $repo 'shader-builder'
    $projectVersion = Join-Path $project 'ProjectSettings/ProjectVersion.txt'
    if (-not [IO.File]::Exists((Join-Path $project 'Assets/Editor/BuildMdvrShader.cs')) -or
        -not [IO.File]::Exists((Join-Path $project 'Packages/manifest.json')) -or
        -not [IO.File]::Exists($projectVersion)) {
        throw 'The shader project is incomplete. Extract the entire MDVR source ZIP.'
    }
    if ([IO.File]::ReadAllLines($projectVersion) -notcontains "m_EditorVersion: $version") {
        throw "The shader project version changed. Extract a fresh copy of the shader-builder folder for Unity $version."
    }
    $editor = Find-UnityEditor $UnityEditor $version
    Write-Host "Building the shader with Unity $version. Log $log"
    & $editor -batchmode -quit -buildTarget Win64 -projectPath $project -executeMethod BuildMdvrShader.Build -logFile - |
        Tee-Object -LiteralPath $log
    $unityExit = $LASTEXITCODE
    if ($unityExit -ne 0) {
        throw "Unity exited with code $unityExit. Close other Editors using this project and check the license and build log. $log"
    }
    if (-not (Get-VerifiedShaderHash $bundle)) { throw "Unity did not publish a verified shader bundle and receipt. See $log" }
    Write-Host "Shader bundle built and verified. $bundle"
} catch {
    Write-Error $_.Exception.Message -ErrorAction Continue
    exit 1
} finally {
    if ($buildLock) { $buildLock.Dispose() }
}
