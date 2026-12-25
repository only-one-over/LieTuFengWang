"""Safely extract curated low-poly Meadow Forest FBX props from POLYGON Meadow Forest v1.8.0
into Assets/ThirdParty/Synty/MeadowProps/ (zero scripts, shaders, prefabs, or settings).
"""
import os
import tarfile

PKG = r"e:\game-app\RawCC0\02_Environment\POLYGON_Meadow_Forest_1.8.0.unitypackage"
OUT_DIR = r"e:\game-app\Assets\ThirdParty\Synty\MeadowProps"

WANT = {
    "Assets/PolygonNatureBiomes/PNB_Meadow_Forest/Models/SM_Env_Bush_01.fbx": "SM_Env_Bush_01.fbx",
    "Assets/PolygonNatureBiomes/PNB_Meadow_Forest/Models/SM_Env_Bush_02.fbx": "SM_Env_Bush_02.fbx",
    "Assets/PolygonNatureBiomes/PNB_Meadow_Forest/Models/SM_Env_Tree_Meadow_01.fbx": "SM_Env_Tree_Meadow_01.fbx",
    "Assets/PolygonNatureBiomes/PNB_Meadow_Forest/Models/SM_Env_Tree_Birch_01.fbx": "SM_Env_Tree_Birch_01.fbx",
    "Assets/PolygonNatureBiomes/PNB_Meadow_Forest/Models/SM_Prop_Meadow_Fence_01.fbx": "SM_Prop_Meadow_Fence_01.fbx",
    "Assets/PolygonNatureBiomes/PNB_Meadow_Forest/Models/SM_Prop_Stonewall_Small_01.fbx": "SM_Prop_Stonewall_Small_01.fbx",
}


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    with tarfile.open(PKG, "r:gz") as tar:
        members = {m.name: m for m in tar.getmembers()}
        guid_to_asset = {}
        for name, m in members.items():
            if name.endswith("/pathname"):
                guid = name.split("/", 1)[0]
                raw = tar.extractfile(m).read().decode("utf-8", "ignore").splitlines()
                if raw:
                    guid_to_asset[guid] = raw[0].strip()

        extracted = 0
        for guid, asset_path in guid_to_asset.items():
            if asset_path not in WANT:
                continue
            data_key = f"{guid}/asset"
            if data_key not in members:
                continue
            out_name = WANT[asset_path]
            out_path = os.path.join(OUT_DIR, out_name)
            with tar.extractfile(members[data_key]) as src, open(out_path, "wb") as dst:
                dst.write(src.read())
            print(f"[stage_meadow_props] {out_name} ({os.path.getsize(out_path)} bytes)")
            extracted += 1

        print(f"[stage_meadow_props] Done: {extracted}/{len(WANT)} props staged in {OUT_DIR}")


if __name__ == "__main__":
    main()
