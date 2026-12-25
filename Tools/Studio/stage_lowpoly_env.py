"""Stage curated Asian environment FBX & textures from Lowpoly Style Ultra Pack 1.2 (no scripts/settings)."""
import gzip
import io
from pathlib import Path
import tarfile

root = Path(__file__).resolve().parents[2]
pkg = root / "RawCC0/02_Environment/Lowpoly_Style_Ultra_Pack_1.2.unitypackage"
out = root / "Assets/ThirdParty/LowpolyEnv"
out.mkdir(parents=True, exist_ok=True)

want_exact = {
    "AsiaTree1.fbx",
    "RedMapleTree1.fbx",
    "DoubleTree.fbx",
    "Conifer1_Low.fbx",
    "Conifer2_Low.fbx",
    "AsianHouse_2.fbx",
    "AsianHouse_Big2.fbx",
    "AsianHouse_Big3.fbx",
    "RockFormation1.fbx",
    "RockFormation2.fbx",
    "RockFormation3.fbx",
    "DistantBackgroundMountains.fbx",
    "Mountains.fbx",
    "ParticleCloudWhite.png",
    "WaterWavesNormal.png",
    "T_MapleLeaf.png",
    "T_Oak.png",
    "T_Roof_CV.png",
    "T_Roof_Normal.png",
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
            asset_member = member.name[:-8] + "asset"
            data = archive.extractfile(asset_member).read()
            target = out / name
            if not target.exists() or target.read_bytes() != data:
                target.write_bytes(data)
            extracted.add(name)
            print(f"staged {name} ({len(data)} bytes)")
    missing = want_exact - extracted
    if missing:
        print(f"WARNING missing: {sorted(missing)}")
    print(f"DONE: {len(extracted)} files staged to {out}")

if __name__ == "__main__":
    stage()
