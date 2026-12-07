#!/bin/bash
# Round-2 full rebuild: geometry, then textures, animation, export, FBX verify, checks, proof renders.
cd /f/Projects/Mods/Schedule1/_wt-Based-secretd/Art/SecretD/vance || exit 1
B="E:/SteamLibrary/steamapps/common/Blender/blender.exe"
rm -f logs/pipeline.status logs/pipeline.progress
"$B" -b --python-exit-code 1 --python build_vance.py > logs/build_vance.log 2>&1 || { echo "FAIL build" > logs/pipeline.status; exit 1; }
echo "done build" >> logs/pipeline.progress
bash run_rest_r2.sh
