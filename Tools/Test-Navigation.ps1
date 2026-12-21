param(
    [string]$UnityEditorPath = 'D:\Unity\2022.3.62f3\Editor'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$validationPath = Join-Path $projectRoot 'Temp\CodexNavigationValidation'
New-Item -ItemType Directory -Path $validationPath -Force | Out-Null
$runtime = Join-Path $UnityEditorPath 'Data\NetCoreRuntime\dotnet.exe'
$compiler = Join-Path $UnityEditorPath 'Data\DotNetSdkRoslyn\csc.dll'
$mono = Join-Path $UnityEditorPath 'Data\MonoBleedingEdge\bin\mono.exe'
$core = Join-Path $UnityEditorPath 'Data\MonoBleedingEdge\lib\mono\4.5\mscorlib.dll'
$executable = Join-Path $validationPath 'NavigationChecks.exe'

& $runtime $compiler /nologo /noconfig /nostdlib+ /target:exe "/r:$core" "/out:$executable" `
    (Join-Path $projectRoot 'Assets\Scripts\GeoNavigation.cs') (Join-Path $PSScriptRoot 'NavigationChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Navigation check compilation failed.' }
& $mono $executable
if ($LASTEXITCODE -ne 0) { throw 'Navigation checks failed.' }
