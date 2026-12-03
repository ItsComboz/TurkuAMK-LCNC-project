"""Normalize SlabMihail's Default and Death views, then optionally wire the prefab.

python Tools/slab_mihail_unifier.py --wire-prefab --update-readme
Requires Pillow, NumPy and SciPy, like the other actor unifiers.
Source PNGs are read only. One fixed, slightly broader build in every pose:
no per-limb warping, invented poses or hardcoded shirt repairs.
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
FRAME_SIZE = 160
PIXELS_PER_UNIT = 160
BODY_HEIGHT = 145
BASELINE = 153
BODY_WIDTH_SCALE = 1.24
WALK_ORDER = ("LeftFirst", "LeftSecond", "RightFirst", "RightSecond")
WALK_CYCLE = ("Default", "LeftFirst", "LeftSecond", "Default", "RightFirst", "RightSecond")
OUTLINE_PIXELS = 2
DEATH_FRAME_SIZE = 200  # Extra transparent headroom, with the same pixel density.
DEATH_BASELINE = BASELINE + DEATH_FRAME_SIZE - FRAME_SIZE
DEATH_ORDER = ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth")
# These three originals contain a stray slice of another object at the right
# edge, separate from both the body and the complete airborne hammer.
DEATH_EDGE_ARTIFACTS = {("NorthEast", "Third"), ("NorthEast", "Fifth"), ("NorthEast", "Sixth")}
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


def load(path, anchors=True):
    data = np.asarray(Image.open(path).convert("RGBA"))
    solid = data[:, :, 3] >= 128
    y, x = np.where(solid)
    if len(x) < 500:
        raise ValueError("Missing body artwork: " + str(path))
    bounds = (int(x.min()), int(y.min()), int(x.max() + 1), int(y.max() + 1))
    if not anchors:
        return dict(data=data.copy(), bounds=bounds)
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


def prepare(frame, exposure, reference, geometry=None):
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
    canvas, baseline, anchor = FRAME_SIZE, BASELINE, frame["anchor"]
    if geometry is not None:
        scale, canvas, baseline, anchor = geometry
    # One fixed broader build for the entire actor, including every death pose.
    # Resample before drawing the contour so pixels and outlines stay square.
    scale_x = scale * BODY_WIDTH_SCALE
    transform = (1 / scale_x, 0, anchor - canvas / (2 * scale_x),
                 0, 1 / scale, bottom - baseline / scale)
    source_image = Image.fromarray(data).convert("RGBa")
    if "walkMesh" in frame:
        image = source_image.transform((canvas, canvas), Image.Transform.MESH,
            frame["walkMesh"], Image.Resampling.BICUBIC).convert("RGBA")
    else:
        image = source_image.transform((canvas, canvas), Image.Transform.AFFINE,
            transform, Image.Resampling.BICUBIC).convert("RGBA")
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
    return small, solid, core, ring, dict(scale=scale, scaleX=scale_x, widthScale=BODY_WIDTH_SCALE, exposureGain=gain,
        sourceBounds=list(frame["bounds"]), sourceBootCenter=anchor, mortarPixels=int(mortar.sum()))


def common_palette(prepared):
    colors = np.concatenate([data[core, :3] for data, _, core, _, _ in prepared])
    atlas = Image.fromarray(colors.reshape(1, -1, 3)).quantize(PALETTE_SIZE, method=Image.Quantize.MEDIANCUT)
    palette = np.asarray(atlas.getpalette(), dtype=np.uint8).reshape(-1, 3)[:PALETTE_SIZE]
    # Core ink remains distinct from the exactly uniform outer contour.
    return np.unique(np.maximum(palette, np.asarray(STROKE) + 6), axis=0)


def metadata(source, target, maximum=256):
    target_meta = Path(str(target) + ".meta")
    if target_meta.exists():
        text = target_meta.read_text()
    else:
        # A clean single-sprite template: source death imports may contain slices
        # with unrelated rects and file IDs. Every output uses the whole canvas.
        template = Path(str(OUTPUT / "South.png") + ".meta")
        text = template.read_text() if template.exists() else Path(str(source) + ".meta").read_text()
        identity = source.relative_to(SOURCE.parent).as_posix() if source.is_relative_to(SOURCE.parent) else source.as_posix()
        generated = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/slab-mihail/" + identity).hex
        text = re.sub(r"(?m)^guid: \w+", "guid: " + generated, text)
    guid = re.search(r"^guid: (\w+)", text, re.M).group(1)
    for field, value in (("maxTextureSize", maximum), ("filterMode", 0), ("enableMipMap", 0),
                         ("textureCompression", 0), ("spritePixelsToUnits", PIXELS_PER_UNIT), ("spriteMode", 1),
                         ("spriteMeshType", 0), ("alphaIsTransparency", 1)):
        text = re.sub(r"(?m)^(\s*" + field + r":) [^\r\n]+", lambda match: match[1] + " " + str(value), text)
    text = re.sub(r"spritePivot: \{[^}]+\}", "spritePivot: {x: 0.5, y: 0}", text)
    target_meta.write_text(text)
    return guid


def folder_metadata(path):
    path.mkdir(parents=True, exist_ok=True)
    meta = Path(str(path) + ".meta")
    if not meta.exists():
        guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/slab-mihail/" + path.relative_to(ACTOR).as_posix()).hex
        meta.write_text(f"fileFormatVersion: 2\nguid: {guid}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n")


def helmet_anchor(frame, front_view=False):
    data = frame["data"]
    r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
    _, top, _, bottom = frame["bounds"]
    mask = (data[:, :, 3] >= 128) & (r > 140) & (g > 85) & (b < g * .65) & (r < g * 2.8)
    # Front-facing skin can join the helmet's yellow band after closing. Use
    # saturated gold only there, so cheek width never changes the body scale.
    if front_view:
        mask &= (r > 170) & (g > 110) & (b < g * .42) & (r < g * 2.2)
    mask &= np.indices(mask.shape)[0] < top + .31 * (bottom - top)
    labels, count = ndimage.label(ndimage.binary_closing(mask, NEIGHBOURS), NEIGHBOURS)
    candidates = []
    for label in range(1, count + 1):
        y, x = np.where(labels == label)
        if len(x) > 35:
            candidates.append((int(y.min()), int(x.min()), int(x.max() + 1), int(y.max() + 1)))
    first_y, left, right, last_y = min(candidates)
    return (left + right) / 2, right - left, first_y, last_y


def walk_sequences(source, output, review, reference, exposure, palette, defaults, selected=None):
    bindings, records, hashes = {}, [], {}
    folders = [name for name in DIRECTIONS if (selected is None or name in selected)
        and all((source / name / (step + ".png")).exists() for step in WALK_ORDER)]
    if selected is not None and set(folders) != set(selected):
        raise ValueError("Every selected walk direction must have all four source poses")
    if not folders:
        return bindings
    folder_metadata(output); review.mkdir(parents=True, exist_ok=True)
    tree = cKDTree(lab(palette))
    sheet = Image.new("RGB", (FRAME_SIZE * 5, (FRAME_SIZE + 22) * len(folders)), (55, 57, 62))
    draw = ImageDraw.Draw(sheet)
    for row, name in enumerate(folders):
        default = defaults[DIRECTIONS.index(name)]
        default_scale = BODY_HEIGHT / (default["bounds"][3] - default["bounds"][1])
        front_view = name in ("NorthEast", "South", "SouthEast", "SouthWest")
        hx, hw, _, _ = helmet_anchor(default, front_view)
        helmet_x = FRAME_SIZE / 2 + (hx - default["anchor"]) * default_scale * BODY_WIDTH_SCALE
        folder = output / name; folder_metadata(folder); bindings[name] = {}
        idle = Image.open(OUTPUT / (name + ".png")).convert("RGBA")
        sheet.paste(idle, (0, row * (FRAME_SIZE + 22) + 22), idle)
        draw.text((3, row * (FRAME_SIZE + 22) + 4), name + " Default", fill="white")
        for column, step in enumerate(WALK_ORDER, 1):
            path = source / name / (step + ".png"); hashes[path] = digest(path)
            frame = load(path)
            px, pw, _, py_bottom = helmet_anchor(frame, front_view)
            scale = default_scale * hw / pw
            scale_x = scale * BODY_WIDTH_SCALE
            anchor = px - (helmet_x - FRAME_SIZE / 2) / scale_x
            left, top, right, bottom = frame["bounds"]
            # Keep the helmet/face proportional and stationary. Compensate for
            # inconsistent source body height below the neck, in one continuous
            # mapping; never resize a head to normalize a raised boot or knee.
            neck = min(bottom - 35, py_bottom + .07 * (bottom - top))
            output_top = BASELINE - BODY_HEIGHT
            split = round(output_top + (neck - top) * scale)
            head_scale = (split - output_top) / (neck - top)
            body_scale = (BASELINE - split) / (bottom - neck)
            x0, x1 = anchor - FRAME_SIZE / (2 * scale_x), anchor + FRAME_SIZE / (2 * scale_x)
            y0, y2 = top - output_top / head_scale, neck + (FRAME_SIZE - split) / body_scale
            frame["walkMesh"] = [((0, 0, FRAME_SIZE, split), (x0, y0, x0, neck, x1, neck, x1, y0)),
                ((0, split, FRAME_SIZE, FRAME_SIZE), (x0, neck, x0, y2, x1, y2, x1, neck))]
            frame.update(anchor=anchor, exposure=default["exposure"])
            data, solid, core, ring, metrics = prepare(frame, exposure, reference,
                (scale, FRAME_SIZE, BASELINE, anchor))
            _, closest = tree.query(lab(data[core, :3])); data[core, :3] = palette[closest]
            image = Image.fromarray(data); bounds = image.getbbox()
            assert min(bounds[0], bounds[1], FRAME_SIZE - bounds[2], FRAME_SIZE - bounds[3]) >= 3, (path, bounds)
            assert np.all(data[ring, :3] == STROKE) and np.all(data[core, 3] == 255)
            target = folder / path.name; image.save(target); guid = metadata(path, target)
            bindings[name][step] = guid
            sheet.paste(image, (column * FRAME_SIZE, row * (FRAME_SIZE + 22) + 22), image)
            draw.text((column * FRAME_SIZE + 3, row * (FRAME_SIZE + 22) + 4), step, fill="white")
            records.append(dict(direction=name, frame=step, outputGuid=guid, sourceSha256=hashes[path],
                outputSha256=digest(target), bounds=list(bounds), helmetAnchorX=helmet_x,
                headScale=head_scale, bodyScaleY=body_scale, **metrics))
    sheet.save(review / "unified-walk.png")
    (review / "manifest.json").write_text(json.dumps(dict(frameSize=FRAME_SIZE, pixelsPerUnit=PIXELS_PER_UNIT,
        widthScale=BODY_WIDTH_SCALE, baseline=BASELINE, cycle=WALK_CYCLE, frames=records), indent=2))
    assert all(digest(path) == old for path, old in hashes.items()), "Walk source artwork changed"
    return bindings


def death_sequences(source, output, review, reference, exposure, palette):
    records, bindings, hashes = [], {}, {}
    tree = cKDTree(lab(palette))
    folder_metadata(output)
    row_height = DEATH_FRAME_SIZE + 22
    sheet = Image.new("RGB", (DEATH_FRAME_SIZE * 9, row_height * 8), (55, 57, 62))
    draw = ImageDraw.Draw(sheet)
    for row, name in enumerate(DIRECTIONS):
        paths = [source / name / (step + ".png") for step in DEATH_ORDER]
        hashes.update({path: digest(path) for path in paths})
        opening = load(paths[0])
        # Calibrate once from the first upright pose. Never height-normalize a
        # falling pose: its shrinking silhouette is the animation, not a defect.
        scale = BODY_HEIGHT / (opening["bounds"][3] - opening["bounds"][1])
        geometry = (scale, DEATH_FRAME_SIZE, DEATH_BASELINE, opening["anchor"])
        folder = output / name; folder_metadata(folder); bindings[name] = []
        idle = Image.open(OUTPUT / (name + ".png")).convert("RGBA")
        sheet.paste(idle, ((DEATH_FRAME_SIZE - FRAME_SIZE) // 2, row * row_height + 22 + DEATH_FRAME_SIZE - FRAME_SIZE), idle)
        draw.text((3, row * row_height + 4), name, fill="white")
        for column, path in enumerate(paths, 1):
            frame = load(path, anchors=False)
            cleaned = 0
            if (name, path.stem) in DEATH_EDGE_ARTIFACTS:
                edge = np.indices(frame["data"].shape[:2])[1] >= 215
                cleaned = int(np.count_nonzero(frame["data"][edge, 3]))
                frame["data"][edge] = 0
            frame.update(anchor=opening["anchor"], exposure=opening["exposure"])
            data, solid, core, ring, metrics = prepare(frame, exposure, reference, geometry)
            _, closest = tree.query(lab(data[core, :3])); data[core, :3] = palette[closest]
            image = Image.fromarray(data); bounds = image.getbbox()
            assert bounds[0] >= 3 and bounds[1] >= 3 and bounds[2] <= DEATH_FRAME_SIZE - 3 and bounds[3] <= DEATH_FRAME_SIZE - 3, (path, bounds)
            assert np.all(data[ring, :3] == STROKE) and np.all(data[core, 3] == 255)
            target = folder / path.name; image.save(target)
            guid = metadata(path, target, maximum=256); bindings[name].append(guid)
            sheet.paste(image, (column * DEATH_FRAME_SIZE, row * row_height + 22), image)
            draw.text((column * DEATH_FRAME_SIZE + 3, row * row_height + 4), path.stem, fill="white")
            records.append(dict(direction=name, frame=path.stem, outputGuid=guid, sourceSha256=hashes[path],
                outputSha256=digest(target), bounds=list(bounds), cleanedEdgePixels=cleaned, **metrics))
    review.mkdir(parents=True, exist_ok=True); sheet.save(review / "unified-death-contact.png")
    (review / "manifest.json").write_text(json.dumps(dict(frameSize=DEATH_FRAME_SIZE, pixelsPerUnit=PIXELS_PER_UNIT,
        baseline=DEATH_BASELINE, outlinePixels=OUTLINE_PIXELS, palette=palette.tolist(),
        scalePolicy=f"One fixed {BODY_WIDTH_SCALE:g} width factor and boot centre per direction; fixed scale/exposure throughout death",
        frames=records), indent=2))
    assert len(set(guid for sequence in bindings.values() for guid in sequence)) == 64
    assert all(digest(path) == old for path, old in hashes.items()), "Death source artwork changed"
    return bindings


def update_readme(walks):
    readme = ACTOR / "README.md"
    text = readme.read_text(encoding="utf-8")
    start, end = "<!-- slab-mihail-death:start -->", "<!-- slab-mihail-death:end -->"
    lines = [start, "## Death animations", "",
        "Default pose followed by First through Eighth, once. Each direction has its own frames.", ""]
    names = {"SouthWest": "South west", "NorthWest": "North west", "NorthEast": "North east", "SouthEast": "South east"}
    for name in ("South", "SouthWest", "West", "NorthWest", "North", "NorthEast", "East", "SouthEast"):
        lines += ["### Death " + names.get(name, name).lower(), "", '<p align="center">',
            f'  <img src="./SourceSpriteFrames/Default/{name}.png" width="256" />']
        lines += [f'  <img src="./SourceSpriteFrames/Death/{name}/{step}.png" width="256" />' for step in DEATH_ORDER]
        lines += ["</p>", ""]
    lines += ["### Unified game frames", "",
        "Run `python Tools/slab_mihail_unifier.py --wire-prefab --update-readme` from the Unity project directory.", "",
        "Sources stay in `SourceSpriteFrames`. Game assets are in `SpriteFrames/Default`, `SpriteFrames/Walk` and `SpriteFrames/Death`.",
        f"Default uses a {FRAME_SIZE} × {FRAME_SIZE} canvas. Death uses a {DEATH_FRAME_SIZE} × {DEATH_FRAME_SIZE} canvas with extra transparent padding for the airborne weapon; both use {PIXELS_PER_UNIT} pixels per unit, Point filtering and the same palette and two-pixel outline.",
        f"A fixed {(BODY_WIDTH_SCALE - 1) * 100:.0f}% broader build is applied to every pose before the two-pixel contour is drawn. The boss root scale is 1.5, keeping him stocky and roughly 1.4 times the player's height with a similar world-space pixel size.",
        "The death scale stays fixed through each fall. Timing, corpse hold and blur fade are configurable on the prefab.", "", end]
    section = "\n".join(lines)
    if start in text:
        text = re.sub(re.escape(start) + r".*?" + re.escape(end), lambda _: section, text, flags=re.S)
    else:
        text = text.rstrip() + "\n\n" + section + "\n"
    walk_start, walk_end = "<!-- slab-mihail-walk:start -->", "<!-- slab-mihail-walk:end -->"
    walk_lines = [walk_start, "## Walk animations", "",
        "Available walk artwork: " + ", ".join(walks) + ". Other directions retain their own default pose. Turns visit adjacent default views along the shortest rotation route.", ""]
    for name in walks:
        walk_lines += ["### Walk " + name.lower(), "", '<p align="center">']
        for step in (*WALK_CYCLE, "Default"):
            path = f"Default/{name}.png" if step == "Default" else f"Walk/{name}/{step}.png"
            walk_lines.append(f'  <img src="./SourceSpriteFrames/{path}" width="256" />')
        walk_lines += ["</p>", ""]
    walk_lines += ["Walk speed and the delay between adjacent turn views are configurable on SlabMihailAnimator.", "", walk_end]
    walk_section = "\n".join(walk_lines)
    if walk_start in text:
        text = re.sub(re.escape(walk_start) + r".*?" + re.escape(walk_end), lambda _: walk_section, text, flags=re.S)
    else:
        text = text.rstrip() + "\n\n" + walk_section + "\n"
    readme.write_text(text, encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--wire-prefab", action="store_true")
    parser.add_argument("--update-readme", action="store_true")
    parser.add_argument("--walk-directions", nargs="+", choices=DIRECTIONS,
        help="Process a reviewed set of walk directions; otherwise use all complete four-pose sets")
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
        assert result.getbbox()[0] >= 3 and result.getbbox()[2] <= FRAME_SIZE - 3
        assert result.getbbox()[1] >= 3 and result.getbbox()[3] <= FRAME_SIZE - 3
        assert not np.any(data[core, 3] != 255), "Unintended transparent body pixel"
        large = result.resize((256, 256), Image.Resampling.NEAREST)
        sheet.paste(large, (index * 256, 24), large)
        draw.text((index * 256 + 8, 5), name, fill="white")
        draw.text((index * 256 + 8, 285), str(result.getbbox()), fill="white")
        records.append(dict(direction=name, sourceSha256=hashes[path], outputSha256=digest(target),
            outputGuid=guid, bounds=list(result.getbbox()), outlinePixels=OUTLINE_PIXELS, outlineColor=STROKE, **metrics))
    sheet.save(args.review / "unified-directions.png")
    deaths = death_sequences(source.parent / "Death", output.parent / "Death",
        args.review.parent / "slab-mihail-death", reference, exposure, palette)
    walks = walk_sequences(source.parent / "Walk", output.parent / "Walk",
        args.review.parent / "slab-mihail-walk", reference, exposure, palette, frames, args.walk_directions)
    if args.wire_prefab:
        text = PREFAB.read_text()
        for index, guid in enumerate(guids):
            walk_guids = [guid if step == "Default" else walks[DIRECTIONS[index]][step] for step in WALK_CYCLE] if DIRECTIONS[index] in walks else []
            walk_entry = "    walk:" + ("\n" + "".join("    - {fileID: 21300000, guid: " + frame + ", type: 3}\n" for frame in walk_guids) if walk_guids else " []\n")
            entry = ("  - direction: " + str(index) + "\n    sprite: {fileID: 21300000, guid: " + guid + ", type: 3}\n" + walk_entry + "    death:\n" +
                "".join("    - {fileID: 21300000, guid: " + frame + ", type: 3}\n" for frame in deaths[DIRECTIONS[index]]))
            pattern = r"  - direction: " + str(index) + r"\n    sprite: [^\n]+\n(?:    walk:(?: \[\]\n|\n(?:    - [^\n]+\n)*))?(?:    death:\n(?:    - [^\n]+\n)*)?"
            text, count = re.subn(pattern, lambda _: entry, text)
            assert count == 1, "Could not wire direction " + str(index)
        text = re.sub(r"(  idleSprite: \{fileID: 21300000, guid: )\w+", lambda m: m[1] + guids[4], text)
        # Preserve the old world-space sole height with the new padded canvas.
        text = text.replace("visualOffset: {x: 0, y: -0.825}", "visualOffset: {x: 0, y: -0.925}")
        text = text.replace("m_LocalPosition: {x: 0, y: -0.825, z: 0}", "m_LocalPosition: {x: 0, y: -0.925, z: 0}")
        text = text.replace("bodySize: {x: 1.9, y: 2.2}", "bodySize: {x: 1.3, y: 2.25}")
        text = text.replace("groundBodySize: {x: 1.9, y: 0.65}", "groundBodySize: {x: 1.3, y: 0.5}")
        text = text.replace("groundBodyOffset: {x: 0, y: -0.7}", "groundBodyOffset: {x: 0, y: -0.6}")
        text = text.replace("groundOffset: {x: 0, y: -0.825}", "groundOffset: {x: 0, y: -0.6}")
        PREFAB.write_text(text)
    if args.update_readme:
        update_readme(walks)
    assert all(digest(path) == old for path, old in hashes.items()), "Source artwork changed"
    (args.review / "manifest.json").write_text(json.dumps(dict(frameSize=FRAME_SIZE,
        bodyHeight=BODY_HEIGHT, baseline=BASELINE, pixelsPerUnit=PIXELS_PER_UNIT, widthScale=BODY_WIDTH_SCALE,
        palette=palette.tolist(), referenceHashes=reference_hashes,
        policy="One fixed broader build; source data unchanged; no internal hole filling or per-limb warping",
        frames=records), indent=2))
    print(f"PASS: eight Default views, {len(walks) * len(WALK_ORDER)} Walk frames and 64 Death frames, shared palette and two-pixel contours; source PNGs unchanged.")
    print("Review:", args.review / "unified-directions.png")


if __name__ == "__main__":
    main()
