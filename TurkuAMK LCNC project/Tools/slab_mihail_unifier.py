"""Match SlabMihail to PourGuy/TrowelManiac's pixel-art rendering.

Run: python Tools/slab_mihail_unifier.py [--wire-prefab]
Requires Pillow, NumPy and SciPy, like the other enemy unifiers.
Source PNGs are read only. No resizing, limb warping or repositioning is used.
Results preserve source alpha, repair damaged shirt transparency and use soft dark contours.
Only the eight Default directions are processed; no frames are synthesized.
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

from pour_guy_unifier import ALPHA_THRESHOLD, OUTLINE_PIXELS, STROKE, lab

ROOT = Path(__file__).resolve().parents[1]
ACTOR = ROOT / "Assets/1Stage/SlabMihail"
SOURCE = ACTOR / "SourceSpriteFrames/Default"
OUTPUT = ACTOR / "SpriteFrames/Default"
REFERENCE = ROOT / "Assets/1Stage/PourGuy/SpriteFrames/Default/South.png"
PREFAB = ACTOR / "SlabMihail.prefab"
REVIEW = ROOT / "Tools/outputs/slab-mihail-concrete"
DIRECTIONS = ("North", "NorthEast", "East", "SouthEast", "South", "SouthWest", "West", "NorthWest")
FRAME_SIZE = (128, 128)
STYLE_PALETTE_STRENGTH = .35
INNER_OUTLINE_MATERIAL_BLEND = .30
MORTAR_EDGE_STRENGTH = .92
MORTAR_LOWER_BODY_Y = 84
MORTAR_FRINGE_MIN_CHANNEL = 125
MORTAR_FRINGE_MAX_CHROMA = 65
MORTAR_FRINGE_MAX_LUMINANCE = 150
NEIGHBOURS = np.ones((3, 3), dtype=bool)
STYLE_REFERENCES = (ROOT / "Assets/1Stage/PourGuy/SpriteFrames/Default",
                    ROOT / "Assets/1Stage/TrowelManiac/SpriteFrames/Default")
MORTAR_MIN_CHANNEL = 170
MORTAR_MAX_CHROMA = 45
SHIRT_COLOR = (64, 47, 37)
# The source cutouts already contain transparent damage inside the dark shirt.
# Repair only these front-facing shirt interiors, never gaps between limbs.
SHIRT_INTERIORS = {
    "South": ((52, 50), (65, 50), (72, 58), (69, 68), (52, 68)),
    "SouthEast": ((49, 44), (75, 44), (80, 55), (72, 70), (49, 70)),
    "SouthWest": ((43, 48), (60, 48), (70, 58), (75, 76), (46, 77), (42, 64)),
}
MUD_COLORS = ((64, 47, 37), (83, 61, 44), (105, 77, 53), (116, 84, 65), (127, 95, 66))
# Pixel coordinates have a top-left origin. Teeth/eyes and the reflective
# safety-vest band must not be mistaken for white mortar splashes.
PROTECTED_REGIONS = {
    "North": ((47, 29, 84, 50), (42, 69, 91, 83)),
    "NorthEast": ((66, 28, 96, 61), (34, 69, 79, 83)),
    "East": ((57, 29, 87, 61), (30, 71, 61, 86)),
    "SouthEast": ((38, 28, 75, 62), (35, 76, 82, 86)),
    "South": ((44, 28, 85, 64), (36, 75, 88, 85)),
    "SouthWest": ((26, 28, 62, 63), (32, 75, 88, 86)),
    "West": ((27, 29, 56, 62), (39, 70, 89, 85)),
    "NorthWest": ((77, 30, 98, 64), (42, 69, 99, 84)),
}


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def concrete_palette() -> np.ndarray:
    # Shared earthy material shades, excluding the grey highlight which made
    # the previous ramp turn pale in the middle of a brown splash.
    return np.asarray(MUD_COLORS, dtype=np.uint8)


def repair_body(image: Image.Image, direction: str) -> tuple[Image.Image, int]:
    data = np.array(image)
    original_alpha = data[:, :, 3].copy()
    if direction in SHIRT_INTERIORS:
        region = Image.new("1", FRAME_SIZE)
        ImageDraw.Draw(region).polygon(SHIRT_INTERIORS[direction], fill=1)
        region = np.asarray(region).astype(bool)
        repair = region & (data[:, :, 3] < 255)
        # Very low-alpha RGB is contaminated by the removed background (even
        # cyan pixels), so it cannot be treated as recoverable shirt texture.
        unknown = repair & (data[:, :, 3] < 64)
        data[unknown, :3] = SHIRT_COLOR
        data[repair, 3] = 255
    # Restore enclosed holes and weak internal garment pixels in every view.
    # Exterior-connected space, including the gap between the legs, stays out.
    silhouette = ndimage.binary_fill_holes(data[:, :, 3] >= 128)
    interior = ndimage.binary_erosion(silhouette, NEIGHBOURS, iterations=1)
    repair = interior & (data[:, :, 3] < 255)
    known_dark = (data[:, :, 3] >= 230) & (data[:, :, :3].max(axis=2) <= 110)
    unknown = repair & (data[:, :, 3] < 64)
    if np.any(known_dark):
        _, nearest = ndimage.distance_transform_edt(~known_dark, return_indices=True)
        colors = data[nearest[0], nearest[1], :3]
        data[unknown, :3] = colors[unknown]
    else:
        data[unknown, :3] = SHIRT_COLOR
    data[repair, 3] = 255
    return Image.fromarray(data), int(np.count_nonzero(data[:, :, 3] > original_alpha))


def shared_style_palette() -> tuple[np.ndarray, dict]:
    pixels, hashes = [], {}
    for directory in STYLE_REFERENCES:
        paths = sorted(directory.glob("*.png"))
        if not paths:
            raise ValueError("Missing enemy style references: " + str(directory))
        for path in paths:
            hashes[str(path.relative_to(ROOT))] = digest(path)
            data = np.array(Image.open(path).convert("RGBA"))
            mask = data[:, :, 3] >= ALPHA_THRESHOLD
            interior = ndimage.binary_erosion(mask, NEIGHBOURS, iterations=OUTLINE_PIXELS)
            colors = data[interior, :3]
            pixels.append(colors[~np.all(colors == STROKE, axis=1)])
    palette = np.unique(np.concatenate(pixels), axis=0)
    return palette, hashes


def finish_style(image: Image.Image, palette: np.ndarray, concrete_colors: np.ndarray) -> tuple[Image.Image, dict]:
    data = np.array(image)
    source_alpha = data[:, :, 3].copy()
    mask = source_alpha > 0
    solid = source_alpha >= 128
    if np.count_nonzero(mask) < 1000:
        raise ValueError("Too little boss artwork after alpha cleanup")
    interior = ndimage.binary_erosion(solid, NEIGHBOURS, iterations=OUTLINE_PIXELS)
    ring = solid & ~interior
    distance, nearest = cKDTree(lab(palette)).query(lab(data[interior, :3]))
    guided = palette[nearest].astype(float)
    data[interior, :3] = np.rint(data[interior, :3] * (1 - STYLE_PALETTE_STRENGTH)
                                + guided * STYLE_PALETTE_STRENGTH).astype(np.uint8)
    # Keep a dark outer pixel; ease the second pixel toward the material.
    # Only the border tones soften, not the silhouette or the sprite itself.
    outer = solid & ~ndimage.binary_erosion(solid, NEIGHBOURS, iterations=1)
    inner_ring = ring & ~outer
    _, nearest_interior = ndimage.distance_transform_edt(~interior, return_indices=True)
    material = data[nearest_interior[0], nearest_interior[1], :3].astype(float)
    data[inner_ring, :3] = np.rint(np.asarray(STROKE) * (1 - INNER_OUTLINE_MATERIAL_BLEND)
                                  + material[inner_ring] * INNER_OUTLINE_MATERIAL_BLEND).astype(np.uint8)
    data[outer, :3] = STROKE
    # Preserve antialias coverage and every small detail. A dark edge RGB
    # removes light halos without deleting semi-transparent body pixels.
    data[mask & ~solid, :3] = STROKE
    rgb = data[:, :, :3].astype(float)
    yy = np.indices(mask.shape)[0]
    r, g, b = np.moveaxis(rgb, -1, 0)
    residual_fringe = (interior & (yy >= MORTAR_LOWER_BODY_Y)
                       & (rgb.min(axis=2) >= MORTAR_FRINGE_MIN_CHANNEL)
                       & (rgb.max(axis=2) - rgb.min(axis=2) <= MORTAR_FRINGE_MAX_CHROMA)
                       & (g >= r * .72) & (b >= g * .72)
                       & (rgb @ np.array([.2126, .7152, .0722]) > MORTAR_FRINGE_MAX_LUMINANCE))
    # Color guidance can turn a nearly neutral edge into a pale grey pixel.
    # Do not reintroduce that highlight on the trousers/boots after recoloring.
    data[residual_fringe, :3] = concrete_colors[-1]
    data[:, :, 3] = source_alpha
    data[~mask] = 0
    result = Image.fromarray(data)
    validate_style(result, palette)
    return result, dict(outlinePixels=OUTLINE_PIXELS, outlinePixelCount=int(ring.sum()),
                        opaquePixels=int(mask.sum()), bounds=list(result.getbbox()),
                        residualFringePixelsRemoved=int(residual_fringe.sum()),
                        meanPaletteDeltaE=round(float(distance.mean()), 4))


def validate_style(image: Image.Image, palette: np.ndarray) -> None:
    data = np.asarray(image)
    if image.mode != "RGBA" or image.size != FRAME_SIZE:
        raise ValueError("Expected RGBA128")
    mask = data[:, :, 3] > 0
    solid = data[:, :, 3] >= 128
    ring = solid & ~ndimage.binary_erosion(solid, NEIGHBOURS, iterations=OUTLINE_PIXELS)
    outer = solid & ~ndimage.binary_erosion(solid, NEIGHBOURS, iterations=1)
    if not np.all(data[outer, :3] == STROKE):
        raise ValueError("Outer silhouette must remain dark")
    maximum = np.asarray(STROKE) * (1 - INNER_OUTLINE_MATERIAL_BLEND) + 255 * INNER_OUTLINE_MATERIAL_BLEND + 1
    if np.any(data[ring, :3] > maximum):
        raise ValueError("A bright halo remains in the contour")
    if np.any(data[~mask]):
        raise ValueError("Transparent RGB must be zero")


def recolor(image: Image.Image, direction: str, palette: np.ndarray) -> tuple[Image.Image, np.ndarray]:
    original = np.array(image)
    rgb = original[:, :, :3].astype(int)
    mask = ((original[:, :, 3] > 0) & (rgb.min(axis=2) >= MORTAR_MIN_CHANNEL)
            & (rgb.max(axis=2) - rgb.min(axis=2) <= MORTAR_MAX_CHROMA))
    yy = np.indices(mask.shape)[0]
    # The dimmer grey edge of dried mortar may contain no bright white seed.
    # Include those trouser/boot pixels as material, not as untouched shading.
    lower_mortar = ((original[:, :, 3] > 0) & (yy >= MORTAR_LOWER_BODY_Y)
                    & (rgb.min(axis=2) >= MORTAR_FRINGE_MIN_CHANNEL)
                    & (rgb.max(axis=2) - rgb.min(axis=2) <= MORTAR_FRINGE_MAX_CHROMA)
                    & (rgb[:, :, 1] >= rgb[:, :, 0] * .72)
                    & (rgb[:, :, 2] >= rgb[:, :, 1] * .72))
    mask |= lower_mortar
    protected = np.zeros(mask.shape, dtype=bool)
    for left, top, right, bottom in PROTECTED_REGIONS[direction]:
        protected[top:bottom, left:right] = True
    # Protect whole features, not rectangular cuts through a splash. A drip
    # which crosses the belt line must be concrete-colored from top to bottom.
    visited = np.zeros(mask.shape, dtype=bool)
    for start_y, start_x in zip(*np.where(mask)):
        if visited[start_y, start_x]:
            continue
        stack, component = [(int(start_y), int(start_x))], []
        visited[start_y, start_x] = True
        while stack:
            y, x = stack.pop()
            component.append((y, x))
            for ny in range(max(0, y - 1), min(mask.shape[0], y + 2)):
                for nx in range(max(0, x - 1), min(mask.shape[1], x + 2)):
                    if mask[ny, nx] and not visited[ny, nx]:
                        visited[ny, nx] = True
                        stack.append((ny, nx))
        ys, xs = np.array(component).T
        # Trouser/boot splashes can touch the reflective belt. Their complete
        # connected patch is mortar, including the part above the belt line.
        if np.mean(protected[ys, xs]) >= .7 and not np.any(ys >= MORTAR_LOWER_BODY_Y):
            mask[ys, xs] = False
    if not np.any(mask):
        raise ValueError("No mortar selected in " + direction)
    # Include the pale antialiased fringe of each splash. Leaving these
    # pixels white creates a conspicuous light outline around the dark mud.
    fringe = ndimage.binary_dilation(mask, NEIGHBOURS, iterations=2) & ~mask
    warm_neutral = ((original[:, :, 3] > 0) & (rgb.min(axis=2) >= 100)
                    & (rgb.max(axis=2) - rgb.min(axis=2) <= 85)
                    & (rgb[:, :, 1] >= rgb[:, :, 0] * .70)
                    & (rgb[:, :, 2] >= rgb[:, :, 1] * .65))
    left, top, right, bottom = PROTECTED_REGIONS[direction][0]
    fringe[top:bottom, left:right] = False
    fringe &= warm_neutral
    light = rgb @ np.array([.2126, .7152, .0722])
    normalized = np.clip((light - 100) / 155, 0, 1)
    result = original.copy()
    # Interpolate the reference shades instead of creating hard color bands.
    tone = normalized * (len(palette) - 1)
    low = np.floor(tone).astype(int)
    high = np.minimum(len(palette) - 1, low + 1)
    weight = (tone - low)[:, :, None]
    tinted = np.rint(palette[low] * (1 - weight) + palette[high] * weight).astype(np.uint8)
    result[mask, :3] = tinted[mask]
    result[fringe, :3] = np.rint(rgb[fringe] * (1 - MORTAR_EDGE_STRENGTH)
                                + tinted[fringe] * MORTAR_EDGE_STRENGTH).astype(np.uint8)
    mask |= fringe
    if not np.array_equal(original[:, :, 3], result[:, :, 3]):
        raise ValueError("Mortar recoloring changed alpha")
    if not np.array_equal(original[~mask], result[~mask]):
        raise ValueError("Mortar recoloring changed a protected pixel")
    return Image.fromarray(result), mask


def metadata(source: Path, target: Path) -> tuple[str, str]:
    original = Path(str(source) + ".meta").read_text()
    source_guid = re.search(r"^guid: ([a-f0-9]+)", original, re.M).group(1)
    target_meta = Path(str(target) + ".meta")
    if target_meta.exists():
        target_guid = re.search(r"^guid: ([a-f0-9]+)", target_meta.read_text(), re.M).group(1)
    else:
        target_guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/slab-mihail-concrete/" + source.name).hex
        text = original.replace("guid: " + source_guid, "guid: " + target_guid, 1)
        text = re.sub(r"spriteID: [a-f0-9]{32}", "spriteID: " + uuid.uuid5(uuid.NAMESPACE_URL, target_guid).hex, text)
        target_meta.write_text(text, encoding="utf-8")
    return source_guid, target_guid


def folder_metadata(path: Path) -> None:
    target = Path(str(path) + ".meta")
    if not target.exists():
        guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/slab-mihail-concrete/folder/" + path.name).hex
        target.write_text("fileFormatVersion: 2\nguid: " + guid
                          + "\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--wire-prefab", action="store_true", help="Use the generated frames in SlabMihail.prefab")
    args = parser.parse_args()
    source, output = args.source.resolve(), args.output.resolve()
    if source == output or source in output.parents or output in source.parents:
        parser.error("Source and output must be separate directories")
    if {p.stem for p in source.glob("*.png")} != set(DIRECTIONS):
        parser.error("Exactly the eight Default directions are required")
    palette = concrete_palette()
    style_palette, reference_hashes = shared_style_palette()
    hashes, frames = {}, []
    for direction in DIRECTIONS:
        path = source / (direction + ".png")
        hashes[path] = digest(path)
        image = Image.open(path).convert("RGBA")
        if image.size != FRAME_SIZE:
            raise ValueError("Default frames must already be 128 x 128: " + str(path))
        repaired, repaired_pixels = repair_body(image, direction)
        concrete, mask = recolor(repaired, direction, palette)
        result, metrics = finish_style(concrete, style_palette, palette)
        if np.any(np.asarray(result)[:, :, 3] < np.asarray(image)[:, :, 3]):
            raise ValueError("Unifier removed source coverage in " + direction)
        metrics["restoredOpacityPixels"] = repaired_pixels
        frames.append((direction, image, result, mask, metrics))
    output.mkdir(parents=True, exist_ok=True)
    folder_metadata(output.parent)
    folder_metadata(output)
    args.review.mkdir(parents=True, exist_ok=True)
    sheet = Image.new("RGB", (256 * 8, 256 * 3 + 80), (63, 66, 73))
    draw = ImageDraw.Draw(sheet)
    records, guid_map = [], {}
    for column, (direction, original, result, mask, metrics) in enumerate(frames):
        target = output / (direction + ".png")
        result.save(target)
        old_guid, new_guid = metadata(source / target.name, target)
        guid_map[old_guid] = new_guid
        with Image.open(target) as encoded:
            if not np.array_equal(np.asarray(encoded), np.asarray(result)):
                raise ValueError("Encoded PNG does not match: " + str(target))
            validate_style(encoded, style_palette)
        for row, (label, image) in enumerate((("SOURCE", original), ("SOFTER PIXEL STYLE", result))):
            x, y = column * 256, row * 280
            draw.text((x + 8, y + 4), label + " " + direction, fill="white")
            large = image.resize((256, 256), Image.Resampling.NEAREST)
            sheet.paste(large, (x, y + 20), large)
        overlay = np.array(original)
        overlay[mask, :3] = [0, 235, 210]
        large = Image.fromarray(overlay).resize((256, 256), Image.Resampling.NEAREST)
        sheet.paste(large, (column * 256, 580), large)
        draw.text((column * 256 + 8, 560), "MORTAR MASK", fill="white")
        records.append(dict(direction=direction, mortarPixels=int(mask.sum()), sourceSha256=hashes[source / target.name],
                            outputSha256=digest(target), sourceGuid=old_guid, outputGuid=new_guid, **metrics))
    sheet.save(args.review / "concrete-comparison.png")
    comparison = Image.new("RGB", (384 * 4, 420), (63, 66, 73))
    draw = ImageDraw.Draw(comparison)
    comparison_paths = ((STYLE_REFERENCES[1] / "South.png", "TrowelManiac"),
                        (STYLE_REFERENCES[0] / "South.png", "PourGuy"),
                        (output / "South.png", "SlabMihail South"),
                        (output / "East.png", "SlabMihail East"))
    for column, (path, label) in enumerate(comparison_paths):
        image = Image.open(path).convert("RGBA").resize((384, 384), Image.Resampling.NEAREST)
        comparison.paste(image, (column * 384, 30), image)
        draw.text((column * 384 + 8, 8), label + " | dark pixel outline", fill="white")
    comparison.save(args.review / "style-comparison.png")
    if any(digest(path) != previous for path, previous in hashes.items()):
        raise RuntimeError("A source PNG changed during recoloring")
    if args.wire_prefab:
        text = PREFAB.read_text()
        for old, new in guid_map.items():
            text = text.replace("guid: " + old + ", type: 3", "guid: " + new + ", type: 3")
        if not all("guid: " + new in text for new in guid_map.values()):
            raise ValueError("The boss prefab does not contain all eight direction sprites")
        PREFAB.write_text(text, encoding="utf-8")
    report = dict(concretePalette=palette.tolist(), palette=[list(STROKE)] + style_palette.tolist(),
                  reference=str(REFERENCE), referenceSha256=digest(REFERENCE), styleReferenceHashes=reference_hashes,
                  alphaPolicy="No source alpha removed; damaged shirt interiors made opaque",
                  contourAlphaThreshold=128, referenceAlphaThreshold=ALPHA_THRESHOLD,
                  outlineColor=list(STROKE), outlinePixels=OUTLINE_PIXELS,
                  outlineMetric="dark outer pixel plus material-blended inner pixel; no light outer halo",
                  stylePaletteStrength=STYLE_PALETTE_STRENGTH, innerOutlineMaterialBlend=INNER_OUTLINE_MATERIAL_BLEND,
                  frameSize=list(FRAME_SIZE), frames=records,
                  policy="Source alpha preserved; front shirt damage repaired; warm brown mud; soft dark contour; no component deletion, resizing or deformation")
    (args.review / "manifest.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print("PASS: eight RGBA128 frames; no source pixels removed; shirt repaired; soft contours and earthy mud; source PNGs unchanged.")
    print("Concrete palette:", palette.tolist())
    print("Review:", args.review / "concrete-comparison.png")


if __name__ == "__main__":
    main()
