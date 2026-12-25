"""Extract curated multi-civilization headgear, crowns, quivers, banners, tents, horns,
and eastern secondary weapons from RawCC0 unitypackages into Assets/ThirdParty/Synty/MultiCiv/.
Does NOT extract any third-party .cs, .shader, or project settings.
"""
import os
import tarfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_BASE = os.path.join(ROOT, "Assets", "ThirdParty", "Synty", "MultiCiv")

JOBS = [
    (
        "AncientEmpire",
        os.path.join(ROOT, "RawCC0", "4004_低多边形古罗马帝国", "POLYGON - Ancient_Empire_-_Low_Poly_3D_Art_by_Synty_v1.0.unitypackage"),
        [
            "SM_Chr_Attach_Helmet_01.fbx",
            "SM_Chr_Attach_Helmet_02.fbx",
            "SM_Chr_Attach_Helmet_03.fbx",
            "SM_Chr_Attach_Helmet_04.fbx",
            "SM_Chr_Attach_Helmet_05.fbx",
            "SM_Chr_Attach_Helmet_06.fbx",
            "SM_Chr_Attach_Helmet_07.fbx",
            "SM_Chr_Attach_Helmet_08.fbx",
            "SM_Chr_Attach_Crown_Leaf_01.fbx",
            "SM_Prop_Banner_01.fbx",
            "SM_Prop_Banner_02.fbx",
            "PolygonAncientWorlds_Texture_01_A.png",
        ],
        "Alts/PolygonAncientWorlds_Texture_01_A.png",
    ),
    (
        "Samurai",
        os.path.join(ROOT, "RawCC0", "4038_武士建筑人物资产", "POLYGON - Samurai Pack v1.2.unitypackage"),
        [
            "SM_Prop_Flag_01.fbx",
            "SM_Prop_Flag_02.fbx",
            "SM_Prop_Tent_01.fbx",
            "SM_Wep_BoStaff_01.fbx",
            "SM_Wep_Ninjato_01.fbx",
            "SM_Wep_Tanto_01.fbx",
            "PolygonSamurai_Tex_01.png",
        ],
        None,
    ),
    (
        "Vikings",
        os.path.join(ROOT, "RawCC0", "4032_低面维京场景角色", "POLYGON - Vikings Pack 1.0.unitypackage"),
        [
            "SM_Prop_Flag_01.fbx",
            "SM_Wep_Horn_01.fbx",
            "SM_Prop_Shield_Decor_01.fbx",
            "SM_Prop_Shield_Decor_02.fbx",
            "Texture_01.png",
        ],
        "Textures/Texture_01.png",
    ),
    (
        "Kingdom",
        os.path.join(ROOT, "RawCC0", "4012_低多边形幻想王国", "POLYGON - Fantasy Kingdom v1.01.unitypackage"),
        [
            "SM_Chr_Attach_King_Crown_01.fbx",
            "SM_Chr_Attach_Queen_Crown_01.fbx",
            "SM_Prop_Quiver_01.fbx",
            "SM_Prop_Quiver_02.fbx",
            "SM_Bld_Tent_Large_01.fbx",
            "PolygonFantasyKingdom_Texture_01_A.png",
        ],
        "Textures/PolygonFantasyKingdom_Texture_01_A.png",
    ),
]


def extract_one(subfolder, pkg, want_list, tex_hint):
    if not os.path.isfile(pkg):
        print(f"[SKIP MISSING PKG] {pkg}")
        return 0, 0
    want = set(want_list)
    out_dir = os.path.join(OUT_BASE, subfolder)
    os.makedirs(out_dir, exist_ok=True)
    done = set()
    total_bytes = 0
    with tarfile.open(pkg, "r:gz") as tf:
        by_dir = {}
        for m in tf.getmembers():
            ps = m.name.split("/")
            if len(ps) == 2:
                by_dir.setdefault(ps[0], {})[ps[1]] = m
        for d, es in by_dir.items():
            if "pathname" not in es or "asset" not in es:
                continue
            path = tf.extractfile(es["pathname"]).read().decode("utf-8", "ignore").splitlines()[0].strip().replace("\\", "/")
            bn = os.path.basename(path)
            if bn not in want or bn in done:
                continue
            if tex_hint and bn.lower().endswith(".png") and tex_hint not in path:
                continue
            dst = os.path.join(out_dir, bn)
            with tf.extractfile(es["asset"]) as src, open(dst, "wb") as f:
                data = src.read()
                f.write(data)
            total_bytes += len(data)
            done.add(bn)
    missing = sorted(want - done)
    print(f"[{subfolder}] extracted {len(done)}/{len(want)} files ({total_bytes / 1024:.0f} KB)" + (f" | MISSING: {missing}" if missing else ""))
    return len(done), total_bytes


def main():
    os.makedirs(OUT_BASE, exist_ok=True)
    total_files = 0
    total_bytes = 0
    for sub, pkg, wants, hint in JOBS:
        n, b = extract_one(sub, pkg, wants, hint)
        total_files += n
        total_bytes += b
    print(f"DONE: {total_files} files ({total_bytes / (1024 * 1024):.2f} MB) -> {OUT_BASE}")


if __name__ == "__main__":
    main()
