"""Safely extract curated stylized VFX PNG textures from RawCC0/Toon Projectiles 2 v1.0.unitypackage.
Extracts ONLY PNG textures into Assets/ThirdParty/ToonVFX/ — never imports third-party scripts,
shaders, prefabs, or project settings.
"""
import os
import tarfile

PKG = r"e:\game-app\RawCC0\04_VFX\Toon_Projectiles_2_v1.0.unitypackage"
OUT_DIR = r"e:\game-app\Assets\ThirdParty\ToonVFX"

WANT = {
    "Assets/Hovl Studio/Toon Projectiles 2/Textures/Trail25.png": "ArrowTrail_Soft.png",
    "Assets/Hovl Studio/Toon Projectiles 2/Textures/Trail5.png": "ArrowTrail_Sharp.png",
    "Assets/Hovl Studio/Toon Projectiles 2/Textures/Impact1.png": "Impact_Burst.png",
    "Assets/Hovl Studio/Toon Projectiles 2/Textures/Smoke18n.png": "Dust_Puff.png",
    "Assets/Hovl Studio/Toon Projectiles 2/Textures/Smoke3.png": "Smoke_Wisp.png",
    "Assets/Hovl Studio/Toon Projectiles 2/Textures/Flare10.png": "Spark_Flare.png",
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
            print(f"[stage_toon_vfx] {out_name} <- {asset_path} ({os.path.getsize(out_path)} bytes)")
            extracted += 1

        print(f"[stage_toon_vfx] Done: {extracted}/{len(WANT)} textures staged in {OUT_DIR}")


if __name__ == "__main__":
    main()
