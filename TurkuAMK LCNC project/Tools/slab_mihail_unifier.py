"""Normalize SlabMihail's eight current Default views, then optionally wire the prefab.

python Tools/slab_mihail_unifier.py --wire-prefab
Requires Pillow, NumPy and SciPy, like the other actor unifiers.
Source PNGs and README are read only. Proportional scaling/translation only:
no limb warping, invented poses, component removal or hardcoded shirt repairs.
"""
from __future__ import annotations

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

from nail_gunner_unifier import lab

ROOT = Path(__file__).resolve().parents[1]
ACTOR = ROOT / "Assets/1Stage/SlabMihail"
SOURCE = ACTOR / "SourceSpriteFrames/Default"
OUTPUT = ACTOR / "SpriteFrames/Default"
PREFAB = ACTOR / "SlabMihail.prefab"
REVIEW = ROOT / "Tools/outputs/slab-mihail-default-v2"
DIRECTIONS = ("North", "NorthEast", "East", "SouthEast", "South", "SouthWest", "West", "NorthWest")
FRAME_SIZE = 128
BODY_HEIGHT = 116
BASELINE = 122
OUTLINE_PIXELS = 2
STROKE = (33, 27, 26)
PALETTE_SIZE = 128
LIGHTING_GAIN_LIMIT = .065
STYLE_GUIDANCE = .25
CONCRETE_STRENGTH = .65
MUD_COLORS = np.asarray(((57, 41, 32), (78, 55, 39), (101, 73, 51), (124, 92, 67), (151, 117, 87)), dtype=float)
NEIGHBOURS = np.ones((3, 3), dtype=bool)
STYLE_REFERENCES = (ROOT / "Assets/1Stage/PourGuy/SpriteFrames/Default",
                    ROOT / "Assets/1Stage/TrowelManiac/SpriteFrames/Default")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def load(path):
    data = np.asarray(Image.open(path).convert("RGBA"))
    solid = data[:, :, 3] >= 128
    y, x = np.where(solid)
    if len(x) < 500:
        raise ValueError("Missing body artwork: " + str(path))
    bounds = (int(x.min()), int(y.min()), int(x.max() + 1), int(y.max() + 1))
    # Anchor the boots rather than the whole silhouette: the weapon changes
    # sides and must not push the character sideways during a direction change.
    rgb = data[:, :, :3].astype(float)
    r, g, b = np.moveaxis(rgb, -1, 0)
    rows = np.indices(solid.shape)[0]
    boots = solid & (rows >= bounds[1] + .81 * (bounds[3] - bounds[1]))
    boots &= (r < 170) & (g < 145) & (b < 120) & (r > g + 3) & (g > b)
    labels, count = ndimage.label(boots, NEIGHBOURS)
    areas = np.bincount(labels.ravel()); areas[0] = 0
    selected = np.argsort(areas)[-2:] if count >= 2 else np.array([int(areas.argmax())])
    boot_mask = np.isin(labels, selected) & (labels > 0)
    by, bx = np.where(boot_mask)
    if len(bx) < 100:
        raise ValueError("Boot anchor could not be found: " + str(path))
    anchor = float(bx.min() + bx.max() + 1) / 2
    # Helmet yellow is the same material in every view. Match its middle
    # illumination gently, rather than equalizing face/back histograms.
    helmet = solid & (rows < bounds[1] + .31 * (bounds[3] - bounds[1]))
    helmet &= (r > 140) & (g > 85) & (b < g * .65) & (r < g * 2.8)
    exposure = float(np.median(rgb[helmet] @ [.2126, .7152, .0722]))
    return dict(data=data.copy(), bounds=bounds, anchor=anchor, exposure=exposure)


def reference_palette():
    colors, hashes = [], {}
    for folder in STYLE_REFERENCES:
        for path in sorted(folder.glob("*.png")):
            data = np.asarray(Image.open(path).convert("RGBA"))
            mask = ndimage.binary_erosion(data[:, :, 3] >= 160, NEIGHBOURS, iterations=2)
            colors.append(data[mask, :3]); hashes[str(path.relative_to(ROOT))] = digest(path)
    if not colors:
        raise ValueError("Missing reference artwork")
    return np.unique(np.concatenate(colors), axis=0), hashes


def prepare(frame, exposure, reference):
    data = frame["data"].copy()
    rgb = data[:, :, :3].astype(float)
    gain = float(np.clip(exposure / frame["exposure"], 1 - LIGHTING_GAIN_LIMIT, 1 + LIGHTING_GAIN_LIMIT))
    rgb = np.clip(rgb * gain, 0, 255)
    r, g, b = np.moveaxis(rgb, -1, 0)
    # The new sources already have brown mortar. Gently bring its pink/grey
    # shades toward earthy concrete; white eyes and safety reflectors stay white.
    mortar = (data[:, :, 3] >= 128) & (r > g * 1.15) & (r < g * 2.0)
    mortar &= (b >= g * .68) & (r < 220) & (g >= 45) & (b >= 30)
    light = rgb @ [.2126, .7152, .0722]
    tone = np.clip((light - 35) / 130, 0, 1) * (len(MUD_COLORS) - 1)
    lo = np.floor(tone).astype(int); hi = np.minimum(lo + 1, len(MUD_COLORS) - 1)
    weight = (tone - lo)[..., None]
    mud = MUD_COLORS[lo] * (1 - weight) + MUD_COLORS[hi] * weight
    rgb[mortar] = rgb[mortar] * (1 - CONCRETE_STRENGTH) + mud[mortar] * CONCRETE_STRENGTH
    mask = data[:, :, 3] >= 128
    _, indices = cKDTree(lab(reference)).query(lab(rgb[mask]))
    rgb[mask] = rgb[mask] * (1 - STYLE_GUIDANCE) + reference[indices] * STYLE_GUIDANCE
    data[:, :, :3] = np.rint(np.clip(rgb, 0, 255)).astype(np.uint8)
    left, top, right, bottom = frame["bounds"]
    scale = BODY_HEIGHT / (bottom - top)
    # One affine transform for the entire view, including the weapon and boots.
    transform = (1 / scale, 0, frame["anchor"] - FRAME_SIZE / (2 * scale),
                 0, 1 / scale, bottom - BASELINE / scale)
    image = Image.fromarray(data).convert("RGBa").transform(
        (FRAME_SIZE, FRAME_SIZE), Image.Transform.AFFINE, transform, Image.Resampling.BICUBIC).convert("RGBA")
    small = np.array(image)
    solid = small[:, :, 3] >= 96
    # Fix precisely the same two-pixel contour in every direction: one outside
    # the original silhouette and one inside, preserving thin weapon interiors.
    expanded = ndimage.binary_dilation(solid, NEIGHBOURS)
    core = ndimage.binary_erosion(solid, NEIGHBOURS)
    ring = expanded & ~core
    small[:, :, 3] = expanded * 255
    small[ring, :3] = STROKE
    small[~expanded] = 0
    return small, solid, core, ring, dict(scale=scale, exposureGain=gain,
        sourceBounds=list(frame["bounds"]), sourceBootCenter=frame["anchor"], mortarPixels=int(mortar.sum()))


def common_palette(prepared):
    colors = np.concatenate([data[core, :3] for data, _, core, _, _ in prepared])
    atlas = Image.fromarray(colors.reshape(1, -1, 3)).quantize(PALETTE_SIZE, method=Image.Quantize.MEDIANCUT)
    palette = np.asarray(atlas.getpalette(), dtype=np.uint8).reshape(-1, 3)[:PALETTE_SIZE]
    # Core ink remains distinct from the exactly uniform outer contour.
    return np.unique(np.maximum(palette, np.asarray(STROKE) + 6), axis=0)


def metadata(source, target):
    source_meta = Path(str(source) + ".meta").read_text()
    original_guid = re.search(r"^guid: (\w+)", source_meta, re.M).group(1)
    target_meta = Path(str(target) + ".meta")
    text = target_meta.read_text() if target_meta.exists() else source_meta.replace(
        original_guid, uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/slab-mihail-default/" + source.name).hex, 1)
    guid = re.search(r"^guid: (\w+)", text, re.M).group(1)
    for field, value in (("maxTextureSize", 128), ("filterMode", 0), ("enableMipMap", 0),
                         ("textureCompression", 0), ("spritePixelsToUnits", 128), ("spriteMode", 1),
                         ("spriteMeshType", 0), ("alphaIsTransparency", 1)):
        text = re.sub(r"(?m)^(\s*" + field + r":) [^\r\n]+", lambda match: match[1] + " " + str(value), text)
    text = re.sub(r"spritePivot: \{[^}]+\}", "spritePivot: {x: 0.5, y: 0}", text)
    target_meta.write_text(text)
    return guid


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--wire-prefab", action="store_true")
    args = parser.parse_args()
    source, output = args.source.resolve(), args.output.resolve()
    if source == output or source in output.parents or output in source.parents:
        parser.error("Source and output must be separate")
    paths = [source / (name + ".png") for name in DIRECTIONS]
    hashes = {path: digest(path) for path in paths}
    frames = [load(path) for path in paths]
    reference, reference_hashes = reference_palette()
    exposure = float(np.median([frame["exposure"] for frame in frames]))
    prepared = [prepare(frame, exposure, reference) for frame in frames]
    palette = common_palette(prepared); tree = cKDTree(lab(palette))
    output.mkdir(parents=True, exist_ok=True); args.review.mkdir(parents=True, exist_ok=True)
    sheet = Image.new("RGB", (256 * 8, 320), (55, 57, 62)); draw = ImageDraw.Draw(sheet)
    records, guids = [], []
    for index, (name, path, frame, processed) in enumerate(zip(DIRECTIONS, paths, frames, prepared)):
        data, solid, core, ring, metrics = processed
        _, closest = tree.query(lab(data[core, :3])); data[core, :3] = palette[closest]
        result = Image.fromarray(data)
        target = output / path.name; result.save(target); guid = metadata(path, target); guids.append(guid)
        mask = data[:, :, 3] > 0
        expected = ndimage.binary_dilation(solid, NEIGHBOURS) & ~ndimage.binary_erosion(solid, NEIGHBOURS)
        assert np.array_equal(expected, ring)
        assert np.all(data[ring, :3] == STROKE) and np.all(data[~mask] == 0)
        assert result.getbbox()[0] >= 3 and result.getbbox()[2] <= 125
        assert result.getbbox()[1] >= 3 and result.getbbox()[3] <= 125
        assert not np.any(data[core, 3] != 255), "Unintended transparent body pixel"
        large = result.resize((256, 256), Image.Resampling.NEAREST)
        sheet.paste(large, (index * 256, 24), large)
        draw.text((index * 256 + 8, 5), name, fill="white")
        draw.text((index * 256 + 8, 285), str(result.getbbox()), fill="white")
        records.append(dict(direction=name, sourceSha256=hashes[path], outputSha256=digest(target),
            outputGuid=guid, bounds=list(result.getbbox()), outlinePixels=OUTLINE_PIXELS, outlineColor=STROKE, **metrics))
    sheet.save(args.review / "unified-directions.png")
    if args.wire_prefab:
        text = PREFAB.read_text()
        for index, guid in enumerate(guids):
            text = re.sub(r"(  - direction: " + str(index) + r"\s+sprite: \{fileID: 21300000, guid: )\w+", lambda m: m[1] + guid, text)
        text = re.sub(r"(  idleSprite: \{fileID: 21300000, guid: )\w+", lambda m: m[1] + guids[4], text)
        # Preserve the old world-space sole height with the new padded canvas.
        text = text.replace("visualOffset: {x: 0, y: -0.825}", "visualOffset: {x: 0, y: -0.925}")
        text = text.replace("m_LocalPosition: {x: 0, y: -0.825, z: 0}", "m_LocalPosition: {x: 0, y: -0.925, z: 0}")
        text = text.replace("bodySize: {x: 1.9, y: 2.2}", "bodySize: {x: 1.3, y: 2.25}")
        text = text.replace("groundBodySize: {x: 1.9, y: 0.65}", "groundBodySize: {x: 1.3, y: 0.5}")
        text = text.replace("groundBodyOffset: {x: 0, y: -0.7}", "groundBodyOffset: {x: 0, y: -0.6}")
        text = text.replace("groundOffset: {x: 0, y: -0.825}", "groundOffset: {x: 0, y: -0.6}")
        PREFAB.write_text(text)
    assert all(digest(path) == old for path, old in hashes.items()), "Source artwork changed"
    (args.review / "manifest.json").write_text(json.dumps(dict(frameSize=FRAME_SIZE,
        bodyHeight=BODY_HEIGHT, baseline=BASELINE, palette=palette.tolist(), referenceHashes=reference_hashes,
        policy="Proportional transforms only; source data unchanged; no internal hole filling or body warping",
        frames=records), indent=2))
    print("PASS: eight normalized RGBA128 views, shared palette, exact two-pixel dark contours; source PNGs unchanged.")
    print("Review:", args.review / "unified-directions.png")


if __name__ == "__main__":
    main()
