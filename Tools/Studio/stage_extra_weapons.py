"""Extract curated eastern weapons (Samurai Naginata, JuMonjiYari, Odachi) and texture
from RawCC0/4038_武士建筑人物资产/POLYGON - Samurai Pack v1.2.unitypackage into
Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/.
"""
import os
import tarfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
PKG = os.path.join(ROOT, "RawCC0", "4038_武士建筑人物资产", "POLYGON - Samurai Pack v1.2.unitypackage")
OUT_DIR = os.path.join(ROOT, "Assets", "ThirdParty", "Synty", "ModularHero", "ExtraWeapons")

WANT = {
    "SM_Wep_Odachi_01.fbx",
    "SM_Wep_Naginata_01.fbx",
    "SM_Wep_Naginata_02.fbx",
    "SM_Wep_JuMonjiYari_01.fbx",
    "PolygonSamurai_Tex_01.png",
}


def main():
    if not os.path.isfile(PKG):
        raise FileNotFoundError(f"Missing package: {PKG}")
    os.makedirs(OUT_DIR, exist_ok=True)
    extracted = []
    with tarfile.open(PKG, "r:gz") as tf:
        by_dir = {}
        for m in tf.getmembers():
            parts = m.name.split("/")
            if len(parts) != 2:
                continue
            d, f = parts
            by_dir.setdefault(d, {})[f] = m

        for d, entries in by_dir.items():
            if "pathname" not in entries or "asset" not in entries:
                continue
            path = tf.extractfile(entries["pathname"]).read().decode("utf-8", "ignore").splitlines()[0].strip()
            bn = os.path.basename(path)
            if bn not in WANT:
                continue
            # Avoid duplicates across subdirs if any
            if bn in extracted:
                continue
            dst = os.path.join(OUT_DIR, bn)
            with tf.extractfile(entries["asset"]) as src, open(dst, "wb") as out:
                out.write(src.read())
            extracted.append(bn)
            print(f"Extracted {bn} ({os.path.getsize(dst)} bytes) <- {path}")

    missing = sorted(WANT - set(extracted))
    if missing:
        raise RuntimeError(f"Missing from package: {missing}")
    print(f"Done: {len(extracted)} files staged to {OUT_DIR}")


if __name__ == "__main__":
    main()
