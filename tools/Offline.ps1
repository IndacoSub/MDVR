function Assert-NoLink([IO.FileSystemInfo]$Item) {
    if ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Choose a local offline folder. A symlink or junction was found at $($Item.FullName)"
    }
}

function Assert-LocalDirectory([IO.DirectoryInfo]$Directory) {
    $root = $Directory.Root.FullName
    if ($root.StartsWith('\\') -or ($env:OS -eq 'Windows_NT' -and [IO.DriveInfo]::new($root).DriveType -eq 'Network')) {
        throw "Choose a folder on a local drive. $($Directory.FullName)"
    }
    for ($folder = $Directory; $folder; $folder = $folder.Parent) { Assert-NoLink $folder }
}

function Get-OfflinePath([IO.DirectoryInfo]$Game, [string]$RelativePath) {
    $path = $Game.FullName
    foreach ($segment in $RelativePath.Split('/')) {
        if ($segment -notmatch '^[A-Za-z0-9_.-]+$' -or $segment.EndsWith('.') -or
            $segment -match '^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') {
            throw "Invalid path inside the offline copy. $RelativePath"
        }
        $path = Join-Path $path $segment
        try { $item = Get-Item -LiteralPath $path -Force -ErrorAction Stop }
        catch [System.Management.Automation.ItemNotFoundException] { continue }
        Assert-NoLink $item
    }
    $path
}

function Remove-PathQuotes([string]$Path) {
    $value = $Path.Trim()
    if ($value.Length -ge 2 -and ($value[0] -eq '"' -or $value[0] -eq "'") -and $value[0] -eq $value[$value.Length - 1]) {
        return $value.Substring(1, $value.Length - 2)
    }
    $value
}

function Get-OfflineGameFolder([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'Choose your offline YgoMaster game folder.' }
    $selection = Remove-PathQuotes $Path
    if ($selection.StartsWith('\\') -or $selection.StartsWith('//')) { throw 'Choose the offline copy on a local drive.' }
    try { $game = Get-Item -LiteralPath $selection -Force -ErrorAction Stop }
    catch [System.Management.Automation.ItemNotFoundException] { throw "That folder could not be found. Choose the offline copy again. $selection" }
    if ($game -isnot [IO.DirectoryInfo]) { throw 'Choose the folder containing masterduel.exe.' }
    Assert-LocalDirectory $game
    for ($folder = $game; $folder; $folder = $folder.Parent) {
        if ($folder.Name -eq 'steamapps') { throw 'This is a Steam library folder. Choose the separate YgoMaster copy.' }
    }
    if ([IO.File]::Exists((Get-OfflinePath $game 'MDVR-COPY-INCOMPLETE.flag'))) {
        throw 'The offline copy is incomplete. Finish copying the game or use a verified offline copy.'
    }
    if (-not [IO.File]::Exists((Get-OfflinePath $game 'masterduel.exe'))) {
        throw 'Choose the offline folder that contains masterduel.exe and masterduel_Data. If you selected YgoMaster, choose its parent folder.'
    }
    foreach ($relative in @('YgoMaster/YgoMaster.exe', 'YgoMaster/YgoMasterClient.exe')) {
        if (-not [IO.File]::Exists((Get-OfflinePath $game $relative))) {
            throw "$relative is missing. Extract YgoMaster into the offline game folder as shown in the README. Check for an extra nested YgoMaster folder."
        }
    }
    if (-not [IO.Directory]::Exists((Get-OfflinePath $game 'masterduel_Data'))) { throw 'masterduel_Data is missing from the offline copy.' }
    $game
}

function Assert-NoPendingInstallation([IO.DirectoryInfo]$Game) {
    $history = Get-OfflinePath $Game 'MDVR/Installations'
    if ([IO.File]::Exists($history)) { throw "Expected an installation history folder at $history" }
    if (-not [IO.Directory]::Exists($history)) { return }
    foreach ($folder in Get-ChildItem -LiteralPath $history -Directory -Force -ErrorAction Stop) {
        Assert-NoLink $folder
        $pending = Join-Path $folder.FullName 'pending.json'
        try { $null = Get-Item -LiteralPath $pending -Force -ErrorAction Stop }
        catch [System.Management.Automation.ItemNotFoundException] { continue }
        throw 'An MDVR installation or restore was interrupted. Open INSTALL-MDVR.cmd for this folder to recover it before launching.'
    }
}

function Assert-GameClosed {
    $running = @(Get-Process -Name masterduel,YgoMaster,YgoMasterClient -ErrorAction SilentlyContinue)
    if ($running.Count) {
        throw 'Close Master Duel, YgoMaster and YgoMasterClient, then try again.'
    }
}

function Assert-GameRuntimeFiles([IO.DirectoryInfo]$Game) {
    foreach ($relative in @('UnityPlayer.dll', 'GameAssembly.dll', 'masterduel_Data/il2cpp_data/Metadata/global-metadata.dat',
            'masterduel_Data/Plugins/x86_64/duel.dll')) {
        $file = [IO.FileInfo]::new((Get-OfflinePath $Game $relative))
        if (-not $file.Exists -or $file.Length -eq 0) {
            throw "$relative is missing or empty. Finish copying the Master Duel files from Steam to the offline folder."
        }
    }
}

function Assert-MdvrInstallPrerequisites([IO.DirectoryInfo]$Game, [hashtable]$BuildProfile) {
    Assert-GameRuntimeFiles $Game
    $player = Get-Item -LiteralPath (Get-OfflinePath $Game 'UnityPlayer.dll') -Force
    $version = $player.VersionInfo.ProductVersion
    if (-not $version) { throw 'Could not read the Unity version from UnityPlayer.dll. Copy a complete Windows Steam installation.' }
    if ($version -notmatch ('^' + [regex]::Escape($BuildProfile.Unity) + '(?:\s|$)')) {
        throw "This build targets Unity $($BuildProfile.Unity). The selected game reports '$version'."
    }
    $loader = [IO.FileInfo]::new((Get-OfflinePath $Game 'YgoMaster/YgoMasterLoader.dll'))
    if (-not $loader.Exists -or $loader.Length -eq 0) {
        throw 'YgoMasterLoader.dll is missing or empty. Extract YgoMaster v1.81 as shown in the README.'
    }
    [void](Read-LocalClientSettings $Game)
}

function Get-ExistingHash([string]$Path) {
    if ([IO.File]::Exists($Path)) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
    if ([IO.Directory]::Exists($Path)) { throw "Expected a file at $Path" }
    ''
}

function Get-BytesHash([byte[]]$Bytes) {
    $stream = [IO.MemoryStream]::new($Bytes)
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
}

function Write-VerifiedFile([string]$Path, [byte[]]$Bytes, [string]$Hash, [string]$PreviousHash) {
    $parent = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    $temp = Join-Path $parent.FullName ".mdvr-$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::WriteAllBytes($temp, $Bytes)
        if ((Get-ExistingHash $temp) -ne $Hash) { throw "SHA-256 verification failed for $Path" }
        if ((Get-ExistingHash $Path) -ne $PreviousHash) { throw "The file changed during the operation. $Path" }

        if ($PreviousHash) { [IO.File]::Replace($temp, $Path, [NullString]::Value) }
        else { [IO.File]::Move($temp, $Path) }

        if ((Get-ExistingHash $Path) -ne $Hash) { throw "Final verification failed for $Path" }
    } finally {
        try { [IO.File]::Delete($temp) }
        catch { Write-Warning "A temporary file remains at $temp" }
    }
}

function Get-RememberedOfflineFile {
    $userData = [Environment]::GetFolderPath('LocalApplicationData')
    if ($userData) { Join-Path $userData 'MDVR/offline-folder.txt' }
}

function Get-RememberedOfflineGame {
    $file = Get-RememberedOfflineFile
    if ($file -and [IO.File]::Exists($file)) { Get-OfflineGameFolder ([IO.File]::ReadAllText($file)) }
}

function Save-RememberedOfflineGame([IO.DirectoryInfo]$Game) {
    $file = Get-RememberedOfflineFile
    if (-not $file) { return }
    $bytes = [Text.Encoding]::UTF8.GetBytes($Game.FullName)
    $hash = Get-BytesHash $bytes
    $previous = Get-ExistingHash $file
    if ($previous -ne $hash) { Write-VerifiedFile $file $bytes $hash $previous }
}

function Get-InstallGame([string]$Path, [string]$Repo) {
    $game = Get-OfflineGameFolder $Path
    if ($game.FullName -eq $Repo -or $game.FullName.StartsWith($Repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Keep the offline game copy outside the source repository.'
    }
    $game
}

function Select-InstallGame([string]$Path, [string]$Repo) {
    if ($Path) { return (Get-InstallGame $Path $Repo) }
    $remembered = $null
    try { $remembered = Get-RememberedOfflineGame } catch { Write-Host 'Choose the moved offline folder again.' }
    if ($remembered) { Write-Host "Last offline copy $($remembered.FullName)" }
    while ($true) {
        $defaultFolder = if ($remembered) { 'use the remembered copy' } else { 'exit' }
        $selection = Read-Host "Paste the offline game folder, or press Enter to $defaultFolder"
        if ([string]::IsNullOrWhiteSpace($selection)) {
            if (-not $remembered) { return }
            $selection = $remembered.FullName
        }
        try { return (Get-InstallGame $selection $Repo) }
        catch {
            Write-Warning $_.Exception.Message
            if ($remembered -and $selection -eq $remembered.FullName) { $remembered = $null }
        }
    }
}

function Test-LoopbackHost([string]$HostName) {
    if ($HostName -eq 'localhost') { return $true }
    $address = $null
    [Net.IPAddress]::TryParse($HostName.Trim([char[]]'[]'), [ref]$address) -and [Net.IPAddress]::IsLoopback($address)
}

function Read-LocalClientSettings([IO.DirectoryInfo]$Game) {
    $clientFolder = Get-OfflinePath $Game 'YgoMaster'
    if ([IO.File]::Exists((Get-OfflinePath $Game 'YgoMaster/masterduel.exe'))) {
        throw 'Found another masterduel.exe inside YgoMaster. The client would launch it first. Keep the game executable in the parent game folder.'
    }
    $dataFolder = Get-OfflinePath $Game 'YgoMaster/Data'
    foreach ($name in @('DataDirClient.txt', 'DataDir.txt')) {
        $override = Get-OfflinePath $Game "YgoMaster/$name"
        if (-not [IO.File]::Exists($override)) { continue }
        $firstLine = [IO.File]::ReadLines($override) | Select-Object -First 1
        # v1.81 uses the first line even if it is blank. A blank line points at the client folder.
        if ($null -ne $firstLine) {
            $candidate = [IO.Path]::GetFullPath([IO.Path]::Combine($clientFolder, $firstLine.Trim()))
            if ($candidate.StartsWith('\\')) { throw "$name points at a network folder. Use a local YgoMaster data folder." }
            if ([IO.Directory]::Exists($candidate)) { $dataFolder = $candidate }
        }
        break
    }

    $path = Join-Path $dataFolder 'ClientData/ClientSettings.json'
    if (-not [IO.File]::Exists($path)) { throw "ClientSettings.json is missing. Check where YgoMaster extracted its Data folder. Expected $path" }
    $file = Get-Item -LiteralPath $path -Force -ErrorAction Stop
    Assert-NoLink $file
    Assert-LocalDirectory $file.Directory
    $json = [IO.File]::ReadAllText($file.FullName)
    # YgoMaster accepts comments and trailing commas. Windows PowerShell expects strict JSON.
    # Match strings first so URLs and punctuation inside values reach the parser unchanged.
    $quotedString = '"(?:\\.|[^"\\])*"'
    $json = [regex]::Replace($json, "$quotedString|//[^\r\n]*|/\*[\s\S]*?\*/", {
        param($match)
        if ($match.Value.StartsWith('"')) { return $match.Value }
        return ' '
    })
    $json = [regex]::Replace($json, "$quotedString|,(?=\s*[}\]])", {
        param($match)
        if ($match.Value -eq ',') { return '' }
        $match.Value
    })
    if (-not $json.TrimStart().StartsWith('{')) { throw "Expected a JSON object in $path" }
    try { $settings = ConvertFrom-Json -InputObject $json -ErrorAction Stop }
    catch { throw "Invalid YgoMaster settings in $path" }
    # Other launch modes can depend on a different YgoMaster integration. Use the tested v1.81 default.
    if ($settings.PSObject.Properties.Name -contains 'LaunchMode' -and $settings.LaunchMode -cne 'Detours') {
        throw "Set LaunchMode to Detours in $path"
    }
    if ([string]$settings.MultiplayerToken -ne '' -or $settings.BaseIP -isnot [string] -or
        -not ($settings.PSObject.Properties.Name -ccontains 'BaseIP') -or -not (Test-LoopbackHost $settings.BaseIP)) {
        throw "Set BaseIP to localhost and MultiplayerToken to an empty string in $path"
    }
    foreach ($key in @('ServerUrl', 'ServerPollUrl')) {
        if ($settings.$key -isnot [string] -or -not ($settings.PSObject.Properties.Name -ccontains $key)) {
            throw "Restore $key in $path from the default YgoMaster v1.81 settings."
        }
        $url = $settings.$key.Replace('{BaseIP}', $settings.BaseIP)
        # Port placeholders change only the port when the client starts its local proxy.
        $url = $url -creplace '\{(?:BasePort|ProxyPort|SessionServerPort)\}', '1'
        $uri = $null
        if (-not [Uri]::TryCreate($url, [UriKind]::Absolute, [ref]$uri) -or
            $uri.Scheme -notin @('http', 'https') -or $uri.UserInfo -or -not (Test-LoopbackHost $uri.Host)) {
            throw "Use a loopback URL for $key in $path"
        }
    }
    $settings
}
