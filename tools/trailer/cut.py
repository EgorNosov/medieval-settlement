#!/usr/bin/env python3
"""Puts the trailer together: shots of the game (Debug/FilmTrailer.cs), words, music.

    cut.py TAKES MUSIC OUT.mp4 [--size 1920x1080] [--fps 30]

TAKES holds the *.avi made by the game with their *.log beside them ("FILM name first last" tells the
frames of every shot); MUSIC holds the mp3 files named in MUSIC.md. Needs ffmpeg and Pillow.
The shots, their order and their words are in plan.json.
"""
import argparse, json, pathlib, re, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = pathlib.Path(__file__).resolve().parent
FONTS = HERE.parent.parent / "site" / "fonts"


def ffmpeg(*args):
    done = subprocess.run(["ffmpeg", "-v", "error", "-y", *map(str, args)], capture_output=True, text=True)
    if done.returncode:
        sys.exit(done.stderr[-3000:])


def takes(folder):
    """Shot name -> [(file, first frame, last frame)], in the order they were made."""
    shots = {}
    for log in sorted(folder.glob("*.log")):
        for name, first, last in re.findall(r"^FILM (\S+) (\d+) (\d+)\s*$", log.read_text(errors="replace"), re.M):
            shots.setdefault(name, []).append((log.with_suffix(".avi"), int(first), int(last)))
    return shots


def words(text, size, kind, height, width, under=None, band=False):
    """A line of the trailer as a transparent picture. Each font file holds one alphabet."""
    face, weight = ("ruslan-display", 400) if kind == "title" else ("alegreya", 700)
    fonts = [ImageFont.truetype(str(FONTS / f"{face}-{part}-{weight}-normal.woff2"), size) for part in ("latin", "cyrillic")]
    font_of = lambda c: fonts[1] if "\u0400" <= c <= "\u04ff" else fonts[0]
    image = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    x, base = (width - sum(font_of(c).getlength(c) for c in text)) / 2, height * (0.5 if kind == "title" else 0.87)
    for c in text:
        draw.text((x, base), c, font=font_of(c), fill=(244, 232, 203, 255), anchor="ls")
        x += font_of(c).getlength(c)
    # A soft dark edge keeps the words readable over snow and grass alike.
    alpha = image.getchannel("A")
    shade = alpha.filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.GaussianBlur(size / 9)).point(lambda v: min(255, int(v * 2.2)))
    dark = Image.new("RGBA", image.size, (24, 14, 8, 0))
    dark.putalpha(shade)
    if band: # over a picture that has words of its own
        strip = Image.new("RGBA", image.size, (0, 0, 0, 0))
        ImageDraw.Draw(strip).rectangle([0, base - size * 1.35, width, base + size * 0.75], fill=(36, 22, 12, 225))
        dark = Image.alpha_composite(strip, dark)
    picture = Image.alpha_composite(dark, image)
    if under: # a smaller line below the title
        line = words(under, round(size * 0.55), "line", height, width)
        picture.alpha_composite(line, (0, 0), (0, round(height * 0.275)))
    return picture


def main():
    p = argparse.ArgumentParser()
    p.add_argument("takes", type=pathlib.Path)
    p.add_argument("music", type=pathlib.Path)
    p.add_argument("out", type=pathlib.Path)
    p.add_argument("--size", default="1920x1080")
    p.add_argument("--fps", type=int, default=30)
    p.add_argument("--crf", type=int, default=18, help="quality: more is a smaller file")
    a = p.parse_args()
    width, height = map(int, a.size.split("x"))
    plan = json.loads((HERE / "plan.json").read_text())
    shots = takes(a.takes)
    work = pathlib.Path(tempfile.mkdtemp(prefix="trailer-"))

    def piece(job):
        i, cut, first, frames = job
        length = frames / a.fps
        video = ("crop=iw*{2}:ih*{3}:iw*{0}:ih*{1},".format(*cut["crop"]) if "crop" in cut else "") + f"scale={width}:{height}:flags=lanczos,setsar=1"
        for edge in ("in", "out"):
            if edge in cut:
                video += f",fade=t={edge}:st={0 if edge == 'in' else length - cut[edge]}:d={cut[edge]}"
        found = shots.get(cut["shot"], [])
        take = cut.get("take", 0)
        if take >= len(found):
            sys.exit(f"no take {take} of {cut['shot']}")
        file, begin, end = found[take]
        begin += round(cut.get("from", 0) * a.fps)
        if begin + frames > end + 1:
            sys.exit(f"{cut['shot']}: {(end + 1 - begin) / a.fps:.1f} s left, {length:.1f} needed")
        source = ["-ss", f"{begin / a.fps:.5f}", "-t", f"{length:.5f}", "-i", file]
        inputs, graph = list(source), f"[0:v]{video}[v0]"
        last = "v0"
        if cut.get("words"):
            kind = cut.get("kind", "line")
            png = work / f"{i}.png"
            words(cut["words"], round(height * (0.1 if kind == "title" else 0.05)), kind, height, width, cut.get("under"), cut.get("band", False)).save(png)
            inputs += ["-loop", "1", "-t", length, "-i", png]
            late, hold = cut.get("late", 0.25), 0.35
            graph += f";[1:v]format=rgba,fade=t=in:st={late}:d={hold}:alpha=1,fade=t=out:st={length - hold}:d={hold}:alpha=1[w];[v0][w]overlay=0:0:shortest=1[v1]"
            last = "v1"
        volume = cut.get("volume", 1)
        soft = min(0.12, length / 4) # no clicks where the shots meet
        sound = f"[0:a]aresample=48000,aformat=channel_layouts=stereo,volume={volume},apad,atrim=0:{length:.5f},afade=t=in:d={soft},afade=t=out:st={length - soft}:d={soft}[a]"
        file = work / f"{i:02}.mkv"
        ffmpeg(*inputs, "-filter_complex", f"{graph};{sound}", "-map", f"[{last}]", "-map", "[a]", "-frames:v", frames, "-r", a.fps,
               "-c:v", "libx264", "-preset", "veryfast", "-crf", "12", "-pix_fmt", "yuv420p", "-c:a", "pcm_s16le", file)
        return file

    # The cuts fall on the beat of the music of their part: rounded on the whole line, not one by one.
    jobs, parts, at = [], [], 0.0
    for part in plan["parts"]:
        begin = at
        for cut in part["cuts"]:
            first = round(at * a.fps)
            at += cut["beats"] * part["beat"]
            jobs.append((len(jobs), cut, first, round(at * a.fps) - first))
            print(f"{first / a.fps:6.2f}  {cut['shot']:16} {cut.get('words', '')}")
        parts.append((begin, at - begin))
    total = at
    print(f"{total:6.2f}  end")
    with ThreadPoolExecutor(3) as pool:
        files = list(pool.map(piece, jobs))
    listing = work / "list.txt"
    listing.write_text("".join(f"file '{f}'\n" for f in files))

    inputs, graph, mixed = ["-f", "concat", "-safe", "0", "-i", listing], "", ""
    for i, tune in enumerate(plan["music"], 1):
        inputs += ["-ss", tune.get("from", 0), "-i", a.music / tune["file"]]
        begin, length = parts[tune["part"]]
        length += tune.get("tail", 0)
        graph += (f"[{i}:a]aresample=48000,aformat=channel_layouts=stereo,atrim=0:{length:.4f},volume={tune.get('volume', 1)},afade=t=in:d={tune.get('in', 0.02)},"
                  f"afade=t=out:st={length - tune.get('out', 1):.4f}:d={tune.get('out', 1)},adelay={round(begin * 1000)}:all=1[m{i}];")
        mixed += f"[m{i}]"
    n = len(plan["music"])
    graph += f"[0:a]{mixed}amix=inputs={n + 1}:normalize=0:duration=first"
    # One gain for the whole film (the quiet places stay quiet), with a limiter for the peaks.
    heard = subprocess.run(["ffmpeg", "-hide_banner", *map(str, inputs), "-filter_complex", graph + ",ebur128[a]", "-map", "[a]", "-f", "null", "-"], capture_output=True, text=True).stderr
    loud = float(re.findall(r"I:\s+(-?[\d.]+) LUFS", heard)[-1])
    graph += f",volume={plan.get('loudness', -15) - loud:.2f}dB,alimiter=limit=0.84:level=false,aresample=48000[a]"
    ffmpeg(*inputs, "-filter_complex", graph, "-map", "0:v", "-map", "[a]", "-c:v", "libx264", "-preset", "slow", "-crf", a.crf, "-pix_fmt", "yuv420p",
           "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", "-t", f"{total:.3f}", a.out)


main()
