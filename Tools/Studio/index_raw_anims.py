"""Scan RawCC0/1-全套动作库带预览 and index curated Three Kingdoms combat/archery/riding/death FBX clips."""
import json
from pathlib import Path

root = Path(__file__).resolve().parents[2]
anim_root = root / "RawCC0/01_Animations/Mixamo_Full_Anim_Library"
out_json = root / "Tools/Studio/curated_anims_index.json"

categories = {
    "archery": ["bow", "arrow", "arch", "shoot_arrow", "aim_overdraw", "aim_recoil"],
    "sword_shield": ["sword_and_shield", "great_sword", "slash", "sword_slash", "stab", "thrust"],
    "spear_polearm": ["spear", "halberd", "polearm", "pike", "staff_attack", "bayonet"],
    "riding_mounted": ["horse", "ride", "riding", "mounted", "saddle", "gallop"],
    "knockback_death": ["knockback", "flying_back", "falling_back_death", "death_from", "dying", "impact"],
    "block_parry": ["block_idle", "parry", "outward_block", "left_block", "right_block"],
    "locomotion_idle": ["breathing_idle", "ready_idle", "offensive_idle", "sprint", "charge", "idle_to_running"],
}

def main():
    if not anim_root.exists():
        print(f"Missing {anim_root}")
        return
    all_fbx = sorted(anim_root.rglob("*.fbx"))
    result = {k: [] for k in categories}
    for f in all_fbx:
        low = f.name.lower()
        rel = str(f.relative_to(root)).replace("\\", "/")
        for cat, kws in categories.items():
            if any(kw in low for kw in kws):
                result[cat].append({"name": f.stem, "path": rel, "bytes": f.stat().st_size})
    summary = {k: len(v) for k, v in result.items()}
    payload = {"total_fbx_scanned": len(all_fbx), "counts": summary, "categories": result}
    out_json.write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"Scanned {len(all_fbx)} FBX files -> {out_json}")
    for k, v in summary.items():
        sample = [item["name"] for item in result[k][:6]]
        print(f"  {k}: {v} clips  e.g. {sample}")

if __name__ == "__main__":
    main()
