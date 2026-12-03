#!/bin/bash
# Renders each proof shot in its own Blender process (the HIP GPU context does not survive a second render
# in one process). Usage: run_renders.sh [shot ...]   (default: every shot)
HERE="$(cd "$(dirname "$0")" && pwd)"
BLENDER="${BLENDER_EXECUTABLE:-E:/SteamLibrary/steamapps/common/Blender/blender.exe}"
SHOTS=("$@")
if [ ${#SHOTS[@]} -eq 0 ]; then
  SHOTS=(overview overview_small closeup_mattress closeup_bucket_open closeup_bucket_lid closeup_shelf closeup_jar
         closeup_tooth_molar closeup_tooth_incisor closeup_rat_skeleton closeup_polaroid closeup_crt_tv closeup_crt_tv_back
         closeup_spoon closeup_spoon_bent closeup_foil closeup_fly)
fi
for s in "${SHOTS[@]}"; do
  "$BLENDER" --background --factory-startup --python-exit-code 1 --python "$HERE/render_corner.py" -- "$s" > "$HERE/render_$s.log" 2>&1
  rc=$?
  OUTD="${CORNER_OUT:-$HERE/renders}"
  if [ -f "$OUTD/$s.png" ] && grep -q "rendered" "$HERE/render_$s.log"; then
    echo "PASS $s (exit $rc)"
  else
    echo "FAIL $s (exit $rc) see render_$s.log"
  fi
done
