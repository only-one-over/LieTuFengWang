"""Stage POLYGON Modular Fantasy Hero assets (models & textures only, never third-party scripts)."""
import gzip
import io
from pathlib import Path
import tarfile

root = Path(__file__).resolve().parents[2] / "Assets"
out = root / "ThirdParty/Synty/ModularHero"
out.mkdir(parents=True, exist_ok=True)

package, = (root / "RawAssets").glob("4011*/**/*.unitypackage")

want_exact = {
    "ModularCharacters.fbx",
    "SM_Wep_Sword_01.fbx",
    "SM_Wep_Sword_Large_01.fbx",
    "SM_Wep_Joust_01.fbx",
    "SM_Wep_Joust_02.fbx",
    "SM_Wep_Axe_01.fbx",
    "SM_Wep_Mace_01.fbx",
    "SM_Wep_Shield_01.fbx",
    "SM_Wep_Shield_Long_01.fbx",
    "PolygonFantasyHero_Texture_01.png",
    "PolygonFantasyHero_Texture_01_A.png",
    "PolygonFantasyHero_Texture_01_B.png",
    "PolygonFantasyHero_Texture_01_C.png",
    "PolygonFantasyHero_Texture_02_A.png",
    "PolygonFantasyHero_Texture_02_B.png",
    "PolygonFantasyHero_Texture_02_C.png",
    "PolygonFantasyHero_Texture_03_A.png",
    "PolygonFantasyHero_Texture_03_B.png",
    "PolygonFantasyHero_Texture_03_C.png",
    "PolygonFantasyHero_Texture_04_A.png",
    "PolygonFantasyHero_Texture_04_B.png",
    "PolygonFantasyHero_Texture_04_C.png",
    "PolygonFantasyHero_Texture_Mask_01.png",
    "PolygonFantasyHero_Texture_Mask_02.png",
    "PolygonFantasyHero_Texture_Mask_03.png",
    "PolygonFantasyHero_Texture_Mask_04.png",
    "PolygonFantasyHero_Texture_Mask_05.png",
    "PolygonFantasyHero_Texture_Mask_06.png",
}

def stage():
    extracted = set()
    with tarfile.open(fileobj=io.BytesIO(gzip.decompress(package.read_bytes())), mode="r:") as archive:
        for member in archive:
            if not member.name.endswith("/pathname"):
                continue
            full = archive.extractfile(member).read().decode().splitlines()[0]
            if "StaticParts" in full or "Masks/Old" in full:
                continue
            name = full.split("/")[-1]
            if name not in want_exact:
                continue
            asset_member = member.name[:-8] + "asset"
            data = archive.extractfile(asset_member).read()
            target = out / name
            if not target.exists() or target.read_bytes() != data:
                target.write_bytes(data)
            extracted.add(name)
            print(f"staged {name} ({len(data)} bytes)")
    missing = want_exact - extracted
    if missing:
        raise FileNotFoundError(f"Missing files: {sorted(missing)}")
    print(f"DONE: {len(extracted)} files staged to {out}")

if __name__ == "__main__":
    stage()
