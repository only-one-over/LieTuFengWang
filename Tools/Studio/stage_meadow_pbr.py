"""Stage curated Synty POLYGON Meadow Forest PBR textures only (no scripts/shaders/settings)."""
import gzip
import io
from pathlib import Path
import tarfile

root = Path(__file__).resolve().parents[2]
pkg = root / "RawCC0/02_Environment/POLYGON_Meadow_Forest_1.8.0.unitypackage"
out = root / "Assets/ThirdParty/Synty/MeadowPBR"
out.mkdir(parents=True, exist_ok=True)

want_exact = {
    "Grass_Texture_01.png",
    "Ground_Normals_01.png",
    "RockWall_Texture_01.png",
    "RockWall_Normals_01.png",
    "Dirt_Cracked_Pebbles_Texture_01.png",
    "Dirt_Cracked_Pebbles_Normals_01.png",
    "WaterNormals_01.png",
}

def stage():
    extracted = set()
    with tarfile.open(fileobj=io.BytesIO(gzip.decompress(pkg.read_bytes())), mode="r:") as archive:
        for member in archive:
            if not member.name.endswith("/pathname"):
                continue
            full = archive.extractfile(member).read().decode().splitlines()[0]
            name = full.split("/")[-1]
            if name not in want_exact:
                continue
            # Prefer PNB_Meadow_Forest/Terrain/ copies when duplicates exist
            if name == "WaterNormals_01.png" and "PNB_Core" not in full:
                continue
            asset_member = member.name[:-8] + "asset"
            data = archive.extractfile(asset_member).read()
            target = out / name
            if not target.exists() or target.read_bytes() != data:
                target.write_bytes(data)
            extracted.add(name)
            print(f"staged {name} ({len(data)} bytes) from {full}")
    missing = want_exact - extracted
    if missing:
        raise FileNotFoundError(f"Missing: {sorted(missing)}")
    print(f"DONE: {len(extracted)} PBR textures staged to {out}")

if __name__ == "__main__":
    stage()
