"""Batch audio ingestion & loudness normalization pipeline for RiverMarch (Unity 6.7 Mobile).

Features:
- Never modifies the read-only PC repo (E:\\game).
- Refreshes the 21 legacy WAVs in Assets/Resources/Audio/*.wav in place (preserving .meta/GUIDs):
  * Trims dead leading/trailing silence (removes the 1s+ silent tails on swish/grass/etc.).
  * Applies short anti-click cosine fades and consistent headroom (-1.5 dBTP to -6 dBTP).
  * Turns wind.wav into a seamless crossfaded loop with subtle -22 LUFS headroom.
- Scans E:\\game-app\\Tools\\AudioRaw\\{Combat,Footstep,Horse,Siege,Ambience,Bgm,UI}\\ for user-dropped
  CC0 / royalty-free assets (.wav/.ogg/.mp3/.flac/.m4a) and outputs ready-to-import files into
  Assets/Resources/Audio/<Category>/ while preserving any existing .meta/GUIDs.
  * Short SFX -> mono 44.1 kHz PCM WAV (Unity compresses to Vorbis once, avoiding double lossy encode).
  * Ambience -> stereo 44.1 kHz OGG Vorbis, two-pass -22 LUFS / -1.5 dBTP, seamless crossfade loop.
  * Bgm      -> stereo 44.1 kHz OGG Vorbis, two-pass -18 LUFS / -1.0 dBTP (mobile loudness target).

Usage:
    e:\\game\\.asset-env\\Scripts\\python.exe -B E:\\game-app\\Tools\\import_audio_assets.py
    e:\\game\\.asset-env\\Scripts\\python.exe -B E:\\game-app\\Tools\\import_audio_assets.py --skip-legacy
"""

from __future__ import annotations

import argparse
import json
import math
import re
import shutil
import subprocess
import sys
import tempfile
import wave
from pathlib import Path

import numpy as np

PROJECT_ROOT = Path(r"E:\game-app")
PC_LEGACY_DIR = Path(r"E:\game\src\art")
RAW_ROOT = PROJECT_ROOT / "Tools" / "AudioRaw"
OUT_ROOT = PROJECT_ROOT / "Assets" / "Resources" / "Audio"

CATEGORIES = ["Combat", "Footstep", "Horse", "Siege", "Ambience", "Bgm", "UI"]
AUDIO_EXTS = {".wav", ".ogg", ".mp3", ".flac", ".m4a", ".aiff", ".aif"}

LEGACY_FILES = [
    "armor", "breach", "clang", "cloth", "command", "earth", "fracture",
    "grass", "hide", "impact", "iron", "parry", "planks", "plates",
    "return", "shield", "stone", "swish", "victory", "water", "wind",
]
LEGACY_FOOTSTEPS = {"earth", "grass", "planks", "stone", "water"}

# Expected cue prefixes for coverage report (matches GameAudioManager.cs)
SLOT_SPECS = [
    ("Combat",   ["swing_light", "swing_heavy", "hit_light", "hit_heavy", "hit_kill",
                  "hit_cloth", "hit_hide", "hit_armor", "hit_plates", "hit_shield",
                  "block", "parry", "fracture", "charge_ready", "arrow_twang", "arrow_hit", "dash"]),
    ("Footstep", ["step_grass", "step_earth", "step_planks", "step_stone", "step_water"]),
    ("Horse",    ["hoof_walk", "hoof_gallop", "horse_neigh", "horse_fall"]),
    ("Siege",    ["drum", "horn", "breach", "command", "retreat", "boss_telegraph", "boss_slam", "victory", "defeat"]),
    ("Ambience", ["wind_plain", "wind_bridge", "wind_rush", "map_breeze", "town_day", "town_festival", "battle_crowd"]),
    ("Bgm",      ["title", "worldmap", "town", "town_festival", "battle", "battle_siege", "battle_boss"]),
    ("UI",       ["ui_click", "ui_tab", "ui_cancel", "ui_coin", "ui_build", "ui_recruit",
                  "ui_equip", "ui_festival", "ui_march", "ui_toast"]),
]


def find_ffmpeg() -> str:
    found = shutil.which("ffmpeg")
    if found:
        return found
    fallback = Path(r"C:\Users\ADMIN\AppData\Local\Programs\ffmpeg-9.1-essentials_build\bin\ffmpeg.exe")
    if fallback.is_file():
        return str(fallback)
    raise FileNotFoundError("ffmpeg not found on PATH or default install path.")


def run_ffmpeg(ffmpeg: str, args: list[str], capture: bool = False) -> subprocess.CompletedProcess[str]:
    cmd = [ffmpeg, "-y", "-hide_banner", "-nostats", *args]
    return subprocess.run(
        cmd,
        check=True,
        stdout=subprocess.PIPE if capture else subprocess.DEVNULL,
        stderr=subprocess.PIPE if capture else subprocess.DEVNULL,
        text=True,
        encoding="utf-8",
        errors="replace",
    )


def db_to_lin(db: float) -> float:
    return math.pow(10.0, db / 20.0)


def read_wav_float(path: Path) -> tuple[np.ndarray, int]:
    with wave.open(str(path), "rb") as wf:
        ch = wf.getnchannels()
        sw = wf.getsampwidth()
        sr = wf.getframerate()
        raw = wf.readframes(wf.getnframes())
    if sw == 2:
        data = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
    elif sw == 4:
        data = np.frombuffer(raw, dtype="<i4").astype(np.float32) / 2147483648.0
    elif sw == 1:
        data = (np.frombuffer(raw, dtype=np.uint8).astype(np.float32) - 128.0) / 128.0
    else:
        raise ValueError(f"Unsupported sample width {sw} in {path}")
    if ch > 1:
        data = data.reshape(-1, ch)
    else:
        data = data.reshape(-1, 1)
    return data, sr


def write_wav_float(path: Path, data: np.ndarray, sr: int) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    if data.ndim == 1:
        data = data[:, None]
    clipped = np.clip(data, -1.0, 0.999969)
    pcm = np.round(clipped * 32767.0).astype("<i2")
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(pcm.shape[1])
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def trim_and_fade_sfx(
    samples: np.ndarray,
    sr: int,
    target_peak_db: float,
    lead_thresh_db: float = -48.0,
    tail_thresh_db: float = -44.0,
    tail_pad_s: float = 0.045,
    fade_out_s: float = 0.014,
    max_dur_s: float = 6.0,
) -> np.ndarray:
    """Trim dead silence while preserving crisp transients and natural decay."""
    mono_abs = np.max(np.abs(samples), axis=1)
    peak_raw = float(np.max(mono_abs)) if len(mono_abs) else 0.0
    if peak_raw < 1e-5:
        return samples[: min(len(samples), int(sr * 0.1))]

    lead_thr = peak_raw * db_to_lin(lead_thresh_db)
    tail_thr = peak_raw * db_to_lin(tail_thresh_db)
    above_lead = np.flatnonzero(mono_abs >= lead_thr)
    above_tail = np.flatnonzero(mono_abs >= tail_thr)

    start = max(0, int(above_lead[0]) - int(sr * 0.002)) if len(above_lead) else 0
    end = min(len(samples), int(above_tail[-1]) + 1 + int(sr * tail_pad_s)) if len(above_tail) else len(samples)
    if end <= start:
        start, end = 0, min(len(samples), int(sr * 0.15))

    max_len = int(sr * max_dur_s)
    if end - start > max_len:
        end = start + max_len

    out = samples[start:end].copy()

    # Tiny 1.5 ms fade-in only if trimmed past sample 0 (prevents DC click)
    if start > 0:
        fi = min(int(sr * 0.0015), len(out) // 4)
        if fi > 1:
            ramp = np.linspace(0.0, 1.0, fi, dtype=np.float32)[:, None]
            out[:fi] *= ramp

    # Gentle cosine fade-out on tail
    fo = min(int(sr * fade_out_s), len(out) // 2)
    if fo > 1:
        t = np.linspace(0.0, math.pi * 0.5, fo, dtype=np.float32)[:, None]
        out[-fo:] *= np.cos(t)

    # Preserve crest factor: peak-normalize (never compress transients on short SFX)
    pk = float(np.max(np.abs(out)))
    if pk > 1e-5:
        out *= db_to_lin(target_peak_db) / pk
    return out


def make_seamless_loop(samples: np.ndarray, sr: int, xfade_s: float = 0.25) -> np.ndarray:
    """Overlap-add tail onto head with equal-power cosine/sine curve for click-free loops."""
    n = len(samples)
    xf = int(sr * xfade_s)
    if xf < 16 or n < xf * 3:
        return samples
    t = np.linspace(0.0, math.pi * 0.5, xf, dtype=np.float32)[:, None]
    fade_in = np.sin(t)
    fade_out = np.cos(t)
    body = samples[: n - xf].copy()
    tail = samples[n - xf :]
    body[:xf] = body[:xf] * fade_in + tail * fade_out
    return body


def process_legacy(ffmpeg: str, tmp_dir: Path) -> None:
    print("=== Refreshing 21 legacy WAVs (preserving .meta/GUID) ===")
    for name in LEGACY_FILES:
        src = PC_LEGACY_DIR / f"{name}.wav"
        if not src.is_file():
            src = OUT_ROOT / f"{name}.wav"
        if not src.is_file():
            print(f"  [Skip] Missing {name}.wav")
            continue

        decoded = tmp_dir / f"legacy_{name}.wav"
        # Preserve native sample rate (22050 Hz) as mono s16le to avoid needless bloat
        run_ffmpeg(ffmpeg, ["-i", str(src), "-ac", "1", "-c:a", "pcm_s16le", str(decoded)])
        samples, sr = read_wav_float(decoded)
        orig_dur = len(samples) / sr

        if name == "wind":
            looped = make_seamless_loop(samples, sr, xfade_s=0.28)
            rms = float(np.sqrt(np.mean(looped * looped))) + 1e-6
            # Subtle ambient bed (~ -20 dBFS RMS, peak capped at -5 dBTP)
            gain = min(db_to_lin(-20.0) / rms, db_to_lin(-5.0) / (float(np.max(np.abs(looped))) + 1e-6))
            out = looped * gain
        else:
            target_db = -5.5 if name in LEGACY_FOOTSTEPS else (-3.0 if name == "swish" else -1.8)
            tail_db = -48.0 if name in {"victory", "breach", "return", "command"} else -42.0
            out = trim_and_fade_sfx(samples, sr, target_peak_db=target_db, tail_thresh_db=tail_db)

        dst = OUT_ROOT / f"{name}.wav"
        write_wav_float(dst, out, sr)
        new_dur = len(out) / sr
        new_pk = float(np.max(np.abs(out)))
        print(f"  [OK] {name + '.wav':14s} {orig_dur:.2f}s -> {new_dur:.2f}s  sr={sr}  peak={new_pk:.2f}")


def measure_loudnorm(ffmpeg: str, src: Path, target_i: float, target_tp: float, target_lra: float) -> dict[str, str] | None:
    af = f"loudnorm=I={target_i}:TP={target_tp}:LRA={target_lra}:print_format=json"
    res = run_ffmpeg(ffmpeg, ["-i", str(src), "-af", af, "-f", "null", "-"], capture=True)
    m = re.search(r"\{[^{}]*\"input_i\"[^{}]*\}", res.stderr, re.DOTALL)
    if not m:
        return None
    try:
        return json.loads(m.group(0))
    except json.JSONDecodeError:
        return None


def sanitize_stem(stem: str) -> str:
    clean = re.sub(r"[^a-zA-Z0-9_]+", "_", stem.strip().lower())
    clean = re.sub(r"_+", "_", clean).strip("_")
    return clean or "clip"


def process_custom_category(ffmpeg: str, category: str, tmp_dir: Path, loop_bgm: bool) -> int:
    src_dir = RAW_ROOT / category
    src_dir.mkdir(parents=True, exist_ok=True)
    out_dir = OUT_ROOT / category
    out_dir.mkdir(parents=True, exist_ok=True)

    files = sorted(
        p for p in src_dir.rglob("*")
        if p.is_file() and p.suffix.lower() in AUDIO_EXTS
    )
    if not files:
        return 0

    print(f"=== Ingesting Tools/AudioRaw/{category} ({len(files)} file(s)) ===")
    count = 0
    for src in files:
        stem = sanitize_stem(src.stem)
        if category in {"Ambience", "Bgm"}:
            decoded = tmp_dir / f"cust_{category}_{stem}.wav"
            run_ffmpeg(ffmpeg, ["-i", str(src), "-ac", "2", "-ar", "44100", "-c:a", "pcm_s16le", str(decoded)])
            samples, sr = read_wav_float(decoded)
            dur = len(samples) / sr

            if category == "Ambience" or loop_bgm:
                xf = 0.85 if dur >= 4.0 else (0.30 if dur >= 1.5 else 0.0)
                if xf > 0.0:
                    samples = make_seamless_loop(samples, sr, xfade_s=xf)
            else:
                # Tiny 12 ms edge fades for clean BGM loop wrap without cutting musical length
                fi = min(int(sr * 0.012), len(samples) // 8)
                if fi > 1:
                    r = np.linspace(0.0, 1.0, fi, dtype=np.float32)[:, None]
                    samples[:fi] *= r
                    samples[-fi:] *= r[::-1]

            staged = tmp_dir / f"staged_{category}_{stem}.wav"
            write_wav_float(staged, samples, sr)

            target_i = -22.0 if category == "Ambience" else -18.0
            target_tp = -1.5 if category == "Ambience" else -1.0
            target_lra = 9.0 if category == "Ambience" else 11.0
            q = "5" if category == "Ambience" else "6"
            stats = measure_loudnorm(ffmpeg, staged, target_i, target_tp, target_lra)
            if stats and stats.get("input_i") not in (None, "-inf", "inf"):
                af = (
                    f"loudnorm=I={target_i}:TP={target_tp}:LRA={target_lra}:linear=true:"
                    f"measured_I={stats['input_i']}:measured_TP={stats['input_tp']}:"
                    f"measured_LRA={stats['input_lra']}:measured_thresh={stats['input_thresh']}:"
                    f"offset={stats['target_offset']}"
                )
            else:
                af = f"loudnorm=I={target_i}:TP={target_tp}:LRA={target_lra}"

            dst = out_dir / f"{stem}.ogg"
            run_ffmpeg(ffmpeg, ["-i", str(staged), "-af", af, "-c:a", "libvorbis", "-q:a", q, str(dst)])
            print(f"  [OK] {category}/{dst.name:28s} {dur:.1f}s -> stereo OGG ({target_i:.0f} LUFS)")
        else:
            decoded = tmp_dir / f"cust_{category}_{stem}.wav"
            run_ffmpeg(ffmpeg, ["-i", str(src), "-ac", "1", "-ar", "44100", "-c:a", "pcm_s16le", str(decoded)])
            samples, sr = read_wav_float(decoded)
            orig_dur = len(samples) / sr
            target_db = -5.5 if category in {"Footstep", "UI"} else -1.5
            max_dur = 8.0 if category == "Siege" else 4.0
            out = trim_and_fade_sfx(samples, sr, target_peak_db=target_db, max_dur_s=max_dur)
            dst = out_dir / f"{stem}.wav"
            write_wav_float(dst, out, sr)
            print(f"  [OK] {category}/{dst.name:28s} {orig_dur:.2f}s -> {len(out)/sr:.2f}s mono 44.1k WAV")
        count += 1
    return count


def print_coverage_report() -> None:
    print("\n=== Custom Audio Slot Coverage (Assets/Resources/Audio/<Category>/) ===")
    total_slots = 0
    filled_slots = 0
    for cat, prefixes in SLOT_SPECS:
        cat_dir = OUT_ROOT / cat
        stems = [p.stem.lower() for p in cat_dir.glob("*") if p.is_file() and p.suffix.lower() in {".wav", ".ogg", ".mp3"}] if cat_dir.is_dir() else []
        hits = []
        missing = []
        for pref in prefixes:
            total_slots += 1
            n = sum(1 for s in stems if s == pref or s.startswith(pref + "_") or re.match(rf"^{re.escape(pref)}\d+$", s))
            if n > 0:
                filled_slots += 1
                hits.append(f"{pref}({n})")
            else:
                missing.append(pref)
        print(f"  {cat:9s}: {len(hits):2d}/{len(prefixes):2d} custom  "
              + (f"loaded=[{', '.join(hits)}]  " if hits else "")
              + (f"fallback=[{', '.join(missing[:6])}{'...' if len(missing) > 6 else ''}]" if missing else "ALL CUSTOM"))
    print(f"Total custom slots filled: {filled_slots}/{total_slots} (unfilled slots automatically use legacy WAV or procedural fallback).")


def main() -> int:
    parser = argparse.ArgumentParser(description="RiverMarch ffmpeg audio ingestion pipeline")
    parser.add_argument("--skip-legacy", action="store_true", help="Skip refreshing the 21 legacy WAV files")
    parser.add_argument("--loop-bgm", action="store_true", help="Also crossfade-loop BGM tails onto heads")
    args = parser.parse_args()

    ffmpeg = find_ffmpeg()
    print(f"Using ffmpeg: {ffmpeg}")

    for cat in CATEGORIES:
        (RAW_ROOT / cat).mkdir(parents=True, exist_ok=True)
        (OUT_ROOT / cat).mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory(prefix="rm_audio_") as td:
        tmp = Path(td)
        if not args.skip_legacy:
            process_legacy(ffmpeg, tmp)
        total_custom = 0
        for cat in CATEGORIES:
            total_custom += process_custom_category(ffmpeg, cat, tmp, loop_bgm=args.loop_bgm)
        if total_custom == 0:
            print("No custom files in Tools/AudioRaw/<Category>/ yet. Drop WAV/OGG/MP3/FLAC files and re-run this script.")

    print_coverage_report()
    return 0


if __name__ == "__main__":
    sys.exit(main())
