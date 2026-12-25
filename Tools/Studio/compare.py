"""Stack two matched render sheets, or summarize measured frame times."""
import argparse
import csv
import json
from math import ceil, isfinite
from pathlib import Path
from statistics import median


def timings(path, column, budget):
    with path.open(encoding="utf-8-sig", newline="") as f:
        values = sorted(float(row[column]) for row in csv.DictReader(f))
    if not values or any(not isfinite(v) or v <= 0 for v in values):
        raise ValueError(f"Expected positive, finite frame times in {path}")
    return dict(n=len(values), median_ms=median(values), p95_ms=values[ceil(.95*len(values))-1],
                over_budget_percent=100*sum(v > budget for v in values)/len(values))


def sheets(a, b):
    import bpy
    import numpy as np
    reports = [json.loads((p/"report.json").read_text(encoding="utf8")) for p in (a,b)]
    for field in ("blender", "renderer_sha256"):
        if not reports[0].get(field) or reports[0][field] != reports[1].get(field):
            raise ValueError("Mismatched or missing "+field)
    settings = [r["settings"] for r in reports]
    for key in ("asset","action"):
        if settings[0][key] != settings[1][key]:
            raise ValueError("Different "+key)
    if a.resolve()==b.resolve() or any(r["status"]!="completed" for r in reports):
        raise ValueError("Two distinct completed batches required")
    images = [bpy.data.images.load(str((p/"sheet.png").resolve())) for p in (b,a)]
    w,h = images[0].size
    if not w*h or list(images[1].size)!=[w,h]:
        raise ValueError("Mismatched sheets")
    output = b/("against-"+a.resolve().name+".png")
    if output.exists():
        raise FileExistsError(output)
    sheet = bpy.data.images.new("Comparison", width=w, height=2*h, alpha=True)
    pixels = np.empty((2,w*h*4), dtype=np.float32)
    for image, row in zip(images,pixels):
        image.pixels.foreach_get(row)
    sheet.pixels.foreach_set(pixels.ravel())
    sheet.filepath_raw = str(output.resolve())
    sheet.file_format = "PNG"
    sheet.save()
    print(output)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode",choices=("frames","sheets"))
    parser.add_argument("before",type=Path)
    parser.add_argument("after",type=Path)
    parser.add_argument("--column",default="frame_ms")
    parser.add_argument("--fps",type=int,default=30)
    args = parser.parse_args()
    if args.mode=="sheets":
        sheets(args.before,args.after)
        return
    if args.fps <= 0:
        parser.error("fps must be positive")
    a,b = [timings(path,args.column,1000/args.fps) for path in (args.before,args.after)]
    print(json.dumps(dict(before=a,after=b, target_fps=args.fps,
                          delta_p95_ms=b["p95_ms"]-a["p95_ms"]),indent=2))


if __name__=="__main__":
    main()
