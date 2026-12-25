"""Stage curated real-foley combat SFX and seamless ambience loops from RawCC0/voice
into Assets/Resources/Audio/ using ffmpeg.

- Backs up replaced clips once to Backup/Audio_PreVoiceUpgrade/
- Preserves existing Unity .meta files so GUIDs remain intact
- Trims leading silence, caps excessively long tails with a gentle fade, and peak-normalizes SFX to -1.5 dBFS
- Converts combat SFX to mono 44.1kHz 16-bit PCM WAV (fast preload, zero decode hitch on mobile)
- Builds compact seamless crossfaded OGG Vorbis loops for missing Ambience slots
"""
import json
import os
import re
import shutil
import subprocess
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
VOICE = os.path.join(ROOT, "RawCC0", "voice")
AUDIO = os.path.join(ROOT, "Assets", "Resources", "Audio")
BACKUP = os.path.join(ROOT, "Backup", "Audio_PreVoiceUpgrade")

FFMPEG = shutil.which("ffmpeg")
if not FFMPEG:
    fallback = os.path.join(
        os.environ.get("LOCALAPPDATA", ""),
        "Programs", "ffmpeg-9.1-essentials_build", "bin", "ffmpeg.exe",
    )
    if os.path.isfile(fallback):
        FFMPEG = fallback
if not FFMPEG:
    raise RuntimeError("ffmpeg not found in PATH")


# (dst_rel_under_Audio, src_rel_under_voice, max_sec)
SFX_MAP = [
    # Light sword/weapon swings (6 crisp airy whooshes)
    ("Combat/swing_light_01.wav", r"冷兵器\刀剑类\刀剑挥舞\刀剑挥舞2-气流带摩擦-高频好-LTT20070510.wav", 0.55),
    ("Combat/swing_light_02.wav", r"冷兵器\刀剑类\刀剑挥舞\刀剑挥舞1-LTT20070510.wav", 0.55),
    ("Combat/swing_light_03.wav", r"冷兵器\其他类\武器挥动的气流声\刀剑挥动2－YS20070419.wav", 0.48),
    ("Combat/swing_light_04.wav", r"冷兵器\其他类\武器挥动的气流声\刀剑挥动3－YS20070419.wav", 0.48),
    ("Combat/swing_light_05.wav", r"冷兵器\其他类\武器挥动的气流声\刀剑挥动5－YS20070419.wav", 0.48),
    ("Combat/swing_light_06.wav", r"冷兵器\其他类\武器挥动的气流声\刀剑挥动6－YS20070419.wav", 0.48),

    # Heavy weapon swings (5 weighty whooshes)
    ("Combat/swing_heavy_01.wav", r"冷兵器\椎斧类\使劲抡武器－xh20070517.wav", 0.72),
    ("Combat/swing_heavy_02.wav", r"冷兵器\刀剑类\刀剑挥舞\刀剑挥舞13-两声-较重-LTT20070510.wav", 0.65),
    ("Combat/swing_heavy_03.wav", r"冷兵器\刀剑类\刀剑挥舞\刀剑挥舞4-气流-LTT20070510.wav", 0.68),
    ("Combat/swing_heavy_04.wav", r"冷兵器\刀剑类\刀剑挥舞\刀剑挥舞11-气流带摩擦-LTT20070510.wav", 0.68),
    ("Combat/swing_heavy_05.wav", r"冷兵器\其他类\攻击动作附加的气流声音\战士挥动武器的声音5-xh20070425.wav", 0.60),

    # Light flesh/weapon hits (6 punchy impacts)
    ("Combat/hit_light_01.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中肉体1－YS20070419.wav", 0.48),
    ("Combat/hit_light_02.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中肉体2－YS20070419.wav", 0.48),
    ("Combat/hit_light_03.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中肉体3－YS20070419.wav", 0.48),
    ("Combat/hit_light_04.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中肉体12－YS20070419.wav", 0.48),
    ("Combat/hit_light_05.wav", r"冷兵器\刀剑类\刀劈的声音1－xh20070511.wav", 0.52),
    ("Combat/hit_light_06.wav", r"冷兵器\刀剑类\劈在肉上的声音－xh20070511.wav", 0.48),

    # Heavy weapon hits (5 visceral heavy impacts)
    ("Combat/hit_heavy_01.wav", r"冷兵器\椎斧类\兵器重击1-LTT20070523.wav", 0.68),
    ("Combat/hit_heavy_02.wav", r"冷兵器\椎斧类\兵器重击2-LTT20070523.wav", 0.68),
    ("Combat/hit_heavy_03.wav", r"冷兵器\椎斧类\兵器重击3-LTT20070523.wav", 0.68),
    ("Combat/hit_heavy_04.wav", r"冷兵器\椎斧类\兵器重击4-LTT20070523.wav", 0.72),
    ("Combat/hit_heavy_05.wav", r"冷兵器\刀剑类\大刀劈－效果好-xh20070509.wav", 0.75),

    # Kill blows (4 dramatic finishing impacts)
    ("Combat/hit_kill_01.wav", r"冷兵器\刀剑类\击中身体－血花四溅-YS070524.wav", 0.70),
    ("Combat/hit_kill_02.wav", r"冷兵器\刀剑类\锋利兵器穿刺后的血溅效果-XYS20070425.wav", 0.68),
    ("Combat/hit_kill_03.wav", r"冷兵器\刀剑类\砍在身上冒血1－xh20070518.wav", 0.65),
    ("Combat/hit_kill_04.wav", r"冷兵器\椎斧类\击中肉体、血液溅出1－XYS20070426.wav", 0.65),

    # Shield hits (6 distinct real shield impacts replacing 3 identical-size old files!)
    ("Combat/hit_shield_01.wav", r"冷兵器\盔甲类\盾\盾与武器的碰撞－YS20070423.wav", 0.58),
    ("Combat/hit_shield_02.wav", r"冷兵器\盔甲类\盾\盾与武器的碰撞2－YS20070423.wav", 0.58),
    ("Combat/hit_shield_03.wav", r"冷兵器\盔甲类\盾\盾与武器的碰撞3－YS20070423.wav", 0.58),
    ("Combat/hit_shield_04.wav", r"冷兵器\盔甲类\盾\盾与武器的碰撞4－YS20070423.wav", 0.58),
    ("Combat/hit_shield_05.wav", r"冷兵器\盔甲类\盾\盾与武器的碰撞5－YS20070423.wav", 0.58),
    ("Combat/hit_shield_06.wav", r"冷兵器\刀剑类\刀剑碰撞盾牌-xys20070521.wav", 0.58),

    # Leather/light armor hits
    ("Combat/hit_armor_01.wav", r"冷兵器\刀剑类\击中装甲－YS20070423.wav", 0.55),
    ("Combat/hit_armor_02.wav", r"冷兵器\刀剑类\击中装甲2－YS20070423.wav", 0.55),
    ("Combat/hit_armor_03.wav", r"冷兵器\刀剑类\击中装甲3－YS20070423.wav", 0.55),
    ("Combat/hit_armor_04.wav", r"冷兵器\刀剑类\击中装甲4－YS20070423.wav", 0.55),
    ("Combat/hit_armor_05.wav", r"冷兵器\刀剑类\击中装甲5－YS20070423.wav", 0.55),

    # Heavy plate armor hits
    ("Combat/hit_plates_01.wav", r"冷兵器\刀剑类\剑器击中铠甲-YS070524.wav", 0.58),
    ("Combat/hit_plates_02.wav", r"冷兵器\刀剑类\剑器击中铠甲2-YS070524.wav", 0.58),
    ("Combat/hit_plates_03.wav", r"冷兵器\刀剑类\剑器击中铠甲3-YS070524.wav", 0.58),
    ("Combat/hit_plates_04.wav", r"冷兵器\刀剑类\剑器击中铠甲4-YS070524.wav", 0.58),
    ("Combat/hit_plates_05.wav", r"冷兵器\棍棒类\金属制锤矛权杖敲砍\2hMaceMetalHitPlate1b.wav", 0.55),

    # Iron/metal hits
    ("Combat/hit_iron_01.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中铁器－YS20070419.wav", 0.55),
    ("Combat/hit_iron_02.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中铁器2－YS20070419.wav", 0.55),
    ("Combat/hit_iron_03.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中铁器3－YS20070419.wav", 0.55),
    ("Combat/hit_iron_04.wav", r"冷兵器\刀剑类\短剑,匕首砍戳刺\击中铁器4－YS20070423.wav", 0.55),

    # Perfect parry ringing steel clashes
    ("Combat/parry_01.wav", r"冷兵器\刀剑类\击中-与刀剑类武器相碰撞1-ltt20070411.wav", 0.85),
    ("Combat/parry_02.wav", r"冷兵器\刀剑类\击中-与刀剑类武器相碰撞2-ltt20070411.wav", 0.85),
    ("Combat/parry_03.wav", r"冷兵器\刀剑类\击中-与刀剑类武器相碰撞3-ltt20070411.wav", 0.85),
    ("Combat/parry_04.wav", r"冷兵器\刀剑类\两把剑撞击zth070523.wav", 0.72),
    ("Combat/parry_05.wav", r"冷兵器\刀剑类\击中-与刀剑类武器相碰撞5-xys20070420.wav", 0.78),

    # Standard blocks
    ("Combat/block_01.wav", r"冷兵器\其他类\两种武器相互撞击，弹开\刀与刀的碰撞－YS20070419.wav", 0.56),
    ("Combat/block_02.wav", r"冷兵器\其他类\两种武器相互撞击，弹开\刀与刀的碰撞2－YS20070419.wav", 0.56),
    ("Combat/block_03.wav", r"冷兵器\其他类\两种武器相互撞击，弹开\刀与刀的碰撞4－YS20070419.wav", 0.56),
    ("Combat/block_04.wav", r"冷兵器\其他类\两种武器相互撞击，弹开\刀与刀的碰撞6－YS20070419.wav", 0.56),
    ("Combat/block_05.wav", r"冷兵器\其他类\两种武器相互撞击，弹开\刀与刀的碰撞8－YS20070419.wav", 0.56),

    # Bow & crossbow release twangs (expands from 1 -> 5!)
    ("Combat/arrow_twang_01.wav", r"冷兵器\弓弩类\弓-射出去1-ltt20070417.wav", 0.45),
    ("Combat/arrow_twang_02.wav", r"冷兵器\弓弩类\弓-射出去2-ltt20070417.wav", 0.45),
    ("Combat/arrow_twang_03.wav", r"冷兵器\弓弩类\弓-射出去3-ltt20070417.wav", 0.45),
    ("Combat/arrow_twang_04.wav", r"冷兵器\弓弩类\弓弩1-LTT20070524.wav", 0.50),
    ("Combat/arrow_twang_05.wav", r"冷兵器\弓弩类\弓弩类发射-mcx20070517.wav", 0.45),

    # Arrow impacts
    ("Combat/arrow_hit_01.wav", r"冷兵器\刀剑类\劈在木头上－xh20070511.wav", 0.40),
    ("Combat/arrow_hit_02.wav", r"冷兵器\棍棒类\金属制锤矛权杖敲砍\击中木头－YS20070423.wav", 0.42),
    ("Combat/arrow_hit_03.wav", r"冷兵器\棍棒类\金属制锤矛权杖敲砍\击中木头3－YS20070423.wav", 0.42),
    ("Combat/arrow_hit_04.wav", r"冷兵器\棍棒类\金属制锤矛权杖敲砍\击中木头11－YS20070423.wav", 0.42),

    # Dash whooshes
    ("Combat/dash_01.wav", r"冷兵器\其他类\攻击动作附加的气流声音\1－YS20070419.wav", 0.45),
    ("Combat/dash_02.wav", r"冷兵器\其他类\攻击动作附加的气流声音\2－YS20070419.wav", 0.45),
    ("Combat/dash_03.wav", r"冷兵器\其他类\攻击动作附加的气流声音\3－YS20070419.wav", 0.45),
    ("Combat/dash_04.wav", r"冷兵器\其他类\攻击动作附加的气流声音\4－YS20070419.wav", 0.45),

    # Charge ready blade draw
    ("Combat/charge_ready_01.wav", r"冷兵器\刀剑类\出鞘刀-WQ20070524.wav", 0.72),
    ("Combat/charge_ready_02.wav", r"冷兵器\刀剑类\出剑zth070523.wav", 0.72),

    # Heavy boss slam variation
    ("Siege/boss_slam_02.wav", r"冷兵器\椎斧类\大椎重击2-YS070524.wav", 0.95),
]

# (dst_rel_under_Audio, src_rel_under_voice, loop_sec, target_gain_db)
AMBIENCE_MAP = [
    ("Ambience/wind_plain.ogg", r"风\清风\饱满的风声－YS2007058.wav", 8.0, -3.0),
    ("Ambience/wind_bridge.ogg", r"环境音效1\01水\03溪流\小河-YS070529.wav", 8.0, -4.0),
    ("Ambience/map_breeze.ogg", r"风\风中有动物叫声\风声带鸟叫-WQ20070523.mp3", 12.0, -4.0),
    ("Ambience/wind_rush.ogg", r"风\疾风\大风-WQ20070508.wav", 9.0, -2.5),
]


def measure_max_db(path):
    cmd = [FFMPEG, "-hide_banner", "-i", path, "-af", "volumedetect", "-f", "null", "-"]
    p = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="ignore")
    m = re.search(r"max_volume:\s*([-\d.]+)\s*dB", p.stderr)
    return float(m.group(1)) if m else -3.0


def backup_if_exists(dst):
    if not os.path.isfile(dst):
        return
    rel = os.path.relpath(dst, AUDIO)
    bak = os.path.join(BACKUP, rel)
    if not os.path.isfile(bak):
        os.makedirs(os.path.dirname(bak), exist_ok=True)
        shutil.copy2(dst, bak)


def stage_sfx(dst_rel, src_rel, max_sec):
    src = os.path.join(VOICE, src_rel)
    dst = os.path.join(AUDIO, dst_rel)
    if not os.path.isfile(src):
        print(f"[SKIP MISSING] {src_rel}")
        return None
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    backup_if_exists(dst)

    # First pass: measure peak after trim so we normalize accurately to -1.5 dBFS
    tmp = dst + ".tmp.wav"
    trim_chain = (
        f"silenceremove=start_periods=1:start_threshold=-42dB:start_silence=0.005,"
        f"atrim=0:{max_sec:.3f},asetpts=PTS-STARTPTS,"
        f"afade=t=out:st={max(0.05, max_sec - 0.06):.3f}:d=0.06"
    )
    subprocess.run(
        [FFMPEG, "-y", "-hide_banner", "-loglevel", "error", "-i", src,
         "-ac", "1", "-ar", "44100", "-af", trim_chain, "-c:a", "pcm_s16le", tmp],
        check=True,
    )
    peak_db = measure_max_db(tmp)
    gain_db = max(-12.0, min(18.0, -1.5 - peak_db))
    subprocess.run(
        [FFMPEG, "-y", "-hide_banner", "-loglevel", "error", "-i", tmp,
         "-af", f"volume={gain_db:.2f}dB,alimiter=limit=0.88:level=disabled",
         "-c:a", "pcm_s16le", dst],
        check=True,
    )
    os.remove(tmp)
    size = os.path.getsize(dst)
    return {
        "dst": dst_rel.replace("\\", "/"),
        "src": src_rel.replace("\\", "/"),
        "bytes": size,
        "peak_in_db": round(peak_db, 2),
        "gain_db": round(gain_db, 2),
        "max_sec": max_sec,
    }


def stage_ambience(dst_rel, src_rel, target_sec, target_peak_db):
    src = os.path.join(VOICE, src_rel)
    dst = os.path.join(AUDIO, dst_rel)
    if not os.path.isfile(src):
        print(f"[SKIP MISSING AMB] {src_rel}")
        return None
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    backup_if_exists(dst)

    # Probe duration by decoding to null
    info = subprocess.run([FFMPEG, "-hide_banner", "-i", src], capture_output=True, text=True, encoding="utf-8", errors="ignore")
    m = re.search(r"Duration:\s*(\d+):(\d+):([\d.]+)", info.stderr)
    dur = int(m.group(1)) * 3600 + int(m.group(2)) * 60 + float(m.group(3)) if m else target_sec
    clip_len = min(target_sec, max(3.5, dur - 0.5))
    fade = min(1.2, clip_len * 0.22)
    half = clip_len - fade

    tmp = dst + ".tmp.wav"
    # Seamless loop trick: overlap tail into head via acrossfade so looping clicks disappear!
    filt = (
        f"[0:a]atrim=0:{clip_len:.3f},asetpts=PTS-STARTPTS,asplit=2[a][b];"
        f"[a]atrim=0:{half:.3f},asetpts=PTS-STARTPTS[a1];"
        f"[b]atrim={fade:.3f}:{clip_len:.3f},asetpts=PTS-STARTPTS[b1];"
        f"[b1][a1]acrossfade=d={fade:.3f}:c1=tri:c2=tri"
    )
    subprocess.run(
        [FFMPEG, "-y", "-hide_banner", "-loglevel", "error", "-i", src,
         "-filter_complex", filt, "-ac", "2", "-ar", "32000", "-c:a", "pcm_s16le", tmp],
        check=True,
    )
    peak_db = measure_max_db(tmp)
    gain_db = max(-18.0, min(14.0, target_peak_db - peak_db))
    subprocess.run(
        [FFMPEG, "-y", "-hide_banner", "-loglevel", "error", "-i", tmp,
         "-af", f"volume={gain_db:.2f}dB", "-c:a", "libvorbis", "-q:a", "3", dst],
        check=True,
    )
    os.remove(tmp)
    size = os.path.getsize(dst)
    return {
        "dst": dst_rel.replace("\\", "/"),
        "src": src_rel.replace("\\", "/"),
        "bytes": size,
        "peak_in_db": round(peak_db, 2),
        "gain_db": round(gain_db, 2),
        "loop_sec": round(clip_len, 2),
    }


def main():
    os.makedirs(BACKUP, exist_ok=True)
    manifest = {"ffmpeg": FFMPEG, "sfx": [], "ambience": []}
    for dst_rel, src_rel, max_sec in SFX_MAP:
        rec = stage_sfx(dst_rel, src_rel, max_sec)
        if rec:
            manifest["sfx"].append(rec)
    for dst_rel, src_rel, target_sec, target_peak_db in AMBIENCE_MAP:
        rec = stage_ambience(dst_rel, src_rel, target_sec, target_peak_db)
        if rec:
            manifest["ambience"].append(rec)

    out_json = os.path.join(AUDIO, "VOICE_UPGRADE_MANIFEST.json")
    with open(out_json, "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)

    sfx_mb = sum(x["bytes"] for x in manifest["sfx"]) / (1024 * 1024)
    amb_mb = sum(x["bytes"] for x in manifest["ambience"]) / (1024 * 1024)
    print(f"Staged {len(manifest['sfx'])} SFX ({sfx_mb:.2f} MB) + {len(manifest['ambience'])} Ambience loops ({amb_mb:.2f} MB).")
    if len(manifest["sfx"]) == 0:
        sys.exit(1)


if __name__ == "__main__":
    main()
