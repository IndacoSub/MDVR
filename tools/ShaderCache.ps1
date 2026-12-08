function Get-MdvrShaderPath([hashtable]$BuildProfile) {
    $userData = [Environment]::GetFolderPath('LocalApplicationData')
    if (-not $userData) { throw 'Windows could not locate Local AppData for the current user.' }
    Join-Path $userData "MDVR/shader/$($BuildProfile.Unity)-urp$($BuildProfile.Urp)/win64/mdvr-uberpost-alpha.bundle"
}

function Get-LegacyMdvrShaderPath([string]$Local) {
    Join-Path $Local 'shader/win64/mdvr-uberpost-alpha.bundle'
}

function Get-VerifiedShaderHash([string]$Bundle) {
    $file = [IO.FileInfo]::new($Bundle)
    $receipt = "$Bundle.sha256"
    if (-not $file.Exists -or $file.Length -eq 0 -or -not [IO.File]::Exists($receipt)) { return }
    $expected = [IO.File]::ReadAllText($receipt).Trim()
    if ($expected -notmatch '\A[0-9a-f]{64}\z') { return }
    $actual = (Get-FileHash -LiteralPath $Bundle -Algorithm SHA256).Hash
    if ($actual -eq $expected) { $actual }
}

function Import-ShaderBundle([string]$Path, [string]$Destination, [switch]$Migrate) {
    $directory = [IO.Directory]::CreateDirectory((Split-Path -Parent $Destination)).FullName
    try { $publishLock = [IO.File]::Open((Join-Path $directory 'publish.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] { throw 'Another process is publishing a shader bundle. Wait for it to finish and retry.' }
    try {
        $cached = Get-VerifiedShaderHash $Destination
        if ($Migrate -and $cached) { return $cached }

        $file = Get-Item -LiteralPath $Path
        if ($file -isnot [IO.FileInfo] -or $file.Extension -ne '.bundle' -or $file.Length -eq 0) {
            throw 'Choose the nonempty mdvr-uberpost-alpha.bundle from your working offline copy.'
        }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        $sourceReceipt = "$($file.FullName).sha256"
        $hasReceipt = [IO.File]::Exists($sourceReceipt)
        if (($Migrate -or $hasReceipt) -and (-not $hasReceipt -or [IO.File]::ReadAllText($sourceReceipt).Trim() -ne $hash)) {
            throw "The selected bundle does not match its SHA-256 receipt. $sourceReceipt"
        }
        if ($cached -eq $hash) { return $hash }

        $staging = [IO.Directory]::CreateDirectory((Join-Path $directory "import-$([Guid]::NewGuid().ToString('N'))")).FullName
        $keepBackup = $false
        try {
            $staged = Join-Path $staging 'mdvr-uberpost-alpha.bundle'
            [IO.File]::Copy($file.FullName, $staged)
            [IO.File]::WriteAllText("$staged.sha256", "$($hash.ToLowerInvariant())`n")
            if (-not (Get-VerifiedShaderHash $staged)) { throw 'The shader copy changed during import. Select it again once the game and installer are closed.' }

            $receipt = "$Destination.sha256"
            $backup = Join-Path $staging 'previous.sha256'
            $hadReceipt = [IO.File]::Exists($receipt)
            if ($hadReceipt) { [IO.File]::Replace("$staged.sha256", $receipt, $backup) }
            else { [IO.File]::Move("$staged.sha256", $receipt) }
            # An installer reading between replacements rejects bundles with mismatched receipts.
            try {
                if ([IO.File]::Exists($Destination)) { [IO.File]::Replace($staged, $Destination, [NullString]::Value) }
                else { [IO.File]::Move($staged, $Destination) }
            } catch {
                $publishError = $_.Exception.Message
                try {
                    if ($hadReceipt) { [IO.File]::Replace($backup, $receipt, [NullString]::Value) }
                    else { [IO.File]::Delete($receipt) }
                } catch {
                    $keepBackup = $true
                    throw "The bundle could not be replaced and the receipt could not be restored. Check $staging. $publishError"
                }
                throw
            }
        } finally {
            if (-not $keepBackup) {
                try { [IO.Directory]::Delete($staging, $true) }
                catch { Write-Warning "Temporary files remain in $staging" }
            }
        }
        $hash
    } finally { $publishLock.Dispose() }
}

function Get-OrMigrateShaderHash([string]$Bundle, [string]$Local) {
    $hash = Get-VerifiedShaderHash $Bundle
    if ($hash) { return $hash }

    $legacy = Get-LegacyMdvrShaderPath $Local
    if (Get-VerifiedShaderHash $legacy) {
        $hash = Import-ShaderBundle $legacy $Bundle -Migrate
        Write-Host "Shader cache ready in Local AppData. $Bundle"
        $hash
    }
}
