"""Offline checks for role routing, catalogs and frame statistics. Python 3.11+."""
import json
from pathlib import Path
import re
import tempfile
import tomllib

from compare import timings

ROOT = Path(__file__).resolve().parents[2]
skills = ROOT/".agents/skills"
router = (skills/"router/SKILL.md").read_text(encoding="utf8")
roles = (skills/"studio-workflow/SKILL.md").read_text(encoding="utf8")

for name in ("game_designer","art_director","technical_artist","unity_engineer","performance_analyst"):
    file = ROOT/".codex/agents"/(name+".toml")
    role = tomllib.loads(file.read_text(encoding="utf8"))
    assert role["name"] == name and file.name in roles, name
    assert role["description"].strip() and role["developer_instructions"].strip(), name

for name in ("studio-workflow","blender-production"):
    assert name in router
    for file in (skills/name).rglob("*.md"):
        md = file.read_text(encoding="utf8")
        if file.name == "SKILL.md":
            assert f"name: {name}\n" in md
        for link in re.findall(r"\]\(([^)]+)\)",md):
            if not link.startswith("https://"):
                assert (file.parent/link).is_file(), link

library = json.loads((Path(__file__).parent/"library.json").read_text(encoding="utf8"))
for entry in library["models"].values():
    if "file" not in entry:
        continue
    path = ROOT/entry["file"]
    if entry.get("optional") and not path.exists():
        print("Optional source absent:", path.name)
        continue
    assert path.is_file(), path
    if "albedo" in entry:
        assert (path.parent/entry["albedo"]).is_file()
    if "proof" in entry:
        assert entry["license"] in (path.parent/entry["proof"]).read_text(encoding="utf8")
for rig in library["rigs"].values():
    assert (ROOT/rig["generator"]).is_file()
    if "model" in rig:
        assert rig["model"] in library["models"]
    if "retarget" in rig:
        assert (ROOT/rig["retarget"]).is_file()
assert len(library["materials"]) <= 8
assert all(re.fullmatch("[0-9A-F]{6}", c) for c in library["materials"].values())

with tempfile.TemporaryDirectory() as temp:
    csv = Path(temp)/"frame.csv"
    csv.write_text("frame_ms\n"+"\n".join(map(str,range(1,21))), encoding="utf8")
    assert timings(csv,"frame_ms",15) == dict(n=20, median_ms=10.5, p95_ms=19, over_budget_percent=25)
    csv.write_text("frame_ms\nnan\n", encoding="utf8")
    try:
        timings(csv,"frame_ms",15)
    except ValueError:
        pass
    else:
        raise AssertionError("Non-finite sample accepted")
print("Studio checks passed")
