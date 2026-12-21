param(
    [string]$DestinationRoot = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AR_POLSRI_Backups')
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$timestamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
$backupDir = Join-Path $DestinationRoot "AR-POLSRI-$timestamp"
$zipPath = "$backupDir.zip"

New-Item -ItemType Directory -Path $DestinationRoot -Force | Out-Null

$lockFile = Join-Path $projectRoot 'Temp\UnityLockfile'
if (Test-Path $lockFile) {
    Write-Warning 'UnityLockfile detected. Ensure all scenes in Unity Editor are saved before relying on this backup.'
}

$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) "ar_polsri_backup_$timestamp"
New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

try {
    $folders = @('Assets', 'Packages', 'ProjectSettings', 'Tools', 'docs', 'tasks', '.agents')
    foreach ($folder in $folders) {
        $src = Join-Path $projectRoot $folder
        if (Test-Path $src) {
            Copy-Item -LiteralPath $src -Destination (Join-Path $stagingDir $folder) -Recurse -Force
        }
    }

    $rootFiles = @('AGENTS.md', 'GEMINI.md', 'skills-lock.json')
    foreach ($file in $rootFiles) {
        $src = Join-Path $projectRoot $file
        if (Test-Path $src) {
            Copy-Item -LiteralPath $src -Destination (Join-Path $stagingDir $file) -Force
        }
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stagingDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entryCount = $zip.Entries.Count
        if ($entryCount -lt 10) { throw "Backup archive verification failed: unexpected entry count ($entryCount)." }
    }
    finally {
        $zip.Dispose()
    }

    $manifestPath = "$backupDir.sha256.txt"
    "$hash  $(Split-Path -Leaf $zipPath)  entries=$entryCount" | Set-Content -LiteralPath $manifestPath -Encoding UTF8
    Write-Output "Backup OK: $zipPath"
    Write-Output "SHA256   : $hash ($entryCount entries)"
}
finally {
    if (Test-Path $stagingDir) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
