"""Normalize PourGuy's current directional source frames without changing originals.

Requires Pillow, NumPy and SciPy, as does trowel_maniac_unifier.py.
Run: python Tools/pour_guy_unifier.py

Reads only SourceSpriteFrames/Default; writes those same five filenames to
SpriteFrames/Default. Existing runtime sprite sheets are not inputs or overwritten.
The review directory contains the original/finished comparison and pixel metrics.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import uuid

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.cluster.vq import kmeans
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "Assets/1Stage/PourGuy/SourceSpriteFrames/Default"
OUTPUT = SOURCE.parent.parent / "SpriteFrames/Default"
REVIEW = ROOT / "Tools/outputs/pour-guy-unified-v1"
FRAME_SIZE = 128
BODY_HEIGHT = 111
BASELINE_Y = 120
OUTLINE_PIXELS = 2
ALPHA_THRESHOLD = 160
GAIN_LIMIT = .06
PALETTE_SIZE = 96
STROKE = (33, 27, 26)
MARGIN = 3
DIRECTIONS = ("South", "SouthEast", "East", "NorthEast", "North")
REFERENCE = Path("South.png")
NEIGHBOURS = np.ones((3, 3), dtype=bool)


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def clean_source(path: Path, threshold: int) -> tuple[Image.Image, tuple[int, ...]]:
    with Image.open(path) as image:
        data = np.array(image.convert("RGBA"))
    mask = data[:, :, 3] >= threshold
    labels, count = ndimage.label(mask, NEIGHBOURS)
    if not count:
        raise ValueError(f"No opaque character in {path}")
    sizes = np.bincount(labels.ravel())
    keep = sizes >= 12
    keep[0] = False
    mask = keep[labels]
    y, x = np.where(mask)
    if len(x) < 100:
        raise ValueError(f"Too little character artwork in {path}")
    bounds = (int(x.min()), int(y.min()), int(x.max() + 1), int(y.max() + 1))
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    return Image.fromarray(data).crop(bounds), bounds


def helmet_region(image: Image.Image) -> np.ndarray:
    data = np.asarray(image)
    mask = data[:, :, 3] > 0
    top, bottom = np.where(mask)[0][[0, -1]]
    r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
    y = np.indices(mask.shape)[0]
    # Restricted to the dome: never label skin, the bucket or the vest by hue.
    return mask & (y < top + (bottom - top) * .25) & (r > 130) & (g > r * .55) & (b < g * .55)


def place(image: Image.Image, height: int) -> tuple[Image.Image, dict]:
    scale = height / image.height
    width = max(1, round(image.width * scale))
    if width > FRAME_SIZE - MARGIN * 2:
        raise ValueError("Character is too wide for the requested body height; lower --body-height")
    resized = image.resize((width, height), Image.Resampling.NEAREST)
    helmet_x = np.where(helmet_region(resized))[1]
    if len(helmet_x) < 20:
        raise ValueError("Cannot find a stable helmet anchor in the Default pose")
    anchor = float(np.median(helmet_x))
    left = round((FRAME_SIZE - 1) * .5 - anchor)
    left = min(max(MARGIN, left), FRAME_SIZE - MARGIN - width)
    top = BASELINE_Y + 1 - height
    if top < MARGIN:
        raise ValueError("Body height would clip the canvas")
    canvas = Image.new("RGBA", (FRAME_SIZE, FRAME_SIZE))
    canvas.paste(resized, (left, top))
    return canvas, dict(scale=scale, placement=[left, top], headAnchorX=round(left + anchor, 3))


def linear_rgb(rgb: np.ndarray) -> np.ndarray:
    values = np.asarray(rgb, dtype=float) / 255
    return np.where(values <= .04045, values / 12.92, ((values + .055) / 1.055) ** 2.4)


def encoded_rgb(linear: np.ndarray) -> np.ndarray:
    linear = np.maximum(linear, 0)
    return np.clip(np.where(linear <= .0031308, linear * 12.92,
                            1.055 * linear ** (1 / 2.4) - .055) * 255, 0, 255)


def lab(rgb: np.ndarray) -> np.ndarray:
    xyz = linear_rgb(rgb) @ np.array([[.4124564,.3575761,.1804375],
                                     [.2126729,.7151522,.0721750],
                                     [.0193339,.1191920,.9503041]]).T
    xyz /= np.array([.95047, 1, 1.08883])
    f = np.where(xyz > (6 / 29) ** 3, np.cbrt(xyz), xyz / (3 * (6 / 29) ** 2) + 4 / 29)
    return np.stack((116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])), axis=-1)


def helmet_luminance(image: Image.Image) -> float:
    pixels = np.asarray(image)[:, :, :3][helmet_region(image)]
    return float(np.median(linear_rgb(pixels) @ np.array([.2126729,.7151522,.0721750])))


def match_light(canvas: Image.Image, reference_luminance: float, limit: float) -> tuple[np.ndarray, dict]:
    # A small, physically linear exposure adjustment preserves every hue and
    # every material boundary. Do not recolor skin based on an HSV threshold.
    gain = float(np.clip(reference_luminance / max(.001, helmet_luminance(canvas)), 1 - limit, 1 + limit))
    corrected = encoded_rgb(linear_rgb(np.asarray(canvas)[:, :, :3]) * gain)
    return corrected, dict(exposureGain=round(gain, 6))


def shared_palette(images: list[np.ndarray], masks: list[np.ndarray], outline: int) -> np.ndarray:
    pixels = np.concatenate([rgb[ndimage.binary_erosion(mask, NEIGHBOURS, iterations=outline)]
                             for rgb, mask in zip(images, masks)])
    # Learn the palette only from these five Default images. Start from a
    # deterministic median-cut palette, then refine in perceptual CIELAB space.
    strip = Image.fromarray(np.rint(pixels)[None].astype(np.uint8))
    seed = strip.quantize(colors=PALETTE_SIZE, method=Image.Quantize.MEDIANCUT,
                          dither=Image.Dither.NONE)
    centers = np.asarray(seed.getpalette(), dtype=float).reshape(-1, 3)[:PALETTE_SIZE]
    values = lab(pixels)
    refined, _ = kmeans(values, lab(centers), iter=1, thresh=.002)
    _, labels = cKDTree(refined).query(values)
    colors = [np.rint(pixels[labels == i].mean(axis=0)).astype(np.uint8)
              for i in range(len(refined)) if np.any(labels == i)]
    colors = sorted({tuple(int(v) for v in c) for c in colors} - {STROKE})
    return np.asarray(colors, dtype=np.uint8)


def finish(canvas: Image.Image, corrected: np.ndarray, palette: np.ndarray, outline: int) -> tuple[Image.Image, dict]:
    data = np.array(canvas)
    mask = data[:, :, 3] > 0
    interior = ndimage.binary_erosion(mask, NEIGHBOURS, iterations=outline)
    ring = mask & ~interior
    values = corrected[interior]
    distance, indices = cKDTree(lab(palette)).query(lab(values))
    data[interior, :3] = palette[indices]
    data[ring, :3] = STROKE
    data[:, :, 3] = mask * 255
    data[~mask] = 0
    return Image.fromarray(data), dict(meanPaletteDeltaE=round(float(distance.mean()), 4),
                                      p95PaletteDeltaE=round(float(np.quantile(distance, .95)), 4))


def validate(image: Image.Image, height: int, outline: int, palette_colors: np.ndarray) -> dict:
    data = np.asarray(image)
    if image.mode != "RGBA" or image.size != (FRAME_SIZE, FRAME_SIZE):
        raise ValueError("Every result must be RGBA128")
    alpha = data[:, :, 3]
    if set(np.unique(alpha)) != {0, 255}:
        raise ValueError("Semi-transparent edges remain")
    mask = alpha == 255
    interior = ndimage.binary_erosion(mask, NEIGHBOURS, iterations=outline)
    ring = mask & ~interior
    is_outline = np.all(data[:, :, :3] == STROKE, axis=-1)
    if not np.array_equal(is_outline & mask, ring):
        raise ValueError("Outline must be exactly the configured inward 8-neighbour rings")
    palette = {tuple(c) for c in palette_colors} | {STROKE}
    if not {tuple(c) for c in data[mask, :3]}.issubset(palette):
        raise ValueError("Unexpected palette colors")
    if np.any(data[~mask]):
        raise ValueError("Transparent pixels must have zero RGB")
    bounds = image.getbbox()
    if bounds[3] != BASELINE_Y + 1 or bounds[3] - bounds[1] != height:
        raise ValueError("Body height or baseline differs")
    if min(bounds[:2]) < MARGIN or bounds[2] > FRAME_SIZE - MARGIN:
        raise ValueError("Artwork touches the frame edge")
    return dict(bounds=list(bounds), baselineY=BASELINE_Y, bodyHeight=height,
                outlinePixels=outline, outlinePixelCount=int(ring.sum()), opaquePixels=int(mask.sum()),
                paletteColors=len({tuple(c) for c in data[mask, :3]}))


def metadata(path: Path, folder: bool = False) -> None:
    """Preserve existing GUIDs; new files match the TrowelManiac import convention."""
    target = Path(str(path) + ".meta")
    if target.exists():
        return
    try:
        identity = path.resolve().relative_to(ROOT).as_posix()
    except ValueError:
        identity = path.resolve().as_posix()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/pour-guy-unified-v1/" + identity).hex
    header = f"fileFormatVersion: 2\nguid: {guid}\n"
    if folder:
        text = "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n"
    else:
        text = """TextureImporter:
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
    target.write_text(header + text, encoding="utf-8")


def review_images(before: dict, after: dict, review: Path) -> None:
    # 2x nearest-neighbour display exposes individual outline pixels.
    cell = 256
    comparison = Image.new("RGB", (cell * len(DIRECTIONS), cell * 2 + 72), (63, 66, 73))
    draw = ImageDraw.Draw(comparison)
    draw.text((8, 6), "SOURCE | five existing Default frames", fill="white")
    draw.text((8, cell + 40), "UNIFIED | 128x128 | baseline 120 | shared Default palette", fill="white")
    for column, direction in enumerate(DIRECTIONS):
        key = Path(f"{direction}.png")
        if key not in after:
            continue
        for image, top in [(before[key], 24), (after[key], cell + 56)]:
            image = image.resize((cell, cell), Image.Resampling.NEAREST)
            comparison.paste(image, (column * cell, top), image)
        draw.text((column * cell + 8, cell + 25), direction, fill="white")
    comparison.save(review / "comparison.png")
    atlas = Image.new("RGBA", (FRAME_SIZE * len(DIRECTIONS), FRAME_SIZE))
    for i, direction in enumerate(DIRECTIONS):
        key = Path(f"{direction}.png")
        if key in after:
            atlas.paste(after[key], (i * FRAME_SIZE, 0))
    atlas.save(review / "unified-atlas.png")
    # Readable turntable, with nearest-neighbour scaling and an opaque review background.
    pages = []
    for direction in DIRECTIONS:
        key = Path(f"{direction}.png")
        if key in after:
            page = Image.new("RGB", (384, 384), (63, 66, 73))
            sprite = after[key].resize(page.size, Image.Resampling.NEAREST)
            page.paste(sprite, (0, 0), sprite)
            pages.append(page)
    if pages:
        pages[0].save(review / "rotation-preview.gif", save_all=True, append_images=pages[1:],
                      duration=220, loop=0, disposal=2)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--body-height", type=int, default=BODY_HEIGHT)
    parser.add_argument("--outline", type=int, choices=(1, 2, 3), default=OUTLINE_PIXELS)
    parser.add_argument("--alpha-threshold", type=int, choices=range(1, 256), default=ALPHA_THRESHOLD, metavar="1..255")
    parser.add_argument("--gain-limit", type=float, default=GAIN_LIMIT)
    args = parser.parse_args()
    if not 16 <= args.body_height <= BASELINE_Y + 1 - MARGIN or not 0 <= args.gain_limit <= .3:
        parser.error("Invalid body height or gain limit (allowed 0..0.3)")
    source, output, review = args.source.resolve(), args.output.resolve(), args.review.resolve()
    if source == output or source in output.parents or output in source.parents:
        parser.error("Source and output must be separate directories")
    # Never recurse into other actions or synthesize additional directions.
    paths = [source / f"{direction}.png" for direction in DIRECTIONS]
    if not paths or not (source / REFERENCE).is_file():
        parser.error(f"Missing source PNGs or reference: {source / REFERENCE}")
    if any(not path.is_file() for path in paths):
        parser.error("The five existing Default directions are required")
    source_hashes = {path: digest(path) for path in paths}
    frames, originals, records = {}, {}, []
    canvases, corrected_images, masks = [], [], []
    reference, _ = clean_source(source / REFERENCE, args.alpha_threshold)
    reference_canvas, _ = place(reference, args.body_height)
    reference_luminance = helmet_luminance(reference_canvas)
    # Finish and validate everything before writing any generated frame.
    for path in paths:
        image, bounds = clean_source(path, args.alpha_threshold)
        canvas, placement = place(image, args.body_height)
        corrected, light_metrics = match_light(canvas, reference_luminance, args.gain_limit)
        relative = path.relative_to(source)
        canvases.append(canvas)
        corrected_images.append(corrected)
        masks.append(np.asarray(canvas)[:, :, 3] > 0)
        with Image.open(path) as original:
            originals[relative] = original.convert("RGBA")
        records.append(dict(path=relative.as_posix(), sourcePath=relative.as_posix(), sourceBounds=list(bounds),
                            sourceSha256=source_hashes[path], **placement, **light_metrics))
    palette = shared_palette(corrected_images, masks, args.outline)
    for record, canvas, corrected in zip(records, canvases, corrected_images):
        result, color_metrics = finish(canvas, corrected, palette, args.outline)
        frames[Path(record["path"])] = result
        record.update(color_metrics)
        record.update(validate(result, args.body_height, args.outline, palette))
    output.mkdir(parents=True, exist_ok=True)
    review.mkdir(parents=True, exist_ok=True)
    folders = {output}
    for relative, image in frames.items():
        target = output / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        image.save(target)
        metadata(target)
        parent = target.parent
        while parent != output:
            folders.add(parent)
            parent = parent.parent
        # Validate the encoded PNG, not just the in-memory intermediate.
        with Image.open(target) as encoded:
            validate(encoded, args.body_height, args.outline, palette)
    for folder in sorted(folders):
        metadata(folder, folder=True)
    for record in records:
        record["outputSha256"] = digest(output / record["path"])
    review_images(originals, frames, review)
    report = dict(frameCount=len(records), originalFrameCount=len(paths), frameSize=[FRAME_SIZE, FRAME_SIZE],
                  bodyHeight=args.body_height, baselineY=BASELINE_Y, outlinePixels=args.outline,
                  outlineColor=list(STROKE), outlineMetric="inward 8-neighbour pixel rings; exclusive outline color",
                  alphaThreshold=args.alpha_threshold, palette=[list(STROKE)] + palette.tolist(),
                  paletteMethod="median-cut seeds, CIELAB refinement; only the five Default sources",
                  referenceHelmetLuminance=reference_luminance,
                  sourceDirectory=str(source), outputDirectory=str(output),
                  unifier="Tools/pour_guy_unifier.py", frames=records)
    (review / "manifest.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    if any(digest(path) != previous for path, previous in source_hashes.items()):
        raise RuntimeError("An original source was modified during the run")
    print(f"PASS: {len(paths)} originals -> {len(frames)} RGBA128 frames; {args.body_height}px body height; "
          f"baseline {BASELINE_Y}; exact {args.outline}px contour; shared palette; originals unchanged.")
    print("Output:", output)
    print("Review:", review / "comparison.png")


if __name__ == "__main__":
    main()
