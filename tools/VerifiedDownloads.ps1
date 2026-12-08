function Get-VerifiedArchive([hashtable]$Artifact, [string]$Cache) {
    [void][IO.Directory]::CreateDirectory($Cache)
    $archive = Join-Path $Cache $Artifact.Name
    if ([IO.File]::Exists($archive)) {
        if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -eq $Artifact.Sha256) { return $archive }
        Write-Warning "The cached $($Artifact.Name) failed its checksum. Downloading a fresh copy."
    }

    $temporary = "$archive.$([Guid]::NewGuid().ToString('N')).part"
    try {
        # Windows PowerShell may default to older TLS versions on an unconfigured .NET Framework installation.
        if ($PSVersionTable.PSEdition -eq 'Desktop') {
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        }
        for ($attempt = 1; $attempt -le 3; $attempt++) {
            try {
                Write-Host "Downloading $($Artifact.Name)"
                Invoke-WebRequest -UseBasicParsing -Uri $Artifact.Url -OutFile $temporary -TimeoutSec 300 -ErrorAction Stop
                break
            } catch {
                if ($attempt -ge 3) {
                    throw "Could not download $($Artifact.Name) from $($Artifact.Url). $($_.Exception.Message)"
                }
                Write-Warning "Download failed. Retrying $($Artifact.Name). $($_.Exception.Message)"
                Start-Sleep -Seconds $attempt
            }
        }
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $Artifact.Sha256) {
            throw "The download from $($Artifact.Url) failed its expected SHA-256. Check for an upstream release issue."
        }
        try {
            if ([IO.File]::Exists($archive)) {
                if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $Artifact.Sha256) {
                    [IO.File]::Replace($temporary, $archive, [NullString]::Value)
                }
            } else { [IO.File]::Move($temporary, $archive) }
        }
        catch [IO.IOException] {
            if (-not [IO.File]::Exists($archive) -or
                (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $Artifact.Sha256) { throw }
        }
        $archive
    } finally {
        try { [IO.File]::Delete($temporary) }
        catch { Write-Warning "Could not remove the temporary download $temporary" }
    }
}

function Expand-VerifiedArchive([string]$Archive, [string]$Destination) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($Archive, $Destination)
}
