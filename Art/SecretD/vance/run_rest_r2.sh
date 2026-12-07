#!/bin/bash
# Round-2 pipeline after build_vance.py: textures, animation, export, FBX verify, checks, proof renders.
cd /f/Projects/Mods/Schedule1/_wt-Based-secretd/Art/SecretD/vance || exit 1
B="E:/SteamLibrary/steamapps/common/Blender/blender.exe"
rm -rf renders_r2
for s in vance_textures vance_anim vance_export check_wall_all check_wall; do
  "$B" -b vance.blend --python-exit-code 1 --python $s.py > logs/$s.log 2>&1 || { echo "FAIL $s" > logs/pipeline.status; exit 1; }
  echo "done $s" >> logs/pipeline.progress
done
"$B" -b --python-exit-code 1 --python vance_verify_fbx.py > logs/vance_verify_fbx.log 2>&1 || { echo "FAIL verify" > logs/pipeline.status; exit 1; }
echo "done verify" >> logs/pipeline.progress
"$B" -b vance.blend --python-exit-code 1 --python vance_proof_r2.py > logs/vance_proof_r2.log 2>&1 || { echo "FAIL proof" > logs/pipeline.status; exit 1; }
echo "ALL DONE" > logs/pipeline.status
