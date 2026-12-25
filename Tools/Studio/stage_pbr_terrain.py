"""Safely extract curated PBR terrain textures from RawCC0/PBR Material Bundle Vol1 (445)_V1.0.unitypackage.
Extracts ONLY PNG albedo + normal maps into Assets/ThirdParty/PBRTerrain/ — never imports third-party
scripts, materials, shaders, or project settings.
"""
import os
import tarfile

PKG = r"e:\game-app\RawCC0\03_Materials_PBR\PBR_Material_Bundle_Vol1_445.unitypackage"
OUT_DIR = r"e:\game-app\Assets\ThirdParty\PBRTerrain"

WANT = {
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/ground_grass_1_AlbedoTransparency.png": "Grass_Albedo.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/ground_grass_1_Normal.png": "Grass_Normal.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/grass_dry_Base_Color.png": "DryGrass_Albedo.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/grass_dry_Normal.png": "DryGrass_Normal.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/ground_dirt_AlbedoTransparency.png": "Dirt_Albedo.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/ground_dirt_Normal.png": "Dirt_Normal.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/rock_moss_AlbedoTransparency.png": "Rock_Albedo.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/rock_moss_Normal.png": "Rock_Normal.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/floor_rocks_pavement_basecolor.png": "Road_Albedo.png",
    "Assets/PBR Material Bundle Vol1/Ultimate Material Pack 1-2/Texture/floor_rocks_pavement_normal.png": "Road_Normal.png",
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
            print(f"[stage_pbr_terrain] {out_name} <- {os.path.basename(asset_path)} ({os.path.getsize(out_path)} bytes)")
            extracted += 1

        print(f"[stage_pbr_terrain] Done: {extracted}/{len(WANT)} textures staged in {OUT_DIR}")


if __name__ == "__main__":
    main()
