# Secret D art: export rules for every asset group

These assets go into Schedule I (Unity 2022.3, URP, IL2CPP) through an AssetBundle built in
`Unity/CursedShaders`. Based swaps every material to the game's URP Lit shader at runtime, so only these
things survive the trip: mesh, UVs, normals, bone weights, object and material names, and the PNG textures.

## Units, axes, pivots
- Metres, real-world size. Apply all transforms (location, rotation, scale) before export, except for rigged
  characters (see the Vance brief).
- "Front" of a prop faces Blender **-Y** (what Blender's Front view looks at). Up is **+Z**.
- The origin of each object is stated per asset (usually bottom centre). The game places objects by origin.

## Export
- One FBX per asset group into `Unity/CursedShaders/Assets/SecretD/<group>/<group>.fbx`, one Blender object per
  game object, named exactly as in the brief (lowercase, underscores).
- FBX settings: Scale 1.0, Apply Scalings "FBX All", Forward "-Z Forward", Up "Y Up", Apply Unit on,
  "Apply Transform" on (static props), Mesh: Apply Modifiers on, Smoothing "Face", tangent space off,
  no cameras, no lights, no animation for static props.
- Keep the .blend and the Python script that builds it in `Art/SecretD/<group>/`. The script must rebuild the
  .blend and the export from scratch. Always run Blender with `--python-exit-code 1`.

## Materials and textures
- One material per surface kind, named `<group>_<surface>` (e.g. `corner_mattress`).
- Textures as PNG next to the FBX, named `<material>_albedo.png` and, when used, `<material>_normal.png`
  (OpenGL normal map, +Y up). Roughness and metal go into `Art/SecretD/<group>/materials.json`:
  `{"corner_mattress": {"smoothness": 0.1, "metallic": 0.0, "emission": [0,0,0]}}`.
- Textures: square, power of two, 512 or 1024 for props, 2048 only where the brief says so. Bake procedural
  materials to these images; nothing may depend on Blender shader nodes at runtime.
- No alpha blending. Alpha only for cut-outs (state it in materials.json as `"cutout": 0.5`).

## Budgets
- Triangles are stated per asset. Small props stay low: the player sees them from 1-3 m under a dim yellow lamp.
- The look must read in low light: strong value contrast in the albedo, no near-black on near-black.

## Proof
- Render every asset in Blender (Eevee or Cycles, a dim warm key light plus a cool fill, neutral grey
  background) at 1024x1024 into `Art/SecretD/<group>/renders/`: one overview of the group and one close-up per
  asset. Open each PNG yourself and describe it in one sentence in the report.
- Print per asset: triangle count, bounding box size in metres, origin position, material names.

## Shell
- No heredocs in Bash (a hook blocks them): write scripts with the Write tool, then run them.
- Errors are logged, never swallowed.
- Touch only `Art/SecretD/<group>/` and `Unity/CursedShaders/Assets/SecretD/<group>/`.
