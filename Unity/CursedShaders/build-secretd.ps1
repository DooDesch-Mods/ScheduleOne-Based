# Builds the secretdlooks AssetBundle (Secret D models, textures, material table, baked poses) in Unity 2022.3.32f1 in
# batch mode and copies it to Assets/Bundles/secretdlooks. Exit code 0 only when every FBX is in the bundle.
param(
    [string]$Editor = 'C:\Program Files\Unity\Hub\Editor\2022.3.32f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$log = Join-Path $project 'build-secretd.log'
if (-not (Test-Path $Editor)) { Write-Error "Unity editor not found: $Editor"; exit 1 }
$run = Start-Process -FilePath $Editor -Wait -PassThru -ArgumentList @(
    '-batchmode', '-nographics', '-quit', '-projectPath', "`"$project`"",
    '-executeMethod', 'BuildSecretDBundle.Build', '-logFile', "`"$log`"")
Get-Content $log | Where-Object { $_ -match 'SECRETD_|error CS|Scripts have compiler errors' } | ForEach-Object { Write-Host $_ }
Write-Host "Unity exit code $($run.ExitCode)"
exit $run.ExitCode
