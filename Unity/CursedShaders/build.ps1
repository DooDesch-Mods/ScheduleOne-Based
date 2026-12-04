# Builds the cursedlooks AssetBundle in Unity 2022.3.32f1 (batch mode) and copies it to Assets/Bundles/cursedlooks.
# Exit code 0 only when all five shaders compiled and are in the bundle. The log is written next to this script.
param(
    [string]$Editor = 'C:\Program Files\Unity\Hub\Editor\2022.3.32f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$log = Join-Path $project 'build.log'
if (-not (Test-Path $Editor)) { Write-Error "Unity editor not found: $Editor"; exit 1 }
$run = Start-Process -FilePath $Editor -Wait -PassThru -ArgumentList @(
    '-batchmode', '-nographics', '-quit', '-projectPath', "`"$project`"",
    '-executeMethod', 'BuildCursedBundle.Build', '-logFile', "`"$log`"")
Get-Content $log | Where-Object { $_ -match 'CURSED_|error CS|Shader error|Scripts have compiler errors' } | ForEach-Object { Write-Host $_ }
Write-Host "Unity exit code $($run.ExitCode)"
exit $run.ExitCode
