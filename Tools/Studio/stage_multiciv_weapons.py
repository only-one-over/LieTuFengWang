"""Extract curated weapons, shields, and main atlas textures from Ancient Empire
and Vikings unitypackages into Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/
for the multi-civilization fantasy arsenal.
"""
import os
import tarfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "ThirdParty", "Synty", "ModularHero", "ExtraWeapons")

JOBS = [
    (
        os.path.join(ROOT, "RawCC0", "4004_低多边形古罗马帝国", "POLYGON - Ancient_Empire_-_Low_Poly_3D_Art_by_Synty_v1.0.unitypackage"),
        {
            "SM_Wep_Sword_02.fbx": "AE_Sword_02.fbx",
            "SM_Wep_Spear_02.fbx": "AE_Spear_02.fbx",
            "SM_Wep_Axe_02.fbx": "AE_Axe_02.fbx",
            "SM_Wep_Shield_03.fbx": "AE_Shield_03.fbx",
            "PolygonAncientWorlds_Texture_01_A.png": "PolygonAncientWorlds_Texture_01_A.png",
        },
    ),
    (
        os.path.join(ROOT, "RawCC0", "4032_低面维京场景角色", "POLYGON - Vikings Pack 1.0.unitypackage"),
        {
            "SM_Wep_LargeAxe_01.fbx": "VK_LargeAxe_01.fbx",
            "SM_Wep_HammerLarge_01.fbx": "VK_HammerLarge_01.fbx",
            "SM_Wep_Shield_04.fbx": "VK_Shield_04.fbx",
            "Texture_01.png": "Vikings_Texture_01.png",
        },
    ),
]


def extract_job(pkg, want):
    if not os.path.isfile(pkg):
        raise FileNotFoundError(f"Missing package: {pkg}")
    done = set()
    with tarfile.open(pkg, "r:gz") as tf:
        by_dir = {}
        for m in tf.getmembers():
            ps = m.name.split("/")
            if len(ps) == 2:
                by_dir.setdefault(ps[0], {})[ps[1]] = m
        for d, es in by_dir.items():
            if "pathname" not in es or "asset" not in es:
                continue
            path = tf.extractfile(es["pathname"]).read().decode("utf-8", "ignore").splitlines()[0].strip()
            bn = os.path.basename(path)
            if bn not in want or bn in done:
                continue
            # Prefer Alts/PolygonAncientWorlds_Texture_01_A.png over Grey
            if bn == "PolygonAncientWorlds_Texture_01_A.png" and "Alts" not in path:
                continue
            # Prefer main Vikings Texture_01.png
            if bn == "Texture_01.png" and "Textures/Texture_01.png" not in path.replace("\\", "/"):
                continue
            dst = os.path.join(OUT_DIR, want[bn])
            with tf.extractfile(es["asset"]) as src, open(dst, "wb") as f:
                f.write(src.read())
            done.add(bn)
            print(f"Extracted {want[bn]} ({os.path.getsize(dst)} bytes) <- {path}")
    missing = sorted(set(want.keys()) - done)
    if missing:
        raise RuntimeError(f"Missing from {os.path.basename(pkg)}: {missing}")


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    for pkg, want in JOBS:
        extract_job(pkg, want)
    print(f"Done: staged multi-civ weapons & textures into {OUT_DIR}")


if __name__ == "__main__":
    main()
