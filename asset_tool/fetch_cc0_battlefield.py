"""Download verified CC0 1.0 HDRI skybox and 1K/2K PBR texture maps from Poly Haven's
documented public API (https://api.polyhaven.com) into E:\\game-app\\Assets\\Art\\CC0\\.

All downloaded assets are CC0 1.0 Public Domain (free for commercial & mobile games).
Run:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\fetch_cc0_battlefield.py
"""
from __future__ import annotations

import json
import urllib.request
from pathlib import Path

OUT = Path(r"E:\game-app\Assets\Art\CC0")
HEADERS = {"User-Agent": "RiverMarchGameDev/1.0 (https://polyhaven.com/api; CC0 asset download)"}

HDRI_CANDIDATES = [
    "autumn_field_puresky",
    "kloofendal_48d_partly_cloudy_puresky",
    "qwantani_sunset_puresky",
    "evening_road_01_puresky",
]

TEXTURE_SLOTS: dict[str, list[str]] = {
    "dirt_road": ["brown_mud_dry", "dirt_floor_01", "dry_ground_rocks", "brown_mud_03"],
    "steppe_grass": ["aerial_grass_rock", "coast_sand_rocks_02", "forrest_ground_01", "leafy_grass"],
    "cliff_rock": ["cliff_side", "rock_04", "aerial_rocks_04", "rock_08"],
    "river_pebbles": ["river_small_rocks", "river_pebbles_01", "brown_mud_leaves_01"],
    "pine_bark": ["bark_brown_02", "bark_brown_01", "pine_bark"],
    "timber_wood": ["weathered_brown_planks", "dark_wooden_planks", "rough_wood"],
    "roof_tiles": ["clay_roof_tiles", "clay_roof_tiles_02", "roof_07"],
    "tent_canvas": ["coarse_dirty_fabric", "dirty_carpet", "linen_01", "fabric_pattern_07"],
}


def fetch_json(url: str) -> dict:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=20) as resp:
        return json.loads(resp.read().decode("utf-8"))


def download_file(url: str, dst: Path) -> bool:
    if dst.exists() and dst.stat().st_size > 1024:
        print(f"  [Skip] {dst.name} already exists ({dst.stat().st_size // 1024} KB)")
        return True
    dst.parent.mkdir(parents=True, exist_ok=True)
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=45) as resp:
        data = resp.read()
    dst.write_bytes(data)
    print(f"  [OK] {dst.name} ({len(data) // 1024} KB)")
    return True


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    manifest: dict[str, dict] = {"license": "CC0 1.0 Public Domain (https://polyhaven.com)", "assets": {}}

    # 1. Fetch 2K HDRI (.hdr or .exr)
    for hid in HDRI_CANDIDATES:
        try:
            info = fetch_json(f"https://api.polyhaven.com/files/{hid}")
            hdri_node = info.get("hdri", {})
            res = "2k" if "2k" in hdri_node else ("1k" if "1k" in hdri_node else None)
            if not res:
                continue
            fmt = "hdr" if "hdr" in hdri_node[res] else ("exr" if "exr" in hdri_node[res] else None)
            if not fmt:
                continue
            url = hdri_node[res][fmt]["url"]
            print(f"[HDRI] {hid} ({res} {fmt})")
            download_file(url, OUT / "Sky" / f"BattleSky_{res}.{fmt}")
            manifest["assets"]["sky"] = {"id": hid, "res": res, "fmt": fmt}
            break
        except Exception as exc:
            print(f"  [Warn] HDRI {hid} failed: {exc}")

    # 2. Fetch 1K PBR texture maps (Diffuse + nor_gl OpenGL Normal + Rough)
    for slot, cands in TEXTURE_SLOTS.items():
        slot_dir = OUT / slot
        for tid in cands:
            try:
                info = fetch_json(f"https://api.polyhaven.com/files/{tid}")
                diff = info.get("Diffuse", {}).get("1k", {})
                norm = info.get("nor_gl", {}).get("1k", {})
                if not diff or not norm:
                    continue
                print(f"[TEX:{slot}] {tid}")
                for map_key, out_name in (("Diffuse", f"{slot}_diff.jpg"), ("nor_gl", f"{slot}_nor_gl.jpg"), ("Rough", f"{slot}_rough.jpg")):
                    node = info.get(map_key, {}).get("1k", {})
                    if not node:
                        continue
                    ext = "jpg" if "jpg" in node else ("png" if "png" in node else None)
                    if not ext:
                        continue
                    dst = slot_dir / out_name.replace(".jpg", f".{ext}")
                    download_file(node[ext]["url"], dst)
                manifest["assets"][slot] = {"id": tid, "res": "1k"}
                break
            except Exception as exc:
                print(f"  [Warn] TEX {tid} failed: {exc}")

    (OUT / "LICENSE_CC0.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"[Done] Downloaded {len(manifest['assets'])} CC0 asset sets into {OUT}")


if __name__ == "__main__":
    main()
