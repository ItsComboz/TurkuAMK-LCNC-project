"""Extract original pixels; never resize or overwrite Background.jpg.

Requires Pillow. Run from any directory with Python 3.
The SVG is a portable SMIL preview; Unity animates the same layers in C#.
"""
from AssetNaming import file_name as canonical_file_name
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageChops, ImageOps
import base64
import hashlib
import json
import math
import uuid
import argparse
from collections import deque

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--svg", type=Path, help="Optionally export an SVG preview to this explicit path")
options = parser.parse_args()

ROOT = Path(__file__).resolve().parents[1]
ART = ROOT / "Assets/MainMenu"
OUT = ART / "Layers"
OUT.mkdir(exist_ok=True)
source = Image.open(ART / "Art/Background.jpg").convert("RGBA")
W, H = source.size
assert (W, H) == (1672, 941), "Update source coordinates before using different artwork."
plate = Image.new("RGBA", source.size)
layers = []


def guid(name):
    return uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/main-menu/" + name).hex


def meta(path, texture=False, folder=False, smooth=False):
    target = Path(str(path) + ".meta")
    if target.exists():
        if texture and smooth:
            # Keep GUIDs, and preserve the original RGB in transparent texels.
            text = target.read_text()
            text = text.replace("filterMode: 1", "filterMode: 0")
            text = text.replace("alphaIsTransparency: 1", "alphaIsTransparency: 0")
            target.write_text(text, encoding="utf-8")
        return
    text = "fileFormatVersion: 2\nguid: " + guid(path.name) + "\n"
    if folder:
        text += "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n"
    elif texture:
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
  maxTextureSize: 2048
  textureType: 8
  textureShape: 1
  spriteMode: 1
  spriteMeshType: 1
  spritePixelsToUnits: 100
  spritePivot: {x: 0.5, y: 0.5}
  alphaUsage: 1
  alphaIsTransparency: 1
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    textureFormat: -1
    textureCompression: 0
    overridden: 0
"""
    else:
        text += "DefaultImporter:\n  externalObjects: {}\n"
    if texture and smooth:
        text = text.replace("filterMode: 1", "filterMode: 0")
        text = text.replace("alphaIsTransparency: 1", "alphaIsTransparency: 0")
    target.write_text(text, encoding="utf-8")


def save(name, image, box, kind):
    path = OUT / (canonical_file_name(name + ".png"))
    image.save(path)
    meta(path, texture=True, smooth=True)
    x, y, right, bottom = box
    layers.append(dict(name=name, x=x, y=y, width=right-x, height=bottom-y, kind=kind))


def restore_behind(core):
    """Extend nearest unobstructed edge colors beneath subpixel moving cutouts."""
    box = core.getbbox()
    queue = deque()
    neighbors = ((-1, 0), (1, 0), (0, -1), (0, 1))
    for y in range(box[1], box[3]):
        for x in range(box[0], box[2]):
            if not core.getpixel((x, y)):
                continue
            for dx, dy in neighbors:
                if not core.getpixel((x + dx, y + dy)):
                    plate.putpixel((x, y), source.getpixel((x + dx, y + dy)))
                    queue.append((x, y))
                    break
    while queue:
        x, y = queue.popleft()
        for dx, dy in neighbors:
            point = (x + dx, y + dy)
            if core.getpixel(point) and not plate.getpixel(point)[3]:
                plate.putpixel(point, plate.getpixel((x, y)))
                queue.append(point)


def cutout(name, points, kind):
    mask = Image.new("L", source.size)
    ImageDraw.Draw(mask).polygon(points, fill=255)
    # Keep the JPEG edge pixels, rather than generating new character artwork.
    mask = mask.filter(ImageFilter.MaxFilter(5))
    silhouette = mask.copy()
    box = mask.getbbox()
    # Feather local body patches into the untouched original. Held
    # objects below get an opaque core and their own narrow restoration plate.
    mask = mask.filter(ImageFilter.MinFilter(9)).filter(ImageFilter.GaussianBlur(2))
    if kind == 2:
        chest = Image.new("L", source.size)
        for y in range(721, 790):
            for x in range(1163, 1261):
                # An opaque torso core makes breathing visible; feather only
                # its edges rather than attenuating the whole moving patch.
                wx = min(1, (x - 1162) / 12, (1261 - x) / 12)
                wy = min(1, (y - 720) / 12, (790 - y) / 12)
                wx = wx * wx * (3 - 2 * wx)
                wy = wy * wy * (3 - 2 * wy)
                chest.putpixel((x, y), round(255 * wx * wy))
        mask = ImageChops.multiply(mask, chest)
        # Restore only the moving forearms, fingers and hammer. Their opaque
        # cutouts cover this plate exactly at rest, while the face stays original.
        held = Image.new("L", source.size)
        draw = ImageDraw.Draw(held)
        draw.polygon([(1153,732),(1170,728),(1187,734),(1189,744),
            (1198,750),(1206,756),(1206,773),(1200,779),(1180,779),
            (1174,770),(1160,768),(1151,757),(1149,746)], fill=255)
        draw.polygon([(1247,730),(1259,730),(1262,736),(1274,739),
            (1283,743),(1287,758),(1282,769),(1272,773),(1258,766),
            (1249,754)], fill=255)
        draw.polygon([(1200,756),(1255,746),(1284,745),(1317,736),
            (1314,718),(1323,713),(1348,710),(1355,737),(1362,746),
            (1362,769),(1350,777),(1327,774),(1321,760),(1283,767),
            (1260,768),(1200,778)], fill=255)
        held = ImageChops.multiply(held.filter(ImageFilter.MaxFilter(5)), silhouette)
        restore_behind(held)
        fringe = held.filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.GaussianBlur(1))
        mask = ImageChops.lighter(mask, ImageChops.lighter(held, fringe))
    sprite = source.copy()
    sprite.putalpha(mask)
    save(name, sprite.crop(box), box, kind)


# Clouds need clean sky underneath and no blue matte in their moving edges.
cloud_boxes = [("cloud-left", (0, 24, 264, 108)),
               ("cloud-right", (836, 24, 1170, 108))]
for name, box in cloud_boxes:
    cloud = Image.new("RGBA", (box[2] - box[0], box[3] - box[1]))
    sample_columns = (range(270, 302) if name == "cloud-left" else
                      list(range(810, 834)) + list(range(1174, 1198)))
    sky_rows = []
    for y in range(box[1] - 3, box[3] + 3):
        samples = [source.getpixel((x, y)) for x in sample_columns]
        sky_rows.append(tuple(sum(p[c] for p in samples) / len(samples) for c in range(3)))
    for y in range(box[1], box[3]):
        row = y - box[1]
        sky = tuple(round(sum(p[c] for p in sky_rows[row:row + 7]) / 7) for c in range(3))
        for x in range(box[0], box[2]):
            original = source.getpixel((x, y))[:3]
            delta = max(abs(original[c] - sky[c]) for c in range(3))
            # Ignore only JPEG noise. Keep the original opaque cloud interior;
            # unmatte the narrow antialiased edge against its estimated sky.
            alpha = min(255, round(max(0, delta - 4) / 45 * 255))
            if alpha:
                # Enough coverage to represent every channel without clipping.
                minimum = max((original[c] - sky[c]) / (255 - sky[c])
                              if original[c] >= sky[c] else
                              (sky[c] - original[c]) / sky[c] for c in range(3))
                alpha = max(alpha, math.ceil(minimum * 255))
                rgb = tuple(max(0, min(255, round(sky[c] +
                            (original[c] - sky[c]) * 255 / alpha))) for c in range(3))
                cloud.putpixel((x - box[0], row), (*rgb, alpha))
            plate.putpixel((x, y), (*sky, 255))
    sprite_box = box
    if name == "cloud-left":
        # The source clips this cloud at the left edge. Continue its original
        # pixels off-canvas so a straight crop edge never drifts into view.
        extended = Image.new("RGBA", (cloud.width * 2, cloud.height))
        extended.paste(ImageOps.mirror(cloud), (0, 0))
        extended.paste(cloud, (cloud.width, 0))
        sprite_box = (-cloud.width, box[1], box[2], box[3])
        cloud = extended
    save(name, cloud, sprite_box, 1)

# Original foreground pixels cover drifting clouds, including the crane's
# open framework. Dark blue/black outlines can have the same hue as the sky;
# only bright sky is transparent, so clouds cannot cut through those outlines.
foreground = source.crop((0, 0, W, 108))
foreground_mask = Image.new("L", foreground.size)
for y in range(foreground.height):
    for x in range(W):
        r, g, b, _ = source.getpixel((x, y))
        in_cloud = any(box[0] <= x < box[2] and box[1] <= y < box[3]
                       for _, box in cloud_boxes)
        is_sky = b > 205 and g > 112 and r > 30 and b > r * 1.5 and b > g * 1.3
        if not in_cloud and not is_sky:
            foreground_mask.putpixel((x, y), 255)
# Keep sky transparent right up to each silhouette, including framework holes.
foreground.putalpha(foreground_mask)
# Regression samples on the crane and rebar's dark outlines, previously
# mistaken for blue sky. Their original edge pixels must fully cover clouds.
for point in [(463, 0), (567, 26), (623, 65), (1378, 65), (1416, 107)]:
    assert foreground.getpixel(point) == source.getpixel(point), "Structure outline clipped as sky"
foreground.save(OUT / "CloudForeground.png")
meta(OUT / "CloudForeground.png", texture=True, smooth=True)

cutout("horse", [(1148,835),(1148,810),(1159,790),(1156,775),(1149,759),
    (1152,739),(1166,712),(1179,699),(1174,688),(1182,678),(1190,674),
    (1191,663),(1204,657),(1210,642),(1227,634),(1242,637),(1247,651),
    (1257,656),(1260,669),(1251,675),(1255,683),(1268,688),(1278,691),
    (1279,702),(1269,708),(1258,708),(1258,728),(1265,738),(1277,742),
    (1285,750),(1314,744),(1314,718),(1330,711),(1350,712),(1356,737),
    (1362,750),(1362,773),(1344,779),(1326,770),(1324,759),(1286,767),
    (1270,777),(1258,775),(1256,794),(1266,808),(1270,831),(1262,838),
    (1231,836),(1226,830),(1223,813),(1216,799),(1207,790),(1197,807),
    (1196,831),(1190,838)], 2)
cutout("generator", [(552,859),(551,797),(560,786),(577,782),(579,775),
    (640,774),(648,780),(663,782),(674,790),(679,854),(670,866),(557,866)],
    3)

plate.save(OUT / "Restoration.png")
meta(OUT / "Restoration.png", texture=True)
meta(OUT, folder=True)
layout = ART / "MainMenuBackgroundLayout.json"
layout.write_text(json.dumps(dict(width=W, height=H, layers=layers), indent=2) + "\n")
meta(layout)

# Small separate pixel sprites, shared by both emitters and the SVG.
smoke = Image.new("RGBA", (16, 16))
draw = ImageDraw.Draw(smoke)
draw.rectangle((4, 0, 10, 15), fill=(171, 165, 151, 140))
draw.rectangle((0, 4, 15, 10), fill=(171, 165, 151, 140))
draw.rectangle((3, 3, 12, 12), fill=(171, 165, 151, 180))
smoke.save(OUT / "Smoke.png")
meta(OUT / "Smoke.png", texture=True, smooth=True)
glow = Image.new("RGBA", (32, 32))
for y in range(32):
    for x in range(32):
        radius = math.hypot((x // 2 * 2 - 15) / 16, (y // 2 * 2 - 15) / 16)
        glow.putpixel((x, y), (255, 255, 255, round(255 * max(0, 1-radius) ** 2)))
glow.save(OUT / "Glow.png")
meta(OUT / "Glow.png", texture=True)


def uri(path):
    mime = "image/jpeg" if path.suffix == ".jpg" else "image/png"
    return "data:" + mime + ";base64," + base64.b64encode(path.read_bytes()).decode()


def picture(path, x, y, width, height, extra="", animation=""):
    return (f'<image x="{x}" y="{y}" width="{width}" height="{height}" '
            f'href="{uri(path)}" {extra}>{animation}</image>')


svg = [f'''<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"
 width="1920" height="1080" viewBox="0 0 {W} {H}" preserveAspectRatio="xMidYMid meet" style="width:100%;height:100%;background:#18212b">
<title>Työmaan hillitty animoitu päävalikkotausta</title>
<style>image {{image-rendering:pixelated}} @media(prefers-reduced-motion:reduce) {{ .ambient {{display:none}} }}</style>
<defs><clipPath id="frame"><rect width="{W}" height="{H}"/></clipPath></defs>
<g clip-path="url(#frame)">''', picture(ART / "Background.jpg", 0, 0, W, H),
    '<g class="ambient">', picture(OUT / "Restoration.png", 0, 0, W, H)]
for layer in layers:
    name = layer["name"]
    animation = ""
    if layer["kind"] == 1:
        # A full loop takes minutes; duplicate the strip for an invisible wrap.
        duration = 1800 if name == "cloud-left" else 2400
        svg.append(f'<g><animateTransform attributeName="transform" type="translate" values="0 0;{W} 0" dur="{duration}s" repeatCount="indefinite"/>')
        for shift in (0, -W):
            svg.append(picture(OUT / (canonical_file_name(name + ".png")), layer["x"]+shift, layer["y"], layer["width"], layer["height"]))
        svg.append('</g>')
        continue
    if layer["kind"] in (2, 3):
        # Feathered cutouts; the face and boots remain in the original still.
        dx, dy, period = {2: (.375, -1, 3.6), 3: (.45, -.3375, .24)}[layer["kind"]]
        animation = f'<animateTransform attributeName="transform" type="translate" values="0 0;{dx} {dy};0 0;{-dx} {-dy};0 0" dur="{period}s" repeatCount="indefinite"/>'
    svg.append(picture(OUT / (canonical_file_name(name + ".png")), layer["x"], layer["y"], layer["width"], layer["height"], animation=animation))

svg.append(picture(OUT / "CloudForeground.png", 0, 0, W, foreground.height))
for x, y, period, rise, count in [(125,516,9,54,4), (656,783,5.5,38,3)]:
    for i in range(count):
        opacity = .22 if x == 656 else .11
        animation = (f'<animateTransform attributeName="transform" type="translate" values="0 0;12 -{rise}" dur="{period}s" begin="-{i*period/count}s" repeatCount="indefinite"/>'
                     f'<animate attributeName="opacity" values="0;{opacity};{opacity*.7};0" keyTimes="0;.15;.55;1" dur="{period}s" begin="-{i*period/count}s" repeatCount="indefinite"/>')
        svg.append(picture(OUT / "Smoke.png", x-5, y-10, 10, 10, 'opacity="0"', animation))
for x,y,w,h in [(1121,297,42,48),(1018,414,60,44)]:
    svg.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="#ffb94c" opacity="0"><animate attributeName="opacity" values="0;.025;0" dur="9.4s" repeatCount="indefinite"/></rect>')
svg.append('</g></g></svg>')
if options.svg:
    options.svg.parent.mkdir(parents=True, exist_ok=True)
    options.svg.write_text("\n".join(svg), encoding="utf-8")

# Unmatting preserves cloud interiors; only low-level JPEG sky noise is removed.
composite = Image.alpha_composite(source, plate)
for layer in layers:
    sprite = Image.open(OUT / (canonical_file_name(layer["name"] + ".png")))
    composite.alpha_composite(sprite, (layer["x"], layer["y"]))
composite.alpha_composite(foreground, (0, 0))
difference = ImageChops.difference(composite.convert("RGB"), source.convert("RGB"))
for _, box in cloud_boxes:
    assert max(channel[1] for channel in difference.crop(box).getextrema()) <= 4, "Cloud unmatting changed the artwork"
    ImageDraw.Draw(difference).rectangle((box[0], box[1], box[2]-1, box[3]-1), fill=(0, 0, 0))
assert not difference.getbbox(), "Resting composition outside cloud cutouts changed"
print(f"Generated {len(layers)} original-pixel layers and restoration plate.")
print("Original JPEG SHA256:", hashlib.sha256((ART / "Background.jpg").read_bytes()).hexdigest())
