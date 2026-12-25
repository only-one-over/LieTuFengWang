# Extracted from blender-agent-studio/plugins/blender-agent-studio/skills/blender-asset-validation/scripts/render_evidence.py (MIT). See blender-agent-studio.LICENSE
from __future__ import annotations
import math
import bpy
import numpy as np
from pathlib import Path


def create_contact_sheet(paths: list[Path], output_path: Path, resolution: int) -> None:
    columns = 3
    rows = math.ceil(len(paths) / columns)
    sheet = np.zeros((rows * resolution, columns * resolution, 4), dtype=np.float32)
    for index, path in enumerate(paths):
        image = bpy.data.images.load(str(path), check_existing=False)
        try:
            pixels = np.empty(len(image.pixels), dtype=np.float32)
            image.pixels.foreach_get(pixels)
            pixels = pixels.reshape((resolution, resolution, 4))
            row = rows - 1 - index // columns
            column = index % columns
            sheet[
                row * resolution : (row + 1) * resolution,
                column * resolution : (column + 1) * resolution,
                :,
            ] = pixels
        finally:
            bpy.data.images.remove(image)

    output = bpy.data.images.new(
        "BAS_ContactSheet",
        width=columns * resolution,
        height=rows * resolution,
        alpha=True,
    )
    output.pixels.foreach_set(sheet.ravel())
    output.filepath_raw = str(output_path)
    output.file_format = "PNG"
    output.save()
    bpy.data.images.remove(output)
