"""Writes Unity/CursedShaders/Assets/SecretD/secretd_materials.json from every Art/SecretD/<group>/materials.json, the
same way the bundle build (BuildSecretDBundle.MergeMaterialTables) does, so the table is current without a Unity run.

Run: python Art/SecretD/cellar/merge_materials.py
"""
import glob
import json
import os
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))   # Art/SecretD
OUT = os.path.join(HERE, "..", "..", "Unity", "CursedShaders", "Assets", "SecretD", "secretd_materials.json")

parts = []
for path in sorted(glob.glob(os.path.join(HERE, "*", "materials.json"))):
    text = open(path, encoding="utf-8").read().strip()
    if len(text) < 2 or text[0] != "{" or text[-1] != "}":
        print("FAIL %s is not a JSON object; skipped" % path, file=sys.stderr)
        continue
    body = text[1:-1].strip()
    if body:
        parts.append(body)
    print("merged %s (%d materials)" % (os.path.relpath(path, HERE), len(json.loads(text))))
merged = "{\n" + ",\n".join(parts) + "\n}\n"
table = json.loads(merged)      # fails loudly on a duplicate-free but malformed merge
with open(OUT, "w", encoding="utf-8", newline="\n") as f:
    f.write(merged)
print("wrote %s: %d materials" % (os.path.normpath(OUT), len(table)))
