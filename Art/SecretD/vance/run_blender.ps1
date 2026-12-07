param([Parameter(Mandatory = $true)][string]$Script, [string[]]$ScriptArgs = @())
# Runs one stage script in background Blender with --python-exit-code 1 and logs next to the script.
$blender = if ($env:BLENDER_EXECUTABLE) { $env:BLENDER_EXECUTABLE } else { "E:/SteamLibrary/steamapps/common/Blender/blender.exe" }
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $dir ("logs/" + [IO.Path]::GetFileNameWithoutExtension($Script) + ".log")
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
& $blender -b --python-exit-code 1 --python (Join-Path $dir $Script) -- @ScriptArgs *>&1 | Tee-Object -FilePath $log
if ($LASTEXITCODE -ne 0) { Write-Error "Blender failed for $Script (exit $LASTEXITCODE), see $log"; exit $LASTEXITCODE }
