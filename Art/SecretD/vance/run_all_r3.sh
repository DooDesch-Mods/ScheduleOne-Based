#!/bin/bash
# Round-3 rebuild: geometry, textures, animation, export, checks, FBX verify, culled proof renders.
cd /f/Projects/Mods/Schedule1/_wt-Based-secretd/Art/SecretD/vance || exit 1
B="E:/SteamLibrary/steamapps/common/Blender/blender.exe"
rm -f logs/pipeline.status logs/pipeline.progress
rm -rf renders_r3
"$B" -b --python-exit-code 1 --python build_vance.py > logs/build_vance.log 2>&1 || { echo "FAIL build" > logs/pipeline.status; exit 1; }
echo "done build" >> logs/pipeline.progress
for s in vance_textures vance_anim vance_export check_wall_all check_wall; do
  "$B" -b vance.blend --python-exit-code 1 --python $s.py > logs/$s.log 2>&1 || { echo "FAIL $s" > logs/pipeline.status; exit 1; }
  echo "done $s" >> logs/pipeline.progress
done
"$B" -b --python-exit-code 1 --python vance_verify_fbx.py > logs/vance_verify_fbx.log 2>&1 || { echo "FAIL verify" > logs/pipeline.status; exit 1; }
echo "done verify" >> logs/pipeline.progress
"$B" -b vance.blend --python-exit-code 1 --python vance_proof_r3.py > logs/vance_proof_r3.log 2>&1 || { echo "FAIL proof" > logs/pipeline.status; exit 1; }
echo "ALL DONE" > logs/pipeline.status
