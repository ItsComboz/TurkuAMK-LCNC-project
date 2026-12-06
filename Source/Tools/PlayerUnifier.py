"""Unify the Player README character frames, leaving SourceSpriteFrames unchanged.

Run: python Tools/PlayerUnifier.py
Dependencies: Pillow, NumPy, SciPy, as used by the existing enemy unifiers.
Walk cycles use the direction's unchanged default upper body and registered source legs.
No per-pose whole-body resizing, head warping or per-frame exposure changes.
Death sequences retain one transform and pivot throughout their complete fall.
"""
from __future__ import annotations
from AssetNaming import file_name as canonical_file_name
import argparse
import hashlib
import json
import re
import uuid
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.spatial import cKDTree, ConvexHull

ROOT = Path(__file__).resolve().parents[1]
ASSET = ROOT / "Assets/Player"
SOURCE = ASSET / "SourceSpriteFrames"
OUTPUT = ASSET / "SpriteFrames"
REVIEW = ROOT / "Tools/Outputs/PlayerUnifiedV1"
FRAME_SIZE = 128
BODY_HEIGHT = 111
BASELINE = 120
MARGIN = 3
OUTLINE = 2
PALETTE_SIZE = 96
ALPHA_THRESHOLD = 128
WALK_BODY_BOB = 1  # Whole pixels only; passing poses lift the same rigid body.
LEG_CONTOUR_MARGIN = 3
WAIST_OVERLAP = 4
MAX_LEG_PINHOLE_PIXELS = 4
STROKE = (33, 27, 26)
NEIGHBOURS = np.ones((3, 3), dtype=bool)
DIRECTIONS = ("South", "SouthWest", "West", "NorthWest", "North", "NorthEast", "East", "SouthEast")
WALK = ("LeftFirst", "LeftSecond", "RightFirst", "RightSecond")
DEATH = ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth")
ATTACK = ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh")
ATTACK_SIZE = (256, 192)  # Padding for the swing; same 128 PPU and two-pixel ink.
ATTACK_CONTACT_SOURCE_PIXEL = (121, 76)
ATTACK_ORDERS = {
    "East": ATTACK,
    "North": ("First", "Second", "First", "Third", "Fourth", "Seventh", "Third"),
    "South": ATTACK,
    "NorthEast": ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Fifth"),
    "NorthWest": ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Second", "First"),
    "West": ("First", "Second", "Third", "Fourth", "Third", "Fifth", "Third", "First"),
    "SouthWest": ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Sixth", "Second", "First"),
    "SouthEast": ("First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Second", "First"),
}
ATTACK_STATES = {direction: ATTACK[:count] for direction, count in
    {"East": 7, "North": 7, "South": 7, "NorthEast": 6,
     "NorthWest": 6, "West": 5, "SouthWest": 7, "SouthEast": 6}.items()}
ATTACK_CONTACTS = {"East": "Sixth", "North": "Seventh", "South": "Sixth", "NorthEast": "Sixth",
    "NorthWest": "Sixth", "West": "Fifth", "SouthWest": "Seventh", "SouthEast": "Sixth"}
# Relative pose durations. A short exact idle bookends these new cycles; the
# raised hammer gets anticipation time, followed by a fast downstroke and a
# separate, readable return. Contact duration remains PlayerAttack's hit window.
ATTACK_WEIGHTS = {
    "NorthWest": (.35, .7, 1, .9, 1.5, .6, 1, 1, 1.3, .65),
    "West": (.35, .7, 1, .8, 1.5, .55, 1, 1, 1.3, .65),
    "SouthWest": (.35, .6, .8, .9, 1.4, .7, .45, 1, .6, 1, 1.25, .65),
    "SouthEast": (.35, .7, .9, 1, 1.5, .55, 1, 1, 1.3, .65),
}
# Playback bookends are separate from the four sets with special geometric
# registration above. Adding timing data must never change foot detection or
# warp an existing accepted attack image.
PLAYBACK_ATTACK_WEIGHTS = dict(ATTACK_WEIGHTS, **{
    "North": (.35, .7, .7, .7, 1, 1.4, 1, 1.2, .6),
    "East": (.35, .7, .8, .9, 1.1, 1.5, 1, 1.3, .6),
    "South": (.35, .65, .8, 1, 1.4, .7, 1, 1.3, .6),
    "NorthEast": (.35, .7, .9, 1.05, 1.4, .6, 1, 1.3, .6),
})
# North's hammer passes behind the head on contact. Its release point is just
# beyond the helmet, on the occluded forward side, rather than at the raised arm.
NORTH_CONTACT_SOURCE_PIXEL = (61, 14)
ATTACK_SOURCE_CONTACTS = {"East": ATTACK_CONTACT_SOURCE_PIXEL, "North": NORTH_CONTACT_SOURCE_PIXEL,
    "South": (88, 113), "NorthEast": (113, 97),
    "NorthWest": (12, 72), "West": (17, 74), "SouthWest": (35, 101), "SouthEast": (101, 80)}
# South's hammer lands below the soles. Move the canvas pivot, not the body in
# world space, to retain the complete swing at the same size and pixel density.
ATTACK_FOOT_PADDING = {direction: 24 if direction == "South" else 8 for direction in ATTACK_ORDERS}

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
    assert image.mode == "RGBA" and image.size == canvas.size
    assert image.size in [(FRAME_SIZE, FRAME_SIZE), ATTACK_SIZE]
    assert set(np.unique(data[:, :, 3])) == {0, 255}, "Translucent fringe"
    assert np.array_equal(mask, np.asarray(canvas)[:, :, 3] > 0), "Contour changed silhouette"
    assert np.array_equal(mask & np.all(data[:, :, :3] == STROKE, axis=-1), ring), "Incorrect outline width"
    assert not data[~mask].any(), "RGB left in transparent pixels"
    assert set(map(tuple, data[mask, :3])).issubset(set(map(tuple, palette)) | {STROKE})
    bounds = image.getbbox()
    assert min(bounds[:2]) >= MARGIN and bounds[2] <= image.width - MARGIN and bounds[3] <= image.height - MARGIN, "Artwork clipped"
    return dict(bounds=list(bounds), contentHeight=bounds[3] - bounds[1],
        opaquePixels=int(mask.sum()), outlinePixels=outline, outlinePixelCount=int(ring.sum()),
        silhouettePreserved=True, opaqueComponents=int(ndimage.label(mask, NEIGHBOURS)[1]))

def canonical(key: str) -> str:
    return key.replace("\\", "/").lower().replace("rigtfirst", "rightfirst").replace("rigtsecond", "rightsecond")


def source_frames():
    # Attack directions are registered independently. Newly supplied source-only
    # directions must not break exporting the already integrated cycles.
    paths = list((SOURCE / "Default").glob("*.png")) + list((SOURCE / "Walk").rglob("*.png")) + list((SOURCE / "Death").rglob("*.png"))
    paths += [p for d in ATTACK_ORDERS for p in (SOURCE / "Attack" / d).glob("*.png")]
    actual = {canonical(p.relative_to(SOURCE).as_posix()): p for p in paths}
    expected = [Path("Default") / (canonical_file_name(d + ".png")) for d in DIRECTIONS]
    expected += [Path(kind) / d / (canonical_file_name(s + ".png")) for kind, states in [("Walk", WALK), ("Death", DEATH)] for d in DIRECTIONS for s in states]
    expected += [Path("Attack") / d / (canonical_file_name(state + ".png")) for d in ATTACK_ORDERS for state in ATTACK_STATES[d]]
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


def legs(frame):
    """Use colour only for landmarks; retain the complete original leg alpha.

    A padded convex envelope around jeans AND boots cannot punch material-shaped
    holes in a raised boot. Intersecting it with the original alpha preserves
    the real silhouette and the open space between the legs.
    """
    data = np.asarray(frame["image"])
    r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
    yy, xx = np.indices(r.shape)
    mask = data[:, :, 3] > 0
    blue = mask & (b > r * 1.35) & (b > g * 1.1) & (b > 45) & (yy > 55)
    counts = blue.sum(axis=1)
    waist = int(np.flatnonzero(counts >= max(4, counts.max() * .35))[0])
    waist_x = np.where(blue[waist:waist + 4])[1]
    center = float((waist_x.min() + waist_x.max()) / 2)
    boots = mask & (yy >= waist + 4) & (r > g * 1.27) & (g > r * .38) & (r > b * 1.45) & (r < 150) & (g < 105) & (b < 90)
    sy, sx = np.where(blue | boots)
    points = np.column_stack((sx, sy))
    hull = ConvexHull(points)
    envelope = Image.new("1", frame["image"].size)
    ImageDraw.Draw(envelope).polygon([tuple(map(int, point)) for point in points[hull.vertices]], fill=1)
    envelope = ndimage.binary_dilation(np.asarray(envelope), NEIGHBOURS, iterations=LEG_CONTOUR_MARGIN)
    region = mask & envelope & (yy >= waist - 2)
    below = mask & (yy >= waist + 12)
    tool_rectangle = np.zeros_like(mask)
    # Keep the held tool out of the leg layer. Locate its purple-grey steel
    # components outside the pelvis; vest highlights must not enlarge its box.
    steel = mask & (np.maximum.reduce((r, g, b)) > 65) & (np.maximum.reduce((r, g, b)) - np.minimum.reduce((r, g, b)) < 45)
    steel &= (b >= r * .97) & (b > g * 1.03) & (yy > 55) & (np.abs(xx - center) > 4)
    labels, count = ndimage.label(steel, NEIGHBOURS)
    pieces = []
    for label in range(1, count + 1):
        py, px = np.where(labels == label)
        if len(px) >= 3: pieces.append((float(px.mean()), px, py))
    if pieces:
        chosen = max(pieces, key=lambda piece: abs(piece[0] - center))
        tool = steel & (np.abs(xx - chosen[0]) < 12)
        ty, tx = np.where(tool)
        # Follow the rounded tool contour. A rectangle's empty lower corner
        # contains a raised boot in two south-west poses.
        tool_points = np.column_stack((tx, ty))
        tool_hull = ConvexHull(tool_points)
        tool_shape = Image.new("1", frame["image"].size)
        ImageDraw.Draw(tool_shape).polygon([tuple(map(int, point)) for point in tool_points[tool_hull.vertices]], fill=1)
        tool_shape = np.asarray(tool_shape)
        for padding in range(3, -1, -1):
            tool_rectangle = ndimage.binary_dilation(tool_shape, NEIGHBOURS, iterations=padding) if padding else tool_shape
            if not np.any(tool_rectangle & (blue | (boots & below))): break
        else: raise AssertionError("Tool contour intersects a source leg")
        region &= ~tool_rectangle
    # Separate the held tool before following each original lower-leg alpha
    # component. Some diagonal poses have a boot touching the hammer's edge.
    below &= ~tool_rectangle
    labels, _ = ndimage.label(below, NEIGHBOURS)
    retained = np.unique(labels[(blue | boots) & below])
    complete_feet = np.isin(labels, retained[retained != 0]) & below
    region |= complete_feet
    labels, _ = ndimage.label(region, NEIGHBOURS)
    retained = np.unique(labels[(blue | boots) & region])
    region &= np.isin(labels, retained[retained != 0])
    # Every opaque component of a lower leg/boot must survive, including its
    # dark shading, sole and outline. This caught the previous missing toes.
    assert not np.any(complete_feet & ~region), "Leg extraction clipped a source foot"
    assert not np.any(ndimage.binary_fill_holes(region) & ~region & mask), "Leg extraction punched a source hole"
    assert region.sum() > 200
    return region, center, waist


def walking(keys, sources, idle, order):
    _, placement = standing(idle)
    default_legs, default_x, default_y = legs(idle)
    yy = np.indices(default_legs.shape)[0]
    default_legs &= yy >= default_y + WAIST_OVERLAP
    scale = placement["scale"]
    crop_x, crop_y = idle["bounds"][:2]
    origin_x = placement["translation"][0] - crop_x * scale
    origin_y = placement["translation"][1] - crop_y * scale
    # Remove only the original legs. The helmet, face, torso, arms and hammer
    # are literally the same pixels as idle throughout this direction's cycle.
    upper = np.array(idle["image"])
    upper[default_legs] = 0
    upper = Image.fromarray(upper).crop(idle["bounds"])
    size = (round((idle["bounds"][2] - crop_x) * scale), BODY_HEIGHT)
    fixed = Image.new("RGBA", (FRAME_SIZE, FRAME_SIZE))
    fixed.paste(upper.resize(size, Image.Resampling.LANCZOS), tuple(placement["translation"]))
    fixed = opaque(fixed)
    target_x, target_y = origin_x + default_x * scale, origin_y + default_y * scale
    protection_y = int(target_y) - 12
    result = []
    for key in keys:
        frame = sources[key]
        region, waist_x, waist_y = legs(frame)
        lower = np.array(frame["image"])
        lower[~region] = 0
        # One identical uniform scale for all four poses, translating only
        # their pelvis onto the default body's fixed attachment point.
        x, y = target_x - waist_x * scale, target_y - waist_y * scale
        lower = Image.fromarray(lower).transform((FRAME_SIZE * 4, FRAME_SIZE * 4), Image.Transform.AFFINE,
            (1 / (scale * 4), 0, -x / scale, 0, 1 / (scale * 4), -y / scale), resample=Image.Resampling.BICUBIC)
        lower = opaque(lower.resize((FRAME_SIZE, FRAME_SIZE), Image.Resampling.LANCZOS))
        # A tiny enclosed transparent pixel in a boot becomes a much larger
        # dark ring when the uniform outline is applied. Repair only these
        # pinholes in the leg layer, away from the hands/tool and waist seam.
        data = np.array(lower)
        alpha = data[:, :, 3] > 0
        holes = ndimage.binary_fill_holes(alpha) & ~alpha
        labels, count = ndimage.label(holes, NEIGHBOURS)
        repair = np.zeros_like(alpha)
        for label in range(1, count + 1):
            region = labels == label
            ys = np.where(region)[0]
            if region.sum() <= MAX_LEG_PINHOLE_PIXELS and ys.min() >= target_y + 8: repair |= region
        if repair.any():
            nearest = ndimage.distance_transform_edt(~alpha, return_distances=False, return_indices=True)
            data[repair] = data[nearest[0][repair], nearest[1][repair]]
            lower = Image.fromarray(data)
        canvas = Image.alpha_composite(lower, fixed)
        assert np.all(np.asarray(canvas)[:, :, 3][np.asarray(lower)[:, :, 3] > 0] == 255), "Composite lost a leg pixel"
        phase = order.index(key.stem)
        bob = -WALK_BODY_BOB if phase % 2 else 0
        if bob:
            shifted = Image.new("RGBA", canvas.size)
            shifted.paste(canvas, (0, bob))
            canvas = shifted
        result.append((key, canvas, dict(scale=scale, sourceOrigin=[x, y], pivot=placement["pivot"],
            upperBodySource="Default/" + key.parts[1] + ".png", bodyBobPixels=bob,
            completeSourceFeet=True, newSourceLegHoles=0, repairedLegPinholes=int(repair.sum()),
            protectedUpperBodyRows=protection_y, waistTarget=[target_x, target_y],
            transformPolicy="identical default upper body; one direction-wide leg scale and fixed pelvis; integer-only step bob")))
    return result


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


def attack_sequence(sources, direction):
    idle = sources[Path("Default") / (canonical_file_name(direction + ".png"))]
    first = sources[Path("Attack") / direction / "First.png"]
    def support(frame):
        data = np.asarray(frame["image"])
        mask = data[:, :, 3] > 0
        if direction in ATTACK_WEIGHTS:
            # In these four supplied sets the hammer stays ABOVE both soles.
            # Use their actual complete alpha, including dark toe/sole ink;
            # a brown-colour estimate can mistake a forearm for a second boot
            # or silently omit the darker front foot.
            ys, xs = np.where(mask)
            feet_x = xs[ys >= ys.max() - 12]
            return float((feet_x.min() + feet_x.max()) / 2), int(ys.max())
        if direction in ("South", "NorthEast"):
            # Use colour solely to locate both boots; never cut or replace any
            # part of a leg. South's Sixth has the hammer below the feet;
            # NorthEast also needs both soles through its backward step.
            r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
            yy = np.indices(mask.shape)[0]
            blue = mask & (b > r * 1.35) & (b > g * 1.1) & (b > 45) & (yy > 55)
            counts = blue.sum(axis=1)
            waist = int(np.flatnonzero(counts >= max(4, counts.max() * .35))[0])
            boots = mask & (yy >= waist + 4) & (r > g * 1.27) & (g > r * .38) & (r > b * 1.45) & (r < 150) & (g < 105) & (b < 90)
            labels, count = ndimage.label(boots, NEIGHBOURS)
            pieces = sorted(range(1, count + 1), key=lambda label: int((labels == label).sum()), reverse=True)[:2]
            assert len(pieces) == 2 and all((labels == label).sum() >= 12 for label in pieces), "Both boot landmarks must be intact"
            boots = np.isin(labels, pieces)
            soles = mask & ndimage.binary_dilation(boots, NEIGHBOURS, iterations=2 if direction == "NorthEast" else 1)
            yy, xx = np.where(soles)
            return float((xx.min() + xx.max()) / 2), int(yy.max())
        yy, xx = np.where(mask)
        xs = xx[yy >= yy.max() - 12]
        return float((xs.min() + xs.max()) / 2), int(yy.max())
    def helmet_width(frame, top, bottom):
        data = np.asarray(frame["image"])
        r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
        yy = np.indices(r.shape)[0]
        mask = (data[:, :, 3] > 0) & (r > 110) & (g > r * .64) & (b < r * .4) & (yy >= top) & (yy < bottom)
        xs = np.where(mask)[1]
        return int(xs.max() - xs.min() + 1)
    _, placement = standing(idle)
    if direction in ATTACK_WEIGHTS:
        # The first preparation is upright and has no overhead tool. Its
        # helmet-to-sole stature is the honest body measurement, unlike the
        # total bounds of the raised hammer. Keep this ONE proportional scale
        # throughout the entire swing: no breathing heads or stretched calves.
        scale = BODY_HEIGHT / (support(first)[1] - first["bounds"][1] + 1)
    elif direction == "East":
        scale = placement["scale"] * helmet_width(idle, 0, 35) / helmet_width(first, 30, 55)
    else:
        # Measure the complete gold helmet, including its amber shadow, rather
        # than only the bright highlight. Use one scale for the entire swing;
        # neither the head nor the legs are cut out or stretched independently.
        def full_helmet_width(frame):
            data = np.asarray(frame["image"])
            r, g, b = np.moveaxis(data[:, :, :3].astype(float), -1, 0)
            yy = np.indices(r.shape)[0]
            helmet_bottom = 70 if direction == "NorthEast" else 47
            mask = (data[:, :, 3] > 0) & (r > 70) & (g > r * .5) & (b < g * .65) & (yy < helmet_bottom)
            labels, _ = ndimage.label(mask)
            label = 1 + np.bincount(labels.ravel())[1:].argmax()
            xs = np.where(labels == label)[1]
            return int(xs.max() - xs.min() + 1)
        authored = [sources[Path("Attack") / direction / (canonical_file_name(s + ".png"))] for s in dict.fromkeys(ATTACK_ORDERS[direction])]
        scale = placement["scale"] * full_helmet_width(idle) / float(np.median([full_helmet_width(f) for f in authored]))
    if direction in ("South", "NorthEast"):
        # The supplied upright preparation pose is shorter but has relatively
        # long legs. Cap helmet matching at the existing standing body height.
        # One proportional scale is shared by every pose, including the crouch.
        scale = min(scale, BODY_HEIGHT / (support(first)[1] - first["bounds"][1] + 1))
    idle_x, _ = support(idle)
    target_x = placement["translation"][0] + (idle_x - idle["bounds"][0]) * placement["scale"] + 64
    foot_padding = ATTACK_FOOT_PADDING[direction]
    target_y = ATTACK_SIZE[1] - foot_padding
    result = []
    for state in ATTACK_STATES[direction]:
        key = Path("Attack") / direction / (canonical_file_name(state + ".png"))
        frame = sources[key]
        anchor_x, anchor_y = support(frame)
        x, y = target_x - anchor_x * scale, target_y - anchor_y * scale
        canvas = frame["image"].transform((ATTACK_SIZE[0] * 4, ATTACK_SIZE[1] * 4), Image.Transform.AFFINE,
            (1 / (scale * 4), 0, -x / scale, 0, 1 / (scale * 4), -y / scale), resample=Image.Resampling.BICUBIC)
        canvas = opaque(canvas.resize(ATTACK_SIZE, Image.Resampling.LANCZOS))
        source_contact = ATTACK_SOURCE_CONTACTS[direction]
        contact = [x + source_contact[0] * scale, y + source_contact[1] * scale]
        result.append((key, canvas, dict(scale=scale, sourceOrigin=[x, y], pivot=[.5, foot_padding / ATTACK_SIZE[1]],
            hammerContactPixel=contact if state == ATTACK_CONTACTS[direction] else None,
            **(dict(sourceBootSupport=[anchor_x, anchor_y], groundBaselineY=target_y) if direction in ("South", "NorthEast") or direction in ATTACK_WEIGHTS else {}),
            transformPolicy="one shared attack scale, original complete anatomy, planted support point, padded canvas at unchanged PPU")))
    return result


def install_attacks(metrics):
    """Install exported poses and their exact hammer coordinates, preserving
    all unrelated prefab components and the four already configured cycles."""
    prefab = ASSET / "Prefabs/Player.prefab"
    text = prefab.read_text(encoding="utf-8-sig")
    enum_order = ("North", "NorthEast", "East", "SouthEast", "South", "SouthWest", "West", "NorthWest")
    for direction, weights in PLAYBACK_ATTACK_WEIGHTS.items():
        order = ATTACK_ORDERS[direction]
        assert len(weights) == len(order) + 2
        keys = [Path("Default") / (canonical_file_name(direction + ".png"))] + [Path("Attack") / direction / (canonical_file_name(state + ".png")) for state in order]
        keys += keys[:1]
        poses = "    attack:\n" + "".join("    - {fileID: 21300000, guid: " + metrics[key]["guid"] + ", type: 3}\n" for key in keys)
        poses += "    attackFrameWeights:\n" + "".join(f"    - {weight:g}\n" for weight in weights)
        contact_index = 1 + order.index(ATTACK_CONTACTS[direction])
        contact = metrics[Path("Attack") / direction / (canonical_file_name(ATTACK_CONTACTS[direction] + ".png"))]["hammerContactPixel"]
        poses += f"    attackContactFrame: {contact_index}\n    attackContactPixel: {{x: {contact[0]:.6f}, y: {contact[1]:.6f}}}\n"
        # These left-facing and diagonal poses are foreshortened. Cover their
        # modest forward arc as well as the actual drawn head; never shift the
        # projectile origin away from the head itself.
        old_block = text.split('  - direction: '+str(enum_order.index(direction))+'\n',1)[1].split('  - direction: ',1)[0]
        old_sweep = re.search(r'    meleeSweepBlend: ([^\n]+)', old_block)
        sweep = ("0.5" if direction in ("SouthWest", "NorthWest", "SouthEast") else "0") if direction in ATTACK_WEIGHTS else (old_sweep[1] if old_sweep else "0")
        poses += "    meleeSweepBlend: " + sweep + "\n"
        pattern = r"(  - direction: " + str(enum_order.index(direction)) + r"\n(?:(?!  - direction:|--- !u!).)*?)    attack:.*?(?=    idleHammerPixel:)"
        text, count = re.subn(pattern, lambda m: m[1] + poses, text, count=1, flags=re.S)
        assert count == 1, (direction, "Missing PlayerAnimator direction")
    prefab.write_text(text, encoding="utf-8")


def write_meta(path, pivot=None):
    meta = Path(str(path) + ".meta")
    texture_limit = (1 << (max(Image.open(path).size) - 1).bit_length()) if path.is_file() else FRAME_SIZE
    identity = path.relative_to(ROOT).as_posix()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/player-unified-v1/" + identity).hex
    if meta.exists():
        original_meta = meta.read_text()
        guid = re.search(r"^guid: ([0-9a-f]+)$", original_meta, re.M)[1]
        if path.is_file():
            # Preserve Unity's expanded metadata, platform settings and sprite
            # IDs. A rerun must not rewrite an already correct importer.
            updated = original_meta
            settings = dict(enableMipMap=0, filterMode=0, maxTextureSize=texture_limit,
                spritePixelsToUnits=FRAME_SIZE, alignment=9, textureCompression=0)
            for field, value in settings.items():
                def replace_setting(match):
                    return match[0] if float(match[2]) == value else match[1] + str(value)
                updated = re.sub(r"^(\s*" + field + r": )([-\d.]+)$", replace_setting, updated, flags=re.M)
            found = re.search(r"spritePivot: \{x: ([-\d.]+), y: ([-\d.]+)\}", updated)
            if found and not np.allclose([float(found[1]), float(found[2])], pivot, rtol=0, atol=1e-6):
                updated = updated[:found.start()] + f"spritePivot: {{x: {pivot[0]:.9f}, y: {pivot[1]:.9f}}}" + updated[found.end():]
            if updated != original_meta: meta.write_text(updated, encoding="utf-8")
            return guid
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
  maxTextureSize: {texture_limit}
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
    maxTextureSize: {texture_limit}
    textureFormat: -1
    textureCompression: 0
    overridden: 0
"""
    meta.write_text(text, encoding="utf-8")
    return guid


def previews(frames, sources, review, walk_orders):
    for kind, states in [("Default", [None]), ("Walk", WALK), ("Death", DEATH)]:
        columns = len(states)
        sheet = Image.new("RGB", (columns * 272, len(DIRECTIONS) * 150 + 24), (52, 55, 58))
        draw = ImageDraw.Draw(sheet)
        draw.text((4, 4), kind + " | source / unified | native pixel size", fill="white")
        for row, direction in enumerate(DIRECTIONS):
            for col, state in enumerate(states):
                key = Path(kind) / (canonical_file_name(direction + ".png")) if state is None else Path(kind) / direction / (canonical_file_name(state + ".png"))
                x, y = col * 272 + 4, row * 150 + 24
                draw.text((x, y), direction + ("" if state is None else "/" + state), fill="white")
                original = sources[key]["original"]
                sheet.paste(original, (x, y + 16), original)
                sheet.paste(frames[key], (x + 136, y + 16), frames[key])
        sheet.save(review / (canonical_file_name(kind.lower() + "-Comparison.png")))
    for kind, states in [("Walk", WALK), ("Death", DEATH)]:
        pages = []
        for phase, state in enumerate(states):
            page = Image.new("RGB", (4 * 256, 2 * 276), (52, 55, 58)); draw = ImageDraw.Draw(page)
            for i, direction in enumerate(DIRECTIONS):
                pose = walk_orders[direction][phase] if kind == "Walk" else state
                key = Path(kind) / direction / (canonical_file_name(pose + ".png"))
                x, y = i % 4 * 256, i // 4 * 276
                draw.text((x + 4, y + 2), direction, fill="white")
                im = frames[key].resize((256, 256), Image.Resampling.NEAREST)
                page.paste(im, (x, y + 20), im)
            pages.append(page)
        duration = [125] * len(states)
        if kind == "Walk": duration = [120, 130, 120, 130]
        if kind == "Death": duration[-1] = 900
        pages[0].save(review / (canonical_file_name(kind.lower() + "-preview.gif")), save_all=True,
            append_images=pages[1:], duration=duration, loop=0, disposal=2)
    sheet = Image.new("RGB", (4 * 512, 2 * 240), (52, 55, 58)); draw = ImageDraw.Draw(sheet)
    pages = []
    idle = Image.new("RGBA", ATTACK_SIZE); idle.paste(frames[Path("Default/East.png")], (64, 64))
    images = [idle] + [frames[Path("Attack/East") / (canonical_file_name(state + ".png"))] for state in ATTACK] + [idle]
    for i, state in enumerate(ATTACK):
        key = Path("Attack/East") / (canonical_file_name(state + ".png")); x, y = (i % 4) * 512, (i // 4) * 240
        draw.text((x + 4, y + 4), state + " | source / unified", fill="white")
        sheet.paste(sources[key]["original"], (x, y + 30), sources[key]["original"])
        sheet.paste(frames[key], (x + 192, y + 30), frames[key])
    sheet.save(review / "AttackComparison.png")
    for sprite in images:
        page = Image.new("RGB", (512, 384), (52, 55, 58))
        sprite = sprite.resize(page.size, Image.Resampling.NEAREST); page.paste(sprite, (0, 0), sprite); pages.append(page)
    pages[0].save(review / "AttackPreview.gif", save_all=True, append_images=pages[1:],
        duration=[300, 60, 60, 60, 60, 60, 120, 100, 300], loop=0, disposal=2)
    for direction, order in ATTACK_ORDERS.items():
        if direction == "East": continue  # Keep the existing East review artifacts unchanged.
        sheet = Image.new("RGB", (4 * 512, 2 * 240), (52, 55, 58)); draw = ImageDraw.Draw(sheet)
        for i, state in enumerate(ATTACK_STATES[direction]):
            key = Path("Attack") / direction / (canonical_file_name(state + ".png")); x, y = i % 4 * 512, i // 4 * 240
            draw.text((x + 4, y + 4), state + " | source / unified", fill="white")
            sheet.paste(sources[key]["original"], (x, y + 30), sources[key]["original"])
            sheet.paste(frames[key], (x + 192, y + 30), frames[key])
        sheet.save(review / (canonical_file_name("attack-" + direction.lower() + "-Comparison.png")))
        idle = Image.new("RGBA", ATTACK_SIZE); idle.paste(frames[Path("Default") / (canonical_file_name(direction + ".png"))], (64, ATTACK_SIZE[1] - ATTACK_FOOT_PADDING[direction] - BASELINE))
        images = [idle] + [frames[Path("Attack") / direction / (canonical_file_name(s + ".png"))] for s in order] + [idle]
        if direction in PLAYBACK_ATTACK_WEIGHTS:
            weights = PLAYBACK_ATTACK_WEIGHTS[direction]
            contact = 1 + order.index(ATTACK_CONTACTS[direction])
            durations = [round(280 * w / sum(weights[:contact])) for w in weights[:contact]] + [200]
            durations += [round(160 * w / sum(weights[contact + 1:])) for w in weights[contact + 1:]]
            # A pause at rest is only for the repeating review, never gameplay.
            durations[0] += 350
            durations[-1] += 350
            storyboard = Image.new("RGB", (256 * len(images), 218), (52, 55, 58))
            draw = ImageDraw.Draw(storyboard)
            for i, sprite in enumerate(images):
                draw.text((i * 256 + 4, 4), ("Default" if i in (0, len(images)-1) else order[i-1]) + (" CONTACT" if i == contact else ""), fill="white")
                storyboard.paste(sprite, (i * 256, 24), sprite)
            storyboard.save(review / (canonical_file_name("attack-" + direction.lower() + "-sequence.png")))
        else:
            durations = [300, 56, 56, 56, 56, 56, 120, 112, 300]
        pages = []
        for sprite in images:
            page = Image.new("RGB", (512, 384), (52, 55, 58))
            sprite = sprite.resize(page.size, Image.Resampling.NEAREST); page.paste(sprite, (0, 0), sprite); pages.append(page)
        pages[0].save(review / (canonical_file_name("attack-" + direction.lower() + "-preview.gif")), save_all=True,
            append_images=pages[1:], duration=durations, loop=0, disposal=2)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--review", type=Path, default=REVIEW)
    parser.add_argument("--install-attacks", action="store_true", help="Install all eight completed directional cycles on the Player prefab.")
    args = parser.parse_args()
    paths = source_frames()
    original_hashes = {path: digest(path) for path in SOURCE.rglob("*") if path.is_file()}
    sources = {key: load(path) for key, path in paths.items()}
    readme = ASSET / "README.md"
    text = readme.read_text(encoding="utf-8-sig")
    listed = [canonical(s) for s in re.findall(r'src="\./(?:SourceSpriteFrames|SpriteFrames)/([^\"]+\.png)"', text)]
    registered = {d.lower() for d in ATTACK_ORDERS}
    deferred_attacks = sorted({Path(key).parts[1] for key in listed if key.startswith("attack/") and Path(key).parts[1] not in registered})
    listed = [key for key in listed if not key.startswith("attack/") or Path(key).parts[1] in registered]
    expected = {canonical(k.as_posix()) for k in paths}
    assert set(listed).issubset(expected), "README references a missing registered frame"
    assert {k for k in listed if not k.startswith("attack/")} == {k for k in expected if not k.startswith("attack/")}, "README/source coverage mismatch"
    for direction, order in ATTACK_ORDERS.items():
        heading = re.sub(r'(?<!^)(?=[A-Z])', '-', direction).lower()
        section = re.search(r'### Attack ' + heading + r'(?=\s|\()(.*?)(?=\n### |\Z)', text, re.S | re.I)
        assert section, (direction, "Missing attack declaration")
        sequence = re.findall(r'src="\./(?:SourceSpriteFrames|SpriteFrames)/Attack/' + direction + r'/([^"/]+)\.png"', section[1], re.I)
        # Repeated contact pictures describe its hold time, not extra hit events.
        sequence = [s for i, s in enumerate(sequence) if i == 0 or s != sequence[i - 1]]
        assert sequence == list(order), (direction, "README/runtime attack order mismatch", sequence)
    walk_orders = {}
    for direction in DIRECTIONS:
        order = []
        for key in listed:
            if key.startswith("walk/" + direction.lower() + "/"):
                name = next(s for s in WALK if s.lower() == Path(key).stem)
                if name not in order: order.append(name)
        assert len(order) == 4, (direction, order)
        walk_orders[direction] = order
    reference_light = float(np.median([sources[Path("Default") / (canonical_file_name(d + ".png"))]["light"] for d in DIRECTIONS]))
    staged, metrics = {}, {}
    for direction in DIRECTIONS:
        idle = sources[Path("Default") / (canonical_file_name(direction + ".png"))]
        for kind, states in [("Default", [None]), ("Walk", WALK), ("Death", DEATH)]:
            keys = [Path(kind) / (canonical_file_name(direction + ".png"))] if kind == "Default" else [Path(kind) / direction / (canonical_file_name(s + ".png")) for s in states]
            light_frames = keys[:1] if kind == "Death" else keys
            light = float(np.median([sources[k]["light"] for k in light_frames]))
            sequence_gain = float(np.clip(reference_light / light, .88, 1.12))
            if kind == "Death": placements = falling(keys, sources, idle)
            elif kind == "Walk": placements = walking(keys, sources, idle, walk_orders[direction])
            else: placements = [(k, *standing(sources[k])) for k in keys]
            for key, canvas, placement in placements:
                gain = sequence_gain
                if kind != "Death":
                    # The complete upright cycle must share exposure as well as
                    # geometry. A separately measured walk gain makes faces flash.
                    gain = float(np.clip(reference_light / idle["light"], .88, 1.12))
                    gain *= float(np.clip(reference_light / (idle["light"] * gain), .97, 1.03))
                staged[key] = (canvas, gain)
                metrics[key] = dict(path=key.as_posix(), sourcePath=paths[key].relative_to(SOURCE).as_posix(),
                    sourceSha256=sources[key]["sha256"], sourceBounds=list(sources[key]["bounds"]), **placement)
    for direction, order in ATTACK_ORDERS.items():
        light_states = ["First"] if direction == "East" else list(dict.fromkeys(order))
        light = float(np.median([sources[Path("Attack") / direction / (canonical_file_name(s + ".png"))]["light"] for s in light_states]))
        attack_gain = float(np.clip(reference_light / light, .88, 1.12))
        for key, canvas, placement in attack_sequence(sources, direction):
            staged[key] = (canvas, attack_gain)
            metrics[key] = dict(path=key.as_posix(), sourcePath=paths[key].relative_to(SOURCE).as_posix(),
                sourceSha256=sources[key]["sha256"], sourceBounds=list(sources[key]["bounds"]), **placement)
    palette = learn_palette([staged[k] for k in staged if k.parts[0] == "Default"], OUTLINE)
    frames = {}
    for key, (canvas, gain) in staged.items():
        result, color_metrics = finish(canvas, gain, palette, OUTLINE)
        metrics[key].update(color_metrics)
        metrics[key].update(validate(result, canvas, palette, OUTLINE))
        frames[key] = result
    for direction in DIRECTIONS:
        idle = np.asarray(frames[Path("Default") / (canonical_file_name(direction + ".png"))])
        for pose in WALK:
            key = Path("Walk") / direction / (canonical_file_name(pose + ".png"))
            data = np.asarray(frames[key])
            bob = metrics[key]["bodyBobPixels"]
            stop = metrics[key]["protectedUpperBodyRows"]
            assert np.array_equal(idle[2:stop], data[2 + bob:stop + bob]), (key, "Upper body changed during walking")
            assert metrics[key]["opaqueComponents"] == 1, (key, "Detached sprite fragment")
            metrics[key]["upperBodyStable"] = True
    OUTPUT.mkdir(parents=True, exist_ok=True)
    args.review.mkdir(parents=True, exist_ok=True)
    for key, image in frames.items():
        path = OUTPUT / key; path.parent.mkdir(parents=True, exist_ok=True)
        image.save(path)
        metrics[key]["guid"] = write_meta(path, metrics[key]["pivot"])
        metrics[key]["outputSha256"] = digest(path)
    for folder in [OUTPUT] + sorted(p for p in OUTPUT.rglob("*") if p.is_dir()): write_meta(folder)
    if args.install_attacks: install_attacks(metrics)
    previews(frames, sources, args.review, walk_orders)
    report = dict(frameCount=len(frames), frameSize=[128, 128], attackFrameSize=list(ATTACK_SIZE), pixelsPerUnit=128,
        attackContactFrame="Sixth", outlinePixels=OUTLINE, outlineColor=list(STROKE),
        attackOrders=ATTACK_ORDERS, attackContactFrames=ATTACK_CONTACTS,
        attackFrameWeights=PLAYBACK_ATTACK_WEIGHTS,
        outlineMetric="exact inward 8-neighbour rings; no expansion, limb warping or lost silhouette",
        baselineY=BASELINE, referenceBodyHeight=BODY_HEIGHT, palette=[list(STROKE)] + palette.tolist(),
        importSettings=dict(filter="Point", maxTextureSize=128, pixelsPerUnit=128, compression="None", mipmaps=False),
        walkOrders=walk_orders, sourceFilesUnchanged=True,
        deferredSourceAttackDirections=deferred_attacks,
        frames=[metrics[key] for key in sorted(metrics)])
    (args.review / "Manifest.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    assert all(digest(path) == previous for path, previous in original_hashes.items()), "Source changed"
    assert len(list(OUTPUT.rglob("*.png"))) == len(paths)
    print(f"PASS: {len(paths)} frames, 128 PPU, shared palette, exact 2px outlines; source files unchanged.")
    print("Output:", OUTPUT)
    print("Review:", args.review)
    if deferred_attacks: print("Source-only attack directions left unchanged:", ", ".join(deferred_attacks))


if __name__ == "__main__":
    main()
