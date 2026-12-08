param([string]$GameRoot = $env:MDVR_LAUNCHER_GAME_ROOT)

$ErrorActionPreference = 'Stop'
trap {
    $message = "The launcher could not open. $($_.Exception.Message)"
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [void][Windows.Forms.MessageBox]::Show($message, 'Master Duel VR')
    } catch { Write-Error $message -ErrorAction Continue }
    exit 1
}

. (Join-Path $PSScriptRoot 'Offline.ps1')
. (Join-Path $PSScriptRoot 'MdvrMonitor.ps1')
$configRelativePath = 'BepInEx/config/raicuparta.uuvr-legacy.cfg'

function Find-VrSetting([string[]]$Lines, [string]$Section, [string]$Key) {
    $currentSection = ''
    $sectionIndex = -1
    $keyIndex = -1
    $keyPattern = '^[ \t]*' + [regex]::Escape($Key) + '[ \t]*='
    for ($index = 0; $index -lt $Lines.Length; $index++) {
        $line = $Lines[$index].Trim()
        if ($line -match '^\[([^\]]+)\]$') {
            $currentSection = $Matches[1]
            if ($currentSection -ceq $Section) { $sectionIndex = $index }
        } elseif ($currentSection -ceq $Section -and $line -cmatch $keyPattern) {
            $keyIndex = $index
        }
    }
    [pscustomobject]@{ Section = $sectionIndex; Key = $keyIndex }
}

function Read-VrSetting([string[]]$Lines, [string]$Section, [string]$Key, [string]$Default) {
    $entry = Find-VrSetting $Lines $Section $Key
    if ($entry.Key -ge 0) { return ($Lines[$entry.Key] -split '=', 2)[1].Trim() }
    $Default
}

function Set-VrSetting([string]$Text, [string]$Section, [string]$Key, [string]$Value) {
    $lines = [System.Collections.Generic.List[string]]::new()
    if ($Text) { $lines.AddRange([string[]]($Text -split '\r?\n')) }
    $entry = Find-VrSetting ($lines.ToArray()) $Section $Key
    $assignment = "$Key = $Value"
    if ($entry.Key -ge 0) { $lines[$entry.Key] = $assignment }
    elseif ($entry.Section -ge 0) { $lines.Insert($entry.Section + 1, $assignment) }
    else {
        if ($lines.Count -gt 0 -and $lines[$lines.Count - 1]) { $lines.Add('') }
        $lines.Add("[$Section]")
        $lines.Add($assignment)
    }
    $newline = if ($Text.Contains("`n") -and -not $Text.Contains("`r`n")) { "`n" } else { "`r`n" }
    $lines -join $newline
}

function Get-LauncherVrMode([IO.DirectoryInfo]$Game) {
    $path = Get-OfflinePath $Game $configRelativePath
    $text = if ([IO.File]::Exists($path)) { [IO.File]::ReadAllText($path) } else { '' }
    $lines = $text -split '\r?\n'
    switch (Read-VrSetting $lines 'General' 'VR Mode' 'Off') {
        'Manual' { 'Manual' }
        'Auto' { 'Auto' }
        default { 'Off' }
    }
}

function Save-LauncherVrSettings([IO.DirectoryInfo]$Game, [ValidateSet('Off', 'Manual', 'Auto')][string]$Mode) {
    $path = Get-OfflinePath $Game $configRelativePath
    $previous = Get-ExistingHash $path
    $encoding = [Text.UTF8Encoding]::new($false)
    $text = ''
    if ($previous) {
        $original = [IO.File]::ReadAllBytes($path)
        if ((Get-BytesHash $original) -ne $previous) {
            throw 'The VR settings changed while the launcher was reading them. Close the other editor and try again.'
        }
        $reader = [IO.StreamReader]::new([IO.MemoryStream]::new($original), $encoding, $true)
        try {
            $text = $reader.ReadToEnd()
            $encoding = $reader.CurrentEncoding
        } finally { $reader.Dispose() }
    }
    $updated = Set-VrSetting $text 'General' 'VR Mode' $Mode
    # Protect launches from a copy that still has the older, in-process mirror DLL.
    $updated = Set-VrSetting $updated 'Master Duel VR' 'Desktop Mirror' 'false'
    if ($updated -ceq $text) { return }

    if ($previous) {
        $backup = [IO.Directory]::CreateDirectory((Get-OfflinePath $Game 'MDVR/Backup-Config'))
        $name = "raicuparta.uuvr-legacy-$([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ')).cfg"
        Write-VerifiedFile (Join-Path $backup.FullName $name) $original $previous ''
    }
    $bytes = [byte[]]($encoding.GetPreamble() + $encoding.GetBytes($updated))
    Write-VerifiedFile $path $bytes (Get-BytesHash $bytes) $previous
}

function Write-LauncherLog([IO.DirectoryInfo]$Game, [string]$Message) {
    try {
        [void][IO.Directory]::CreateDirectory((Get-OfflinePath $Game 'MDVR/Log'))
        $path = Get-OfflinePath $Game 'MDVR/Log/launcher.log'
        [IO.File]::AppendAllText($path, "$([DateTime]::UtcNow.ToString('o')) $Message$([Environment]::NewLine)")
    } catch { Write-Warning "The launcher could not write its log. $($_.Exception.Message)" }
}

function Invoke-OfflineLaunchAction([IO.DirectoryInfo]$Game, [string]$Mode, [switch]$Launch) {
    [void][IO.Directory]::CreateDirectory((Get-OfflinePath $Game 'MDVR'))
    $lockPath = Get-OfflinePath $Game 'MDVR/installer.lock'
    try { $lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None') }
    catch {
        throw "Could not lock this offline copy. Close any running installer or second launcher and check that the folder is writable. $($_.Exception.Message)"
    }
    try {
        if (Get-Process -Name masterduel,YgoMasterClient -ErrorAction SilentlyContinue) {
            throw 'Close Master Duel and YgoMasterClient before changing settings or starting the game.'
        }
        Assert-NoPendingInstallation $Game
        if ($Launch) {
            Assert-GameRuntimeFiles $Game
            $settings = Read-LocalClientSettings $Game
            if ($Mode -ne 'Off') {
                foreach ($file in @('BepInEx/plugins/UUVR/Uuvr.dll', 'BepInEx/patchers/UUVR/Uuvr.Patcher.dll',
                        'BepInEx/plugins/UUVR/mdvr-uberpost-alpha.bundle')) {
                    if (-not [IO.File]::Exists((Get-OfflinePath $Game $file))) {
                        throw 'Finish the build and run INSTALL-MDVR.cmd before starting VR.'
                    }
                }
            }
            $client = Get-OfflinePath $Game 'YgoMaster/YgoMasterClient.exe'
            $server = Get-OfflinePath $Game 'YgoMaster/YgoMaster.exe'
            if (-not [IO.File]::Exists((Get-OfflinePath $Game 'YgoMaster/YgoMasterLoader.dll'))) {
                throw 'YgoMasterLoader.dll is missing. Extract YgoMaster into the offline game folder as shown in the README.'
            }
            $servers = @(Get-Process -Name YgoMaster -ErrorAction SilentlyContinue)
            if ($servers | Where-Object { $_.Path -ne $server }) {
                throw 'Close the YgoMaster server from the other folder before starting this copy.'
            }
            if ($settings.DontAutoRunServerExe -eq $true -and $servers.Count -eq 0) {
                throw 'Start YgoMaster.exe in this offline copy. Server auto-start is disabled in ClientSettings.json.'
            }
        }

        Save-LauncherVrSettings $Game $Mode
        try { Save-RememberedOfflineGame $Game }
        catch { Write-Warning "The launcher could not remember the offline folder. $($_.Exception.Message)" }
        if ($Launch) {
            $process = Start-Process -FilePath $client -WorkingDirectory ([IO.Path]::GetDirectoryName($client)) -PassThru
            try {
                if ($process.WaitForExit(350) -and $process.ExitCode -ne 0) {
                    throw "YgoMaster exited immediately with code $($process.ExitCode). Check the offline folder and its logs."
                }
            } finally { $process.Dispose() }
        }
        Write-LauncherLog $Game "VR Mode = $Mode, legacy mirror disabled, YgoMaster started = $([bool]$Launch)"
    } catch {
        Write-LauncherLog $Game "The launcher action failed. $($_.Exception.Message)"
        throw
    } finally { $lock.Dispose() }
}

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$form = [Windows.Forms.Form]::new()
$form.Text = 'Master Duel VR'
$form.StartPosition = 'CenterScreen'
$form.AutoScaleMode = 'Dpi'
$form.ClientSize = [Drawing.Size]::new(704, 280)
$form.MinimumSize = [Drawing.Size]::new(630, 318)
$form.Font = [Drawing.Font]::new('Segoe UI', 10)
$form.BackColor = [Drawing.Color]::FromArgb(245, 247, 250)

$layout = [Windows.Forms.TableLayoutPanel]::new()
$layout.Dock = 'Fill'
$layout.Padding = [Windows.Forms.Padding]::new(20)
$layout.ColumnCount = 1
$layout.RowCount = 5
[void]$layout.ColumnStyles.Add([Windows.Forms.ColumnStyle]::new('Percent', 100))
foreach ($height in @(32, 46, 52)) { [void]$layout.RowStyles.Add([Windows.Forms.RowStyle]::new('Absolute', $height)) }
[void]$layout.RowStyles.Add([Windows.Forms.RowStyle]::new('Percent', 100))
[void]$layout.RowStyles.Add([Windows.Forms.RowStyle]::new('Absolute', 50))
$form.Controls.Add($layout)

$location = [Windows.Forms.Label]::new()
$location.Text = 'Offline YgoMaster game folder'
$location.Font = [Drawing.Font]::new('Segoe UI Semibold', 13)
$location.Dock = 'Fill'
$layout.Controls.Add($location, 0, 0)

$pathRow = [Windows.Forms.TableLayoutPanel]::new()
$pathRow.Dock = 'Fill'
$pathRow.ColumnCount = 2
[void]$pathRow.ColumnStyles.Add([Windows.Forms.ColumnStyle]::new('Percent', 100))
[void]$pathRow.ColumnStyles.Add([Windows.Forms.ColumnStyle]::new('Absolute', 118))
$pathBox = [Windows.Forms.TextBox]::new()
$pathBox.ReadOnly = $true
$pathBox.Dock = 'Fill'
$browse = [Windows.Forms.Button]::new()
$browse.Text = 'Choose folder'
$browse.Height = 36
$browse.Dock = 'Top'
$pathRow.Controls.Add($pathBox, 0, 0)
$pathRow.Controls.Add($browse, 1, 0)
$layout.Controls.Add($pathRow, 0, 1)

$settingsRow = [Windows.Forms.FlowLayoutPanel]::new()
$settingsRow.Dock = 'Fill'
$settingsRow.WrapContents = $false
$modeLabel = [Windows.Forms.Label]::new()
$modeLabel.Text = 'VR Mode'
$modeLabel.AutoSize = $true
$modeLabel.Margin = [Windows.Forms.Padding]::new(3, 10, 8, 3)
$mode = [Windows.Forms.ComboBox]::new()
$mode.DropDownStyle = 'DropDownList'
$mode.Width = 110
$mode.Margin = [Windows.Forms.Padding]::new(0, 5, 24, 3)
$mode.Items.AddRange(@('Off', 'Manual', 'Auto'))
$monitor = [Windows.Forms.Button]::new()
$monitor.Text = 'Pin VR or OBS view...'
$monitor.Size = [Drawing.Size]::new(180, 34)
$monitor.Margin = [Windows.Forms.Padding]::new(0, 2, 3, 3)
$settingsRow.Controls.AddRange(@($modeLabel, $mode, $monitor))
$layout.Controls.Add($settingsRow, 0, 2)

$status = [Windows.Forms.TextBox]::new()
$status.Dock = 'Fill'
$status.Multiline = $true
$status.ReadOnly = $true
$status.ScrollBars = 'Vertical'
$status.BorderStyle = 'None'
$status.BackColor = $form.BackColor
$layout.Controls.Add($status, 0, 3)

$actions = [Windows.Forms.FlowLayoutPanel]::new()
$actions.Dock = 'Fill'
$actions.FlowDirection = 'RightToLeft'
$actions.WrapContents = $false
$launch = [Windows.Forms.Button]::new()
$launch.Text = 'Play offline in YgoMaster'
$launch.Size = [Drawing.Size]::new(220, 42)
$launch.BackColor = [Drawing.Color]::FromArgb(19, 62, 103)
$launch.ForeColor = [Drawing.Color]::White
$launch.FlatStyle = 'Flat'
$save = [Windows.Forms.Button]::new()
$save.Text = 'Save settings'
$save.Size = [Drawing.Size]::new(160, 42)
$actions.Controls.AddRange(@($launch, $save))
$layout.Controls.Add($actions, 0, 4)

function Update-LauncherSelection([string]$Path) {
    $pathBox.Text = $Path
    try {
        $game = Get-OfflineGameFolder $Path
        $pathBox.Text = $game.FullName
        $mode.SelectedItem = Get-LauncherVrMode $game
        $monitor.Enabled = $true
        $save.Enabled = $true
        $launch.Enabled = $true
        $status.Text = 'Connect your headset and start SteamVR before playing in Auto. On Pico, open Virtual Desktop first.'
    } catch {
        $monitor.Enabled = $false
        $save.Enabled = $false
        $launch.Enabled = $false
        $status.Text = $_.Exception.Message
    }
}

function Invoke-LauncherAction([switch]$Start) {
    try {
        $game = Get-OfflineGameFolder $pathBox.Text
        Invoke-OfflineLaunchAction $game ([string]$mode.SelectedItem) -Launch:$Start
        if ($Start) { $status.Text = 'YgoMaster opened. Wait for the game window to appear.' }
        else { $status.Text = 'Settings saved.' }
    } catch {
        $status.Text = $_.Exception.Message
    }
}

$browse.Add_Click({
    $dialog = [Windows.Forms.FolderBrowserDialog]::new()
    try {
        $dialog.Description = 'Choose the offline folder containing masterduel.exe.'
        $dialog.ShowNewFolderButton = $false
        if ([IO.Directory]::Exists($pathBox.Text)) { $dialog.SelectedPath = $pathBox.Text }
        if ($dialog.ShowDialog($form) -eq 'OK') { Update-LauncherSelection $dialog.SelectedPath }
    } catch { $status.Text = "Could not select the offline folder. $($_.Exception.Message)" }
    finally { $dialog.Dispose() }
})
$save.Add_Click({ Invoke-LauncherAction })
$launch.Add_Click({ Invoke-LauncherAction -Start })
$monitor.Add_Click({
    try { $game = Get-OfflineGameFolder $pathBox.Text }
    catch { $status.Text = $_.Exception.Message; return }
    try {
        $message = Show-MdvrMonitorPicker $form $game
        if ($message) {
            $status.Text = $message
            Write-LauncherLog $game $message
        }
    } catch {
        $status.Text = "Could not pin the spectator view. $($_.Exception.Message)"
        Write-LauncherLog $game $status.Text
    }
})

if (-not $GameRoot) {
    try {
        $remembered = Get-RememberedOfflineGame
        if ($remembered) { $GameRoot = $remembered.FullName }
    } catch { $GameRoot = '' }
}
Update-LauncherSelection $GameRoot
try { [void]$form.ShowDialog() }
finally { $form.Dispose() }
