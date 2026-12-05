"""Normalize SlabMihail's Default, Walk, Attack, Death and Ultimate views and optionally wire the prefab.

python Tools/SlabMihailUnifier.py --wire-prefab
Requires Pillow, NumPy and SciPy, like the other actor unifiers.
Source PNGs are read only. One fixed, slightly broader build in every pose;
no per-limb warping or hardcoded shirt repairs. Reviewed additional artwork
is normalized separately, then restored after the canonical cycles are wired.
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

from NailGunnerUnifier import lab
from SlabMihailWeapon import calibrate as calibrate_weapon, layout as weapon_layout, normalize_pin_row, mask_polygon

ROOT = Path(__file__).resolve().parents[1]
ACTOR = ROOT / "Assets/Stage1/SlabMihail"
SOURCE = ACTOR / "SourceSpriteFrames/Default"
OUTPUT = ACTOR / "SpriteFrames/Default"
PREFAB = ACTOR / "SlabMihail.prefab"
REVIEW = ROOT / "Tools/Outputs/SlabMihailDefaultV2"
DIRECTIONS = ("North", "NorthEast", "East", "SouthEast", "South", "SouthWest", "West", "NorthWest")
FRAME_SIZE = 160
PIXELS_PER_UNIT = 160
BODY_HEIGHT = 145
BASELINE = 153
BODY_WIDTH_SCALE = 1.24
WALK_ORDER = ("LeftFirst", "LeftSecond", "RightFirst", "RightSecond")
WALK_CYCLE = WALK_ORDER
ATTACK_FRAME_SIZE = 224
ATTACK_BASELINE = BASELINE + ATTACK_FRAME_SIZE - FRAME_SIZE
ATTACK_ORDER = ("First", "Second", "Third")
ATTACK_ORDERS = {"NorthWest": ("First", "Second", "Third", "Fourth")}
ATTACK_CONTACT = {"North": (85, 110), "NorthEast": (221, 122), "East": (218, 127),
                  "SouthEast": (151, 141), "South": (182, 125), "SouthWest": (177, 152), "West": (32, 109),
                  "NorthWest": (30, 118)}
ATTACK_CANVAS = {"West": 256}  # Transparent room for the fully extended hammer.
ATTACK_RECOVERY = {"West": ("Second", "Default"), "South": ("Second", "Default"),
                   "SouthWest": ("Second", "Default"), "SouthEast": ("Second", "Default"),
                   "NorthWest": ("Third", "Default")}
# Full helmet silhouettes, reviewed rather than using the variable yellow
# band/cheek detector. A planted boot anchors these wider swings.
NORTHWEST_HELMETS = {"Default": (92,5,166,64), "First": (91,10,172,76),
                    "Second": (94,10,176,77), "Third": (98,14,180,79), "Fourth": (104,14,184,80)}
WEST_HELMETS = {"Default": (93,4,171,67), "First": (72,10,148,69),
                "Second": (85,9,165,68), "Third": (117,24,189,82)}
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
STYLE_REFERENCES = (ROOT / "Assets/Stage1/PourGuy/SpriteFrames/Default",
                    ROOT / "Assets/Stage1/TrowelManiac/SpriteFrames/Default")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def registered_points(points, registration):
    points = np.asarray(points, dtype=float)
    source_y = registration["sourceY"]
    left = np.interp(points[:,1], source_y, registration["left"])
    right = np.interp(points[:,1], source_y, registration["right"])
    return np.column_stack(((points[:,0]-left)/(right-left)*registration["canvas"],
                            np.interp(points[:,1], source_y, registration["outputY"])))


def grounded_attack_registration(frame, default, canvas, baseline, helmets=None, match_body_to_helmet=False):
    """Continuous three-band registration, preserving whole limbs and boot soles.

    Match the complete helmet, keep the near boot planted, and blend through
    the torso. No limb-shaped masks, pasted body parts or missing anatomy.
    """
    def planted_sole(item):
        a = item["data"]; rows = np.indices(a.shape[:2])[0]
        y,x = np.where((a[:,:,3]>=128)&(rows>=item["bounds"][3]-10))
        return (x.min()+x.max()+1)/2
    step = Path(frame["sourceKey"]).stem
    helmets = NORTHWEST_HELMETS if helmets is None else helmets
    helmet = helmets[step]; reference = helmets["Default"]
    reference_scale = BODY_HEIGHT/(default["bounds"][3]-default["bounds"][1])
    head_scale = reference_scale*(reference[2]-reference[0])/(helmet[2]-helmet[0])
    head_xscale = head_scale*BODY_WIDTH_SCALE
    body_xscale = (head_scale if match_body_to_helmet else reference_scale)*BODY_WIDTH_SCALE
    head_x = canvas/2+((reference[0]+reference[2])/2-default["anchor"])*body_xscale
    head_anchor = (helmet[0]+helmet[2])/2-(head_x-canvas/2)/head_xscale
    sole_x = canvas/2+(planted_sole(default)-default["anchor"])*body_xscale
    body_anchor = planted_sole(frame)-(sole_x-canvas/2)/body_xscale
    top,bottom = frame["bounds"][1],frame["bounds"][3]
    neck = helmet[3]+17
    output_top = baseline-BODY_HEIGHT
    split = round(output_top+(neck-top)*head_scale)
    body_yscale = (baseline-split)/(bottom-neck)
    hip = max(neck+15,top+(bottom-top)*.61)
    hip_output = split+(hip-neck)*body_yscale
    y0 = top-output_top/head_scale
    y3 = neck+(canvas-split)/body_yscale
    source_y = [y0,neck,hip,y3]
    output_y = [0,split,hip_output,canvas]
    anchors = [head_anchor,head_anchor,body_anchor,body_anchor]
    scales = [head_xscale,head_xscale,body_xscale,body_xscale]
    left = [anchor-canvas/(2*scale) for anchor,scale in zip(anchors,scales)]
    right = [anchor+canvas/(2*scale) for anchor,scale in zip(anchors,scales)]
    mesh=[]
    # Integer mesh boundaries keep the neighbouring quads perfectly joined.
    output_y=[int(round(y)) for y in output_y]
    for i in range(3):
        mesh.append(((0,output_y[i],canvas,output_y[i+1]),
            (left[i],source_y[i],left[i+1],source_y[i+1],right[i+1],source_y[i+1],right[i],source_y[i])))
    frame["walkMesh"] = mesh
    frame["registration"] = dict(sourceY=source_y,outputY=output_y,left=left,right=right,canvas=canvas)
    return head_scale,head_anchor,head_x,body_yscale


def load(path, anchors=True):
    data = np.asarray(Image.open(path).convert("RGBA"))
    solid = data[:, :, 3] >= 128
    y, x = np.where(solid)
    if len(x) < 500:
        raise ValueError("Missing body artwork: " + str(path))
    bounds = (int(x.min()), int(y.min()), int(x.max() + 1), int(y.max() + 1))
    key = path.relative_to(ACTOR / "SourceSpriteFrames").as_posix()
    identity = dict(sourceKey=key, sourceRgbaSha256=hashlib.sha256(data.tobytes()).hexdigest())
    if not anchors:
        return dict(data=data.copy(), bounds=bounds, **identity)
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
    return dict(data=data.copy(), bounds=bounds, anchor=anchor, exposure=exposure, **identity)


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
    reviewed = weapon_layout().get(frame["sourceKey"])
    if reviewed is None or reviewed["rgbaSha256"] != frame["sourceRgbaSha256"]:
        raise ValueError("Weapon landmarks need visual review for changed source: " + frame["sourceKey"])
    data = frame["data"].copy()
    if 'pinRow' in reviewed:
        data,_=normalize_pin_row(data,reviewed['pinRow'])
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
    if 'neutralConcretePolygon' in reviewed:
        # A stray silver collar in the new contact pose belongs to the same
        # earthy concrete head. Limit recolouring to that reviewed head patch.
        neutral=mask_polygon(data.shape,reviewed['neutralConcretePolygon']) & (data[:,:,3]>=128)
        neutral &= (g>90)&(r<g*1.24)&(b>g*.75)
        rgb[neutral]=rgb[neutral]*.08+mud[neutral]*.92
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
    raw_r, raw_g, raw_b = np.moveaxis(frame["data"][:, :, :3].astype(float), -1, 0)
    metal = (raw_r > 145) & (raw_g < raw_r*.57) & (raw_g > 25) & (raw_b > raw_g*.35) & (raw_b < raw_g*1.08)
    anatomy = (frame["data"][:, :, 3] >= 128) & ~metal & (
        ((raw_r > raw_g*1.34) & (raw_b < raw_g*.80) & (raw_g > 25)) |
        ((raw_r > 130) & (raw_g > 100) & (raw_b < raw_g*.65)))
    anatomy_image = Image.fromarray(anatomy.astype(np.uint8)*255)
    if "walkMesh" in frame:
        image = source_image.transform((canvas, canvas), Image.Transform.MESH,
            frame["walkMesh"], Image.Resampling.BICUBIC).convert("RGBA")
        anatomy_image = anatomy_image.transform((canvas, canvas), Image.Transform.MESH, frame["walkMesh"], Image.Resampling.NEAREST)
    else:
        image = source_image.transform((canvas, canvas), Image.Transform.AFFINE,
            transform, Image.Resampling.BICUBIC).convert("RGBA")
        anatomy_image = anatomy_image.transform((canvas, canvas), Image.Transform.AFFINE, transform, Image.Resampling.NEAREST)
    frame["protectedMaterials"] = ndimage.binary_dilation(np.asarray(anatomy_image)>0, NEIGHBOURS)
    small = np.array(image)
    def project(points):
        if "registration" in frame:
            return registered_points(points,frame["registration"])
        points = np.asarray(points, dtype=float)
        result = np.empty_like(points)
        result[:, 0] = (points[:, 0] - anchor) * scale_x + canvas / 2
        if "walkMesh" in frame:
            split = frame["walkMesh"][0][0][3]
            quad0, quad1 = frame["walkMesh"][0][1], frame["walkMesh"][1][1]
            neck = quad0[3]
            upper = points[:, 1] <= neck
            result[upper, 1] = (points[upper, 1] - quad0[1]) * split / (neck - quad0[1])
            result[~upper, 1] = split + (points[~upper, 1] - neck) * (canvas - split) / (quad1[3] - neck)
        else:
            result[:, 1] = (points[:, 1] - bottom) * scale + baseline
        return result
    name = Path(frame["sourceKey"]).stem if frame["sourceKey"].startswith("Default/") else Path(frame["sourceKey"]).parent.name
    default_data = np.asarray(Image.open(SOURCE / (canonical_file_name(name + ".png"))).convert("RGBA"))
    yy = np.where(default_data[:, :, 3] >= 128)[0]
    frame.update(weaponScale=scale, defaultScale=BODY_HEIGHT/(yy.max()+1-yy.min()), bodyWidthScale=BODY_WIDTH_SCALE)
    small, weapon_metrics = calibrate_weapon(small, frame, project)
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
        sourceBounds=list(frame["bounds"]), sourceBootCenter=anchor, mortarPixels=int(mortar.sum()), **weapon_metrics)


def common_palette(prepared):
    accepted = Path(__file__).with_name("SlabMihailPalette.json")
    if accepted.exists():
        return np.asarray(json.loads(accepted.read_text()), dtype=np.uint8)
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
        and all((source / name / (canonical_file_name(step + ".png"))).exists() for step in WALK_ORDER)]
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
        # Use the same saturated-gold helmet landmark in every view. The loose
        # detector can join the cheek/neck in West poses and change head size.
        hx, hw, _, _ = helmet_anchor(default, True)
        helmet_x = FRAME_SIZE / 2 + (hx - default["anchor"]) * default_scale * BODY_WIDTH_SCALE
        folder = output / name; folder_metadata(folder); bindings[name] = {}
        idle = Image.open(OUTPUT / (canonical_file_name(name + ".png"))).convert("RGBA")
        sheet.paste(idle, (0, row * (FRAME_SIZE + 22) + 22), idle)
        draw.text((3, row * (FRAME_SIZE + 22) + 4), name + " Default", fill="white")
        for column, step in enumerate(WALK_ORDER, 1):
            path = source / name / (canonical_file_name(step + ".png")); hashes[path] = digest(path)
            frame = load(path)
            px, pw, _, py_bottom = helmet_anchor(frame, True)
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
    sheet.save(review / "UnifiedWalk.png")
    (review / "Manifest.json").write_text(json.dumps(dict(frameSize=FRAME_SIZE, pixelsPerUnit=PIXELS_PER_UNIT,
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
        paths = [source / name / (canonical_file_name(step + ".png")) for step in DEATH_ORDER]
        hashes.update({path: digest(path) for path in paths})
        opening = load(paths[0])
        # Calibrate once from the first upright pose. Never height-normalize a
        # falling pose: its shrinking silhouette is the animation, not a defect.
        scale = BODY_HEIGHT / (opening["bounds"][3] - opening["bounds"][1])
        geometry = (scale, DEATH_FRAME_SIZE, DEATH_BASELINE, opening["anchor"])
        folder = output / name; folder_metadata(folder); bindings[name] = []
        idle = Image.open(OUTPUT / (canonical_file_name(name + ".png"))).convert("RGBA")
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
    review.mkdir(parents=True, exist_ok=True); sheet.save(review / "UnifiedDeathContact.png")
    (review / "Manifest.json").write_text(json.dumps(dict(frameSize=DEATH_FRAME_SIZE, pixelsPerUnit=PIXELS_PER_UNIT,
        baseline=DEATH_BASELINE, outlinePixels=OUTLINE_PIXELS, palette=palette.tolist(),
        scalePolicy=f"One fixed {BODY_WIDTH_SCALE:g} width factor and boot centre per direction; fixed scale/exposure throughout death",
        frames=records), indent=2))
    assert len(set(guid for sequence in bindings.values() for guid in sequence)) == 64
    assert all(digest(path) == old for path, old in hashes.items()), "Death source artwork changed"
    return bindings


def attack_sequences(wire_prefab=True, selected=None):
    """Reviewed attacks; preserve head size, ground anchor and declared recovery."""
    reference, _ = reference_palette()
    palette = common_palette([]); tree = cKDTree(lab(palette))
    defaults = [load(SOURCE / (canonical_file_name(name + ".png"))) for name in DIRECTIONS]
    exposure = float(np.median([f["exposure"] for f in defaults]))
    output = OUTPUT.parent / "Attack"; folder_metadata(output)
    names = [name for name in ATTACK_CONTACT if selected is None or name in selected]
    review_name = "slab-mihail-attack" + ("-" + "-".join(name.lower() for name in names) if selected else "")
    review = REVIEW.parent / review_name; review.mkdir(parents=True, exist_ok=True)
    cell = max(ATTACK_FRAME_SIZE, *ATTACK_CANVAS.values())
    columns = max(len(ATTACK_ORDERS.get(name,ATTACK_ORDER)) for name in names)+2
    sheet = Image.new("RGB", (cell * columns, (cell + 22) * len(names)), (48, 50, 54))
    draw = ImageDraw.Draw(sheet); bindings = {}; records = []
    for row, name in enumerate(names):
        order = ATTACK_ORDERS.get(name, ATTACK_ORDER)
        canvas = ATTACK_CANVAS.get(name, ATTACK_FRAME_SIZE)
        baseline = BASELINE + canvas - FRAME_SIZE
        default = defaults[DIRECTIONS.index(name)]
        default_scale = BODY_HEIGHT / (default["bounds"][3] - default["bounds"][1])
        front_view = name in ("South", "NorthEast", "SouthWest", "SouthEast")
        hx, hw, _, _ = helmet_anchor(default, front_view)
        helmet_x = canvas/2 + (hx-default["anchor"])*default_scale*BODY_WIDTH_SCALE
        folder = output/name; folder_metadata(folder); poses = []
        for column, step in enumerate(order, 1):
            path = ACTOR / "SourceSpriteFrames/Attack" / name / (canonical_file_name(step+".png"))
            before = digest(path); frame = load(path)
            px, pw, _, py_bottom = helmet_anchor(frame, front_view)
            scale = default_scale * hw/pw; scale_x = scale*BODY_WIDTH_SCALE
            anchor = px - (helmet_x-canvas/2)/scale_x
            _, top, _, bottom = frame["bounds"]
            neck = min(bottom-35, py_bottom+.07*(bottom-top))
            output_top = baseline-BODY_HEIGHT
            split = round(output_top+(neck-top)*scale)
            head_scale = (split-output_top)/(neck-top)
            body_scale = (baseline-split)/(bottom-neck)
            x0, x1 = anchor-canvas/(2*scale_x), anchor+canvas/(2*scale_x)
            y0, y2 = top-output_top/head_scale, neck+(canvas-split)/body_scale
            frame["walkMesh"] = [((0,0,canvas,split),(x0,y0,x0,neck,x1,neck,x1,y0)),
                ((0,split,canvas,canvas),(x0,neck,x0,y2,x1,y2,x1,neck))]
            frame["anchor"] = anchor
            if name in ("NorthWest", "West"):
                helmets = WEST_HELMETS if name == "West" else NORTHWEST_HELMETS
                scale,anchor,helmet_x,body_scale = grounded_attack_registration(frame,default,canvas,baseline,helmets,name=="West")
                head_scale = scale
                scale_x = scale*BODY_WIDTH_SCALE
                frame["anchor"] = anchor
            if not front_view:
                # Preserve the accepted North/East/West treatment. Newly reviewed
                # front-facing attacks use their measured gold-band exposure.
                frame["exposure"] = default["exposure"]
            data, solid, core, ring, metrics = prepare(frame,exposure,reference,(scale,canvas,baseline,anchor))
            _, indices = tree.query(lab(data[core,:3]));data[core,:3]=palette[indices]
            image=Image.fromarray(data);bounds=image.getbbox()
            assert min(bounds[0],bounds[1],canvas-bounds[2],canvas-bounds[3])>=3,(path,bounds)
            assert np.all(data[ring,:3] == STROKE) and np.all(data[core,3] == 255)
            target=folder/path.name;image.save(target);poses.append(metadata(path,target,maximum=512 if canvas>256 else 256))
            sheet.paste(image,(column*cell+(cell-canvas)//2,row*(cell+22)+22+cell-canvas),image)
            draw.text((column*cell+4,row*(cell+22)+4),name+' '+step,fill='white')
            if step==order[-1]:
                sx,sy=ATTACK_CONTACT[name]
                contact=registered_points([[sx,sy]],frame["registration"])[0] if "registration" in frame else (
                    canvas/2+(sx-anchor)*scale_x,(sy-y0)*head_scale if sy<=neck else split+(sy-neck)*body_scale)
            assert digest(path)==before,'Source artwork changed'
            records.append(dict(direction=name,frame=step,frameSize=canvas,sourceSha256=before,outputSha256=digest(target),
                bounds=list(bounds),outlinePixels=OUTLINE_PIXELS,outlineColor=STROKE,
                helmetAnchorX=helmet_x,headScale=head_scale,bodyScaleY=body_scale,**metrics))
        idle=Image.new('RGBA',(cell,cell));idle.alpha_composite(Image.open(OUTPUT/(canonical_file_name(name+'.png'))).convert('RGBA'),((cell-FRAME_SIZE)//2,cell-FRAME_SIZE))
        for column in (0,len(order)+1):sheet.paste(idle,(column*cell,row*(cell+22)+22),idle)
        bindings[name]=(poses,contact)
    text=PREFAB.read_text()
    for name,(poses,contact) in bindings.items():
        index=DIRECTIONS.index(name)
        start=text.index('  - direction: '+str(index)+'\n');end=text.find('  - direction: ',start+1)
        if end<0:end=text.index('  directionCamera:',start)
        block=text[start:end]
        block=re.sub(r'    attack:\n(?:    - [^\n]+\n)*|    attackHammerPixel: [^\n]+\n','',block)
        entry='    attack:\n'+''.join('    - {fileID: 21300000, guid: '+g+', type: 3}\n'for g in poses)
        entry+=f'    attackHammerPixel: {{x: {contact[0]:.4f}, y: {contact[1]:.4f}}}\n'
        if name in ATTACK_RECOVERY:
            block=re.sub(r'    attackRecovery:\n(?:    - [^\n]+\n)*','',block)
            order=ATTACK_ORDERS.get(name,ATTACK_ORDER)
            recovery=[metadata(SOURCE/(canonical_file_name(name+'.png')),OUTPUT/(canonical_file_name(name+'.png'))) if step=='Default' else poses[order.index(step)] for step in ATTACK_RECOVERY[name]]
            entry+='    attackRecovery:\n'+''.join('    - {fileID: 21300000, guid: '+g+', type: 3}\n'for g in recovery)
        text=text[:start]+block+entry+text[end:]
    # Missing attack artwork still fires from the held hammer in its own
    # standing view. It must not launch from a generic point in front of the body.
    for index,name in enumerate(DIRECTIONS):
        default=defaults[index];geo=weapon_layout()['Default/'+name+'.png']
        point=np.mean([p['base']for p in geo['pins']],axis=0)+np.array(geo['inwardAxis'])*geo['depth']*.5
        scale=BODY_HEIGHT/(default['bounds'][3]-default['bounds'][1])
        x=FRAME_SIZE/2+(point[0]-default['anchor'])*scale*BODY_WIDTH_SCALE
        y=BASELINE+(point[1]-default['bounds'][3])*scale
        start=text.index('  - direction: '+str(index)+'\n');end=text.find('  - direction: ',start+1)
        if end<0:end=text.index('  directionCamera:',start)
        block=re.sub(r'    idleHammerPixel: [^\n]+\n','',text[start:end])
        text=text[:start]+block+f'    idleHammerPixel: {{x: {x:.4f}, y: {y:.4f}}}\n'+text[end:]
    if wire_prefab:
        PREFAB.write_text(text)
    sheet.save(review/'UnifiedAttack.png')
    (review/'Manifest.json').write_text(json.dumps(dict(frameSize=ATTACK_FRAME_SIZE,frameSizesByDirection=ATTACK_CANVAS,pixelsPerUnit=PIXELS_PER_UNIT,recovery=ATTACK_RECOVERY,frames=records),indent=2))
    print(f'PASS: {len(records)} attack poses, stable helmet/feet, shared palette, padded Full Rect imports and hammer contact markers.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--wire-prefab", action="store_true")
    parser.add_argument("--attack-only", action="store_true", help="Unify and install the reviewed attack poses only")
    parser.add_argument("--walk-only", action="store_true", help="Unify walking without regenerating Default, Death or Attack artwork")
    parser.add_argument("--ultimate-only", action="store_true", help="Normalize the reviewed Ultimate poses for all eight reviewed directions without changing other cycles")
    parser.add_argument("--ultimate-directions", nargs="+", choices=("North","East","South","West","SouthWest","SouthEast","NorthWest","NorthEast"), help="Limit an ultimate update to selected reviewed directions")
    parser.add_argument("--attack-directions", nargs="+", choices=DIRECTIONS,
        help="Limit an attack-only update to these directions, preserving other generated artwork")
    parser.add_argument("--walk-directions", nargs="+", choices=DIRECTIONS,
        help="Process a reviewed set of walk directions; otherwise use all complete four-pose sets")
    args = parser.parse_args()
    if args.ultimate_only:
        if args.attack_only or args.walk_only:
            parser.error("Choose one cycle family at a time")
        from SlabMihailUltimate import run as install_ultimate
        install_ultimate(args.wire_prefab,args.ultimate_directions)
        return
    if args.attack_only and args.walk_only:
        parser.error("Choose one cycle family at a time")
    if args.walk_only:
        defaults = [load(SOURCE / (canonical_file_name(name + ".png"))) for name in DIRECTIONS]
        reference, _ = reference_palette()
        exposure = float(np.median([frame["exposure"] for frame in defaults]))
        walks = walk_sequences(SOURCE.parent/"Walk", OUTPUT.parent/"Walk",
            REVIEW.parent/"SlabMihailWalk", reference, exposure, common_palette([]), defaults, args.walk_directions)
        from SlabMihailAnimationAdditions import array as sprite_array, run as install_additions
        if args.wire_prefab:
            text = PREFAB.read_text()
            for name, poses in walks.items():
                start=text.index('  - direction: '+str(DIRECTIONS.index(name))+'\n')
                end=text.find('  - direction: ', start+1)
                if end<0:end=text.index('  directionCamera:',start)
                values=['{fileID: 21300000, guid: '+poses[step]+', type: 3}' for step in WALK_CYCLE]
                text=text[:start]+sprite_array(text[start:end], 'walk', values)+text[end:]
            PREFAB.write_text(text)
        install_additions(install=True, wire_prefab=args.wire_prefab)
        return
    if args.attack_only:
        attack_sequences(selected=args.attack_directions)
        from SlabMihailAnimationAdditions import run as install_additions
        install_additions(install=True)
        return
    source, output = args.source.resolve(), args.output.resolve()
    if source == output or source in output.parents or output in source.parents:
        parser.error("Source and output must be separate")
    paths = [source / (canonical_file_name(name + ".png")) for name in DIRECTIONS]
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
    sheet.save(args.review / "UnifiedDirections.png")
    deaths = death_sequences(source.parent / "Death", output.parent / "Death",
        args.review.parent / "SlabMihailDeath", reference, exposure, palette)
    walks = walk_sequences(source.parent / "Walk", output.parent / "Walk",
        args.review.parent / "SlabMihailWalk", reference, exposure, palette, frames, args.walk_directions)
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
    if source == SOURCE and output == OUTPUT and all((ACTOR/"SourceSpriteFrames/Attack"/name/(canonical_file_name(step+".png"))).exists()
            for name in ATTACK_CONTACT for step in ATTACK_ORDERS.get(name,ATTACK_ORDER)):
        attack_sequences(args.wire_prefab)
    if source == SOURCE and output == OUTPUT:
        from SlabMihailAnimationAdditions import run as install_additions
        install_additions(install=True, wire_prefab=args.wire_prefab)
        if (ACTOR / "SourceSpriteFrames/Ultimate/East/Eighth.png").exists():
            from SlabMihailUltimate import run as install_ultimate
            install_ultimate(args.wire_prefab,args.ultimate_directions)
    assert all(digest(path) == old for path, old in hashes.items()), "Source artwork changed"
    (args.review / "Manifest.json").write_text(json.dumps(dict(frameSize=FRAME_SIZE,
        bodyHeight=BODY_HEIGHT, baseline=BASELINE, pixelsPerUnit=PIXELS_PER_UNIT, widthScale=BODY_WIDTH_SCALE,
        palette=palette.tolist(), referenceHashes=reference_hashes,
        policy="One fixed broader build; source data unchanged; no internal hole filling or per-limb warping",
        frames=records), indent=2))
    print(f"PASS: eight Default views, {len(walks) * len(WALK_ORDER)} Walk frames and 64 Death frames, shared palette and two-pixel contours; source PNGs unchanged.")
    print("Review:", args.review / "UnifiedDirections.png")


if __name__ == "__main__":
    main()
