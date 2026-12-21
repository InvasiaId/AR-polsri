param([string]$UnityEditorPath = 'D:\Unity\2022.3.62f3\Editor')

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$validationRoot = Join-Path $projectRoot 'Temp\CodexFourFindings\UnityProject'
$pluginPath = Join-Path $validationRoot 'Assets\Plugins'
$editorPath = Join-Path $validationRoot 'Assets\Editor'
New-Item -ItemType Directory -Force -Path $pluginPath, $editorPath,
    (Join-Path $validationRoot 'Packages'), (Join-Path $validationRoot 'ProjectSettings') | Out-Null

$response = Get-ChildItem (Join-Path $projectRoot 'Library\Bee\artifacts') -Recurse -Filter 'Assembly-CSharp.rsp' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($null -eq $response) { throw 'Open this project in Unity once to generate compiler references.' }
$arguments = @(Get-Content -LiteralPath $response.FullName | Where-Object {
    $_ -notmatch '^-(out|refout):' -and $_ -notmatch '^[-/]analyzer:' -and $_ -notmatch '^"Assets/.*\.cs"$'
})
# Generated response files can still list archived scripts and omit newly added ones.
$arguments += Get-ChildItem (Join-Path $projectRoot 'Assets\Scripts') -Filter '*.cs' -Recurse |
    ForEach-Object { '"' + $_.FullName + '"' }
$outputAssembly = Join-Path $pluginPath 'ARPOLSRI.Runtime.Validation.dll'
$arguments += '-out:"' + $outputAssembly + '"'
$responsePath = Join-Path $validationRoot 'compile-runtime.rsp'
$arguments | Set-Content -LiteralPath $responsePath -Encoding UTF8
Push-Location $projectRoot
try {
    & (Join-Path $UnityEditorPath 'Data\NetCoreRuntime\dotnet.exe') `
        (Join-Path $UnityEditorPath 'Data\DotNetSdkRoslyn\csc.dll') "@$responsePath"
    if ($LASTEXITCODE -ne 0) { throw 'Production assembly compilation failed.' }
}
finally { Pop-Location }

# Copy the dependencies actually built by this project; no production Assets or scenes are opened by the test editor.
Get-ChildItem (Join-Path $projectRoot 'Library\ScriptAssemblies') -Filter '*.dll' | Where-Object {
    $_.Name -notmatch 'Editor|^Assembly-CSharp|CollabProxy|PlasticSCM|DocCodeSamples'
} | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $pluginPath -Force }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuditFixIntegrationChecks.cs') -Destination $editorPath -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'ProjectSettings\ProjectVersion.txt') `
    -Destination (Join-Path $validationRoot 'ProjectSettings\ProjectVersion.txt') -Force
$manifest = Get-Content -LiteralPath (Join-Path $projectRoot 'Packages\manifest.json') -Raw | ConvertFrom-Json
$modules = @{}
$manifest.dependencies.PSObject.Properties | Where-Object { $_.Name -like 'com.unity.modules.*' } |
    ForEach-Object { $modules[$_.Name] = $_.Value }
@{ dependencies = $modules } | ConvertTo-Json -Depth 5 |
    Set-Content -LiteralPath (Join-Path $validationRoot 'Packages\manifest.json') -Encoding UTF8

$escapeOwners = @(Get-ChildItem (Join-Path $projectRoot 'Assets\Scripts') -Filter '*.cs' |
    Select-String -SimpleMatch 'Input.GetKeyDown(KeyCode.Escape)')
if ($escapeOwners.Count -ne 1 -or $escapeOwners[0].Path -notlike '*AndroidBridge.cs') {
    throw 'System Back must have exactly one input owner: AndroidBridge.'
}

$logPath = Join-Path $validationRoot 'integration.log'
$unityArguments = @('-batchmode', '-nographics', '-projectPath', ('"' + $validationRoot + '"'),
    '-executeMethod', 'AuditFixIntegrationChecks.Run', '-logFile', ('"' + $logPath + '"'))
$process = Start-Process -FilePath (Join-Path $UnityEditorPath 'Unity.exe') -ArgumentList $unityArguments `
    -WindowStyle Hidden -PassThru
Write-Output "Integration editor PID: $($process.Id). Log: $logPath"
$process.WaitForExit()
if ($process.ExitCode -ne 0) {
    Get-Content -LiteralPath $logPath -Tail 70
    throw "Unity integration checks failed (exit $($process.ExitCode))."
}
Get-Content -LiteralPath (Join-Path $validationRoot 'audit-fix-results.txt')
