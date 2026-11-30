"""Unify the Player README character frames, leaving SourceSpriteFrames unchanged.

Run: python Tools/player_unifier.py
Dependencies: Pillow, NumPy, SciPy, as used by the existing enemy unifiers.
Only proportional scale and translation are allowed; limbs and faces are never warped.
Death sequences retain one transform and pivot throughout their complete fall.
"""
from __future__ import annotations
import argparse
import hashlib
import json
import re
import uuid
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[1]
ASSET = ROOT / "Assets/Player"
SOURCE = ASSET / "SourceSpriteFrames"
OUTPUT = ASSET / "SpriteFrames"
REVIEW = ROOT / "Tools/outputs/player-unified-v1"
FRAME_SIZE = 128
BODY_HEIGHT = 111
BASELINE = 120
MARGIN = 3
OUTLINE = 2
PALETTE_SIZE = 96
ALPHA_THRESHOLD = 128
STROKE = (33, 27, 26)
NEIGHBOURS = np.ones((3, 3), dtype=bool)
DIRECTIONS = ("South", "SouthWest", "West", "NorthWest", "North", "NorthEast", "East", "SouthEast")
WALK = ("LeftFirst", "LeftSecond", "RightFirst", "RightSecond")
DEATH = ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth")

def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()

def linear_rgb(rgb):
    v = np.asarray(rgb, dtype=float) / 255
    return np.where(v <= .04045, v / 12.92, ((v + .055) / 1.055) ** 2.4)

def encoded_rgb(rgb):
    v = np.maximum(rgb, 0)
    return np.clip(np.where(v <= .0031308, v * 12.92, 1.055 * v ** (1 / 2.4) - .055) * 255, 0, 255)

def lab(rgb):
    xyz = linear_rgb(rgb) @ np.array([[.4124564, .3575761, .1804375],
                                     [.2126729, .7151522, .0721750],
                                     [.0193339, .1191920, .9503041]]).T
    xyz /= [.95047, 1, 1.08883]
    v = np.where(xyz > (6 / 29) ** 3, np.cbrt(xyz), xyz / (3 * (6 / 29) ** 2) + 4 / 29)
    return np.stack((116 * v[..., 1] - 16, 500 * (v[..., 0] - v[..., 1]),
                     200 * (v[..., 1] - v[..., 2])), axis=-1)

def learn_palette(canvases: list[tuple[Image.Image, float]], outline: int) -> np.ndarray:
    samples = []
    for canvas, gain in canvases:
        data = np.asarray(canvas)
        interior = ndimage.binary_erosion(data[:, :, 3] > 0, NEIGHBOURS, iterations=outline)
        samples.append(encoded_rgb(linear_rgb(data[:, :, :3][interior]) * gain))
    pixels = np.rint(np.concatenate(samples)).astype(np.uint8)
    seed = Image.fromarray(pixels[None]).quantize(colors=PALETTE_SIZE, method=Image.Quantize.MEDIANCUT,
                                               dither=Image.Dither.NONE)
    colors = np.asarray(seed.getpalette(), dtype=np.uint8).reshape(-1, 3)[:PALETTE_SIZE]
    # Reserve the contour color exclusively for the generated two-pixel ring.
    # A separate nearby ink tone preserves the source's facial/garment lines.
    colors[np.max(colors, axis=1) < 35] = (39, 32, 29)
    return np.array(sorted(set(map(tuple, colors)) - {STROKE}), dtype=np.uint8)

def finish(canvas: Image.Image, gain: float, palette: np.ndarray, outline: int) -> tuple[Image.Image, dict]:
    data = np.array(canvas)
    mask = data[:, :, 3] > 0
    inside = ndimage.binary_erosion(mask, NEIGHBOURS, iterations=outline)
    contour = mask & ~inside
    rgb = encoded_rgb(linear_rgb(data[:, :, :3][inside]) * gain)
    distances, labels = cKDTree(lab(palette)).query(lab(rgb))
    data[inside, :3] = palette[labels]
    data[contour, :3] = STROKE
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    return Image.fromarray(data), dict(exposureGain=round(gain, 6),
        meanPaletteDeltaE=round(float(distances.mean()), 4),
        p95PaletteDeltaE=round(float(np.quantile(distances, .95)), 4))

def validate(image: Image.Image, canvas: Image.Image, palette: np.ndarray, outline: int) -> dict:
    data = np.asarray(image)
    mask = data[:, :, 3] > 0
    ring = mask & ~ndimage.binary_erosion(mask, NEIGHBOURS, iterations=outline)
    assert image.mode == "RGBA" and image.size == (FRAME_SIZE, FRAME_SIZE)
    assert set(np.unique(data[:, :, 3])) == {0, 255}, "Translucent fringe"
    assert np.array_equal(mask, np.asarray(canvas)[:, :, 3] > 0), "Contour changed silhouette"
    assert np.array_equal(mask & np.all(data[:, :, :3] == STROKE, axis=-1), ring), "Incorrect outline width"
    assert not data[~mask].any(), "RGB left in transparent pixels"
    assert set(map(tuple, data[mask, :3])).issubset(set(map(tuple, palette)) | {STROKE})
    bounds = image.getbbox()
    assert min(bounds[:2]) >= MARGIN and max(bounds[2:]) <= FRAME_SIZE - MARGIN, "Artwork clipped"
    return dict(bounds=list(bounds), contentHeight=bounds[3] - bounds[1],
        opaquePixels=int(mask.sum()), outlinePixels=outline, outlinePixelCount=int(ring.sum()),
        silhouettePreserved=True, opaqueComponents=int(ndimage.label(mask, NEIGHBOURS)[1]))

def canonical(key: str) -> str:
    return key.replace("\\", "/").lower().replace("rigtfirst", "rightfirst").replace("rigtsecond", "rightsecond")


def source_frames():
    paths = list((SOURCE / "Default").glob("*.png")) + list((SOURCE / "Walk").rglob("*.png")) + list((SOURCE / "Death").rglob("*.png"))
    actual = {canonical(p.relative_to(SOURCE).as_posix()): p for p in paths}
    expected = [Path("Default") / (d + ".png") for d in DIRECTIONS]
    expected += [Path(kind) / d / (s + ".png") for kind, states in [("Walk", WALK), ("Death", DEATH)] for d in DIRECTIONS for s in states]
    assert set(actual) == {canonical(p.as_posix()) for p in expected}, "Missing or unexpected character frames"
    return {key: actual[canonical(key.as_posix())] for key in expected}


def load(path):
    im = Image.open(path).convert("RGBA")
    data = np.array(im)
    mask = data[:, :, 3] >= ALPHA_THRESHOLD
    assert mask.sum() > 100, path
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    image = Image.fromarray(data)
    bounds = image.getbbox()
    r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
    yy = np.indices(mask.shape)[0]
    torso = mask & (r > 100) & (g < r * .66) & (b < g * .6)
    torso &= (yy > bounds[1] + (bounds[3] - bounds[1]) * .28) & (yy < bounds[1] + (bounds[3] - bounds[1]) * .72)
    _, xx = np.where(torso)
    anchor = float(np.median(xx)) if len(xx) >= 8 else (bounds[0] + bounds[2] - 1) * .5
    colored = mask & (r > 125) & (g > 55) & (b < g * .60)
    luminance = linear_rgb(data[:, :, :3][colored]) @ np.array([.2126729, .7151522, .0721750])
    assert len(luminance) > 12, path
    return dict(original=im, image=image, bounds=bounds, anchor=anchor,
                light=float(np.quantile(luminance, .65)), sha256=digest(path))


def opaque(image):
    data = np.array(image)
    mask = data[:, :, 3] >= ALPHA_THRESHOLD
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    return Image.fromarray(data)


def standing(frame):
    crop = frame["image"].crop(frame["bounds"])
    scale = BODY_HEIGHT / crop.height
    size = (max(1, round(crop.width * scale)), BODY_HEIGHT)
    x = round(63.5 - (frame["anchor"] - frame["bounds"][0]) * scale)
    x = max(MARGIN, min(x, FRAME_SIZE - MARGIN - size[0]))
    y = BASELINE + 1 - size[1]
    canvas = Image.new("RGBA", (FRAME_SIZE, FRAME_SIZE))
    canvas.paste(crop.resize(size, Image.Resampling.LANCZOS), (x, y))
    return opaque(canvas), dict(scale=scale, translation=[x, y], pivot=[.5, .0625],
        transformPolicy="uniform proportional scale; fixed stature, torso centre and ground baseline")


def falling(keys, sources, idle):
    sequence = [sources[k] for k in keys]
    first = sequence[0]
    union = [min(f["bounds"][0] for f in sequence), min(f["bounds"][1] for f in sequence),
             max(f["bounds"][2] for f in sequence), max(f["bounds"][3] for f in sequence)]
    scale = min(BODY_HEIGHT / (idle["bounds"][3] - idle["bounds"][1]),
        (FRAME_SIZE - 2 * MARGIN - 1) / (union[2] - union[0]),
        (BASELINE + 1 - MARGIN) / (union[3] - union[1]))
    x = np.clip(63.5 - first["anchor"] * scale, MARGIN - union[0] * scale,
                FRAME_SIZE - MARGIN - union[2] * scale)
    y = BASELINE + 1 - union[3] * scale
    # A sequence pivot keeps the first body aligned with idle even when a fall
    # occupies one side of the canvas. The corpse can extend naturally past the root.
    pivot = [(x + first["anchor"] * scale + .5) / FRAME_SIZE,
             (FRAME_SIZE - (y + first["bounds"][3] * scale - 1)) / FRAME_SIZE]
    assert all(0 <= v <= 1 for v in pivot), pivot
    result = []
    for key, frame in zip(keys, sequence):
        canvas = frame["image"].transform((FRAME_SIZE * 4, FRAME_SIZE * 4), Image.Transform.AFFINE,
            (1 / (scale * 4), 0, -x / scale, 0, 1 / (scale * 4), -y / scale), resample=Image.Resampling.BICUBIC)
        canvas = opaque(canvas.resize((FRAME_SIZE, FRAME_SIZE), Image.Resampling.LANCZOS))
        result.append((key, canvas, dict(scale=scale, sourceOrigin=[float(x), float(y)], pivot=pivot,
            sequenceUnion=union, transformPolicy="one uniform affine transform and ground pivot for the whole death sequence")))
    return result


def write_meta(path, pivot=None):
    meta = Path(str(path) + ".meta")
    identity = path.relative_to(ROOT).as_posix()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/player-unified-v1/" + identity).hex
    if meta.exists():
        guid = re.search(r"^guid: ([0-9a-f]+)$", meta.read_text(), re.M)[1]
    text = "fileFormatVersion: 2\nguid: " + guid + "\n"
    if path.is_dir():
        if meta.exists(): return
        text += "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n"
    else:
        px, py = pivot
        text += f"""TextureImporter:
  serializedVersion: 13
  mipmaps:
    enableMipMap: 0
    sRGBTexture: 1
  isReadable: 0
  textureSettings:
    serializedVersion: 2
    filterMode: 0
    aniso: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  maxTextureSize: 128
  textureType: 8
  textureShape: 1
  spriteMode: 1
  spriteMeshType: 0
  spritePixelsToUnits: 128
  alignment: 9
  spritePivot: {{x: {px:.9f}, y: {py:.9f}}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 128
    textureFormat: -1
    textureCompression: 0
    overridden: 0
"""
    meta.write_text(text, encoding="utf-8")
    return guid


def previews(frames, sources, review):
    for kind, states in [("Default", [None]), ("Walk", WALK), ("Death", DEATH)]:
        columns = len(states)
        sheet = Image.new("RGB", (columns * 272, len(DIRECTIONS) * 150 + 24), (52, 55, 58))
        draw = ImageDraw.Draw(sheet)
        draw.text((4, 4), kind + " | source / unified | native pixel size", fill="white")
        for row, direction in enumerate(DIRECTIONS):
            for col, state in enumerate(states):
                key = Path(kind) / (direction + ".png") if state is None else Path(kind) / direction / (state + ".png")
                x, y = col * 272 + 4, row * 150 + 24
                draw.text((x, y), direction + ("" if state is None else "/" + state), fill="white")
                original = sources[key]["original"]
                sheet.paste(original, (x, y + 16), original)
                sheet.paste(frames[key], (x + 136, y + 16), frames[key])
        sheet.save(review / (kind.lower() + "-comparison.png"))
    for kind, states in [("Walk", WALK), ("Death", DEATH)]:
        pages = []
        for state in states:
            page = Image.new("RGB", (4 * 256, 2 * 276), (52, 55, 58)); draw = ImageDraw.Draw(page)
            for i, direction in enumerate(DIRECTIONS):
                key = Path(kind) / direction / (state + ".png")
                x, y = i % 4 * 256, i // 4 * 276
                draw.text((x + 4, y + 2), direction, fill="white")
                im = frames[key].resize((256, 256), Image.Resampling.NEAREST)
                page.paste(im, (x, y + 20), im)
            pages.append(page)
        duration = [125] * len(states)
        if kind == "Death": duration[-1] = 900
        pages[0].save(review / (kind.lower() + "-preview.gif"), save_all=True,
            append_images=pages[1:], duration=duration, loop=0, disposal=2)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--review", type=Path, default=REVIEW)
    args = parser.parse_args()
    paths = source_frames()
    original_hashes = {path: digest(path) for path in SOURCE.rglob("*") if path.is_file()}
    sources = {key: load(path) for key, path in paths.items()}
    readme = ASSET / "README.md"
    text = readme.read_text(encoding="utf-8-sig")
    listed = [canonical(s) for s in re.findall(r'src="\./(?:SourceSpriteFrames|SpriteFrames)/([^\"]+\.png)"', text)]
    assert set(listed) == {canonical(k.as_posix()) for k in paths}, "README/source coverage mismatch"
    walk_orders = {}
    for direction in DIRECTIONS:
        order = []
        for key in listed:
            if key.startswith("walk/" + direction.lower() + "/"):
                name = next(s for s in WALK if s.lower() == Path(key).stem)
                if name not in order: order.append(name)
        assert len(order) == 4, (direction, order)
        walk_orders[direction] = order
    reference_light = float(np.median([sources[Path("Default") / (d + ".png")]["light"] for d in DIRECTIONS]))
    staged, metrics = {}, {}
    for direction in DIRECTIONS:
        idle = sources[Path("Default") / (direction + ".png")]
        for kind, states in [("Default", [None]), ("Walk", WALK), ("Death", DEATH)]:
            keys = [Path(kind) / (direction + ".png")] if kind == "Default" else [Path(kind) / direction / (s + ".png") for s in states]
            light_frames = keys[:1] if kind == "Death" else keys
            light = float(np.median([sources[k]["light"] for k in light_frames]))
            sequence_gain = float(np.clip(reference_light / light, .88, 1.12))
            placements = falling(keys, sources, idle) if kind == "Death" else [(k, *standing(sources[k])) for k in keys]
            for key, canvas, placement in placements:
                gain = sequence_gain
                if kind != "Death": gain *= float(np.clip(reference_light / (sources[key]["light"] * gain), .97, 1.03))
                staged[key] = (canvas, gain)
                metrics[key] = dict(path=key.as_posix(), sourcePath=paths[key].relative_to(SOURCE).as_posix(),
                    sourceSha256=sources[key]["sha256"], sourceBounds=list(sources[key]["bounds"]), **placement)
    palette = learn_palette([staged[k] for k in staged if k.parts[0] == "Default"], OUTLINE)
    frames = {}
    for key, (canvas, gain) in staged.items():
        result, color_metrics = finish(canvas, gain, palette, OUTLINE)
        metrics[key].update(color_metrics)
        metrics[key].update(validate(result, canvas, palette, OUTLINE))
        frames[key] = result
    OUTPUT.mkdir(parents=True, exist_ok=True)
    args.review.mkdir(parents=True, exist_ok=True)
    for key, image in frames.items():
        path = OUTPUT / key; path.parent.mkdir(parents=True, exist_ok=True)
        image.save(path)
        metrics[key]["guid"] = write_meta(path, metrics[key]["pivot"])
        metrics[key]["outputSha256"] = digest(path)
    for folder in [OUTPUT] + sorted(p for p in OUTPUT.rglob("*") if p.is_dir()): write_meta(folder)
    previews(frames, sources, args.review)
    report = dict(frameCount=len(frames), frameSize=[128, 128], outlinePixels=OUTLINE, outlineColor=list(STROKE),
        outlineMetric="exact inward 8-neighbour rings; no expansion, limb warping or lost silhouette",
        baselineY=BASELINE, referenceBodyHeight=BODY_HEIGHT, palette=[list(STROKE)] + palette.tolist(),
        importSettings=dict(filter="Point", maxTextureSize=128, pixelsPerUnit=128, compression="None", mipmaps=False),
        walkOrders=walk_orders, sourceFilesUnchanged=True,
        frames=[metrics[key] for key in sorted(metrics)])
    (args.review / "manifest.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    assert all(digest(path) == previous for path, previous in original_hashes.items()), "Source changed"
    assert len(list(OUTPUT.rglob("*.png"))) == 104
    print("PASS: 104 RGBA128 frames, shared palette, exact 2px outlines; source files unchanged.")
    print("Output:", OUTPUT)
    print("Review:", args.review)


if __name__ == "__main__":
    main()
