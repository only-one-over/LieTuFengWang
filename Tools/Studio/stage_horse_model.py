"""Safely extract curated Horse Poly Art model, textures & 7 in-place gait FBXs from Horse Animset Pro v4.4.5a.
Extracts ONLY FBX and PNG assets into Assets/ThirdParty/HorsePro/ — never imports third-party scripts,
controllers, shaders, or project settings.
"""
import os
import tarfile

PKG = r"e:\game-app\RawCC0\01_Animations\Horse_Animset_Pro_4.4.5a.unitypackage"
OUT_DIR = r"e:\game-app\Assets\ThirdParty\HorsePro"

WANT = {
    "Assets/Malbers Animations/Horse AnimSet Pro/7 - Models/Horses/Horse Poly Art.FBX": "Horse_PolyArt.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/5 - Materials & Textures/Horse Poly Art/T_Horse_Sadle_Armour_1.png": "Horse_PolyArt_Tex1.png",
    "Assets/Malbers Animations/Horse AnimSet Pro/5 - Materials & Textures/Horse Poly Art/T_Horse_Sadle_Armour_2.png": "Horse_PolyArt_Tex2.png",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Idle_01.FBX": "h_idle.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Walk_IP.FBX": "h_walk.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Trot_IP.FBX": "h_trot.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Canter_IP.FBX": "h_canter.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Gallop_IP.FBX": "h_gallop.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Sprint_IP.FBX": "h_sprint.fbx",
    "Assets/Malbers Animations/Horse AnimSet Pro/2 - Animations/Animations Clips/Horse/H_Death_Gallop.FBX": "h_death.fbx",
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
            print(f"[stage_horse_model] {out_name} <- {os.path.basename(asset_path)} ({os.path.getsize(out_path)} bytes)")
            extracted += 1

        print(f"[stage_horse_model] Done: {extracted}/{len(WANT)} assets staged in {OUT_DIR}")


if __name__ == "__main__":
    main()
