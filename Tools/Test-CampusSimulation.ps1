param([string]$UnityEditorPath = 'D:\Unity\2022.3.62f3\Editor')

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$simProject = Join-Path $projectRoot 'Temp\CampusSimulationValidation\FullProject'

New-Item -ItemType Directory -Force -Path $simProject | Out-Null

# Sinkronkan Assets, Packages, dan ProjectSettings ke proyek terisolasi (mempertahankan Library cache antar run)
foreach ($dir in @('Assets', 'Packages', 'ProjectSettings')) {
    $src = Join-Path $projectRoot $dir
    $dst = Join-Path $simProject $dir
    & robocopy $src $dst /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS /NC /NS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Robocopy failed for $dir with exit code $LASTEXITCODE" }
}

$simEditor = Join-Path $simProject 'Assets\Editor'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CampusSimulationChecks.cs') -Destination $simEditor -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuditFixIntegrationChecks.cs') -Destination $simEditor -Force

# 1. Verifikasi kompilasi player Android & eksklusi skrip simulasi
$compileLog = Join-Path $simProject 'compile-android.log'
$compileArgs = @('-batchmode', '-nographics', '-projectPath', ('"' + $simProject + '"'),
    '-executeMethod', 'CampusSimulationChecks.CompileAndroid', '-logFile', ('"' + $compileLog + '"'))
$p1 = Start-Process -FilePath (Join-Path $UnityEditorPath 'Unity.exe') -ArgumentList $compileArgs -WindowStyle Hidden -PassThru
Write-Output "Campus Android compile check PID: $($p1.Id). Log: $compileLog"
$p1.WaitForExit()
if ($p1.ExitCode -ne 0) {
    Get-Content -LiteralPath $compileLog -Tail 70
    throw "Campus Android script compilation check failed (exit $($p1.ExitCode))."
}
Get-Content -LiteralPath (Join-Path $simProject 'AndroidScriptValidation\result.txt')

# 2. Jalankan simulasi Play Mode terisolasi di scene AR.unity (semua 14 maskot)
$simLog = Join-Path $simProject 'campus-simulation.log'
$simArgs = @('-batchmode', '-projectPath', ('"' + $simProject + '"'),
    '-executeMethod', 'CampusSimulationChecks.Run', '-logFile', ('"' + $simLog + '"'))
$p2 = Start-Process -FilePath (Join-Path $UnityEditorPath 'Unity.exe') -ArgumentList $simArgs -WindowStyle Hidden -PassThru
Write-Output "Campus simulation run PID: $($p2.Id). Log: $simLog"
$p2.WaitForExit()
if ($p2.ExitCode -ne 0) {
    Get-Content -LiteralPath $simLog -Tail 80
    throw "Campus simulation checks failed (exit $($p2.ExitCode))."
}
Get-Content -LiteralPath (Join-Path $simProject 'simulation-check-results.txt')
