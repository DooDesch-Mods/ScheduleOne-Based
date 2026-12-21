# Secret D group "tunnel": Mr. Vance's tunnel from the motel cellar into the sewer

Read `../EXPORT-RULES.md` first; it holds. The cellar group (`../cellar/build_cellar.py`, room_a) is the look to
match: a hand-dug earth shell with rounded corners, a sagging ceiling and spoon-scoop relief. Mr. Vance dug this
tunnel with spoons over thirty years. It may look raw. It must be clean: no gaps, no floating parts, no view into the
void, no faces through which the player sees outside the tube.

## Frame and placement

- One Blender scene, one FBX `Unity/CursedShaders/Assets/SecretD/tunnel/tunnel.fbx`.
- Blender frame: X east, Y north, Z up, metres. The origin O is the floor point in the middle of the hole in the
  cellar's east wall, on the wall's inner face. In game coordinates O = (x -68.20, y -2.40, z 84.00); game x = O.x + X,
  game y = O.y + Z, game z = O.z + Y.
- All objects keep their origin at O (0, 0, 0), transforms applied. The game places every part at O and solves the
  turn from two markers.
- Markers: `tunnel_marker_o`, a 4 cm cube centred on (0, 0, 0); `tunnel_marker_f`, a 4 cm cube centred on F (below).
  Same material as the earth. 12 tris each.

## Route (Blender frame)

| Point | X | Y | Z (floor) | What |
|---|---|---|---|---|
| A | -0.07 | 0 | 0 | lip in the cellar, 7 cm in front of the wall face |
| O | 0 | 0 | 0 | wall's inner face (the concrete wall is 0.30 thick, X 0..0.30) |
| B | 1.50 | 0 | 0 | end of the flat first stretch (stage V1 ends here) |
| C | 5.2 | 1.5 | falls | stair, curving north-east |
| D | 9.7 | 5.2 | falls | stair |
| E | 12.20 | 6.45 | -5.10 | foot of the stair |
| F | 14.58 | 6.45 | -5.10 | end wall: back face of the sewer's end wall (game x -53.62) |

- Plan path: straight A to B, then one smooth curve through C and D into E with its tangent pointing east (+X) at E
  and at B, then straight E to F. Keep the path's bends gentle (radius 3 m or more).
- Stair: exactly 30 risers of 0.17 m between B and E (Z 0 to -5.10), treads of equal length along the path (about
  0.41 m). Treads are dug, not cut: slightly worn front edges, a shallow dip in the middle, each tread level within
  1 cm so the player does not slide. E to F is a flat landing at Z -5.10.
- Cross-section: inner width 1.40 m at the floor, slightly wider at shoulder height (1.50 m), rounded transition
  into a low arched ceiling. Clear height 2.10 m above every tread's front edge and above flat floor. On the stair the
  ceiling follows a smooth slope, not steps.
- Hand-dug relief on walls and ceiling as in room_a (scoops, bulges up to 4 cm inwards, never more), smoother on the
  floor. The path wanders by up to 5 cm left and right so it does not read as a pipe.

## Hard limits (checked in `verify_tunnel.py`, must pass)

- The tube is a single surface like room_a (no modelled outer side). Everything that is not the lip stays within
  X -0.07..14.60. Over X 0..1.6 the surface stays at or below Z 2.20 (the ground is at Z 2.40); further on the ceiling
  stays at most 2.25 above the floor beneath it.
- The concrete hole the game cuts is Y -0.80..0.80, Z 0..2.20 over X 0..0.30. Over X -0.07..0.30 the tube's inner
  face lies at least 4 cm inside that hole on every side, and the lip (a dug earth collar, 6 to 10 cm wide, X -0.07
  to 0) covers the hole's edge all round, overlapping the hole outline by 5 cm or more. Its back faces the wall.
- At F the tube ends flush at X 14.58. Its section there must lie inside Y 5.55..7.35, Z -5.10..-2.85.
- Closed tube: from any point on the walk line at eye height (Z floor + 1.6) no ray in any direction may leave the
  tube before X 14.58 or before X -0.07 (verify with a ray fan, at least 2000 rays per sample, samples every 0.5 m).
- Normals face into the tube. No hidden interior duplicate faces.

## Parts (object names exact)

| Object | Stage | Content | Tris |
|---|---|---|---|
| `tunnel_alcove` | V1 | Lip, A..B tube (1.5 m) with a dug end face at B. A loose earth heap on the floor at the end (25 cm high). One table spoon stuck in the end face at shoulder height, handle out. | 8k |
| `tunnel_gallery` | V2, V3 | Lip and the whole tube A..F, open at F. | 45k |
| `tunnel_end_brick` | V2 | Closes the tube at F: old sewer bricks, red-brown, mortar recessed, exposed by digging (earth crust round the edge, overlapping the tube's end by 5 cm so no seam shows). Front at X 14.55. | 4k |
| `tunnel_breach` | V3 | Same brick face with a broken hole through it: hole Y 5.75..7.15, Z -5.10..-3.20 (game z 89.75..91.15, y -7.5..-5.6), ragged brick edges, brick depth 0.12 (X 14.58..14.70). Rubble and loose bricks: a low pile on the tunnel floor at the hole (X 13.9..14.58), and 8 to 12 bricks lying on the sewer floor east of the hole (X 14.75..15.7, Y 5.7..7.1, resting on Z -5.10). Keep X 15.85..16.35, Y 7.15..7.85 empty (ladder). | 6k |
| `tunnel_timbers` | V2, V3 | Props ("Stempel") every 1.8 m to 2.2 m along B..F: two posts against the walls and a cap beam under the ceiling, square-ish hewn timber 10 to 12 cm, set 2 cm into earth at feet and cap, posts vertical. Not on the treads' walking line (posts stand within 12 cm of the wall). | 10k |
| `tunnel_cable` | V2, V3 | A sagging black cable along the north wall just under the ceiling from A to F, held by nails at each cap beam, with 5 bulb sockets hanging 10 cm on short drops at even spacing. | 3k |
| `tunnel_bulb_1` .. `tunnel_bulb_5` | V2, V3 | One small bare bulb each (glass), centred where the light goes. | 200 each |
| `tunnel_alcove_col`, `tunnel_gallery_col` | collision | Low-poly collision of the matching tube: smooth walls and ceiling (no relief), the floor as exact flat treads and vertical risers. Not rendered (game makes them MeshColliders). | 4k each |
| `tunnel_breach_col` | collision | Collision ring of the broken brick face (the hole open), so the player walks through the hole and not through the wall. | 500 |
| `tunnel_marker_o`, `tunnel_marker_f` | all | see above | 12 |

## Materials

- `tunnel_earth` (walls, ceiling, lip, end face, heap), `tunnel_floor` (floor and treads), `tunnel_timber`: the game
  replaces these with the cellar's own earth, trodden floor and timber, tiled by world metres. So UVs of these three
  are in metres (1 UV unit = 1 m along the surface), unwrapped without visible stretching. Still bake simple
  placeholder textures for the proof renders (copy the cellar's PNGs from
  `Unity/CursedShaders/Assets/SecretD/cellar/`), but do not export textures for these three.
- New, exported with textures: `tunnel_brick` (albedo + normal, 1024, real brick size 21.5 x 6.5 cm with 1 cm joints,
  sooty, damp at the foot), `tunnel_metal` (the spoon, worn steel, 256), `tunnel_cable` (black rubber, 256),
  `tunnel_bulb` (warm glass; emission [1.0, 0.78, 0.5] x 0.6 in materials.json).
- `materials.json` in `Art/SecretD/tunnel/` with all seven entries.

## Proof

- `build_tunnel.py` rebuilds the .blend and the FBX from scratch; `verify_tunnel.py` checks every hard limit above
  and prints PASS or FAIL per check; `render_tunnel.py` renders: overview from above with the route, a view from the
  cellar into V1, into V2 (looking down the stair), V2 landing looking at the brick face, V3 from the sewer side
  through the hole, and a cut-away side elevation. Open each render and describe it in one sentence.
- Then build the bundle: `pwsh -File Unity/CursedShaders/build-secretd.ps1` (Unity batch, a few minutes). Exit code 0
  is required; report the `SECRETD_` lines and the bundle's SHA256.

## Shell

- Blender: `E:/SteamLibrary/steamapps/common/Blender/blender.exe -b --python-exit-code 1 --python <script>`, or the
  runner `../vance/run_blender.ps1`.
- Touch only `Art/SecretD/tunnel/`, `Unity/CursedShaders/Assets/SecretD/tunnel/` and the bundle that the build script
  writes. No git commits.
