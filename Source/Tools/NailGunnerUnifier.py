"""Normalize the current NailGunner artwork, without modifying SourceSpriteFrames.

Run: python Tools/NailGunnerUnifier.py
Dependencies: Pillow, NumPy, SciPy (also used by the other enemy unifiers).
README is read only: its frame references are checked against the source tree.
Results: Assets/Stage1/NailGunner/SpriteFrames, with matching relative filenames.
Review: Tools/Outputs/NailGunnerUnifiedV1, including every before/after pose.

Only proportional scaling and translation are used: no limb stretching, row
warping, pose generation, mirroring, or replacement of artwork. A death action
keeps one transform and exposure throughout the fall, including detached props.
"""
from __future__ import annotations

from AssetNaming import file_name as canonical_file_name
import argparse
import hashlib
import json
from pathlib import Path
import re
import uuid

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[1]
ASSET = ROOT / "Assets/Stage1/NailGunner"
SOURCE = ASSET / "SourceSpriteFrames"
OUTPUT = ASSET / "SpriteFrames"
REVIEW = ROOT / "Tools/Outputs/NailGunnerUnifiedV1"
FRAME_SIZE = 128
BODY_HEIGHT = 111
BASELINE = 120
MARGIN = 3
OUTLINE = 2
ALPHA_THRESHOLD = 128
PALETTE_SIZE = 96
EXPOSURE_LIMIT = .15
RESIDUAL_GAIN_LIMIT = .035
HEAD_SWAY_PIXELS = 1
PROJECTILE_LENGTH = 112
DEATH_SUPERSAMPLE = 4
STROKE = (33, 27, 26)
DIRECTIONS = ("South", "SouthWest", "West", "NorthWest", "North", "NorthEast", "East", "SouthEast")
WALK = ("RightFirst", "RightSecond", "LeftFirst", "LeftSecond")
ORDINALS = ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh")
NEIGHBOURS = np.ones((3, 3), dtype=bool)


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


def load_frame(path: Path) -> dict:
    with Image.open(path) as opened:
        image = opened.convert("RGBA")
    data = np.array(image)
    mask = data[:, :, 3] >= ALPHA_THRESHOLD
    if mask.sum() < 20:
        raise ValueError(f"Empty sprite: {path}")
    # Keep all opaque components: the cigarette, dropped gun, and flying
    # fragments in the death poses are intentional artwork, not dirt to erase.
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    clean = Image.fromarray(data)
    bounds = clean.getbbox()
    yy, xx = np.where(mask)
    head = xx[yy < bounds[1] + (bounds[3] - bounds[1]) * .20]
    return dict(image=clean, original=image, bounds=bounds,
                headX=float(np.median(head)), sourceSha256=digest(path),
                sourceSize=list(image.size))


def light_sample(frame: dict) -> float:
    data = np.asarray(frame["image"])
    rgb = data[:, :, :3].astype(float)
    r, g, b = np.moveaxis(rgb, -1, 0)
    # Orange vest and yellow ear protectors/gun are visible from all eight
    # directions. Restrict to their chromatic interiors, excluding black ink.
    colored = (data[:, :, 3] > 0) & (r > 125) & (g > 55) & (b < g * .60)
    values = linear_rgb(rgb[colored]) @ np.array([.2126729, .7151522, .0721750])
    if len(values) < 12:
        raise ValueError("Cannot calibrate clothing/ear-protector exposure")
    return float(np.quantile(values, .65))


def place_upright(frame: dict, scale: float, baseline: int = BASELINE, x_bob: float = 0) -> tuple[Image.Image, dict]:
    bounds = frame["bounds"]
    crop = frame["image"].crop(bounds)
    width, height = [max(1, round(value * scale)) for value in crop.size]
    head_x = (frame["headX"] - bounds[0]) * scale
    left = round((FRAME_SIZE - 1) * .5 + x_bob - head_x)
    top = baseline + 1 - height
    return place_crop(crop, (width, height), left, top), dict(
        scale=round(scale, 8), translation=[left, top],
        headAnchorX=round(left + head_x, 4), baselineY=baseline,
        transformPolicy="proportional scale; head anchor and ground baseline")


def place_crop(crop: Image.Image, size: tuple, left: int, top: int) -> Image.Image:
    if left < MARGIN or top < MARGIN or left + size[0] > FRAME_SIZE - MARGIN or top + size[1] > FRAME_SIZE - MARGIN:
        raise ValueError(f"Artwork would clip: xy={left, top}, size={size}")
    canvas = Image.new("RGBA", (FRAME_SIZE, FRAME_SIZE))
    # These sources are already 128px with antialiased drawing edges. Nearest
    # downscaling skips their one-pixel details and makes stair steps uneven.
    # Filter coverage once, then return to an opaque pixel grid before inking.
    canvas.paste(crop.resize(size, Image.Resampling.LANCZOS), (left, top))
    return opaque_coverage(canvas)


def opaque_coverage(image: Image.Image) -> Image.Image:
    data = np.array(image)
    mask = data[:, :, 3] >= ALPHA_THRESHOLD
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    return Image.fromarray(data)


def place_death(sequence: list[tuple[Path, dict]], height: int) -> list[tuple]:
    first = sequence[0][1]
    scale = height / (first["bounds"][3] - first["bounds"][1])
    # Fit the union once, not each fallen pose. A corpse stays flat and the
    # cigarette/gun continue moving naturally relative to the falling body.
    union = [min(f["bounds"][0] for _, f in sequence), min(f["bounds"][1] for _, f in sequence),
             max(f["bounds"][2] for _, f in sequence), max(f["bounds"][3] for _, f in sequence)]
    capacity = min((FRAME_SIZE - 2 * MARGIN - 1) / (union[2] - union[0]),
                   (BASELINE + 1 - MARGIN) / (union[3] - union[1]))
    scale = min(scale, capacity)
    x_origin = (FRAME_SIZE - 1) * .5 - first["headX"] * scale
    # Translate the complete sequence minimally when a detached prop would
    # otherwise leave the canvas. Never crop the gun or force it onto the body.
    x_origin = max(x_origin, MARGIN - union[0] * scale)
    x_origin = min(x_origin, FRAME_SIZE - MARGIN - union[2] * scale)
    y_origin = BASELINE + 1 - union[3] * scale
    # Resample the complete source canvas with one affine transform for every
    # pose; independently rounding crop coordinates would jitter by one pixel.
    # Supersampling supplies stable pixel coverage during both enlargement and
    # reduction; the finished sprites still have binary alpha and no dithering.
    result = []
    for key, frame in sequence:
        canvas = frame["image"].transform((FRAME_SIZE * DEATH_SUPERSAMPLE, FRAME_SIZE * DEATH_SUPERSAMPLE), Image.Transform.AFFINE,
            (1 / (scale * DEATH_SUPERSAMPLE), 0, -x_origin / scale,
             0, 1 / (scale * DEATH_SUPERSAMPLE), -y_origin / scale),
            resample=Image.Resampling.BICUBIC)
        canvas = opaque_coverage(canvas.resize((FRAME_SIZE, FRAME_SIZE), Image.Resampling.LANCZOS))
        result.append((key, canvas, dict(scale=round(scale, 8),
            sourceOrigin=[round(x_origin, 8), round(y_origin, 8)],
            transformPolicy="one proportional affine transform for the complete death sequence",
            sequenceUnion=union, referenceBodyHeight=height,
            fitScaleReduction=round(scale / (height / (first["bounds"][3] - first["bounds"][1])), 6))))
    return result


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


def write_meta(path: Path, folder: bool = False, projectile: bool = False):
    target = Path(str(path) + ".meta")
    identity = path.resolve().relative_to(ROOT).as_posix()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/nail-gunner-unified-v1/" + identity).hex
    if target.exists():
        match = re.search(r"^guid: ([a-f0-9]+)$", target.read_text(), re.M)
        if not match:
            raise ValueError(f"Missing existing GUID: {target}")
        guid = match[1]
    text = f"fileFormatVersion: 2\nguid: {guid}\n"
    if folder:
        if target.exists():
            return
        text += "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n"
    else:
        text += """TextureImporter:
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
  spritePivot: {x: 0.5, y: 0.0625}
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
        if projectile:
            text = text.replace("alignment: 9", "alignment: 0").replace(
                "spritePivot: {x: 0.5, y: 0.0625}", "spritePivot: {x: 0.5, y: 0.5}")
    if not target.exists() or target.read_text() != text:
        target.write_text(text, encoding="utf-8")


def sequence_paths(kind: str, direction: str) -> list[Path]:
    if kind == "Default":
        return [Path(kind) / (canonical_file_name(direction + ".png"))]
    states = WALK if kind == "Walk" else ORDINALS[:5] if kind == "Attack" else ORDINALS
    return [Path(kind) / direction / (canonical_file_name(state + ".png")) for state in states]


def review_images(frames: dict, sources: dict, review: Path):
    for kind in ("Default", "Walk", "Attack", "Death"):
        columns = {"Default": 1, "Walk": 4, "Attack": 5, "Death": 7}[kind]
        # Pair each pose, so differences can be inspected at native pixel scale.
        sheet = Image.new("RGB", (columns * 280, len(DIRECTIONS) * 154 + 24), (63, 66, 73))
        draw = ImageDraw.Draw(sheet)
        draw.text((8, 5), f"{kind} | each pair: source / unified | native 128px", fill="white")
        after = Image.new("RGBA", (columns * FRAME_SIZE, len(DIRECTIONS) * FRAME_SIZE))
        for row, direction in enumerate(DIRECTIONS):
            for col, key in enumerate(sequence_paths(kind, direction)):
                x, y = col * 280 + 4, row * 154 + 24
                draw.text((x, y), direction + "/" + ("Idle" if kind == "Default" else key.stem), fill="white")
                original = sources[key]["original"].copy()
                original.thumbnail((128, 128), Image.Resampling.NEAREST)
                sheet.paste(original, (x, y + 18), original)
                sheet.paste(frames[key], (x + 136, y + 18), frames[key])
                after.paste(frames[key], (col * FRAME_SIZE, row * FRAME_SIZE))
        sheet.save(review / (canonical_file_name(kind.lower() + "-Comparison.png")))
        after.save(review / (canonical_file_name(kind.lower() + "-atlas.png")))
    default_sheet = Image.new("RGB", (8 * 256, 276), (63, 66, 73))
    draw = ImageDraw.Draw(default_sheet)
    for i, direction in enumerate(DIRECTIONS):
        draw.text((i * 256 + 6, 4), direction, fill="white")
        image = frames[Path("Default") / (canonical_file_name(direction + ".png"))].resize((256, 256), Image.Resampling.NEAREST)
        default_sheet.paste(image, (i * 256, 20), image)
    default_sheet.save(review / "DefaultDirections2x.png")
    # All eight directions together, with the same source/finished order.
    for kind in ("Walk", "Attack", "Death"):
        count = {"Walk": 4, "Attack": 5, "Death": 7}[kind]
        pages = []
        for index in [-1] + list(range(count)):
            page = Image.new("RGB", (4 * 256, 2 * 276), (63, 66, 73))
            draw = ImageDraw.Draw(page)
            for i, direction in enumerate(DIRECTIONS):
                key = sequence_paths("Default", direction)[0] if index < 0 else sequence_paths(kind, direction)[index]
                x, y = i % 4 * 256, i // 4 * 276
                draw.text((x + 4, y + 2), direction + "/" + key.stem, fill="white")
                image = frames[key].resize((256, 256), Image.Resampling.NEAREST)
                page.paste(image, (x, y + 20), image)
            pages.append(page)
        durations = [200] + [130] * count
        if kind == "Death":
            durations[-1] = 950
        pages[0].save(review / (canonical_file_name(kind.lower() + "-preview.gif")), save_all=True, append_images=pages[1:],
                      duration=durations, loop=0, disposal=2)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--body-height", type=int, default=BODY_HEIGHT)
    parser.add_argument("--outline", type=int, choices=(1, 2), default=OUTLINE)
    args = parser.parse_args()
    source, output, review = args.source.resolve(), args.output.resolve(), args.review.resolve()
    if source == output or source in output.parents or output in source.parents:
        parser.error("Source and output must be separate trees")
    if not 80 <= args.body_height <= 116:
        parser.error("Body height must be 80..116 pixels")
    expected = {key for kind in ("Default", "Walk", "Attack", "Death") for direction in DIRECTIONS
                for key in sequence_paths(kind, direction)} | {Path("Projectile/Projectile.png")}
    actual = {p.relative_to(source) for p in source.rglob("*.png")}
    if expected != actual:
        raise ValueError(f"Source coverage differs: missing {expected - actual}; unexpected {actual - expected}")
    readme = source.parent / "README.md"
    readme_hash = digest(readme)
    listed = {Path(p) for p in re.findall(r'src="\./(?:SourceSpriteFrames|SpriteFrames)/([^"]+\.png)"', readme.read_text())}
    if listed != expected - {Path("Projectile/Projectile.png")}:
        raise ValueError("README frame coverage differs from character sources")
    original_hashes = {p: digest(p) for p in source.rglob("*") if p.is_file()}
    sources = {key: load_frame(source / key) for key in sorted(expected)}
    default_light = float(np.median([light_sample(sources[Path("Default") / (canonical_file_name(d + ".png"))]) for d in DIRECTIONS]))
    staged, metrics = {}, {}
    for direction in DIRECTIONS:
        for kind in ("Default", "Walk", "Attack", "Death"):
            keys = sequence_paths(kind, direction)
            sequence = [(key, sources[key]) for key in keys]
            heights = [f["bounds"][3] - f["bounds"][1] for _, f in sequence]
            calibration = sequence[:1] if kind == "Death" else sequence
            sequence_light = float(np.median([light_sample(f) for _, f in calibration]))
            sequence_gain = float(np.clip(default_light / sequence_light, 1 - EXPOSURE_LIMIT, 1 + EXPOSURE_LIMIT))
            if kind == "Death":
                placements = place_death(sequence, args.body_height)
            else:
                scale = args.body_height / float(np.median(heights))
                head_center = float(np.median([f["headX"] for _, f in sequence]))
                placements = []
                for key, frame in sequence:
                    bob = float(np.clip((frame["headX"] - head_center) * scale,
                                        -HEAD_SWAY_PIXELS, HEAD_SWAY_PIXELS)) if kind != "Default" else 0
                    canvas, placement = place_upright(frame, scale, x_bob=bob)
                    placements.append((key, canvas, placement))
            for key, canvas, placement in placements:
                gain = sequence_gain
                if kind != "Death":
                    gain *= float(np.clip(default_light / (light_sample(sources[key]) * gain),
                                          1 - RESIDUAL_GAIN_LIMIT, 1 + RESIDUAL_GAIN_LIMIT))
                staged[key] = (canvas, gain)
                metrics[key] = dict(path=key.as_posix(), sourceSha256=sources[key]["sourceSha256"],
                    sourceSize=sources[key]["sourceSize"], sourceBounds=list(sources[key]["bounds"]),
                    sequenceGain=round(sequence_gain, 6), **placement)
    key = Path("Projectile/Projectile.png")
    frame = sources[key]
    crop = frame["image"].crop(frame["bounds"])
    scale = PROJECTILE_LENGTH / crop.width
    size = (PROJECTILE_LENGTH, round(crop.height * scale))
    left, top = (FRAME_SIZE - size[0]) // 2, (FRAME_SIZE - size[1]) // 2
    staged[key] = (place_crop(crop, size, left, top), 1)
    metrics[key] = dict(path=key.as_posix(), sourceSha256=frame["sourceSha256"],
        sourceSize=frame["sourceSize"], sourceBounds=list(frame["bounds"]), scale=round(scale, 8),
        translation=[left, top], transformPolicy=f"proportional {PROJECTILE_LENGTH}px nail length; centered pivot; tip faces right")
    # Skin, cap, vest and yellow tools use one learned palette. Include the
    # steel nail so its neutral metal tones are not forced into brown clothing.
    palette = learn_palette([staged[key] for key in staged if key.parts[0] in ("Default", "Projectile")], args.outline)
    frames = {}
    for key, (canvas, gain) in staged.items():
        result, color_metrics = finish(canvas, gain, palette, args.outline)
        metrics[key].update(color_metrics)
        metrics[key].update(validate(result, canvas, palette, args.outline))
        frames[key] = result
    # Validate the complete batch before writing a single generated frame.
    output.mkdir(parents=True, exist_ok=True)
    review.mkdir(parents=True, exist_ok=True)
    for key, image in frames.items():
        path = output / key
        path.parent.mkdir(parents=True, exist_ok=True)
        image.save(path)
        write_meta(path, projectile=key.parts[0] == "Projectile")
        metrics[key]["outputSha256"] = digest(path)
    for folder in [output] + sorted(p for p in output.rglob("*") if p.is_dir()):
        write_meta(folder, folder=True)
    review_images(frames, sources, review)
    nail = Image.new("RGB", (512, 276), (63, 66, 73))
    draw = ImageDraw.Draw(nail)
    draw.text((6, 4), "Nail: source / unified (nearest-neighbour 2x)", fill="white")
    nail_key = Path("Projectile/Projectile.png")
    for i, image in enumerate([sources[nail_key]["original"], frames[nail_key]]):
        image = image.copy()
        image.thumbnail((256, 256), Image.Resampling.NEAREST)
        if image.width <= 128:
            image = image.resize((image.width * 2, image.height * 2), Image.Resampling.NEAREST)
        nail.paste(image, (i * 256 + (256 - image.width) // 2, 20 + (256 - image.height) // 2), image)
    nail.save(review / "ProjectileComparison.png")
    report = dict(frameCount=len(frames), actionFrameCounts={kind: sum(k.parts[0] == kind for k in frames)
        for kind in ("Default", "Walk", "Attack", "Death", "Projectile")},
        frameSize=[FRAME_SIZE, FRAME_SIZE], referenceBodyHeight=args.body_height, baselineY=BASELINE,
        outlinePixels=args.outline, outlineColor=list(STROKE),
        outlineMetric="exact inward 8-neighbour pixel rings; resampled silhouette preserved",
        resampling="coverage-filtered proportional scale; binary alpha; nearest-neighbour review zoom",
        alphaThreshold=ALPHA_THRESHOLD, palette=[list(STROKE)] + palette.tolist(),
        paletteMethod="shared Default and steel-projectile median-cut; CIELAB nearest color; no dithering",
        exposureGainLimit=EXPOSURE_LIMIT, perFrameResidualLimit=RESIDUAL_GAIN_LIMIT,
        sourceDirectory=str(source), outputDirectory=str(output), readmeSha256=readme_hash,
        sourceFilesUnchanged=True, unifier="Tools/NailGunnerUnifier.py",
        importSettings=dict(maxTextureSize=128, pixelsPerUnit=128, filter="Point", compression="None", mipmaps=False),
        frames=[metrics[key] for key in sorted(metrics)])
    (review / "Manifest.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    assert digest(readme) == readme_hash, "README changed"
    assert all(digest(path) == previous for path, previous in original_hashes.items()), "Source changed"
    assert len(list(output.rglob("*.png"))) == len(expected), "Unexpected result frames"
    print(f"PASS: {len(frames)} RGBA128 frames; {args.outline}px contours; one palette; originals unchanged.")
    print("Output:", output)
    print("Review:", review)


if __name__ == "__main__":
    main()
