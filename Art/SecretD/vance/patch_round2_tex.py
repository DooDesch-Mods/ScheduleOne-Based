"""One-off patch: round-2 texture changes (kept for the record)."""
import os
D = os.path.dirname(os.path.abspath(__file__))
p = os.path.join(D, "vance_textures.py")
s = open(p, encoding="utf-8").read()


def rep(old, new, count=1):
    global s
    assert old in s, old[:90]
    s = s.replace(old, new, count)


rep("def paint_skin(ob):", '''def sore(c, d, P, seed):
    """Irregular crusted wound: swollen halo, raw red with dark scabs and pus specks. d = scaled distance."""
    n = noise(P, 700, 3, seed + 100) - 0.5
    dd = d * (1 + 1.1 * (noise(P, 260, 3, seed) - 0.5)) + 0.55 * n
    halo = S(1.8, 1.05, dd)
    wound = S(1.0, 0.72, dd)
    c = mix(c, np.tile(col(0.52, 0.40, 0.44), (len(dd), 1)), halo * 0.30)
    scab = S(0.45, 0.62, noise(P, 450, 3, seed + 3))
    wc = mix(np.tile(col(0.50, 0.07, 0.08), (len(dd), 1)), col(0.21, 0.10, 0.05), scab * 0.9)
    wc = mix(wc, col(0.70, 0.60, 0.30), S(0.80, 0.92, noise(P, 900, 2, seed + 7)) * 0.5)
    wc = mix(wc, col(0.10, 0.015, 0.02), S(0.35, 0.1, dd) * 0.7)
    return mix(c, wc, wound)


def paint_skin(ob):''')
rep("    pname = np.array(names)[np.clip(part, 0, None)]\n    isp = lambda *ns: np.isin(pname, ns)",
    "    pname = np.array(names)[np.clip(part, 0, None)]\n    headlike = np.isin(pname, [\"head\", \"earL\", \"earR\", \"teeth\", \"eyeL\", \"eyeR\"])\n    P[:, 2] -= HEAD_DZ * headlike      # the head sits HEAD_DZ higher in the mesh; features are placed in head coordinates\n    isp = lambda *ns: np.isin(pname, ns)")
rep("c = mix(c, col(0.36, 0.44, 0.50), S(0.80, 0.95, ridge(noise(P, 40, 3, 5))) * 0.55)", "c = mix(c, col(0.40, 0.48, 0.50), S(0.88, 0.98, ridge(noise(P, 40, 3, 5))) * 0.18)") if "col(0.36, 0.44, 0.50), S(0.80" in s else None
rep("    d = np.hypot((ax - 0.011) / 0.0075, (z - 1.693) / 0.006)",
    '''    for sx in (1, -1):
        # red, raw rims round the deep eyes
        dr = np.hypot(x - sx * 0.044, z - 1.768)
        rim = S(0.030, 0.024, dr) * S(0.0125, 0.0175, dr) * (0.65 + 0.35 * noise(P, 300, 2, 17))
        c = np.where(ishead[:, None], mix(c, np.tile(col(0.52, 0.09, 0.10), (len(x), 1)), rim * 0.85), c)
    d = np.hypot((ax - 0.011) / 0.0075, (z - 1.693) / 0.006)''')
rep("    gum = (S(1.0, 0.6, slit) * (np.abs(z - 1.652) > 0.0055)) * (np.abs(z - 1.652) < 0.011)",
    '''    gum = S(1.15, 0.8, slit) * (np.abs(z - 1.652) > 0.0075) * 0.9
    lipz = ishead * S(1.9, 1.35, slit) * S(0.95, 1.2, slit)
    crack = S(0.90, 0.985, ridge(noise(P * np.array([3.0, 0.6, 0.6]), 170, 3, 12)))
    c = mix(c, np.tile(col(0.46, 0.36, 0.38), (len(x), 1)), lipz * 0.75)             # thin grey-violet lips
    c = mix(c, np.tile(col(0.14, 0.05, 0.05), (len(x), 1)), lipz * crack * 0.9)      # cracks''')
rep("sores_head = [((0.034, 1.652), 0.0085), ((-0.036, 1.650), 0.0078), ((0.075, 1.78), 0.0075), ((-0.065, 1.70), 0.007), ((0.02, 1.60), 0.0065)]",
    "sores_head = [((0.036, 1.650), 0.0125), ((-0.039, 1.656), 0.0065), ((0.078, 1.78), 0.0055), ((-0.068, 1.70), 0.0095), ((0.022, 1.598), 0.0048), ((-0.03, 1.765), 0.0038)]")
rep('''        d = d + 0.25 * (noise(P, 400, 2, 13) - 0.5)
        c = np.where(ishead[:, None], mix(c, col(0.78, 0.66, 0.30), S(1.45, 1.1, d)), c)      # crust ring
        c = np.where(ishead[:, None], mix(c, col(0.52, 0.07, 0.07), S(1.05, 0.7, d)), c)      # raw red
        c = np.where(ishead[:, None], mix(c, col(0.22, 0.02, 0.03), S(0.6, 0.2, d)), c)       # dark centre''',
    "        c = np.where(ishead[:, None], sore(c, d, P, 13 + int(sr * 1e4)), c)")
rep("arm_sores = [(0.22, 1.2, 0.0125), (0.30, -0.4, 0.010), (0.27, 2.6, 0.009), (0.33, 3.9, 0.011), (0.19, 0.2, 0.008), (0.47, 1.8, 0.010), (0.55, 4.3, 0.008)]",
    "arm_sores = [(0.22, 1.2, 0.021), (0.30, -0.4, 0.008), (0.27, 2.6, 0.013), (0.33, 3.9, 0.017), (0.19, 0.2, 0.006), (0.47, 1.8, 0.014), (0.55, 4.3, 0.007), (0.16, 3.1, 0.010)]")
rep('''            d = d + 0.25 * (noise(P, 400, 2, 14) - 0.5)
            sel = (startswith("arm"))
            c = np.where(sel[:, None], mix(c, col(0.76, 0.64, 0.28), S(1.5, 1.15, d)), c)
            c = np.where(sel[:, None], mix(c, col(0.50, 0.07, 0.07), S(1.1, 0.7, d)), c)
            c = np.where(sel[:, None], mix(c, col(0.2, 0.02, 0.03), S(0.6, 0.2, d)), c)''',
    '''            sel = (startswith("arm"))
            c = np.where(sel[:, None], sore(c, d, P, 14 + int(sr * 1e4)), c)''')
rep('''        d = np.sqrt((x - nx_) ** 2 + (y - ny_) ** 2 + (z - nz_) ** 2) / sr + 0.2 * (noise(P, 400, 2, 15) - 0.5)
        c = np.where(isneck[:, None], mix(c, col(0.76, 0.64, 0.28), S(1.5, 1.15, d)), c)
        c = np.where(isneck[:, None], mix(c, col(0.50, 0.07, 0.07), S(1.1, 0.7, d)), c)
        c = np.where(isneck[:, None], mix(c, col(0.2, 0.02, 0.03), S(0.6, 0.2, d)), c)''',
    '''        d = np.sqrt((x - nx_) ** 2 + (y - ny_) ** 2 + (z - nz_) ** 2) / sr
        c = np.where(isneck[:, None], sore(c, d, P, 15 + int(sr * 1e4)), c)''')
rep("dirt_edge = 0.36 + 0.035 * (noise(P, 25, 3, 21) - 0.5) * 2 + 0.012 * (noise(P, 140, 2, 22) - 0.5)",
    "dirt_edge = 0.37 + 0.06 * (noise(P, 22, 3, 21) - 0.5) * 2 + 0.022 * (noise(P, 120, 3, 22) - 0.5)")
rep("dirt = S(dirt_edge - 0.01, dirt_edge + 0.02, ax) * isarm", "dirt = S(dirt_edge - 0.004, dirt_edge + 0.010, ax) * isarm")
rep('''    nail_zone = ((ax > 0.774) & startswith("finger")) | (startswith("thumb") & (np.hypot(np.hypot(ax - 0.739, y + 0.0525), z - 1.328) < 0.0125))
    nail = nail_zone * (Nn[:, 2] > -0.1) * (1 - 0.5 * S(0.4, 0.9, noise(P, 500, 2, 31)))''',
    '''    fys = np.array([0.004, 0.0185, 0.033, 0.0465])
    ftips = np.array([0.847, 0.860, 0.845, 0.817])
    tipx = ftips[np.argmin(np.abs(y[:, None] - fys[None, :]), axis=1)]
    nail_zone = ((ax > tipx - 0.034 + 0.008 * (noise(P, 300, 2, 33) - 0.5)) & startswith("finger")) | (startswith("thumb") & (np.hypot(np.hypot(ax - 0.739, y + 0.0525), z - 1.328) < 0.0125))
    nail = nail_zone * ((Nn[:, 2] > -0.1) | (ax > tipx - 0.014)) * (1 - 0.5 * S(0.4, 0.9, noise(P, 500, 2, 31)))''')
rep('''    isfoot = startswith("foot")
    fc = mix(np.tile(col(0.05, 0.045, 0.04), (len(x), 1)), col(0.14, 0.11, 0.08), S(0.5, 0.9, noise(P, 200, 3, 42)))
    c = mix(c, fc, np.clip(S(0.085, 0.05, z + 0.02 * (noise(P, 60, 2, 43) - 0.5)) + 0.55, 0, 1) * isfoot)''',
    '''    isfoot = startswith("foot") | startswith("toe")
    fdirt = mix(np.tile(col(0.24, 0.17, 0.11), (len(x), 1)), col(0.42, 0.33, 0.23), S(0.45, 0.8, noise(P, 150, 3, 45)))
    c = mix(c, fdirt, np.clip(S(0.20, 0.10, z + 0.03 * (noise(P, 40, 3, 46) - 0.5)), 0, 1) * 0.85 * isfoot)    # dirt to the ankles
    fblack = mix(np.tile(col(0.03, 0.028, 0.025), (len(x), 1)), col(0.10, 0.08, 0.06), S(0.5, 0.9, noise(P, 200, 3, 42)))
    blk = np.clip(np.maximum(S(0.045, 0.02, z), (Nn[:, 2] < -0.35) * 1.0), 0, 1) * isfoot
    c = mix(c, fblack, blk)                                                                                  # black soles''')
rep('''            e = mix(e, col(0.30, 0.42, 0.30), S(0.52, 0.47, alpha))
            e = mix(e, col(0.012, 0.012, 0.012), S(0.43, 0.40, alpha))''',
    '''            rag = 0.045 * np.sin(3 * ang + 1.0) + 0.035 * np.sin(5 * ang + 2.0) + 0.06 * (noise(P, 500, 2, 62) - 0.5)
            e = mix(e, col(0.30, 0.40, 0.30), S(0.62 + rag, 0.56 + rag, alpha))
            e = mix(e, col(0.012, 0.012, 0.012), S(0.47 + rag, 0.42 + rag, alpha))      # wide, ragged pupil
            e = mix(e, col(0.55, 0.10, 0.10), S(0.9, 1.25, alpha) * 0.6)''')
rep("dv = (P - np.array([ex, ey, ez])) / er", "dv = (P - np.array([ex, ey, ez - HEAD_DZ])) / er")
rep("    c = np.clip(c, 0, 1)\n    albedo = scatter(size, mask, c)\n    # height: pores", "    c = np.clip(c, 0, 1)\n    albedo = scatter(size, mask, c)\n    # height: pores")
rep("normal = height_to_normal(h2d, 12.0)", "normal = height_to_normal(h2d, 3.5)")
# robe: belt parts, collar, big stains
rep('''def paint_robe(ob):
    size = LAY["vance_robe"]["size"]
    pos, nrm, mask = raster(ob, size)
    idx = np.nonzero(mask)
    P = pos[idx].astype(np.float64)''', '''def paint_robe(ob):
    size = LAY["vance_robe"]["size"]
    pos, nrm, mask = raster(ob, size)
    pmr, rnames = partmap_for("vance_robe", size)
    idx = np.nonzero(mask)
    rname = np.array(rnames)[np.clip(pmr[idx], 0, None)]
    P = pos[idx].astype(np.float64)''')
rep("    # terry weave", '''    c = mix(c, col(0.08, 0.06, 0.05), S(0.70, 0.82, noise(P, 6, 3, 116)) * 0.8)
    c = mix(c, col(0.15, 0.11, 0.08), S(1.55, 1.62, z) * 0.6 * (0.5 + noise(P, 50, 2, 117)))        # greasy collar
    belt = np.isin(rname, ["belt", "beltend"])
    c = np.where(belt[:, None], mix(np.tile(col(0.30, 0.24, 0.17), (len(x), 1)), col(0.13, 0.10, 0.07), S(0.4, 0.8, noise(P, 40, 3, 115))), c)
    # terry weave''')
rep("np.array([0.96, 0.92, 0.70], np.float32), (gs, gs, 1))", "np.array([0.92, 0.74, 0.32], np.float32), (gs, gs, 1))")
rep('c = np.where((pname == "glass")[:, None], col(0.95, 0.90, 0.68), c)', 'c = np.where((pname == "glass")[:, None], col(0.92, 0.74, 0.32), c)')
rep('bsdf.inputs["Emission Strength"].default_value = 3.0', 'bsdf.inputs["Emission Strength"].default_value = 0.8')
open(p, "w", encoding="utf-8").write(s)
print("texture patch ok")
