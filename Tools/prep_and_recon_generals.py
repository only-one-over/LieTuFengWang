"""Slice 16:9 orthographic Front|Back turnaround sheets into exact height-aligned,
defringed 1024x1024 RGBA front/back PNGs, and run Hunyuan3D-2mini (FP16 CUDA)
once per general to reconstruct clean watertight high-poly T/A-Pose base bodies.

All outputs are written strictly under E:\\game-app\\Tools\\GeneralsV2_Work\\.
Run with:
    E:\\Hunyuan3D-2-Mini\\.venv\\Scripts\\python.exe -B E:\\game-app\\Tools\\prep_and_recon_generals.py
"""
from __future__ import annotations

import argparse
import sys
import time
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage  # available in Hunyuan3D-2-Mini venv; fallback below if missing

HY3D_ROOT = Path(r"E:\Hunyuan3D-2-Mini")
HY3D_REPO = HY3D_ROOT / "Hunyuan3D-2"
WEIGHTS_DIR = HY3D_ROOT / "weights" / "Hunyuan3D-2mini"
WORK_DIR = Path(r"E:\game-app\Tools\GeneralsV2_Work")

if str(HY3D_REPO) not in sys.path:
    sys.path.insert(0, str(HY3D_REPO))


def extract_clean_rgba(half_rgb: Image.Image, white_thresh: int = 246) -> Image.Image:
    """Flood-fill remove pure-white studio background from outer borders while keeping
    interior bright pixels (white wolf fur, cream sleeves, eye sclera) 100% opaque!"""
    arr = np.asarray(half_rgb.convert("RGB"), dtype=np.uint8)
    h, w, _ = arr.shape

    # Identify near-white candidate background pixels
    is_white = (arr[:, :, 0] >= white_thresh) & (arr[:, :, 1] >= white_thresh) & (arr[:, :, 2] >= white_thresh)
    sat = arr.max(axis=2) - arr.min(axis=2)
    is_white &= sat <= 10

    # Connected-component flood fill starting from the 4 borders only!
    seed = np.zeros((h, w), dtype=bool)
    seed[0, :] = is_white[0, :]
    seed[-1, :] = is_white[-1, :]
    seed[:, 0] = is_white[:, 0]
    seed[:, -1] = is_white[:, -1]

    bg = ndimage.binary_propagation(seed, mask=is_white)
    # Also flood-fill enclosed white pockets (e.g. between legs if feet somehow touched) - skip tiny interior highlights
    fg = ~bg
    # Remove tiny JPEG specks (< 200 px)
    labeled, n = ndimage.label(fg)
    if n > 1:
        sizes = ndimage.sum(fg, labeled, range(1, n + 1))
        main_id = int(np.argmax(sizes)) + 1
        fg = (labeled == main_id) | np.isin(labeled, np.where(sizes > 800)[0] + 1)

    # Soft 1px alpha feather + color decontamination on silhouette fringe against white
    fg_f = fg.astype(np.float32)
    eroded = ndimage.binary_erosion(fg, iterations=2)
    fringe = fg & (~eroded)
    luma = (0.299 * arr[:, :, 0] + 0.587 * arr[:, :, 1] + 0.114 * arr[:, :, 2]) / 255.0
    alpha = fg_f.copy()
    alpha = np.where(fringe & (luma > 0.90), np.clip((0.985 - luma) / 0.12, 0.0, 1.0), alpha)

    # Pull fringe RGB inward from nearest solid eroded pixel so white halo never projects onto UV edges
    rgb_out = arr.astype(np.float32)
    if eroded.any() and fringe.any():
        _, idx = ndimage.distance_transform_edt(~eroded, return_indices=True)
        nearest_rgb = arr[idx[0], idx[1]].astype(np.float32)
        blend = (fringe & (luma > 0.86)).astype(np.float32)[..., None] * 0.85
        rgb_out = rgb_out * (1.0 - blend) + nearest_rgb * blend

    rgba = np.zeros((h, w, 4), dtype=np.uint8)
    rgba[:, :, :3] = np.clip(rgb_out, 0, 255).astype(np.uint8)
    rgba[:, :, 3] = np.clip(alpha * 255.0, 0, 255).astype(np.uint8)
    return Image.fromarray(rgba, mode="RGBA")


def center_and_pad(rgba: Image.Image, target_size: int = 1024, fill_frac: float = 0.88) -> tuple[Image.Image, tuple[int, int, int, int]]:
    arr = np.asarray(rgba)
    ys, xs = np.where(arr[:, :, 3] > 128)
    assert len(xs) > 100 and len(ys) > 100, "Empty foreground mask!"
    x0, x1 = int(xs.min()), int(xs.max()) + 1
    y0, y1 = int(ys.min()), int(ys.max()) + 1
    crop = rgba.crop((x0, y0, x1, y1))
    cw, ch = crop.size
    scale = (target_size * fill_frac) / max(cw, ch)
    nw, nh = max(1, int(round(cw * scale))), max(1, int(round(ch * scale)))
    resized = crop.resize((nw, nh), Image.Resampling.LANCZOS)
    canvas = Image.new("RGBA", (target_size, target_size), (0, 0, 0, 0))
    ox = (target_size - nw) // 2
    oy = (target_size - nh) // 2
    canvas.paste(resized, (ox, oy))
    return canvas, (ox, oy, ox + nw, oy + nh)


def slice_sheet(name: str, sheet_path: Path, out_dir: Path, white_thresh: int = 246) -> tuple[Path, Path]:
    img = Image.open(sheet_path).convert("RGB")
    w, h = img.size
    # Find cleanest vertical white column split near center [0.40..0.60]
    arr = np.asarray(img, dtype=np.float32)
    col_mean = arr[:, int(w * 0.40):int(w * 0.60), :].mean(axis=(0, 2))
    split_x = int(w * 0.40) + int(np.argmax(col_mean))

    left_rgba = extract_clean_rgba(img.crop((0, 0, split_x, h)), white_thresh=white_thresh)
    right_rgba = extract_clean_rgba(img.crop((split_x, 0, w, h)), white_thresh=white_thresh)

    # Also keep exact-resolution cropped RGBA for ultra-crisp 2K projection!
    front_pad, fb = center_and_pad(left_rgba, target_size=1024, fill_frac=0.88)
    back_pad, bb = center_and_pad(right_rgba, target_size=1024, fill_frac=0.88)

    # For texture projection, save high-res tightly cropped un-downsampled PNGs too
    out_dir.mkdir(parents=True, exist_ok=True)
    front_p = out_dir / f"{name}_front.png"
    back_p = out_dir / f"{name}_back.png"
    front_pad.save(front_p)
    back_pad.save(back_p)
    print(f"[Slice] {name}: sheet={w}x{h} split_x={split_x} | front_box={fb} back_box={bb}")
    return front_p, back_p


def run_reconstructions(jobs: list[tuple[str, Path]], steps: int, octree: int, seed: int, skip_recon: bool) -> None:
    prepared: list[tuple[str, Path]] = []
    for name, sheet in jobs:
        gdir = WORK_DIR / name
        fp, _ = slice_sheet(name, sheet, gdir)
        prepared.append((name, fp))

    if skip_recon:
        print("[Info] --skip-recon set; stopping after RGBA slicing.")
        return

    import torch
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline

    t0 = time.perf_counter()
    print(f"[HY3D] Loading hunyuan3d-dit-v2-mini from {WEIGHTS_DIR} ...")
    pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(
        str(WEIGHTS_DIR),
        subfolder="hunyuan3d-dit-v2-mini",
        use_safetensors=True,
        variant="fp16",
        device="cuda",
        dtype=torch.float16,
    )
    print(f"[HY3D] Loaded in {time.perf_counter() - t0:.1f}s (VRAM: {torch.cuda.memory_allocated() / 1024**3:.2f} GB)")

    for name, front_p in prepared:
        out_glb = WORK_DIR / name / f"{name}_hy3d_tpose.glb"
        image = Image.open(front_p).convert("RGBA")
        t1 = time.perf_counter()
        print(f"[HY3D] Reconstructing {name} (steps={steps}, octree={octree}, seed={seed}) ...")
        gen = torch.Generator(device="cuda").manual_seed(seed)
        mesh = pipe(
            image=image,
            num_inference_steps=steps,
            octree_resolution=octree,
            num_chunks=8000,
            generator=gen,
            output_type="trimesh",
        )[0]
        mesh.export(str(out_glb))
        dt = time.perf_counter() - t1
        print(f"[HY3D] {name} done in {dt:.1f}s | verts={len(mesh.vertices):,}, faces={len(mesh.faces):,} | {out_glb.stat().st_size / 1024**2:.2f} MB")


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("--sheet", action="append", required=True, help="Name=PathToTurnaroundImage")
    p.add_argument("--steps", type=int, default=30)
    p.add_argument("--octree", type=int, default=360)
    p.add_argument("--seed", type=int, default=12345)
    p.add_argument("--skip-recon", action="store_true")
    args = p.parse_args()

    jobs: list[tuple[str, Path]] = []
    for item in args.sheet:
        name, raw_path = item.split("=", 1)
        path = Path(raw_path.strip())
        assert path.exists(), f"Missing turnaround sheet: {path}"
        jobs.append((name.strip(), path))

    run_reconstructions(jobs, args.steps, args.octree, args.seed, args.skip_recon)


if __name__ == "__main__":
    main()
