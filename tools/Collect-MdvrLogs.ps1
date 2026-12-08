[CmdletBinding()]
param(
    [string]$GameDirectory,
    [string]$OutputPath,
    [ValidateSet('Off', 'Auto-No-HMD', 'Auto-HMD', 'Manual', 'Disconnect', 'Mirror', 'Input', 'Crash')]
    [string]$Scenario,
    [switch]$SnapshotOnly
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Offline.ps1')
$inputSignals = '^UUVR [0-9.]+ trace, UTC start|MDVR input:|MD-DIAG-(17|27|28|39|40|46):|XR (configuration|session|cleanup)|MissingMethodException|GetPinnableReference|AccessViolationException|Exception in IL2CPP-to-Managed'
$privateSignals = 'password|https?://|(?:token|secret|api[_ -]?key|authorization|cookie)\s*[:=]'

function Get-ProcessState {
    param([string]$Phase)
    $names = @('masterduel', 'YgoMaster', 'YgoMasterClient', 'vrserver', 'vrmonitor', 'vrcompositor')
    $runningNames = @(Get-Process -Name $names -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessName)
    foreach ($name in $names) { "$Phase $name = $($runningNames -contains $name)" }
}

function Get-VrSettings {
    param([IO.DirectoryInfo]$Game)
    $section = ''
    $keys = @{
        'General' = 'VR Mode|VR Startup Method|VR Start Delay|Start VR Automatically'
        'Master Duel VR' = 'Automatic VR|Desktop Mirror|Spatial Tracking|Spatial 2D Effects|Render Only Tracking'
    }
    try {
        $configPath = Get-OfflinePath $Game 'BepInEx/config/raicuparta.uuvr-legacy.cfg'
        if (-not [IO.File]::Exists($configPath)) {
            'UUVR configuration is missing. VR Mode defaults to Off.'
            return
        }
        $lines = Get-Content -LiteralPath $configPath
    } catch {
        "Could not read the UUVR configuration ($($_.Exception.GetType().Name))."
        return
    }
    foreach ($line in $lines) {
        if ($line -match '^\s*\[([^\]]+)\]\s*$') { $section = $Matches[1]; continue }
        if ($keys.ContainsKey($section) -and $line -match ('^\s*(' + $keys[$section] + ')\s*=\s*([a-z0-9.]+)\s*$')) {
            "[$section] $($Matches[1]) = $($Matches[2])"
        }
    }
}

function Get-YgoMasterState {
    param([IO.DirectoryInfo]$Game)
    try {
        [void](Read-LocalClientSettings $Game)
        'YgoMaster client settings passed the offline launch check.'
    } catch {
        'YgoMaster client settings failed the offline launch check. Check the launcher message for details.'
    }
}

function Protect-LogLine([string]$Line, [string]$Root, [int]$MaxLength = 65536) {
    if ($Line -match $privateSignals) { return }
    $clean = $Line -replace [regex]::Escape($Root), '<game>'
    if ($env:USERPROFILE) { $clean = $clean -replace [regex]::Escape($env:USERPROFILE), '<profile>' }
    $clean = ($clean -replace '(?i)(?:[a-z]:[\\/]|\\\\[^<>|"''\s\\/]+[\\/])[^<>|"''\r\n;]*', '<path>').Trim()
    if ($clean.Length -gt $MaxLength) { $clean = $clean.Substring(0, $MaxLength) + ' [line shortened]' }
    $clean
}

function Read-RecentLogLines([string]$Path) {
    $stream = [IO.File]::Open($Path, 'Open', 'Read', ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    $reader = $null
    try {
        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8, $true)
        $length = $stream.Length
        if ($length -gt 2MB) {
            # Detect any BOM first. Align the seek for UTF-16/32 logs and skip the partial line.
            [void]$reader.Peek()
            $offset = $length - 2MB
            $reader.DiscardBufferedData()
            $stream.Position = $offset - ($offset % 4)
            [void]$reader.ReadLine()
        }
        while ($null -ne ($line = $reader.ReadLine())) { $line }
    } finally {
        if ($reader) { $reader.Dispose() } else { $stream.Dispose() }
    }
}

function Get-LogSignals {
    param([string]$Label, [string]$Path, [IO.DirectoryInfo]$Game, [DateTime]$SinceUtc, [switch]$SharedPath)
    "[$Label]"
    try {
        if (-not $SharedPath) { $Path = Get-OfflinePath $Game $Path }
        if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { 'Missing'; return }
        if ((Get-Item -LiteralPath $Path).LastWriteTimeUtc -lt $SinceUtc) { 'The file was last updated before the test'; return }
        if ($Label -eq 'UUVR') {
            $header = Get-Content -LiteralPath $Path -TotalCount 1
            if ($header -match '^UUVR [0-9.]+ trace, UTC start [0-9T:Z.+-]+$') { $header }
        }
        $signals = 'UUVR (preloader|OFF|XR session|cleanup|initialization failed|trace file)|XR (startup|configuration|session|opening|provider|stopped|cleanup|render pose)|Desktop mirror|MD camera restoration|display subsystem running|MD-DIAG-02: (display|input|invoking)|MD-DIAG-17: (direct UI pointer stopped|native OpenVR|game not foreground|OpenVR input unavailable|invalid HMD pose|no right controller role|invalid tracking)|MD-DIAG-21: (ordered|UI compositor restor|stack)|MD-DIAG-27: spatial marker error|MD-DIAG-35: AUTO START COMPLETE|MD-DIAG-38: shader protected|MD-DIAG-46: (draw shortcut|native match)|MD-DIAG-50: (ScreenFiller|Solo)|View (pinned|unpinned)|Could not pin the spectator view|BepInEx 6\.|Running under Unity|Runtime version|Chainloader startup complete|Initializing Il2CppInterop|Method unstripping failed|MissingMethodException|GetPinnableReference|AccessViolationException|VerificationException|fatal error|Crash detected'
        if ($Scenario -eq 'Input') { $signals += '|MDVR input:|MD-DIAG-28: (inventory|trigger down|release without click)|MD-DIAG-39: scroll inventory' }
        Read-RecentLogLines $Path |
            Where-Object { $_ -match $signals -and $_ -notmatch $privateSignals } |
            Select-Object -Last 120 |
            ForEach-Object { Protect-LogLine $_ $Game.FullName 4096 }
    } catch {
        "Could not read the log ($($_.Exception.GetType().Name))."
    }
}

function Export-InputLog([string]$Path, [string]$Label, [IO.DirectoryInfo]$Game, [string]$OutputPath, [DateTime]$SinceUtc) {
    $stem = [IO.Path]::GetFileNameWithoutExtension($OutputPath)
    $encoding = [Text.UTF8Encoding]::new($false)
    $newlineBytes = $encoding.GetByteCount([Environment]::NewLine)
    $limit = 20MB
    $part = 0
    $written = 0
    $source = $reader = $writer = $null
    try {
        $Path = Get-OfflinePath $Game $Path
        if (-not [IO.File]::Exists($Path) -or [IO.File]::GetLastWriteTimeUtc($Path) -lt $SinceUtc) { return }
        $source = [IO.File]::Open($Path, 'Open', 'Read', ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $reader = [IO.StreamReader]::new($source, $encoding, $true)
        while ($null -ne ($line = $reader.ReadLine())) {
            if ($line -notmatch $inputSignals) { continue }
            $clean = Protect-LogLine $line $Game.FullName
            if (-not $clean) { continue }
            $size = $encoding.GetByteCount($clean) + $newlineBytes
            if (-not $writer -or $written + $size -gt $limit) {
                if ($writer) { $writer.Dispose(); $writer = $null }
                $part++
                $name = '{0}-{1}-{2:000}.txt' -f $stem, $Label, $part
                $destination = Join-Path ([IO.Path]::GetDirectoryName($OutputPath)) $name
                $stream = [IO.File]::Open($destination, 'CreateNew', 'Write', 'Read')
                try { $writer = [IO.StreamWriter]::new($stream, $encoding) }
                catch { $stream.Dispose(); throw }
                $written = 0
                $name
            }
            $writer.WriteLine($clean)
            $written += $size
            if ($clean -match 'MDVR input: F8 (snapshot|complete)') { "$name $clean" }
        }
        if ($part -eq 0) { "No matching input lines were found in the $Label log." }
        if ($writer) { $writer.Flush() }
    } catch {
        "The $Label export was incomplete ($($_.Exception.GetType().Name))."
    } finally {
        try { if ($writer) { $writer.Dispose() } }
        catch { "The last $Label detail file could not be finalized ($($_.Exception.GetType().Name))." }
        finally { if ($reader) { $reader.Dispose() } elseif ($source) { $source.Dispose() } }
    }
}

function Get-ApplicationCrashes {
    param([IO.DirectoryInfo]$Game, [DateTime]$SinceUtc)
    if (-not (Get-Command Get-WinEvent -ErrorAction SilentlyContinue)) { return }
    $events = @(Get-WinEvent -FilterHashtable @{
        LogName = 'Application'; Id = 1000; StartTime = $SinceUtc.ToLocalTime()
    } -MaxEvents 40 -ErrorAction SilentlyContinue)
    foreach ($event in $events) {
        $data = @{}
        try { $eventData = ([xml]$event.ToXml()).Event.EventData.Data }
        catch { continue }
        foreach ($field in $eventData) {
            if ($field.Name) { $data[$field.Name] = $field.'#text' }
        }
        if ($data['AppName'] -notmatch '^(masterduel|YgoMaster|YgoMasterClient)\.exe$') { continue }
        $relative = if ($data['AppName'] -eq 'masterduel.exe') { 'masterduel.exe' } else { "YgoMaster/$($data['AppName'])" }
        if ($data['AppPath'] -ne (Join-Path $Game.FullName $relative)) { continue }
        $module = [IO.Path]::GetFileName([string]$data['ModuleName'])
        "Crash $($event.TimeCreated.ToString('s')) $($data['AppName']) module=$module code=$($data['ExceptionCode'])"
    }
}

function Open-NewReport([string]$Path) {
    $provider = $null
    $drive = $null
    $fullPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path, [ref]$provider, [ref]$drive)
    $name = [IO.Path]::GetFileName($fullPath)
    if ($provider.Name -ne 'FileSystem' -or [IO.Path]::GetExtension($name) -ne '.txt' -or
        $name.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or
        $name -match '^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\.') {
        throw 'Choose a new .txt file on the file system for -OutputPath.'
    }
    if (-not [IO.Directory]::Exists([IO.Path]::GetDirectoryName($fullPath))) {
        throw 'Choose an existing folder for the report.'
    }
    try {
        $stream = [IO.File]::Open($fullPath, 'CreateNew', 'Write', 'Read')
    } catch {
        if ([IO.File]::Exists($fullPath) -or [IO.Directory]::Exists($fullPath)) {
            throw 'The report path is already in use. Choose a new .txt filename.'
        }
        throw
    }
    [pscustomobject]@{ Path = $fullPath; Stream = $stream }
}

try {
    if (-not $GameDirectory) {
        $remembered = $null
        try { $remembered = Get-RememberedOfflineGame } catch { Write-Host 'Choose the moved offline folder again.' }
        if ($remembered) { Write-Host "Last offline copy $($remembered.FullName)" }
        $GameDirectory = Read-Host 'Paste the offline game folder, or press Enter to use the remembered copy'
        if (-not $GameDirectory -and $remembered) { $GameDirectory = $remembered.FullName }
    }
    $game = Get-OfflineGameFolder $GameDirectory
    if (-not $Scenario) {
        Write-Host 'Available scenarios Off, Auto-No-HMD, Auto-HMD, Manual, Disconnect, Mirror, Input, Crash'
        $Scenario = ([string](Read-Host 'Scenario')).Trim()
        if ($Scenario -notin @('Off', 'Auto-No-HMD', 'Auto-HMD', 'Manual', 'Disconnect', 'Mirror', 'Input', 'Crash')) {
            throw 'Choose a scenario from the list.'
        }
    }

    $startUtc = [DateTime]::UtcNow
    if ($SnapshotOnly -or $Scenario -eq 'Crash') { $startUtc = $startUtc.AddMinutes(-20) }
    $before = @(Get-ProcessState 'Before')
    if (-not $SnapshotOnly -and $Scenario -ne 'Crash') {
        [void](Read-LocalClientSettings $game)
        Write-Host 'Reproduce the issue in your offline YgoMaster copy and keep this window open.'
        if ($Scenario -eq 'Input') { Write-Host 'Point at the control and press F8 to record the controls on screen.' }
        [void](Read-Host 'Press Enter when the test ends or the game closes')
    }
    $after = @(Get-ProcessState 'After')

    $report = @(
        'Master Duel VR diagnostic report'
        "Scenario = $Scenario"
        "UTC time window = $($startUtc.ToString('o')) / $([DateTime]::UtcNow.ToString('o'))"
        "System = $([Environment]::OSVersion.VersionString)"
        Get-YgoMasterState $game
        Get-VrSettings $game
        try {
            $bootConfig = Get-OfflinePath $game 'masterduel_Data/boot.config'
            if ([IO.File]::Exists($bootConfig)) {
                foreach ($key in @('xr-pre-init-library', 'xr-enabled', 'vr-enabled')) {
                    $bootValue = Select-String -LiteralPath $bootConfig -Pattern ('^\s*' + $key + '\s*=\s*([a-z0-9._-]+)\s*$') |
                        Select-Object -First 1
                    if ($bootValue) { "Unity boot $key = $($bootValue.Matches[0].Groups[1].Value)" }
                }
            }
        } catch {
            "Could not read the Unity boot configuration ($($_.Exception.GetType().Name))."
        }
        $before
        $after
        foreach ($relative in @(
            'UnityPlayer.dll',
            'BepInEx/core/BepInEx.Unity.IL2CPP.dll',
            'BepInEx/core/Il2CppInterop.Common.dll',
            'BepInEx/core/Il2CppInterop.Generator.dll',
            'BepInEx/core/Il2CppInterop.HarmonySupport.dll',
            'BepInEx/core/Il2CppInterop.Runtime.dll',
            'BepInEx/patchers/UUVR/Uuvr.Patcher.dll',
            'BepInEx/plugins/UUVR/Uuvr.dll',
            'BepInEx/plugins/UUVR/mdvr-uberpost-alpha.bundle',
            'masterduel_Data/Plugins/XRSDKOpenVR.dll',
            'masterduel_Data/Plugins/openvr_api.dll')) {
            try {
                $path = Get-OfflinePath $game $relative
                if ([IO.File]::Exists($path)) {
                    $file = Get-Item -LiteralPath $path
                    Protect-LogLine "$relative version=$($file.VersionInfo.ProductVersion) sha256=$((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash)" $game.FullName
                } else {
                    "$relative missing"
                }
            } catch {
                "Could not read $relative ($($_.Exception.GetType().Name))."
            }
        }
        Get-LogSignals 'UUVR' 'BepInEx/plugins/UUVR/uuvr-trace.log' $game $startUtc
        Get-LogSignals 'BepInEx' 'BepInEx/LogOutput.log' $game $startUtc
        if ($Scenario -eq 'Mirror') {
            Get-LogSignals 'Launcher' 'MDVR/Log/launcher.log' $game $startUtc
        }
        if ($env:USERPROFILE) {
            $player = Join-Path $env:USERPROFILE 'AppData/LocalLow/Konami Digital Entertainment Co., Ltd_/masterduel/Player.log'
            Get-LogSignals 'Unity Player (shared with other copies)' $player $game $startUtc -SharedPath
        }
        Get-ApplicationCrashes $game $startUtc
    )
    if ($OutputPath) {
        $reportFile = Open-NewReport $OutputPath
    } else {
        $name = 'MDVR-Report-{0}-{1}-{2}.txt' -f $Scenario, (Get-Date -Format 'yyyyMMdd-HHmmss'), [Guid]::NewGuid().ToString('N').Substring(0, 8)
        try {
            $documents = [Environment]::GetFolderPath('MyDocuments')
            if (-not $documents) { throw 'Documents is unavailable.' }
            $reportFile = Open-NewReport (Join-Path $documents $name)
        } catch {
            $reportFile = Open-NewReport (Join-Path ([IO.Path]::GetTempPath()) $name)
            Write-Host 'Documents is unavailable for this report. Saving to the system temporary folder.'
        }
    }
    $writer = $null
    try {
        $writer = [IO.StreamWriter]::new($reportFile.Stream, [Text.UTF8Encoding]::new($true))
        foreach ($line in $report) { $writer.WriteLine([string]$line) }
        $writer.Flush()
        if ($Scenario -eq 'Input') {
            $writer.WriteLine('[Input details, up to 20 MiB per file]')
            Export-InputLog 'BepInEx/plugins/UUVR/uuvr-trace.log' 'UUVR' $game $reportFile.Path $startUtc |
                ForEach-Object { $writer.WriteLine($_); Write-Host $_ }
            Export-InputLog 'BepInEx/LogOutput.log' 'BepInEx' $game $reportFile.Path $startUtc |
                ForEach-Object { $writer.WriteLine($_); Write-Host $_ }
        }
    } finally {
        if ($writer) { $writer.Dispose() } else { $reportFile.Stream.Dispose() }
    }
    Write-Host "Report saved to $($reportFile.Path). Review it before sharing."
} catch {
    Write-Error $_.Exception.Message -ErrorAction Continue
    exit 1
}
