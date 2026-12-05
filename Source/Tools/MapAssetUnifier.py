"""Unify Stage1 props at the visible world grid, retaining approved reference art.

Run with the same Pillow/NumPy/SciPy environment as PlayerUnifier.py.
Original PNG sheets and approved reference art remain unchanged. The runtime
profile applies the baked visual layers, registered gate and ground footprints.
"""
from __future__ import annotations
from AssetNaming import file_name as canonical_file_name
import hashlib
import json
import re
import unicodedata
import uuid
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import gaussian_filter, distance_transform_edt, binary_fill_holes, binary_closing
from scipy.spatial import cKDTree
from PlayerUnifier import lab
from AssetNaming import pascal_name

ROOT = Path(__file__).resolve().parents[1]
MAP = ROOT / "Assets/Stage1/MapGeneration"
OUTPUT = MAP / "UnifiedSprites"
REVIEW = ROOT / "Tools/Outputs/MapUnifiedV1"
CONFIG = ROOT / "Tools/MapAssetSources.json"
INK = (33, 27, 26)


def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest()
def identity(name): return uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/map-unified-v1/" + name).hex
def slug(name): return re.sub(r"[^a-zA-Z0-9_-]+", "_", unicodedata.normalize("NFKD", name).encode("ascii", "ignore").decode()).strip("_")
def canonical_filename(tag):
    parts = tag.split('__')
    if len(parts) < 3:
        return pascal_name(tag)
    name = re.sub(r'_0$', '', parts[0]).replace('Avoin_punainen_tyokalupakki', 'OpenRedToolbox')
    name = re.sub(r'_258x258$', '', name)
    scale = parts[2].replace('_', 'X').replace('p', 'P')
    return pascal_name(name) + 'Asset' + parts[1].upper() + 'Scale' + scale + ''.join(pascal_name(part) for part in parts[3:])
def protected(source, config): return any(part.lower() in source["path"].lower() for part in config["preserve"])


def crop(source):
    image = Image.open(ROOT / source["path"]).convert("RGBA")
    sx, sy = image.width / source["textureWidth"], image.height / source["textureHeight"]
    rect = source["rect"]
    box = [rect["x"] * sx, image.height - (rect["y"] + rect["height"]) * sy,
           (rect["x"] + rect["width"]) * sx, image.height - rect["y"] * sy]
    return image.crop(tuple(round(v) for v in box))


def artwork_footprints(source):
    """Solid low formwork follows its opaque frame, including posts and braces.

    Close the enclosed rebar openings, retain the open inside of corner forms,
    and simplify only within one source pixel. No runtime texture readback.
    """
    alpha = np.asarray(crop(source))[:, :, 3]
    mask = np.pad(alpha >= 160, 2)
    mask = binary_fill_holes(binary_closing(mask, iterations=1))
    edges = {}
    for y, x in zip(*np.where(mask)):
        for absent, a, b in (
            (not mask[y-1, x], (x, y), (x+1, y)),
            (not mask[y, x+1], (x+1, y), (x+1, y+1)),
            (not mask[y+1, x], (x+1, y+1), (x, y+1)),
            (not mask[y, x-1], (x, y+1), (x, y)),
        ):
            if absent: edges.setdefault(a, []).append(b)
    contours = []
    while edges:
        first = min(edges); current = first; polygon = []
        while True:
            polygon.append(current)
            following = edges[current].pop()
            if not edges[current]: del edges[current]
            current = following
            if current == first: break
        if len(polygon) < 4: continue
        area = abs(sum(a[0]*b[1]-b[0]*a[1] for a, b in zip(polygon, polygon[1:]+polygon[:1]))) / 2
        if area < 8: continue
        def simplify(points):
            if len(points) < 3: return points
            a, b = np.asarray(points[0], float), np.asarray(points[-1], float)
            delta = b-a; length = np.linalg.norm(delta)
            distances = [abs(delta[0]*(p[1]-a[1])-delta[1]*(p[0]-a[0]))/max(.001, length) for p in points]
            index = int(np.argmax(distances))
            if distances[index] <= 1: return [points[0], points[-1]]
            return simplify(points[:index+1])[:-1]+simplify(points[index:])
        middle = max(range(1, len(polygon)), key=lambda i: (polygon[i][0]-polygon[0][0])**2+(polygon[i][1]-polygon[0][1])**2)
        points = simplify(polygon[:middle+1])[:-1]+simplify(polygon[middle:]+[polygon[0]])[:-1]
        contours.append((area, [[round((x-2)/alpha.shape[1], 6), round((y-2)/alpha.shape[0], 6)] for x, y in points]))
    return [points for area, points in sorted(contours, reverse=True)]


def palette_for(sources, crops):
    # Equal weight per reference avoids allowing the many brown floor tiles to
    # erase blue cabins or yellow machinery. Keep the character palette as well.
    reference, props = [], []
    for source in sources:
        data = np.asarray(crops[source["key"]]); pixels = data[data[:, :, 3] >= 128, :3]
        if not len(pixels): continue
        sample = pixels[np.linspace(0, len(pixels) - 1, min(16000, len(pixels))).astype(int)]
        (reference if any(word in source["path"] for word in ("GroundTile", "Wheelbarrow", "FenceTiles")) else props).append(sample)
    colors = []
    for samples, count in [(reference, 96), (props, 64)]:
        pixels = np.concatenate(samples)
        quantized = Image.fromarray(pixels[None]).quantize(colors=count, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
        colors.extend(np.asarray(quantized.getpalette(), np.uint8).reshape(-1, 3)[:count].tolist())
    character = json.loads((ROOT / "Tools/Outputs/PlayerUnifiedV1/Manifest.json").read_text())
    colors.extend(character["palette"])
    colors = np.array(sorted(set(map(tuple, colors))), np.uint8)
    colors[np.max(colors, axis=1) < 52] = INK
    return np.unique(colors, axis=0)


def quantize(image, palette, tree):
    data = np.array(image); mask = data[:, :, 3] >= 128
    data[mask, :3] = palette[tree.query(lab(data[mask, :3]))[1]]
    data[:, :, 3] = mask * 255; data[~mask] = 0
    return data


def master_surface(image, settings):
    """Gently soften colour noise inside materials, retaining dark ink and alpha."""
    data = np.array(image)
    rgb = data[:, :, :3].astype(np.float32)
    alpha = data[:, :, 3].astype(np.float32) / 255
    radius = settings.get("softenRadius", .55)
    strength = settings.get("softenStrength", .30)
    edge_stop = max(1, settings.get("edgeStop", 24))
    if radius <= 0 or strength <= 0: return image, 0
    # Normalized premultiplied filtering cannot pull transparent black into an edge.
    coverage = gaussian_filter(alpha, radius, mode="constant")
    smooth = gaussian_filter(rgb * alpha[:, :, None], (radius, radius, 0), mode="constant")
    smooth /= np.maximum(coverage, 1e-6)[:, :, None]
    difference = np.sqrt(np.mean((smooth - rgb) ** 2, axis=2))
    luminance = rgb @ np.array([.2126, .7152, .0722], np.float32)
    # Keep outline strokes, bright glints and boundaries between materials crisp.
    weight = strength * np.exp(-.5 * (difference / edge_stop) ** 2)
    weight *= np.clip((luminance - 28) / 60, 0, 1)
    weight[np.max(rgb, axis=2) > 235] *= .5
    weight[alpha < .5] = 0
    data[:, :, :3] = np.clip(np.rint(rgb + (smooth-rgb) * weight[:, :, None]), 0, 255).astype(np.uint8)
    data[data[:, :, 3] == 0] = 0
    assert np.array_equal(data[:, :, 3], np.asarray(image)[:, :, 3]), "Surface mastering altered the silhouette"
    changed = np.any(data[:, :, :3] != np.asarray(image)[:, :, :3], axis=2)
    return Image.fromarray(data), int(changed.sum())


def finish_prop(image, color_count):
    # Keep each material's own colours. A shared nearest-colour palette can
    # turn desaturated blue paint into brown speckles, especially on the cabin.
    data = np.array(image); mask = data[:, :, 3] >= 128
    pixels = data[mask, :3]
    sample = pixels[np.linspace(0, len(pixels)-1, min(160000, len(pixels))).astype(int)]
    q = Image.fromarray(sample[None]).quantize(colors=color_count, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    colors = np.asarray(q.getpalette(), np.uint8).reshape(-1,3)[:color_count]
    colors[np.max(colors, axis=1) < 42] = INK
    data[mask, :3] = colors[cKDTree(lab(colors)).query(lab(pixels))[1]]
    data[:, :, 3] = mask * 255; data[~mask] = 0
    # Openings between braces and ladder rungs are deliberate. Area sampling
    # doesn't create pinholes in opaque surfaces, so don't fill small openings.
    return data, 0


def bury(data, ground, name, seed, depth, settings):
    """Blend sand into the contact contour and feather only its outermost grains."""
    original = data.copy(); mask = original[:, :, 3] > 0
    yy, xx = np.where(mask)
    if not len(yy): return data, 0
    bottom = int(yy.max()); height = int(yy.max() - yy.min() + 1)
    concrete = any(word in name.lower() for word in ("horizontal", "vertical", "corners")) and "mold" not in name.lower()
    wood_mold = "mold" in name.lower()
    ground_contour = concrete or wood_mold or name == "BuildingUnderConstruction_0"
    band = max(4, round(height * .10))
    def grain(x, y): return int((x * 73856093 ^ y * 19349663 ^ seed) & 0x7fffffff)
    def sand(x, y): return ground[(y + seed // 31) % ground.shape[0], (x + seed // 97) % ground.shape[1], :3]
    def deposit(x, y, cover, opacity=1):
        color = sand(x, y).astype(np.float32)
        if mask[y, x]:
            data[y, x, :3] = np.rint(original[y, x, :3] * (1-cover) + color * cover).astype(np.uint8)
            data[y, x, 3] = 255
        else:
            data[y, x, :3] = color.astype(np.uint8)
            data[y, x, 3] = round(255 * opacity)
    fringe_opacity = np.clip(settings.get("sandFringeOpacity", .72), 0, 1)
    for x in range(mask.shape[1]):
        rows = np.flatnonzero(mask[:, x])
        if not len(rows): continue
        foot = int(rows[-1]); n = grain(x // 2, foot // 2)
        if name == "BuildingUnderConstruction_0" and x>mask.shape[1]*.535 and foot<mask.shape[0]*.85:continue
        if (not ground_contour and foot < bottom - band) or n % 6 == 0: continue
        inside = min(depth, 1 + n % depth); outside = (n // 7) % 3
        for offset in range(1 - inside, outside + 1):
            y = foot + offset
            if y < 0 or y >= data.shape[0]: continue
            if offset < 0 and not mask[y, x]: continue
            if offset < 0 and grain(x, y) % 4 == 0: continue
            cover = .40 if offset < 0 else .86
            cover += (grain(x, y) % 7 - 3) * .025
            opacity = fringe_opacity * (1 - .55 * offset / (outside + 1)) if offset > 0 else fringe_opacity
            deposit(x, y, cover, opacity)
    # The shadow-facing edge of a vertical structure also meets the sand.
    # On concrete, exclude the brown exposed rebar above the grey beam.
    if ground_contour and ("vertical" in name.lower() or "corner" in name.lower()):
        for y in range(int(yy.min()) + round(height * .15), bottom + 1):
            columns = np.flatnonzero(mask[y])
            if not len(columns): continue
            x = int(columns[-1]); color = original[y, max(0, x - 2), :3].astype(int)
            if (not wood_mold and (color.max() - color.min() > 55 or color.max() < 55)) or grain(x, y) % 4 == 0: continue
            for dx in (-1, 0, 1):
                if 0 <= x + dx < data.shape[1]: deposit(x+dx, y, .40 if dx < 0 else .86, fringe_opacity * .65)
    if name == "BuildingUnderConstruction_0":
        # Feather the flat wet ground's entire exposed silhouette. Preserve
        # every solid texel; this adds sand at its edge rather than cutting it.
        inside=distance_transform_edt(mask)
        outside,nearest=distance_transform_edt(~mask,return_indices=True)
        for y,x in zip(*np.where(mask & (inside<=2))):
            if y<data.shape[0]*.52 or x>data.shape[1]*.535:continue
            deposit(x,y,.30 if inside[y,x]>1 else .66)
        for y,x in zip(*np.where((~mask)&(outside<=2.25))):
            sy,sx=nearest[:,y,x]
            if sy<data.shape[0]*.52 or sx>data.shape[1]*.535:continue
            opacity=fringe_opacity*(1-outside[y,x]/2.5)**1.4
            deposit(x,y,.85,opacity)
    changed = np.any(original != data, axis=2)
    assert np.all(data[:, :, 3][mask] == 255), "Grounding erased an opaque part of the prop"
    return data, int(changed.sum())


def meta(path, pivot, density, filter_mode=0):
    file = Path(str(path) + ".meta"); guid = identity(path.relative_to(ROOT).as_posix())
    limit = 1 << (max(Image.open(path).size) - 1).bit_length()
    if file.exists():
        text = file.read_text(); guid = re.search(r"^guid: (\w+)$", text, re.M)[1]
        previous = text
        for key, value in dict(enableMipMap=0, filterMode=filter_mode, maxTextureSize=limit, spritePixelsToUnits=density, textureCompression=0, spriteMeshType=0, alignment=9).items():
            text = re.sub(r"^(\s*" + key + r": )([-\d.]+)$",
                          lambda m: m[0] if abs(float(m[2])-value) < 1e-6 else m[1]+str(value), text, flags=re.M)
        pivot_match = re.search(r"spritePivot: \{x: ([-\d.]+), y: ([-\d.]+)\}", text)
        if pivot_match and any(abs(float(pivot_match[i+1])-pivot[i]) > 1e-6 for i in range(2)):
            text = text[:pivot_match.start()] + f"spritePivot: {{x: {pivot[0]:.10f}, y: {pivot[1]:.10f}}}" + text[pivot_match.end():]
        # Preserve Unity's importer expansion when its settings already match.
        if text != previous: file.write_text(text)
        return guid
    file.write_text(f"""fileFormatVersion: 2
guid: {guid}
TextureImporter:
  serializedVersion: 13
  mipmaps:
    enableMipMap: 0
    sRGBTexture: 1
  isReadable: 0
  textureSettings:
    serializedVersion: 2
    filterMode: {filter_mode}
    aniso: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  maxTextureSize: {limit}
  spriteMode: 1
  spriteExtrude: 1
  spriteMeshType: 0
  alignment: 9
  spritePivot: {{x: {pivot[0]:.10f}, y: {pivot[1]:.10f}}}
  spritePixelsToUnits: {density:.8f}
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  alphaUsage: 1
  alphaIsTransparency: 0
  textureType: 8
  textureShape: 1
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: {limit}
    textureFormat: -1
    textureCompression: 0
    overridden: 0
  spriteSheet:
    sprites: []
    outline: []
    physicsShape: []
    spriteID: {identity(guid)}
    internalID: 0
    nameFileIdTable: {{}}
""")
    return guid


def sprite_reference(source):
    return f"{{fileID: {source['id']}, guid: {source['guid']}, type: 3}}"


def bake_layers(data, source, tag, pivot, density, padding, rule):
    """Partition an image without losing or duplicating a single painted texel."""
    h,w=data.shape[:2];bh,bw=h-2*padding,w-2*padding
    layers=[];yaml=[]
    def save(name,rgba,point,ground_only=False,offset=(0,0),sorting_order_offset=0):
        path=OUTPUT/(canonical_file_name(canonical_filename(tag+'__'+slug(name))+'.png'));Image.fromarray(rgba).save(path)
        guid=meta(path,pivot,density,rule.get('filterMode',0))
        layers.append(dict(name=name,path=path.relative_to(ROOT).as_posix(),groundPoint=point,groundOnly=ground_only))
        yaml.extend([f"    - name: {name}",f"      sprite: {{fileID: 21300000, guid: {guid}, type: 3}}",f"      groundPoint: {{x: {point[0]}, y: {point[1]}}}",f"      groundOnly: {int(ground_only)}",f"      offset: {{x: {offset[0]}, y: {offset[1]}}}"])
        if sorting_order_offset: yaml.append(f"      sortingOrderOffset: {sorting_order_offset}")
    parts=rule.get('parts',[])
    if parts:
        labels=np.zeros((h,w),np.uint8)
        for i,part in enumerate(parts[1:],1):
            mask=Image.new('L',(w,h));ImageDraw.Draw(mask).polygon([(round(x*bw+padding),round(y*bh+padding)) for x,y in part['polygon']],fill=255)
            labels[np.asarray(mask)>0]=i
        rebuilt=np.zeros_like(data)
        for i,part in enumerate(parts):
            rgba=data.copy();rgba[labels!=i]=0;rebuilt[labels==i]=rgba[labels==i]
            save(part['name'],rgba,part['groundPoint'],ground_only=part.get('groundOnly',False),sorting_order_offset=part.get('sortingOrderOffset',0))
        assert np.array_equal(rebuilt,data),'Occlusion partition changed the artwork'
    if 'shadow' in rule:
        shadow=rule['shadow'];rgba=np.zeros_like(data);rgba[:,:,:3]=(22,19,16)
        rgba[:,:,3]=np.rint(gaussian_filter(data[:,:,3].astype(float),shadow['radius'])*shadow['opacity']).astype(np.uint8)
        rgba[rgba[:,:,3]==0]=0;save('Soft rear ground shadow',rgba,[.5,.95],True,shadow['offset'],-1)
    if 'doorway' in rule:
        doorway=rule['doorway'];mask=Image.new('L',(w,h));ImageDraw.Draw(mask).polygon([(round(x*bw+padding),round(y*bh+padding)) for x,y in doorway['polygon']],fill=255)
        yy=(np.arange(h)-padding)/bh
        fade=np.clip((doorway['fadeEnd']-yy)/(doorway['fadeEnd']-doorway['fadeStart']),0,1)
        fade=fade*fade*(3-2*fade)
        alpha=gaussian_filter(np.asarray(mask).astype(float)*fade[:,None],.65)*.98
        rgba=np.zeros_like(data);rgba[:,:,:3]=(8,7,6);rgba[:,:,3]=np.rint(alpha).astype(np.uint8);rgba[rgba[:,:,3]==0]=0
        save('Dark doorway with soft threshold',rgba,[.85,.95],True)
    return layers,yaml


def bake_gate(config,sources,crops):
    gate=config['gate'];source=next(s for s in sources.values() if s['name']==gate['source'])
    original=crops[source['key']];cut=Image.open(ROOT/gate['cutImage']).convert('RGBA')
    a=np.asarray(original)
    registration=gate['registration']
    # Register the horizontal arm of the corner, keeping its vertical return intact.
    sx=(registration['meshRight']-registration['meshLeft'])*original.width/((registration['cutMeshRight']-registration['cutMeshLeft'])*cut.width)
    ox=registration['meshLeft']*original.width-registration['cutMeshLeft']*cut.width*sx
    sy=(registration['bottomRail']-registration['topRail'])*original.height/(registration['cutBottomRail']-registration['cutTopRail'])
    oy=registration['topRail']*original.height-registration['cutTopRail']*sy
    registered=cut.transform(original.size,Image.Transform.AFFINE,(1/sx,0,-ox/sx,0,1/sy,-oy/sy),Image.Resampling.BICUBIC)
    # Preserve the approved posts and top rail exactly. Replace only the torn mesh.
    region=Image.new('L',original.size);ImageDraw.Draw(region).rectangle((round(original.width*.027),round(original.height*.108),round(original.width*.90),round(original.height*.34)),fill=255)
    result=Image.composite(registered,original,region)
    assert np.array_equal(np.asarray(result)[np.asarray(region)==0],a[np.asarray(region)==0]),'Fence frame or vertical return changed'
    path=OUTPUT/'CutOpenRegistered.png';result.save(path)
    pivot=[source['pivot']['x']/source['rect']['width'],source['pivot']['y']/source['rect']['height']]
    guid=meta(path,pivot,source['ppu'])
    return source,guid


def main():
    config = json.loads(CONFIG.read_text()); sources = {s["key"]: s for s in config["sources"]}
    for source in sources.values():
        rule = config.get("spatialRules", {}).get(source["name"], {})
        if rule.get("footprintFromArtwork"):
            rule["footprints"] = artwork_footprints(source)
    before = {p: sha(p) for p in MAP.rglob("*") if p.is_file() and "UnifiedSprites" not in p.parts and p.suffix.lower() == ".png"}
    crops = {key: crop(s) for key, s in sources.items()}
    palette = np.asarray(config["sandPalette"],dtype=np.uint8) if "sandPalette" in config else palette_for(list(sources.values()), crops); tree = cKDTree(lab(palette))
    ground_source = next(s for s in sources.values() if s["name"] == "ground_tile_11_0")
    ground = quantize(crops[ground_source["key"]].resize((205,205), Image.Resampling.BOX), palette, tree)
    OUTPUT.mkdir(exist_ok=True); REVIEW.mkdir(parents=True, exist_ok=True)
    density = config["density"]; padding = config["padding"]; records = []; yaml_variants = []; comparisons = []
    for use in config["variants"]:
        source = sources[use["source"]]
        if protected(source, config): continue
        sx, sy = use["scale"]; rect = source["rect"]
        width = max(4, round(rect["width"] / source["ppu"] * sx * density))
        height = max(4, round(rect["height"] / source["ppu"] * sy * density))
        # A common *world* texel size, including differently scaled instances.
        # Area averaging removes sub-grid detail without Lanczos edge ringing.
        image = crops[source["key"]].convert("RGBa").resize((width,height), Image.Resampling.BOX).convert("RGBA")
        image, mastered = master_surface(image, config.get("mastering", {}))
        body, repaired = finish_prop(image, config.get("propPaletteColors",128)); data = np.pad(body, ((padding,padding),(padding,padding),(0,0)))
        tag = slug(source["name"]) + "__" + source["guid"][:8] + "__" + (f"{sx:g}_{sy:g}").replace(".","p")
        seed = int(hashlib.sha256(tag.encode()).hexdigest()[:8],16)
        opaque_body = data[:, :, 3] == 255
        data, grains = bury(data, ground, source["name"], seed, config["sandDepth"], config.get("mastering", {}))
        assert np.all(data[:, :, 3][opaque_body] == 255) and not data[data[:,:,3]==0].any()
        path = OUTPUT / (canonical_file_name(canonical_filename(tag) + ".png")); Image.fromarray(data).save(path)
        pivot = [(source["pivot"]["x"] / rect["width"] * width + padding)/(width+2*padding),
                 (source["pivot"]["y"] / rect["height"] * height + padding)/(height+2*padding)]
        guid = meta(path, pivot, density)
        rule=config.get('spatialRules',{}).get(source['name'],{})
        ground_point=rule.get('groundPoint',[.5,float(np.where(body[:,:,3]>0)[0].max()/height)])
        layers,layer_yaml=bake_layers(data,source,tag,pivot,density,padding,rule)
        yaml_variants += [f"  - source: {sprite_reference(source)}",f"    unified: {{fileID: 21300000, guid: {guid}, type: 3}}",f"    worldScale: {{x: {sx}, y: {sy}}}",f"    padding: {padding}",f"    groundPoint: {{x: {ground_point[0]}, y: {ground_point[1]}}}","    layers:" if layers else "    layers: []"]+layer_yaml
        if rule.get('groundOnly'):yaml_variants.append('    groundOnly: 1')
        records.append(dict(path=path.relative_to(ROOT).as_posix(),source=source["path"],sourceId=source["id"],worldScale=[sx,sy],bodyPixels=[width,height],padding=padding,sandPixels=grains,masteredTexels=mastered,softSandTexels=int(((data[:,:,3]>0)&(data[:,:,3]<255)).sum()),repairedPinholes=repaired,pivot=pivot,guid=guid,sha256=sha(path),layers=layers))
        if not any(n==source["name"] for n,_,_ in comparisons):comparisons.append((source["name"],crops[source["key"]],Image.fromarray(data)))
    folder_meta = Path(str(OUTPUT)+".meta")
    if not folder_meta.exists():folder_meta.write_text(f"fileFormatVersion: 2\nguid: {identity('folder')}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n")
    gate_source,gate_guid=bake_gate(config,sources,crops)
    def append_native_partition(source, image, rule, tag):
        # Approved fence art keeps its ORIGINAL resolution and palette.
        # Only draw ownership changes; every RGBA texel is retained.
        data=np.asarray(image.convert('RGBA'))
        pivot=[source['pivot']['x']/source['rect']['width'],source['pivot']['y']/source['rect']['height']]
        path=OUTPUT/(canonical_file_name(canonical_filename(tag)+'.png'));image.save(path)
        guid=meta(path,pivot,source['ppu'],rule.get('filterMode',1))
        layers,layer_yaml=bake_layers(data,source,tag,pivot,source['ppu'],0,rule)
        point=rule['groundPoint']
        yaml_variants.extend([f"  - source: {sprite_reference(source)}",f"    unified: {{fileID: 21300000, guid: {guid}, type: 3}}","    worldScale: {x: 1, y: 1}","    padding: 0",f"    groundPoint: {{x: {point[0]}, y: {point[1]}}}","    layers:"]+layer_yaml)
        records.append(dict(path=path.relative_to(ROOT).as_posix(),source=source['path'],sourceId=source['id'],worldScale=[1,1],
            bodyPixels=list(image.size),padding=0,nativePartition=True,pixelsPerUnit=source['ppu'],pivot=pivot,guid=guid,sha256=sha(path),layers=layers))
    for source in sources.values():
        rule=config.get('spatialRules',{}).get(source['name'],{})
        if rule.get('nativeParts'):
            append_native_partition(source,crops[source['key']],rule,slug(source['name'])+'__native')
    gate_rule=config['spatialRules'].get(gate_source['name'],{})
    if gate_rule.get('nativeParts'):
        registered=dict(gate_source,guid=gate_guid,id=21300000,path=(OUTPUT/'CutOpenRegistered.png').relative_to(ROOT).as_posix())
        append_native_partition(registered,Image.open(OUTPUT/'CutOpenRegistered.png').convert('RGBA'),gate_rule,'CutOpenRegistered__native')
    profile = MAP / "MapArtStyle.asset"; script_guid = re.search(r"^guid: (\w+)$",(MAP/'Scripts/MapArtStyleProfile.cs.meta').read_text(),re.M)[1]
    profile.write_text("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!114 &11400000\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: 0}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n  m_Script: {fileID: 11500000, guid: "+script_guid+", type: 3}\n  m_Name: MapArtStyle\n  m_EditorClassIdentifier: Assembly-CSharp::MapArtStyleProfile\n  pixelsPerWorldUnit: "+str(density)+"\n  variants:\n"+"\n".join(yaml_variants)+"\n")
    east=next(s for s in sources.values() if s['name']==config['gate']['eastFenceSource'])
    with profile.open('a') as f:
        f.write('  footprintSafetyMargin: 0.12\n  spatialRules:\n')
        for source in sources.values():
            rule=config.get('spatialRules',{}).get(source['name'])
            if not rule:continue
            f.write(f"  - source: {sprite_reference(source)}\n    rotationDegrees: {rule.get('rotationDegrees',0)}\n    scaleMultiplier: {{x: {rule.get('scaleMultiplier',[1,1])[0]}, y: {rule.get('scaleMultiplier',[1,1])[1]}}}\n    alignEastFence: {int(rule.get('alignEastFence',False))}\n    movableEntryObstacle: {int(rule.get('movableEntryObstacle',False))}\n    depthSortUnchanged: {int(rule.get('depthSortUnchanged',False))}\n    groundPoint: {{x: {rule.get('groundPoint',[.5,.9])[0]}, y: {rule.get('groundPoint',[.5,.9])[1]}}}\n    footprints:"+(' []\n' if not rule.get('footprints') else '\n'))
            for polygon in rule.get('footprints',[]):
                f.write('    - points:\n')
                for x,y in polygon:f.write(f'      - {{x: {x}, y: {y}}}\n')
        gate=config['gate']
        f.write(f"  gateSource: {sprite_reference(gate_source)}\n  gateSprite: {{fileID: 21300000, guid: {gate_guid}, type: 3}}\n  gateBlockerPrefab: {{fileID: {gate['blockerPrefabFileId']}, guid: {gate['blockerPrefabGuid']}, type: 3}}\n  gateBlockerWidth: {gate['blockerWidth']}\n  gateBlockerFrontOffset: {gate['blockerFrontOffset']}\n  eastFenceSprite: {sprite_reference(east)}\n")
    with profile.open('a') as f:f.write('  usePlayerGroundCollider: 1\n  playerFootprintSize: {x: 1.08, y: 0.54}\n  playerFootprintOffset: {x: 0, y: 0.144}\n')
    with profile.open('a') as f:f.write('  groundEffectSortingOrder: 2\n  gateGroundPoint: {x: 0.44, y: 0.335}\n  blockerGroundPoint: {x: 0.5, y: 0.94}\n  buildingFenceAnchor: {x: 0.945, y: 0.94}\n  buildingFenceRearAnchor: {x: 0.945, y: 0.26}\n  buildingUpperFenceAnchor: {x: 0.945, y: 0.20}\n  buildingLowerFenceAnchor: {x: 0.945, y: 0.78}\n  entryClearanceMin: {x: 0.76, y: 0.96}\n  entryClearanceMax: {x: 0.92, y: 1.12}\n  entryObstacleParkingPoint: {x: 0.57, y: 1.08}\n  entryObstacleSpacing: 0.14\n')
    horizontal=next(s for s in sources.values() if s['name']=='Aitapala 2_22')
    blend_guid=re.search(r"^guid: (\w+)$",(MAP/'MapGroundEdgeBlend.mat.meta').read_text(),re.M)[1]
    with profile.open('a') as f:
        f.write(f"  horizontalFenceSource: {sprite_reference(horizontal)}\n  northFenceSortingOrder: 500\n  northLowerClampTrimStart: 0.25\n  cornerRailTrimWidth: 0.019\n  cornerRailTrimBand: {{x: 0.125, y: 0.22}}\n  accessRoadBlendMaterial: {{fileID: 2100000, guid: {blend_guid}, type: 2}}\n  accessRoadWidth: 6.5\n  accessRoadLength: 60\n  accessRoadBlendWidth: 0.8\n  accessRoadCenterOffsetY: 0\n")
    profile_meta=Path(str(profile)+".meta")
    if not profile_meta.exists():profile_meta.write_text("fileFormatVersion: 2\nguid: "+uuid.uuid5(uuid.NAMESPACE_URL,'lcnc/map-art-style-profile/asset').hex+"\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 11400000\n")
    sheet=Image.new("RGB",(1200,((len(comparisons)+2)//3)*260),(54,57,60));draw=ImageDraw.Draw(sheet)
    for i,(name,original,unified) in enumerate(comparisons):
        x,y=i%3*400,i//3*260;draw.text((x+4,y+3),name,fill="white")
        draw.text((x+4,y+17),"Source",fill="white");draw.text((x+204,y+17),"Unified",fill="white")
        # Compare the same physical footprint, rather than making lower texture
        # resolution look like a smaller prop. Runtime placement stays identical.
        scale=min(190/unified.width,220/unified.height)
        source_size=(max(1,round((unified.width-2*padding)*scale)),max(1,round((unified.height-2*padding)*scale)))
        source_display=original.convert("RGBa").resize(source_size,Image.Resampling.LANCZOS).convert("RGBA")
        target_display=unified.resize((max(1,round(unified.width*scale)),max(1,round(unified.height*scale))),Image.Resampling.NEAREST)
        sheet.paste(source_display,(x+round(padding*scale),y+32+round(padding*scale)),source_display)
        sheet.paste(target_display,(x+200,y+32),target_display)
    sheet.save(REVIEW/'PropsComparison.png')
    report=dict(density=density,preserve=config['preserve'],mastering=config.get('mastering',{}),palette=palette.tolist(),variants=records,originalPngsUnchanged=True,
                gate=dict(path=(OUTPUT/'CutOpenRegistered.png').relative_to(ROOT).as_posix(),sourceSprite=gate_source['name'],existingFrameAndVerticalReturnRetained=True),
                spatialSources=list(config.get('spatialRules',{})))
    (REVIEW/'Manifest.json').write_text(json.dumps(report,indent=2)+'\n')
    assert all(sha(p)==digest for p,digest in before.items()),'Source artwork changed'
    print(f"PASS: {len(records)} prop variants at {density:.3f} world texels; visual partitions and cut gate baked, original reference images intact.")


if __name__ == '__main__': main()
