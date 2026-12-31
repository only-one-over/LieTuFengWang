"""Stage short battle cues from the local Y pack. Requires ffmpeg and NumPy.

Run from any directory. Never extract an archive to the project or rewrite
existing audio categories. The game's old pools remain the fallback.
"""
import io
import shutil
import subprocess
import wave
import zipfile
from pathlib import Path

import numpy as np


ROOT = Path(__file__).resolve().parents[2]
PACK = ROOT / "RawCC0/Y 游戏音效声效大全"
OUTPUT = ROOT / "Assets/Resources/Audio/Combat"
RATE = 24000
ARMS = "冷兵器/冷兵器"
BOW = f"{ARMS}/弓弩类"
HAMMER = f"{ARMS}/椎斧类"
STAFF = f"{ARMS}/棍棒类"
BLADE = f"{ARMS}/刀剑类/刀剑挥舞"
FIST = "人物/人物/03武术动作类/空拳打斗"
AIR = f"{ARMS}/其他类/武器挥动的气流声"
SWEEP = f"{ARMS}/其他类/攻击动作附加的气流声音"

# Source, start and length in ms. Keep a short pre-roll on the air rush,
# but trim the wind-up out of contact sounds. @ reads one member in memory.
CUTS = {
    "blade_pass": [
        (f"{BLADE}/刀剑挥舞10-气流-LTT20070510.wav", 336, 205),
        (f"{BLADE}/刀剑挥舞8-气流带摩擦-LTT20070510.wav", 640, 230),
        (f"{BLADE}/刀剑挥舞5-LTT20070510.wav", 358, 245),
        (f"{BLADE}/刀剑挥舞9-LTT20070510.wav", 391, 280),
    ],
    "greatblade_pass": [
        (f"{SWEEP}/战士挥动武器的声音1-xh20070425.wav", 108, 360),
        (f"{SWEEP}/战士挥动武器的声音4-xh20070425.wav", 91, 362),
        (f"{BLADE}/刀剑挥舞14-气流-LTT20070510.wav", 662, 325),
    ],
    "pole_pass": [
        (f"{STAFF}/棍、枪挥动的气流声2-xys20070510.wav", 355, 285),
        (f"{STAFF}/棍、枪挥动的气流声7-xys20070510.wav", 579, 270),
        (f"{STAFF}/棍、枪挥动的气流声3-xys20070510.wav", 602, 310),
    ],
    "hammer_pass": [
        (f"{AIR}/棍棒挥动4－YS20070419.wav.wav", 80, 485),
        (f"{AIR}/棍棒挥动5－YS20070419.wav.wav", 124, 485),
    ],
    "fist_pass": [
        (f"{FIST}/空拳打斗1-出拳-ltt20070510.wav", 306, 240),
        (f"{AIR}/棍棒挥动2－YS20070419.wav.wav", 62, 245),
    ],
    "body_thud": [
        (f"{STAFF}/金属制锤矛权杖敲砍/击中身体3－YS20070423.wav", 6, 240),
        (f"{STAFF}/金属制锤矛权杖敲砍/击中身体13－YS20070423.wav", 3, 245),
        (f"{STAFF}/金属制锤矛权杖敲砍/击中身体9－YS20070423.wav", 0, 265),
    ],
    "charge_crash": [
        (f"{HAMMER}/大椎重击-YS070524.wav", 18, 570),
        (f"{HAMMER}/大椎重击5-YS070524.wav", 12, 560),
    ],
    "bow_draw": [
        (f"{BOW}/弓-拉弓4-ltt20070417.wav", 633, 315),
        (f"{BOW}/弓-拉弓6-ltt20070417.wav", 818, 310),
    ],
    "bow_snap": [
        (f"{BOW}/弓-射出去1-ltt20070417.wav", 0, 145),
        (f"{BOW}/弓-射出去2-ltt20070417.wav", 0, 220),
        (f"{BOW}/弓-射出去3-ltt20070417.wav", 0, 230),
    ],
    "bolt_snap": [(f"{BOW}/弓弩类发射-mcx20070517.wav", 275, 315)],
    "arrow_pass": [
        (f"{BOW}/箭0-mcx20070511.wav", 83, 240),
        (f"{BOW}/箭1-mcx20070511.wav", 56, 245),
        (f"{BOW}/箭3-mcx20070511.wav", 112, 175),
    ],
    "arrow_strike": [
        (f"{BOW}/箭击中1-ltt20070417.wav", 0, 245),
        (f"{BOW}/箭击中2-ltt20070417.wav", 0, 170),
        (f"{BOW}/箭击中3-ltt20070417.wav", 4, 160),
    ],
    "arrow_soil": [(f"{STAFF}/矛类插入沙石地面-xys20070424.wav", 6, 395)],
    "arrow_splash": [("@小水花－xh20070518.wav", 0, 350)],
    "arrow_stone": [("@落石16-WQ20070419.wav", 0, 300), ("@落石19-WQ20070419.wav", 12, 380)],
    "catapult_release": [
        (f"{BOW}/抛石车zth070509.wav", 0, 415),
        (f"{ARMS}/其他类/投石车－弹射-mcx20070511.wav", 94, 740),
    ],
    "boulder_land": [("@落石3-WQ20070419.wav", 7, 1240), ("@落石4-WQ20070419.wav", 10, 1300)],
}


def read_environment():
    wanted = {path[1:] for group in CUTS.values() for path, _, _ in group if path.startswith("@")}
    clips = {}
    with zipfile.ZipFile(PACK / "音效01/环境音效1.zip") as archive:
        for entry in archive.infolist():
            name = entry.filename
            if not entry.flag_bits & 0x800:
                name = name.encode("cp437").decode("gbk", errors="replace")
            basename = Path(name).name
            if basename in wanted:
                clips["@" + basename] = archive.read(entry)
    return clips


def render(ffmpeg, source, start, length):
    raw = subprocess.run(
        [ffmpeg, "-v", "error", "-i", "pipe:0", "-ac", "1", "-af", "highpass=f=55",
         "-ar", str(RATE), "-f", "f32le", "pipe:1"],
        input=source, stdout=subprocess.PIPE, check=True,
    ).stdout
    samples = np.frombuffer(raw, dtype="<f4")[start * RATE // 1000:(start + length) * RATE // 1000].copy()
    if len(samples) < length * RATE // 1000 or np.max(np.abs(samples)) < 1e-5:
        raise ValueError("Unexpected source length or silent recording")
    fade_in = RATE // 1000
    fade_out = min(len(samples) // 5, RATE // 12)
    samples[:fade_in] *= np.linspace(0, 1, fade_in)
    samples[-fade_out:] *= np.linspace(1, 0, fade_out) ** 2
    # Match the loudest 40 ms, while leaving headroom for the armor layer.
    window = RATE * 40 // 1000
    energy = np.cumsum(np.r_[0., samples * samples], dtype=np.float64)
    rms = np.sqrt(np.max(energy[window:] - energy[:-window]) / window)
    samples *= min(0.80 / np.max(np.abs(samples)), 0.24 / rms)
    out = io.BytesIO()
    with wave.open(out, "wb") as wav:
        wav.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        wav.writeframes(np.rint(samples * 32767).astype("<i2").tobytes())
    return out.getvalue()


def main():
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        raise SystemExit("ffmpeg is required on PATH")
    env = read_environment()
    rendered = {}
    for cue, cuts in CUTS.items():
        for i, (path, start, length) in enumerate(cuts, 1):
            data = env[path] if path.startswith("@") else (PACK / "音效03" / path).read_bytes()
            rendered[OUTPUT / f"{cue}_{i:02}.wav"] = render(ffmpeg, data, start, length)
    OUTPUT.mkdir(parents=True, exist_ok=True)
    for path, data in rendered.items():
        if not path.exists() or path.read_bytes() != data:
            path.write_bytes(data)
    print(f"{len(rendered)} clips, {len(CUTS)} cues, {sum(map(len, rendered.values())) / 1024:.0f} KiB")


if __name__ == "__main__":
    main()
