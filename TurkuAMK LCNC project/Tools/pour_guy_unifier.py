"""Normalize PourGuy's current directional source frames without changing originals.

Requires Pillow, NumPy and SciPy, as does trowel_maniac_unifier.py.
Run: python Tools/pour_guy_unifier.py

Reads the local frames listed by PourGuy/README.md: Default, Walk, Attack, Death,
and Splash. Writes matching filenames under SpriteFrames. Default supplies the
shared palette, directional chest proportions and canonical leg thickness.
Default stays unchanged; walking/throwing legs use its trouser silhouette.
Walk poses share one stature;
throws retain their crouches and falls retain one transform for the whole action.
Splash retains its separate droplets and center.
The review directory contains the original/finished comparison and pixel metrics.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import re
import uuid

import numpy as np
from PIL import Image, ImageDraw, ImageOps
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
SEQUENCE_GAIN_LIMIT = .3
BODY_WIDTH_LIMIT = .18
WIDTH_RESIDUAL_LIMIT = .025
WALK_BOB_PIXELS = 1
LEG_SCALE_MIN = .65
LEG_SCALE_MAX = 2.0
LEG_PROFILE_BANDS = (.74, .90)
PALETTE_SIZE = 96
STROKE = (33, 27, 26)
MARGIN = 3
DIRECTIONS = ("South", "SouthEast", "East", "NorthEast", "North")
WALK_STATES = {
    "South": ("First", "Second", "Third", "Fourth", "Fifth"),
    "SouthEast": ("RightFirst", "RightSecond", "RightThird", "LeftFirst", "LeftSecond", "LeftThird"),
    "East": ("RightFirst", "RightSecond", "LeftFirst", "LeftSecond"),
    "NorthEast": ("RightFirst", "RightSecond", "RightThird", "LeftFirst", "LeftSecond", "LeftThird"),
    "North": ("First", "Second", "Third", "Fourth", "Fifth"),
}
ORDINALS = ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth")
REFERENCE = Path("South.png")
NEIGHBOURS = np.ones((3, 3), dtype=bool)


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def clean_source(path: Path, threshold: int, minimum_component_pixels: int = 12) -> tuple[Image.Image, tuple[int, ...]]:
    with Image.open(path) as image:
        data = np.array(image.convert("RGBA"))
    mask = data[:, :, 3] >= threshold
    labels, count = ndimage.label(mask, NEIGHBOURS)
    if not count:
        raise ValueError(f"No opaque character in {path}")
    sizes = np.bincount(labels.ravel())
    keep = sizes >= minimum_component_pixels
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


def validate(image: Image.Image, height: int, outline: int, palette_colors: np.ndarray,
             standing: bool = True, pose_type: str | None = None) -> dict:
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
    if standing and (bounds[3] != BASELINE_Y + 1 or bounds[3] - bounds[1] != height):
        raise ValueError("Body height or baseline differs")
    if min(bounds[:2]) < MARGIN or max(bounds[2:]) > FRAME_SIZE - MARGIN:
        raise ValueError("Artwork touches the frame edge")
    kind = pose_type or ("Default" if standing else "Walk")
    if kind == "Walk" and (bounds[3] - bounds[1] != height or abs(bounds[3] - BASELINE_Y - 1) > WALK_BOB_PIXELS):
        raise ValueError("Walk stature or controlled ground bob differs")
    return dict(bounds=list(bounds), baselineY=None if kind == "Splash" else BASELINE_Y,
                bodyHeight=None if kind == "Splash" else bounds[3] - bounds[1], contentHeight=bounds[3] - bounds[1],
                referenceBodyHeight=None if kind == "Splash" else height, poseType=kind,
                outlinePixels=outline, outlinePixelCount=int(ring.sum()), opaquePixels=int(mask.sum()),
                paletteColors=len({tuple(c) for c in data[mask, :3]}))


def torso_width(image: Image.Image) -> float:
    """Median chest span; exclude the helmet, boots and grey moving bucket."""
    data = np.asarray(image)
    r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
    y = np.indices(data.shape[:2])[0]
    mask = ((data[:, :, 3] > 0) & (y >= image.height * .30) & (y < image.height * .60)
            & (r > 100) & (r > g * 1.05) & (g > b * 1.6) & (g > r * .45))
    widths = []
    for row in mask:
        x = np.flatnonzero(row)
        if len(x) > 4:
            widths.append(x[-1] - x[0] + 1)
    if not widths:
        raise ValueError("Cannot measure the upright chest")
    return float(np.median(widths))


def spans(row: np.ndarray) -> list[tuple[int, int]]:
    edges = np.diff(np.r_[False, row, False].astype(int))
    return list(zip(np.flatnonzero(edges == 1), np.flatnonzero(edges == -1)))


def leg_contours(canvas: Image.Image) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    data = np.asarray(canvas)
    r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
    yy = np.indices(data.shape[:2])[0]
    alpha = data[:, :, 3] > 0
    top, bottom = np.where(alpha)[0][[0, -1]]
    fraction = (yy[:, 0] - top) / max(1, bottom - top)
    orange = alpha & (r > 100) & (r > g * 1.6) & (g > b * 2) & (b < 85)
    metal = alpha & (yy > top + (bottom - top) * .4) & (r + g + b > 200) & (b > g * .7) & (r < g * 1.4)
    protected = ndimage.binary_dilation(metal, NEIGHBOURS, iterations=2)
    candidates = []
    for y in range(canvas.height):
        if not LEG_PROFILE_BANDS[0] <= fraction[y] <= LEG_PROFILE_BANDS[-1]:
            continue
        runs = [(first, last) for first, last in spans(alpha[y] & ~protected[y])
                if 7 <= last - first <= 35 and np.count_nonzero(orange[y, first:last]) >= 3]
        if len(runs) in (1, 2):
            candidates.append((y, runs))
    # Do not confuse one occluded leg with the joined width of two thighs.
    # Keep the same number of visible contours while measuring a pose.
    two = sum(len(runs) == 2 for _, runs in candidates)
    count = 2 if two >= 4 else 1
    centres = np.full((canvas.height, count), np.nan)
    widths = np.full_like(centres, np.nan)
    for y, runs in candidates:
        if len(runs) != count:
            continue
        for track, (first, last) in enumerate(runs):
            centres[y, track] = (first + last - 1) * .5
            widths[y, track] = last - first
    return centres, widths, protected, fraction


def leg_measurements(canvas: Image.Image) -> dict:
    centres, widths, _, _ = leg_contours(canvas)
    values = []
    for track in range(centres.shape[1]):
        known = np.flatnonzero(np.isfinite(centres[:, track]))
        if len(known) < 3:
            continue
        centreline = ndimage.gaussian_filter1d(np.interp(np.arange(canvas.height), known, centres[known, track]), 2)
        slope = np.gradient(centreline)
        values.extend((widths[known, track] / np.sqrt(1 + slope[known] ** 2)).tolist())
    return dict(thickness=float(np.median(values)) if values else None, visibleLegs=centres.shape[1])


def fit_leg_thickness(canvas: Image.Image, reference: dict) -> tuple[Image.Image, dict]:
    centres, widths, protected, fraction = leg_contours(canvas)
    original = np.asarray(canvas)
    yy, xx = np.indices(original.shape[:2])
    source_x = xx.astype(float)
    fields, corrections = [], []
    for track in range(centres.shape[1]):
        known = np.flatnonzero(np.isfinite(centres[:, track]))
        if len(known) < 3:
            fields.append(None)
            continue
        centreline = ndimage.gaussian_filter1d(np.interp(np.arange(canvas.height), known, centres[known, track]), 2)
        slope = np.gradient(centreline)
        perpendicular = widths[known, track] / np.sqrt(1 + slope[known] ** 2)
        # One scale per visible leg: do not chase texture shadows or individual
        # scanline widths. Its centreline and the stride remain in place.
        factor = float(np.clip(reference["thickness"] / np.median(perpendicular), LEG_SCALE_MIN, LEG_SCALE_MAX))
        confidence = ndimage.gaussian_filter1d(np.isfinite(centres[:, track]).astype(float), 2)
        confidence /= max(.001, float(confidence.max()))
        ramp = np.clip((fraction - .68) / .08, 0, 1) * np.clip((.94 - fraction) / .08, 0, 1)
        ramp = ramp * ramp * (3 - 2 * ramp)
        ratio = 1 + (factor - 1) * confidence * ramp
        fields.append((centreline, ratio))
        corrections.append(factor)
    if len(fields) == 1 and fields[0] is not None:
        centreline, ratio = fields[0]
        source_x = centreline[:, None] + (xx - centreline[:, None]) / ratio[:, None]
    elif len(fields) == 2 and all(field is not None for field in fields):
        middle = (fields[0][0] + fields[1][0]) * .5
        for track, (centreline, ratio) in enumerate(fields):
            side = xx <= middle[:, None] if track == 0 else xx > middle[:, None]
            mapped = centreline[:, None] + (xx - centreline[:, None]) / ratio[:, None]
            source_x[side] = mapped[side]
    source_x = np.clip(np.rint(source_x).astype(int), 0, canvas.width - 1)
    data = original[yy, source_x].copy()
    preserve = protected | protected[yy, source_x]
    data[preserve] = original[preserve]
    result = Image.fromarray(data)
    before = leg_measurements(canvas)["thickness"]
    after = leg_measurements(result)["thickness"]
    bounds = result.getbbox()
    clipped = min(bounds[:2]) < MARGIN or max(bounds[2:]) > FRAME_SIZE - MARGIN
    if clipped or (before and (after is None or abs(after - reference["thickness"]) > abs(before - reference["thickness"]))):
        result = canvas
        corrections = []
    return result, dict(referenceLegThickness=round(reference["thickness"], 3),
                        individualLegScales=[round(value, 4) for value in corrections])


def body_width_corrections(poses: list, default_record: dict, kind: str, limit: float) -> list[float]:
    # Calibrate a whole action first: an exposed shoulder or outstretched arm
    # must not make the actor expand/contract every animation frame.
    calibration = poses[:2] if kind == "Death" else poses
    widths = [torso_width(image) for _, image, _ in calibration]
    median = float(np.median(widths))
    common = float(np.clip(default_record["sourceTorsoWidth"] / median, 1, 1 + limit))
    if kind == "Death":
        return [common] * len(poses)
    return [float(np.clip(common * np.clip(median / width, 1 - WIDTH_RESIDUAL_LIMIT,
                                           1 + WIDTH_RESIDUAL_LIMIT), 1, 1 + limit))
            for width in widths]


def width_profile(top: float, height: float, falling: bool) -> np.ndarray:
    yy = np.indices((FRAME_SIZE, FRAME_SIZE))[0]
    # Upright heads keep their original proportions. Ease the width change
    # through the shoulders rather than making a seam at the neck.
    blend = np.clip((yy - top - height * .23) / (height * .19), 0, 1)
    blend = blend * blend * (3 - 2 * blend)
    if falling:
        # One affine width for the entire fall; never stretch a corpse upright
        # or recompute its width from changing lying-down bounds.
        blend[:] = 1
    return blend


def width_capacity(canvas: Image.Image, anchor_x: float, top: float, height: float, falling: bool) -> float:
    data = np.asarray(canvas)
    xx = np.indices(data.shape[:2])[1]
    movement = (xx - anchor_x) * width_profile(top, height, falling)
    opaque = data[:, :, 3] > 0
    right = opaque & (movement > 0)
    left = opaque & (movement < 0)
    capacities = [float("inf")]
    if np.any(right):
        capacities.append(1 + float(np.min((FRAME_SIZE - MARGIN - 1 - xx[right]) / movement[right])))
    if np.any(left):
        capacities.append(1 + float(np.min((MARGIN - xx[left]) / movement[left])))
    return max(1, min(capacities))


def widen_body(canvas: Image.Image, factor: float, anchor_x: float, top: float, height: float,
               falling: bool) -> Image.Image:
    if factor <= 1.0001:
        return canvas
    data = np.asarray(canvas)
    yy, xx = np.indices(data.shape[:2])
    blend = width_profile(top, height, falling)
    scale = 1 + (factor - 1) * blend
    source_x = np.rint(anchor_x + (xx - anchor_x) / scale).astype(int)
    valid = (source_x >= 0) & (source_x < FRAME_SIZE)
    warped = data[yy, np.clip(source_x, 0, FRAME_SIZE - 1)].copy()
    warped[~valid] = 0
    return Image.fromarray(warped)


def place_sequence(image: Image.Image, bounds: tuple[int, ...], default_record: dict,
                   width_factor: float = 1, kind: str = "Walk", bob: int = 0,
                   death_scale: float | None = None, death_baseline: float | None = None) -> tuple[Image.Image, dict]:
    scale = default_record["scale"] if death_scale is None else death_scale
    scale_x = scale
    default_bounds = default_record["sourceBounds"]
    origin = [default_record["placement"][i] - round(default_bounds[i] * scale) for i in range(2)]
    left, top = [origin[i] + round(bounds[i] * scale) for i in range(2)]
    size = (max(1, round(image.width * scale)), max(1, round(image.height * scale)))
    if kind == "Walk":
        # Every walk pose is upright. Normalize its stature independently of
        # the stance/stride, then retain a small intentional one-pixel bob.
        scale = default_record["bodyHeight"] / image.height
        size = (max(1, round(image.width * default_record["scale"])), default_record["bodyHeight"])
        top = BASELINE_Y + 1 - size[1] + bob
    elif death_baseline is not None:
        origin[1] = BASELINE_Y + 1 - round(death_baseline * scale)
        top = origin[1] + round(bounds[1] * scale)
    else:
        # A throw can crouch, but its feet stay on the same ground plane.
        top = BASELINE_Y + 1 - size[1]
    if min(left, top) < MARGIN or left + size[0] > FRAME_SIZE - MARGIN or top + size[1] > FRAME_SIZE - MARGIN:
        raise ValueError("Action pose does not fit the Default transform; adjust the common body height")
    canvas = Image.new("RGBA", (FRAME_SIZE, FRAME_SIZE))
    canvas.paste(image.resize(size, Image.Resampling.NEAREST), (left, top))
    width_factor = min(width_factor, width_capacity(canvas, default_record["headAnchorX"], top, size[1], kind == "Death"))
    canvas = widen_body(canvas, width_factor, default_record["headAnchorX"], top, size[1], kind == "Death")
    leg_metrics = {}
    if kind != "Death":
        canvas, leg_metrics = fit_leg_thickness(canvas, default_record["legReference"])
    return canvas, dict(scale=scale, scaleX=scale_x, scaleY=scale,
                        bodyWidthCorrection=round(width_factor, 6), sequenceOrigin=origin, placement=[left, top], **leg_metrics)


def process_walk(source: Path, default_records: list[dict], palette: np.ndarray,
                 reference_luminance: float, args) -> tuple[dict, dict, list, dict]:
    frames, originals, records, source_hashes = {}, {}, [], {}
    if not source.is_dir():
        return frames, originals, records, source_hashes
    expected = {Path(direction) / f"{state}.png" for direction, states in WALK_STATES.items() for state in states}
    actual = {p.relative_to(source) for p in source.rglob("*.png")}
    if actual != expected:
        raise ValueError(f"Unexpected Walk layout. Missing: {sorted(map(str, expected - actual))}; "
                         f"extra: {sorted(map(str, actual - expected))}")
    for direction, states in WALK_STATES.items():
        default_record = next(r for r in default_records if r["path"] == f"{direction}.png")
        source_poses = []
        for state in states:
            relative = Path(direction) / f"{state}.png"
            path = source / relative
            source_hashes[path] = digest(path)
            image, bounds = clean_source(path, args.alpha_threshold)
            source_poses.append((relative, image, bounds))
            with Image.open(path) as original:
                originals[relative] = original.convert("RGBA")
        corrections = body_width_corrections(source_poses, default_record, "Walk", args.body_width_limit)
        middle_top = float(np.median([bounds[1] for _, _, bounds in source_poses]))
        poses = []
        for (relative, image, bounds), correction in zip(source_poses, corrections):
            bob = round(float(np.clip((bounds[1] - middle_top) * default_record["scale"], -WALK_BOB_PIXELS, WALK_BOB_PIXELS)))
            canvas, placement = place_sequence(image, bounds, default_record, correction, "Walk", bob)
            poses.append((relative, canvas, bounds, placement))
        luminances = [helmet_luminance(canvas) for _, canvas, _, _ in poses]
        sequence_gain = float(np.clip(reference_luminance / max(.001, float(np.median(luminances))),
                                      1 - SEQUENCE_GAIN_LIMIT, 1 + SEQUENCE_GAIN_LIMIT))
        for (relative, canvas, bounds, placement), luminance in zip(poses, luminances):
            residual = float(np.clip(reference_luminance / max(.001, luminance * sequence_gain),
                                     1 - args.gain_limit, 1 + args.gain_limit))
            gain = sequence_gain * residual
            corrected = encoded_rgb(linear_rgb(np.asarray(canvas)[:, :, :3]) * gain)
            result, color_metrics = finish(canvas, corrected, palette, args.outline)
            frames[relative] = result
            records.append(dict(path=relative.as_posix(), sourcePath=relative.as_posix(),
                                sourceSha256=source_hashes[source / relative], sourceBounds=list(bounds),
                                sequenceGain=round(sequence_gain, 6), exposureGain=round(gain, 6),
                                **placement, **color_metrics,
                                **validate(result, args.body_height, args.outline, palette, standing=False)))
    return frames, originals, records, source_hashes


def process_character_action(kind: str, source: Path, default_records: list[dict], palette: np.ndarray,
                             reference_luminance: float, args) -> tuple[dict, dict, list, dict]:
    frames, originals, records, hashes = {}, {}, [], {}
    if not source.is_dir():
        return frames, originals, records, hashes
    consumed = set()
    for direction in DIRECTIONS:
        paths = [source / direction / f"{state}.png" for state in ORDINALS
                 if (source / direction / f"{state}.png").is_file()]
        if not paths:
            continue
        default = next(r for r in default_records if r["path"] == f"{direction}.png")
        source_poses = []
        for path in paths:
            consumed.add(path)
            hashes[path] = digest(path)
            image, bounds = clean_source(path, args.alpha_threshold)
            key = path.relative_to(source)
            with Image.open(path) as original:
                originals[key] = original.convert("RGBA")
            source_poses.append((key, image, bounds))
        corrections = body_width_corrections(source_poses, default, kind, args.body_width_limit)
        death_scale = death_baseline = None
        if kind == "Death":
            death_scale = default["bodyHeight"] / float(np.median([im.height for _, im, _ in source_poses[:2]]))
            death_baseline = float(np.median([bounds[3] for _, _, bounds in source_poses[:2]]))
            # Choose a width which fits EVERY falling pose, not just the first.
            # Keep that same affine transform until the corpse fades out.
            capacities = []
            for _, image, bounds in source_poses:
                canvas, placement = place_sequence(image, bounds, default, 1, kind,
                                                   death_scale=death_scale, death_baseline=death_baseline)
                capacities.append(width_capacity(canvas, default["headAnchorX"], placement["placement"][1],
                                                 round(image.height * death_scale), True))
            corrections = [min(corrections[0], min(capacities))] * len(source_poses)
        poses = []
        for (key, image, bounds), correction in zip(source_poses, corrections):
            canvas, placement = place_sequence(image, bounds, default, correction, kind,
                                               death_scale=death_scale, death_baseline=death_baseline)
            poses.append((key, canvas, bounds, placement))
        # A fallen helmet changes orientation and may disappear. Calibrate only
        # from the opening upright poses, then hold the exposure through death.
        calibration = poses[:2] if kind == "Death" else poses
        luminances = [helmet_luminance(canvas) for _, canvas, _, _ in calibration]
        if not np.all(np.isfinite(luminances)) or min(luminances) <= 0:
            raise ValueError(f"Cannot calibrate {kind}/{direction} opening poses")
        sequence_gain = float(np.clip(reference_luminance / float(np.median(luminances)),
                                      1 - SEQUENCE_GAIN_LIMIT, 1 + SEQUENCE_GAIN_LIMIT))
        for key, canvas, bounds, placement in poses:
            gain = sequence_gain
            if kind != "Death":
                gain *= float(np.clip(reference_luminance / max(.001, helmet_luminance(canvas) * gain),
                                      1 - args.gain_limit, 1 + args.gain_limit))
            corrected = encoded_rgb(linear_rgb(np.asarray(canvas)[:, :, :3]) * gain)
            result, color_metrics = finish(canvas, corrected, palette, args.outline)
            frames[key] = result
            records.append(dict(path=key.as_posix(), sourcePath=key.as_posix(), sourceSha256=hashes[source / key],
                                sourceBounds=list(bounds), sequenceGain=round(sequence_gain, 6),
                                exposureGain=round(gain, 6), exposurePolicy="fixed for whole action" if kind == "Death" else "bounded helmet exposure",
                                **placement, **color_metrics,
                                **validate(result, args.body_height, args.outline, palette, standing=False, pose_type=kind)))
    unexpected = set(source.rglob("*.png")) - consumed
    if unexpected:
        raise ValueError(f"Unsupported {kind} frames: {sorted(str(p.relative_to(source)) for p in unexpected)}")
    return frames, originals, records, hashes


def process_splash(source: Path, palette: np.ndarray, args) -> tuple[dict, dict, list, dict]:
    frames, originals, records, hashes = {}, {}, [], {}
    if not source.is_dir():
        return frames, originals, records, hashes
    for state in ORDINALS:
        path = source / f"{state}.png"
        if not path.is_file():
            continue
        hashes[path] = digest(path)
        # Keep even tiny disconnected droplets. They are intentional VFX,
        # unlike isolated alpha noise on a standing character silhouette.
        image, bounds = clean_source(path, args.alpha_threshold, minimum_component_pixels=1)
        with Image.open(path) as original:
            original = original.convert("RGBA")
            if original.size != (FRAME_SIZE, FRAME_SIZE):
                raise ValueError(f"Splash uses a fixed 128px effect origin: {path}")
            originals[Path(path.name)] = original.copy()
        canvas = Image.new("RGBA", (FRAME_SIZE, FRAME_SIZE))
        canvas.paste(image, bounds[:2])
        result, color_metrics = finish(canvas, np.asarray(canvas)[:, :, :3], palette, args.outline)
        key = Path(path.name)
        frames[key] = result
        mask = np.asarray(result)[:, :, 3] > 0
        records.append(dict(path=key.as_posix(), sourcePath=key.as_posix(), sourceSha256=hashes[path],
                            sourceBounds=list(bounds), scale=1, sequenceOrigin=[0, 0], placement=list(bounds[:2]),
                            effectPivot=[.5, .5], connectedComponents=int(ndimage.label(mask, NEIGHBOURS)[1]),
                            exposureGain=1, exposurePolicy="fixed; preserve splash progression", **color_metrics,
                            **validate(result, args.body_height, args.outline, palette, standing=False, pose_type="Splash")))
    unexpected = set(source.rglob("*.png")) - set(hashes)
    if unexpected:
        raise ValueError(f"Unsupported Splash frames: {sorted(str(p.relative_to(source)) for p in unexpected)}")
    return frames, originals, records, hashes


def readme_sequences(path: Path) -> tuple[list[dict], set[Path]]:
    """Read local image ordering/mirroring as data; no document code is executed."""
    sequences, listed = [], set()
    current, heading = None, ""
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        if line.startswith("### "):
            heading = line[4:].strip()
            current = dict(name=heading, frames=[])
            sequences.append(current)
        elif line.startswith("#### "):
            current = dict(name=heading + " " + line[5:].strip(), frames=[])
            sequences.append(current)
        for tag in re.findall(r"<img\b([^>]+)>", line):
            attrs = dict(re.findall(r'([\w-]+)\s*=\s*"([^"]*)"', tag))
            src = attrs.get("src", "")
            prefix = next((prefix for prefix in ("./SourceSpriteFrames/", "./SpriteFrames/") if src.startswith(prefix)), None)
            if prefix is None:
                continue
            relative = Path(src[len(prefix):])
            if relative.is_absolute() or ".." in relative.parts:
                raise ValueError("README image must stay inside SourceSpriteFrames")
            listed.add(relative)
            if current is None:
                raise ValueError("README image has no sequence heading")
            style = attrs.get("style", "")
            angle = re.search(r"rotate\(\s*(-?[\d.]+)deg\s*\)", style)
            current["frames"].append(dict(path=relative.as_posix(), mirror="scaleX(-1)" in style,
                                          clockwiseDegrees=float(angle.group(1)) if angle else 0))
    return [s for s in sequences if s["frames"]], listed


def write_frames(frames: dict, output: Path, palette: np.ndarray, args, standing: bool, pose_type: str | None = None) -> None:
    folders = {output}
    for relative, image in frames.items():
        target = output / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        image.save(target)
        metadata(target, centered=pose_type == "Splash")
        parent = target.parent
        while parent != output:
            folders.add(parent)
            parent = parent.parent
        with Image.open(target) as encoded:
            validate(encoded, args.body_height, args.outline, palette, standing=standing, pose_type=pose_type)
    for folder in sorted(folders):
        metadata(folder, folder=True)


def metadata(path: Path, folder: bool = False, centered: bool = False) -> None:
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
    if centered and not folder:
        text = text.replace("alignment: 9", "alignment: 0").replace("spritePivot: {x: 0.5, y: 0.0625}", "spritePivot: {x: 0.5, y: 0.5}")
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


def review_walk(defaults_before: dict, defaults_after: dict, before: dict, after: dict, review: Path) -> None:
    if not after:
        return
    columns, cell, row_height = 7, FRAME_SIZE, FRAME_SIZE + 30
    sheet = Image.new("RGB", (columns * cell * 2, len(DIRECTIONS) * row_height + 24), (63, 66, 73))
    draw = ImageDraw.Draw(sheet)
    draw.text((8, 5), "SOURCE | Default, then supplied walk frames", fill="white")
    draw.text((columns * cell + 8, 5), "UNIFIED | matched stature/chest | controlled 1px bob", fill="white")
    for row, direction in enumerate(DIRECTIONS):
        default_key = Path(f"{direction}.png")
        keys = [Path(direction) / f"{state}.png" for state in WALK_STATES[direction]]
        for side, default, walking in [(0, defaults_before, before), (1, defaults_after, after)]:
            images = [("Default", default[default_key])] + [(key.stem, walking[key]) for key in keys]
            for column, (name, sprite) in enumerate(images):
                x, y = side * columns * cell + column * cell, 24 + row * row_height
                draw.text((x + 4, y), direction + "/" + name, fill="white")
                sheet.paste(sprite, (x, y + 20), sprite)
        pages = []
        # Literal source poses only: no additional mirrored asset directions.
        for sprite in [defaults_after[default_key]] + [after[key] for key in keys] + [defaults_after[default_key]]:
            page = Image.new("RGB", (384, 384), (63, 66, 73))
            scaled = sprite.resize(page.size, Image.Resampling.NEAREST)
            page.paste(scaled, (0, 0), scaled)
            pages.append(page)
        pages[0].save(review / f"walk-{direction.lower()}-preview.gif", save_all=True,
                      append_images=pages[1:], duration=[250] + [120] * len(keys) + [250], loop=0, disposal=2)
    sheet.save(review / "walk-comparison.png")


def review_action(kind: str, defaults_before: dict, defaults_after: dict,
                  before: dict, after: dict, review: Path) -> None:
    if not after:
        return
    groups = [(direction, [Path(direction) / f"{state}.png" for state in ORDINALS
                           if Path(direction) / f"{state}.png" in after]) for direction in DIRECTIONS]
    if kind == "Splash":
        groups = [("Splash", [Path(f"{state}.png") for state in ORDINALS if Path(f"{state}.png") in after])]
    columns = max(len(keys) + (kind != "Splash") for _, keys in groups)
    cell, row_height = FRAME_SIZE, FRAME_SIZE + 28
    sheet = Image.new("RGB", (columns * cell * 2, len(groups) * row_height + 24), (63, 66, 73))
    draw = ImageDraw.Draw(sheet)
    draw.text((8, 5), "SOURCE | " + kind, fill="white")
    draw.text((columns * cell + 8, 5), "UNIFIED | same action origin and scale", fill="white")
    for row, (direction, keys) in enumerate(groups):
        for side, defaults, frames in [(0, defaults_before, before), (1, defaults_after, after)]:
            images = [] if kind == "Splash" else [("Default", defaults[Path(f"{direction}.png")])]
            images += [(key.stem, frames[key]) for key in keys]
            for column, (name, sprite) in enumerate(images):
                x, y = side * columns * cell + column * cell, 24 + row * row_height
                draw.text((x + 4, y), direction + "/" + name, fill="white")
                sheet.paste(sprite, (x, y + 20), sprite)
    sheet.save(review / f"{kind.lower()}-comparison.png")


def review_readme(sequences: list[dict], frames: dict, review: Path) -> list[dict]:
    index = []
    for sequence in sequences:
        if len(sequence["frames"]) < 2 or any(Path(f["path"]) not in frames for f in sequence["frames"]):
            continue
        sprites = []
        for frame in sequence["frames"]:
            sprite = frames[Path(frame["path"])]
            if frame["mirror"]:
                sprite = ImageOps.mirror(sprite)
            if frame["clockwiseDegrees"]:
                # CSS rotates clockwise. Extra canvas prevents a rotated effect
                # from clipping in the preview; PNG sources retain their origin.
                sprite = sprite.rotate(-frame["clockwiseDegrees"], resample=Image.Resampling.NEAREST, expand=True)
            sprites.append(sprite)
        maximum = max(max(sprite.size) for sprite in sprites)
        scale = min(3, (384 - 16) // maximum)
        pages = []
        for sprite in sprites:
            page = Image.new("RGB", (384, 384), (63, 66, 73))
            sprite = sprite.resize((sprite.width * scale, sprite.height * scale), Image.Resampling.NEAREST)
            page.paste(sprite, ((384 - sprite.width) // 2, (384 - sprite.height) // 2), sprite)
            pages.append(page)
        slug = re.sub(r"[^a-z0-9]+", "-", sequence["name"].lower()).strip("-")
        filename = "readme-" + slug + ".gif"
        durations = [120] * len(pages)
        if sequence["name"].lower().startswith("death"):
            durations[-1] = 800
        pages[0].save(review / filename, save_all=True, append_images=pages[1:],
                      duration=durations, loop=0, disposal=2)
        index.append(dict(name=sequence["name"], preview=filename, frames=sequence["frames"]))
    return index


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--readme", type=Path, help="Default: PourGuy README.md beside SourceSpriteFrames")
    parser.add_argument("--walk-source", type=Path, help="Default: Walk beside the Default source directory")
    parser.add_argument("--skip-walk", action="store_true", help="Skip Walk while processing the other listed actions")
    parser.add_argument("--only-default", action="store_true", help="Only regenerate the five Default frames")
    parser.add_argument("--body-height", type=int, default=BODY_HEIGHT)
    parser.add_argument("--body-width-limit", type=float, default=BODY_WIDTH_LIMIT,
                        help="Maximum proportional chest-width correction; 0 disables it (default .18)")
    parser.add_argument("--outline", type=int, choices=(1, 2, 3), default=OUTLINE_PIXELS)
    parser.add_argument("--alpha-threshold", type=int, choices=range(1, 256), default=ALPHA_THRESHOLD, metavar="1..255")
    parser.add_argument("--gain-limit", type=float, default=GAIN_LIMIT)
    args = parser.parse_args()
    if not 0 <= args.body_width_limit <= .25:
        parser.error("Body-width correction must be in 0..0.25")
    if not 16 <= args.body_height <= BASELINE_Y + 1 - MARGIN or not 0 <= args.gain_limit <= .3:
        parser.error("Invalid body height or gain limit (allowed 0..0.3)")
    source, output, review = args.source.resolve(), args.output.resolve(), args.review.resolve()
    if source == output or source in output.parents or output in source.parents:
        parser.error("Source and output must be separate directories")
    readme = args.readme.resolve() if args.readme else source.parent.parent / "README.md"
    sequences, listed = readme_sequences(readme)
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
                            sourceSha256=source_hashes[path], sourceTorsoWidth=torso_width(image),
                            legReference=leg_measurements(canvas), **placement, **light_metrics))
    # Default is canonical. Use its clearly separated legs to establish the
    # physical trouser thickness; an overlapped side pose is not two-leg width.
    leg_references = [r["legReference"]["thickness"] for r in records
                      if r["legReference"]["visibleLegs"] == 2 and r["legReference"]["thickness"]]
    canonical_leg_thickness = float(np.median(leg_references))
    for record in records:
        measured = record["legReference"]["thickness"]
        record["legReference"]["thickness"] = float(np.clip(measured or canonical_leg_thickness,
                                                            canonical_leg_thickness * .9, canonical_leg_thickness * 1.1))
    palette = shared_palette(corrected_images, masks, args.outline)
    for record, canvas, corrected in zip(records, canvases, corrected_images):
        result, color_metrics = finish(canvas, corrected, palette, args.outline)
        frames[Path(record["path"])] = result
        record.update(color_metrics)
        record.update(validate(result, args.body_height, args.outline, palette))
    walk_source = args.walk_source.resolve() if args.walk_source else source.parent / "Walk"
    walk_output = output.parent / "Walk"
    walk_frames, walk_originals, walk_records, walk_hashes = ({}, {}, [], {}) if args.skip_walk or args.only_default else process_walk(
        walk_source, records, palette, reference_luminance, args)
    actions = {}
    if not args.only_default:
        for kind in ("Attack", "Death"):
            actions[kind] = process_character_action(kind, source.parent / kind, records, palette, reference_luminance, args)
        actions["Splash"] = process_splash(source.parent / "Splash", palette, args)
    registry = {Path("Default") / key: image for key, image in frames.items()}
    registry.update({Path("Walk") / key: image for key, image in walk_frames.items()})
    for kind, (action_frames, _, _, _) in actions.items():
        registry.update({Path(kind) / key: image for key, image in action_frames.items()})
    expected = {p for p in listed if (not args.only_default or p.parts[0] == "Default")
                and (not args.skip_walk or p.parts[0] != "Walk")}
    if set(registry) != expected:
        raise ValueError(f"README coverage mismatch. Missing: {sorted(map(str, expected - set(registry)))}; "
                         f"extra: {sorted(map(str, set(registry) - expected))}")
    output.mkdir(parents=True, exist_ok=True)
    review.mkdir(parents=True, exist_ok=True)
    write_frames(frames, output, palette, args, standing=True)
    if walk_frames:
        write_frames(walk_frames, walk_output, palette, args, standing=False)
    for kind, (action_frames, _, action_records, _) in actions.items():
        action_output = output.parent / kind
        write_frames(action_frames, action_output, palette, args, standing=False, pose_type=kind)
        for record in action_records:
            record["outputSha256"] = digest(action_output / record["path"])
    for record in records:
        record["outputSha256"] = digest(output / record["path"])
    for record in walk_records:
        record["outputSha256"] = digest(walk_output / record["path"])
    review_images(originals, frames, review)
    review_walk(originals, frames, walk_originals, walk_frames, review)
    for kind, (action_frames, action_originals, _, _) in actions.items():
        review_action(kind, originals, frames, action_originals, action_frames, review)
    preview_index = review_readme(sequences, registry, review)
    report_records = [dict(record, path="Default/" + record["path"], sourcePath="Default/" + record["sourcePath"])
                      for record in records]
    report_records += [dict(record, path="Walk/" + record["path"], sourcePath="Walk/" + record["sourcePath"])
                       for record in walk_records]
    for kind, (_, _, action_records, hashes) in actions.items():
        report_records += [dict(record, path=kind + "/" + record["path"], sourcePath=kind + "/" + record["sourcePath"])
                           for record in action_records]
        source_hashes.update(hashes)
    report = dict(frameCount=len(report_records), originalFrameCount=len(source_hashes) + len(walk_hashes), frameSize=[FRAME_SIZE, FRAME_SIZE],
                  defaultFrameCount=len(records), walkFrameCount=len(walk_records),
                  actionFrameCounts={"Default": len(records), "Walk": len(walk_records),
                                     **{kind: len(data[0]) for kind, data in actions.items()}},
                  bodyHeight=args.body_height, baselineY=BASELINE_Y, outlinePixels=args.outline,
                  outlineColor=list(STROKE), outlineMetric="inward 8-neighbour pixel rings; exclusive outline color",
                  alphaThreshold=args.alpha_threshold, palette=[list(STROKE)] + palette.tolist(),
                  paletteMethod="median-cut seeds, CIELAB refinement; only the five Default sources",
                  referenceHelmetLuminance=reference_luminance,
                  sequenceGainLimit=SEQUENCE_GAIN_LIMIT,
                  bodyWidthLimit=args.body_width_limit, widthResidualLimit=WIDTH_RESIDUAL_LIMIT, walkBobPixels=WALK_BOB_PIXELS,
                  walkPlacementPolicy="Default stature and directional chest proportions; foot baseline +/-1px; head width preserved",
                  widthPlacementPolicy="Whole-action chest calibration with bounded residual; smooth shoulder transition; never clip artwork",
                  deathPlacementPolicy="One affine transform calibrated from first two upright poses; shared width fits all fallen poses",
                  legScaleLimits=[LEG_SCALE_MIN, LEG_SCALE_MAX],
                  legPlacementPolicy="Default silhouette thickness; individual leg centreline scaling, perpendicular to stride; no vertical leg or boot resizing",
                  sourceDirectory=str(source), outputDirectory=str(output),
                  walkSourceDirectory=str(walk_source), walkOutputDirectory=str(walk_output),
                  readme=str(readme), readmeSha256=digest(readme), readmeFrameCoverage=len(expected),
                  sequencePreviews=preview_index,
                  unifier="Tools/pour_guy_unifier.py", frames=report_records)
    (review / "manifest.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    if any(digest(path) != previous for path, previous in (source_hashes | walk_hashes).items()):
        raise RuntimeError("An original source was modified during the run")
    counts = ", ".join(f"{count} {kind}" for kind, count in report["actionFrameCounts"].items())
    print(f"PASS: {counts} RGBA128 frames; {args.body_height}px reference body height; "
          f"baseline {BASELINE_Y}; exact {args.outline}px contour; shared palette; originals unchanged.")
    print("Output:", output)
    if walk_frames:
        print("Walk output:", walk_output)
    print("Review:", review / "comparison.png")


if __name__ == "__main__":
    main()
