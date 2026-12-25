"""Extract all .unitypackage archives under E:\\game-app\\Assets\\RawAssets
into E:\\game-app\\Assets\\ThirdParty\\Synty\\Packs\\<PackRoot>\\...
with strict deduplication:
  1. Skip if GUID already exists in E:\\game-app\\Assets or was already extracted.
  2. Skip if target pathname already exists or was already extracted.
  3. Skip if exact SHA-256 file content already exists in Assets\\ThirdParty\\Synty
     or was already extracted from an earlier pack.
Preserves original asset.meta files so Unity GUID links inside prefabs/materials stay intact.
Never deletes the original .unitypackage files in Assets\\RawAssets.
"""
from __future__ import annotations

import hashlib
import json
import os
import tarfile
from pathlib import Path

ASSETS = Path(r"E:\game-app\Assets")
RAW_DIR = ASSETS / "RawAssets"
OUT_BASE = ASSETS / "ThirdParty" / "Synty" / "Packs"
REPORT_PATH = Path(r"E:\game-app\Tools\extract_raw_report.json")


def collect_existing() -> tuple[dict[str, str], set[str], dict[str, str]]:
    existing_guids: dict[str, str] = {}
    existing_paths: set[str] = set()
    thirdparty_hashes: dict[str, str] = {}

    for root, _dirs, files in os.walk(ASSETS):
        rel_root = Path(root).relative_to(ASSETS)
        if rel_root.parts and rel_root.parts[0].lower() == "rawassets":
            continue
        is_tp = bool(rel_root.parts and rel_root.parts[0].lower() == "thirdparty")
        for fn in files:
            p = Path(root) / fn
            rel = str(p.relative_to(ASSETS)).replace("\\", "/")
            existing_paths.add(rel.lower())
            if fn.endswith(".meta"):
                try:
                    with open(p, "r", encoding="utf-8", errors="ignore") as f:
                        for line in f:
                            if line.startswith("guid:"):
                                existing_guids[line.split(":", 1)[1].strip().lower()] = rel[:-5]
                                break
                except Exception:
                    pass
            elif is_tp:
                try:
                    h = hashlib.sha256(p.read_bytes()).hexdigest()
                    thirdparty_hashes.setdefault(h, rel)
                except Exception:
                    pass
    return existing_guids, existing_paths, thirdparty_hashes


def main() -> None:
    OUT_BASE.mkdir(parents=True, exist_ok=True)
    existing_guids, existing_paths, existing_hashes = collect_existing()
    print(f"[Init] Existing Assets: {len(existing_guids)} GUIDs, {len(existing_hashes)} ThirdParty hashes")

    pkgs = sorted(RAW_DIR.rglob("*.unitypackage"))
    summary: dict = {"outputRoot": str(OUT_BASE), "packs": [], "totals": {}}

    tot_scanned = 0
    tot_extracted = 0
    tot_bytes = 0
    skip_counts = {
        "dup_guid_existing": 0,
        "dup_guid_crosspack": 0,
        "dup_path": 0,
        "dup_hash_thirdparty": 0,
        "dup_hash_crosspack": 0,
    }
    extracted_guids: dict[str, str] = {}
    extracted_hashes: dict[str, str] = {}
    skipped_samples: list[dict] = []

    for pkg in pkgs:
        # Read all tar members grouped by GUID folder
        entries: dict[str, dict] = {}
        with tarfile.open(pkg, "r:*") as tf:
            for m in tf.getmembers():
                if not m.isfile():
                    continue
                parts = m.name.lstrip("./").split("/")
                if len(parts) < 2:
                    continue
                guid, kind = parts[0], parts[1]
                rec = entries.setdefault(guid, {})
                if kind == "pathname":
                    lines = tf.extractfile(m).read().decode("utf-8", errors="replace").splitlines()
                    if lines:
                        rec["pathname"] = lines[0].strip().replace("\\", "/")
                elif kind == "asset":
                    rec["asset"] = tf.extractfile(m).read()
                elif kind == "asset.meta":
                    rec["meta"] = tf.extractfile(m).read()

        p_scanned = 0
        p_extracted = 0
        p_skipped = 0
        p_bytes = 0

        for guid, rec in entries.items():
            pn = rec.get("pathname")
            data = rec.get("asset")
            if not pn or data is None:
                continue
            p_scanned += 1
            tot_scanned += 1

            # Strip leading Assets/ and route under Assets/ThirdParty/Synty/Packs/
            rel_sub = pn[7:] if pn.lower().startswith("assets/") else pn
            rel_sub = rel_sub.lstrip("/")
            dst = OUT_BASE / Path(rel_sub)
            dst_rel = str(dst.relative_to(ASSETS)).replace("\\", "/")
            gl = guid.lower()
            h = hashlib.sha256(data).hexdigest()

            reason = None
            dup_of = None
            if gl in existing_guids:
                reason, dup_of = "dup_guid_existing", existing_guids[gl]
            elif gl in extracted_guids:
                reason, dup_of = "dup_guid_crosspack", extracted_guids[gl]
            elif dst_rel.lower() in existing_paths or dst.exists():
                reason, dup_of = "dup_path", dst_rel
            elif h in existing_hashes:
                reason, dup_of = "dup_hash_thirdparty", existing_hashes[h]
            elif h in extracted_hashes:
                reason, dup_of = "dup_hash_crosspack", extracted_hashes[h]

            if reason is not None:
                skip_counts[reason] += 1
                p_skipped += 1
                if len(skipped_samples) < 80:
                    skipped_samples.append({"pack": pkg.name, "path": rel_sub, "reason": reason, "dup_of": dup_of})
                continue

            dst.parent.mkdir(parents=True, exist_ok=True)
            dst.write_bytes(data)
            meta = rec.get("meta")
            if meta is not None:
                Path(str(dst) + ".meta").write_bytes(meta)

            extracted_guids[gl] = dst_rel
            extracted_hashes[h] = dst_rel
            existing_paths.add(dst_rel.lower())
            p_extracted += 1
            tot_extracted += 1
            p_bytes += len(data)
            tot_bytes += len(data)

        print(f"  [OK] {pkg.name:58s} | scanned={p_scanned:4d} extracted={p_extracted:4d} skipped={p_skipped:3d} ({p_bytes/1048576:5.1f} MB)")
        summary["packs"].append({
            "pack": pkg.name,
            "scanned": p_scanned,
            "extracted": p_extracted,
            "skipped": p_skipped,
            "extractedMB": round(p_bytes / 1048576.0, 2),
        })

    summary["totals"] = {
        "scanned": tot_scanned,
        "extracted": tot_extracted,
        "skippedTotal": sum(skip_counts.values()),
        "skipBreakdown": skip_counts,
        "extractedMB": round(tot_bytes / 1048576.0, 2),
    }
    summary["skippedSamples"] = skipped_samples
    REPORT_PATH.write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"\n[Done] Extracted {tot_extracted}/{tot_scanned} files ({tot_bytes/1048576:.1f} MB), skipped {sum(skip_counts.values())} duplicates: {skip_counts}")
    print(f"[Report] {REPORT_PATH}")


if __name__ == "__main__":
    main()
