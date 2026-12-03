# Rebuilds Mr. Vance from scratch: geometry -> textures -> animation -> FBX export + checks -> proof renders.
# Every stage runs in its own background Blender with --python-exit-code 1; logs go to ./logs.
param([string[]]$Stages = @("build_vance.py", "vance_textures.py", "vance_anim.py", "vance_export.py", "vance_proof.py"))
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$blender = if ($env:BLENDER_EXECUTABLE) { $env:BLENDER_EXECUTABLE } else { "E:/SteamLibrary/steamapps/common/Blender/blender.exe" }
New-Item -ItemType Directory -Force (Join-Path $dir "logs") | Out-Null
foreach ($s in $Stages) {
    $log = Join-Path $dir ("logs/" + [IO.Path]::GetFileNameWithoutExtension($s) + ".log")
    $blend = Join-Path $dir "vance.blend"
    if ($s -eq "build_vance.py") { $args = @("-b", "--python-exit-code", "1", "--python", (Join-Path $dir $s)) }
    else { $args = @("-b", $blend, "--python-exit-code", "1", "--python", (Join-Path $dir $s)) }
    Write-Host "== $s"
    & $blender @args *>&1 | Tee-Object -FilePath $log | Select-String "VANCE|Error|Traceback"
    if ($LASTEXITCODE -ne 0) { throw "stage $s failed, see $log" }
}
