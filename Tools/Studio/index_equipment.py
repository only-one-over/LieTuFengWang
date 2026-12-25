"""Inventory local POLYGON packages without importing package assets or scripts."""
from pathlib import Path
import csv
import gzip
import re
import tarfile

root = Path(__file__).resolve().parents[2]
out = root / "Artifacts/Studio/Equipment.csv"
categories = {
    "siege": "ballista|catapult|trebuchet|siege|battering|ladder",
    "mount": "horse|bridle|stirrup|saddle|barding",
    "ranged": "crossbow|_bow_|quiver|arrow",
    "shield": "shield|sheild|buckler",
    "polearm": "halberd|spear|pike|lance|joust",
    "melee": "axe|sword|dagger|mace|rapier|hammer|scythe",
    "armor": "helmet|pauldron|shoulder|chest|armor|armour|gauntlet|greave|elbow|knee|cape|torso|boots",
    "weapon": "_wep_|weapon",
}


def inventory(package):
    # Open gzip separately because some Unity archives have optional gzip headers.
    with gzip.open(package, "rb") as stream, tarfile.open(fileobj=stream, mode="r|") as archive:
        for entry in archive:
            if not entry.name.endswith("/pathname"):
                continue
            path = archive.extractfile(entry).read().decode("utf8").splitlines()[0]
            name = Path(path).name.lower()
            if not name.endswith((".fbx", ".png")) or "collision" in name:
                continue
            if name.endswith(".png"):
                group = "texture"
            else:
                group = next((k for k, pattern in categories.items() if re.search(pattern, name)), None)
            if group:
                yield (package.relative_to(root / "Assets/RawAssets").parts[0][:4], group, path)


if __name__ == "__main__":
    packages = sorted((root / "Assets/RawAssets").rglob("*.unitypackage"))
    rows = sorted(row for package in packages for row in inventory(package))
    out.parent.mkdir(parents=True, exist_ok=True)
    with out.open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(("package", "category", "path"))
        writer.writerows(rows)
    print(out, len(packages), len(rows))
