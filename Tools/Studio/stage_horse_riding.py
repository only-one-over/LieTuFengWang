"""Safely extract curated Horseback Rider FBX animations from Horse Animset Pro v4.4.5a.
Extracts ONLY FBX animation files into Assets/ThirdParty/CuratedAnims/ — never imports third-party
scripts, controllers, shaders, or project settings.
"""
import os
import tarfile

PKG = r"e:\game-app\RawCC0\01_Animations\Horse_Animset_Pro_4.4.5a.unitypackage"
OUT_DIR = r"e:\game-app\Assets\ThirdParty\CuratedAnims"

WANT = {
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Rider/Rider_Idle_01.FBX": "ride_idle.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Rider/Rider_Walk.FBX": "ride_walk.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Rider/Rider_Trot.FBX": "ride_trot.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Rider/Rider_Gallop.FBX": "ride_gallop.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Rider/Rider_Sprint.FBX": "ride_sprint.fbx",
    "Assets/Malbers Animations/Common/Human Anims/Weapons/Sword_OneHand/Rider_Weapon_Sword_New.FBX": "ride_weapon_sword.fbx",
    "Assets/Malbers Animations/Common/Human Anims/Weapons/Spear/Rider_Weapon_Spear.fbx": "ride_weapon_spear.fbx",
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
            print(f"[stage_horse_riding] {out_name} <- {os.path.basename(asset_path)} ({os.path.getsize(out_path)} bytes)")
            extracted += 1

        print(f"[stage_horse_riding] Done: {extracted}/{len(WANT)} rider FBX clips staged in {OUT_DIR}")


if __name__ == "__main__":
    main()
