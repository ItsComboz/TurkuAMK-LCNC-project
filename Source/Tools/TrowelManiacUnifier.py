"""Unify TrowelManiac's directional idle, walk, attack and death frames.

Requires Pillow, NumPy and SciPy. Inputs: Tools/Outputs/TrowelUnifiedV1/Inputs.json.
Original artwork in SourceSpriteFrames is read only. Results go to SpriteFrames.
The existing idle/walk/attack sheets and new source death poses share one palette.
"""
from AssetNaming import file_name as canonical_file_name
from pathlib import Path
import hashlib
import json
import shutil
import uuid

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "Assets/Stage1/TrowelManiac/SourceSpriteFrames"
REVIEW = ROOT / "Tools/Outputs/TrowelUnifiedV1"
OUT = SOURCE.parent / "SpriteFrames"
DIRECTIONS = ["South", "SouthWest", "West", "NorthWest", "North", "NorthEast", "East", "SouthEast"]
STATES = ["Default", "LeftFirst", "LeftSecond", "RightFirst", "RightSecond", "First", "Second", "Third"]
DEATH_STATES = ["First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh"]
ALL_STATES = STATES + ["Death" + state for state in DEATH_STATES]
FRAME_SIZE = 128
BASELINE_Y = 120
OUTLINE_PIXELS = 2
DEATH_MARGIN = 3
STROKE = (33, 27, 26)
COLORS = [STROKE,
    (48,35,30),(64,47,37),(83,61,44),(105,77,53),(127,95,66),
    (93,87,76),(127,124,110),(165,161,142),(201,195,170),(227,219,195),(246,239,217),
    (74,75,78),(108,111,115),(148,152,154),(185,190,193),(224,227,222),
    (102,49,27),(137,67,36),(168,88,49),(194,108,63),(220,132,81),(240,155,101),(251,179,125),(255,203,154),
    (100,35,12),(134,43,10),(169,55,9),(201,66,7),(229,80,7),(245,99,12),(255,122,22),(255,146,42),
    (119,62,7),(153,88,5),(187,113,3),(220,143,4),(244,171,8),(255,197,27),(255,221,69),(255,238,123)]
PALETTE = np.array(COLORS, dtype=np.int32)


def relative_frame(direction, state):
    if state.startswith("Death"): return Path("Death") / direction / (canonical_file_name(state[5:] + ".png"))
    if state == "Default": return Path("Default") / (canonical_file_name(direction + ".png"))
    return Path("Walk" if state in STATES[1:5] else "Attack") / direction / (canonical_file_name(state + ".png"))


def meta(path, folder=False):
    target = Path(str(path) + ".meta")
    if target.exists():
        previous = target.read_text()
        corrected = previous.replace("spriteAlignment: 9", "alignment: 9")
        if corrected != previous: target.write_text(corrected, encoding="utf-8")
        return
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/trowel-unified-v1/" + path.relative_to(ROOT).as_posix()).hex
    text = "fileFormatVersion: 2\nguid: " + guid + "\n"
    if folder:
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
    target.write_text(text, encoding="utf-8")


def clean_cell(image, with_bounds=False):
    data = np.asarray(image).copy()
    mask = data[:,:,3] >= 160
    labels, count = ndimage.label(mask, np.ones((3,3)))
    sizes = np.bincount(labels.ravel())
    keep = sizes >= 12
    keep[0] = False
    mask = keep[labels]
    yy, xx = np.where(mask)
    assert len(xx) > 1000, "Missing generated sprite"
    data[:,:,3] = mask * 255
    bounds = tuple(int(value) for value in (xx.min(), yy.min(), xx.max()+1, yy.max()+1))
    cropped = Image.fromarray(data).crop(bounds)
    return (cropped, bounds) if with_bounds else cropped


def material_masks(rgb, mask):
    r,g,b = np.moveaxis(rgb.astype(float), -1, 0)
    yy = np.indices(mask.shape)[0]
    helmet = mask & (yy < 40) & (g > r*.55) & (b < g*.65) & (r > 100)
    orange = mask & (yy >= 40) & (r > 95) & (g < r*.66) & (b < g*.7)
    skin = mask & ~helmet & ~orange & (r > 125) & (g > r*.53) & (b > g*.43) & (b < g*.88)
    return [helmet, orange, skin]


def death_material_masks(rgb, mask):
    # A fallen character's helmet/vest no longer occupy the standing body's rows.
    r,g,b = np.moveaxis(rgb.astype(float), -1, 0)
    helmet = mask & (g > r*.7) & (b < g*.55) & (r > 100)
    orange = mask & ~helmet & (r > 95) & (g < r*.66) & (b < g*.7)
    skin = mask & ~helmet & ~orange & (r > 125) & (g > r*.53) & (b > g*.43) & (b < g*.88)
    return [helmet, orange, skin]


def finish(image, height, reference_materials):
    width = round(image.width * height / image.height)
    image = image.resize((width,height), Image.Resampling.NEAREST)
    # Anchor the vest's torso span. Lower-body color medians move with the
    # swinging leg and can shift a walking frame sideways by many pixels.
    data = np.asarray(image)
    rgb = data[:,:,:3].astype(float)
    orange = (rgb[:,:,0] > 95) & (rgb[:,:,1] < rgb[:,:,0]*.62) & (rgb[:,:,2] < rgb[:,:,1]*.4) & (data[:,:,3] > 0)
    orange[:round(height*.34)] = False
    orange[round(height*.59):] = False
    ys,xs = np.where(orange)
    pelvis = float(xs.min()+xs.max())/2 if len(xs) else (width-1)/2
    left = round(64-pelvis)
    left = min(max(left,3),125-width)
    assert left >= 3 and left+width <= 125, "Sprite would clip the frame"
    canvas = Image.new("RGBA",(128,128))
    canvas.paste(image,(left,121-height))
    return finish_canvas(canvas, reference_materials)


def finish_canvas(canvas, reference_materials, masks=material_masks):
    data = np.asarray(canvas).copy()
    mask = data[:,:,3] > 0
    rgb = data[:,:,:3].astype(float)
    materials = masks(rgb,mask)
    # Moderate exposure matching within helmet/fabric/skin; preserve local
    # directional shading and avoid equalizing unrelated visible materials.
    for region, target in zip(materials,reference_materials):
        if region.sum() < 30 or target is None: continue
        median = np.median(rgb[region],axis=0)
        gain = np.clip(target / np.maximum(1,median),.85,1.15)
        rgb[region] *= gain
    rgb = np.clip(rgb,0,255)
    # One shared palette, without dithering or interpolation-generated colors.
    distances = ((rgb[:,:,None,:]-PALETTE[None,None,:,:])**2).sum(axis=-1)
    colors = PALETTE[distances.argmin(axis=-1)].astype(np.uint8)
    interior = ndimage.binary_erosion(mask, structure=np.ones((3,3)), iterations=OUTLINE_PIXELS)
    ring = mask & ~interior
    # Keep the outline color exclusive to the two-pixel contour. Interior
    # dark areas use a distinct dark-brown fill, avoiding variable-width black.
    colors[interior & np.all(colors==STROKE,axis=-1)] = COLORS[1]
    colors[ring] = STROKE
    data[:,:,:3] = colors
    data[:,:,3] = mask*255
    data[~mask] = 0
    result = Image.fromarray(data)
    assert result.size == (FRAME_SIZE,FRAME_SIZE)
    assert set(np.unique(data[:,:,3])) == {0,255}
    assert np.all(data[ring,:3] == STROKE)
    assert not np.any(np.all(data[interior,:3]==STROKE,axis=-1))
    assert result.getbbox()[3] == BASELINE_Y+1
    return result, dict(bounds=list(result.getbbox()), baselineY=BASELINE_Y, outlinePixels=OUTLINE_PIXELS,
                        outlineMetric="two inward 8-neighbour pixel rings", opaquePixels=int(mask.sum()))


def finish_death_sequence(direction, common_height, reference_materials):
    cells = []
    for state in DEATH_STATES:
        source = SOURCE / relative_frame(direction, "Death"+state)
        with Image.open(source) as image:
            assert image.size == (FRAME_SIZE,FRAME_SIZE), f"Unexpected death frame size: {source}"
            cells.append(clean_cell(image.convert("RGBA"), with_bounds=True))

    # One scale for the whole action. Scaling each crop to standing height would
    # enlarge kneeling/fallen poses and turn the collapse into a stretching body.
    union_left = min(bounds[0] for _,bounds in cells)
    union_right = max(bounds[2] for _,bounds in cells)
    max_height = max(image.height for image,_ in cells)
    scale = min(common_height/cells[0][0].height,
                (FRAME_SIZE-2*DEATH_MARGIN)/(union_right-union_left),
                (BASELINE_Y+1-DEATH_MARGIN)/max_height)
    first, bounds = cells[0]
    data = np.asarray(first)
    r,g,b = np.moveaxis(data[:,:,:3].astype(float),-1,0)
    torso = (data[:,:,3]>0) & (r>95) & (g<r*.62) & (b<g*.4)
    torso[:round(first.height*.34)] = False
    torso[round(first.height*.59):] = False
    _,xs = np.where(torso)
    anchor = bounds[0]+(float(xs.min()+xs.max())/2 if len(xs) else (first.width-1)/2)
    sizes = [(max(1,round(image.width*scale)),max(1,round(image.height*scale))) for image,_ in cells]
    # Keep a common horizontal origin so the falling body retains its lateral movement.
    desired = round(FRAME_SIZE/2-anchor*scale)
    minimum = max(DEATH_MARGIN-round(bounds[0]*scale) for _,bounds in cells)
    maximum = min(FRAME_SIZE-DEATH_MARGIN-round(bounds[0]*scale)-size[0]
                  for (_,bounds),size in zip(cells,sizes))
    assert minimum<=maximum, f"Death sequence does not fit: {direction}"
    origin = min(max(desired,minimum),maximum)
    results = {}
    for state,(image,bounds),size in zip(DEATH_STATES,cells,sizes):
        canvas = Image.new("RGBA",(FRAME_SIZE,FRAME_SIZE))
        left = origin+round(bounds[0]*scale)
        top = BASELINE_Y+1-size[1]
        canvas.paste(image.resize(size,Image.Resampling.NEAREST),(left,top))
        result,metrics = finish_canvas(canvas,reference_materials,death_material_masks)
        results["Death"+state] = (result,dict(**metrics,sequenceScale=scale,
                                                 sourceBounds=list(bounds),sequenceOriginX=origin))
    return results


def main():
    inputs = json.loads((REVIEW/"Inputs.json").read_text())
    OUT.mkdir(parents=True,exist_ok=True)
    sheets = REVIEW/"SourceSheets"
    sheets.mkdir(parents=True,exist_ok=True)
    cells = {}
    for direction in DIRECTIONS:
        source_sheet = Path(inputs["sheets"][direction])
        if not source_sheet.is_absolute(): source_sheet = REVIEW/source_sheet
        sheet = Image.open(source_sheet).convert("RGBA")
        if source_sheet.resolve() != (sheets/(canonical_file_name(direction+".png"))).resolve():
            shutil.copyfile(source_sheet,sheets/(canonical_file_name(direction+".png")))
        for i,state in enumerate(STATES):
            x,y = i%4,i//4
            box = (round(x*sheet.width/4),round(y*sheet.height/2),round((x+1)*sheet.width/4),round((y+1)*sheet.height/2))
            cells[direction,state] = clean_cell(sheet.crop(box))
    common_height = min(111,min(int(121*im.height/im.width) for im in cells.values()))
    reference = np.asarray(cells["South","Default"].resize((round(cells["South","Default"].width*common_height/cells["South","Default"].height),common_height),Image.Resampling.NEAREST))
    refcanvas = np.zeros((128,128,4),np.uint8)
    refcanvas[121-common_height:121,:reference.shape[1]] = reference
    reference_materials = [np.median(refcanvas[:,:,:3][m],axis=0) if m.sum()>30 else None
                           for m in material_masks(refcanvas[:,:,:3],refcanvas[:,:,3]>0)]
    atlas = Image.new("RGBA",(FRAME_SIZE*len(ALL_STATES),FRAME_SIZE*len(DIRECTIONS)))
    before = Image.new("RGBA",atlas.size)
    records = []
    frames = {}
    for row,direction in enumerate(DIRECTIONS):
        death_frames = finish_death_sequence(direction,common_height,reference_materials)
        for col,state in enumerate(ALL_STATES):
            relative = relative_frame(direction,state)
            source = SOURCE/relative
            output = OUT/relative
            output.parent.mkdir(parents=True,exist_ok=True)
            if state.startswith("Death"):
                result,metrics = death_frames[state]
            else:
                result,metrics = finish(cells[direction,state],common_height,reference_materials)
            result.save(output)
            meta(output)
            frames[direction,state] = result
            atlas.paste(result,(col*128,row*128))
            before.paste(Image.open(source),(col*128,row*128))
            records.append(dict(path=relative.as_posix(),sourceSha256=hashlib.sha256(source.read_bytes()).hexdigest(),
                                outputSha256=hashlib.sha256(output.read_bytes()).hexdigest(),**metrics))
    for folder in [OUT]+sorted([p for p in OUT.rglob('*') if p.is_dir()]): meta(folder,folder=True)
    atlas.save(REVIEW/"UnifiedAtlas.png")
    # Review artifact: consistent order, original on left, experiment on right.
    comparison = Image.new("RGB",(atlas.width*2+32,atlas.height+36),(63,66,73))
    comparison.paste(before,(8,30),before)
    comparison.paste(atlas,(atlas.width+24,30),atlas)
    draw = ImageDraw.Draw(comparison)
    draw.text((12,8),"ORIGINAL | rows S, SW, W, NW, N, NE, E, SE",fill="white")
    draw.text((atlas.width+28,8),"UNIFIED | idle, walk L1 L2 R1 R2, attack 1 2 3, death 1-7",fill="white")
    comparison.save(REVIEW/"Comparison.png")
    # Each preview shows all directions together at a readable 2x pixel scale.
    for kind,sequence in [("walk",["Default","LeftFirst","LeftSecond","Default","RightFirst","RightSecond"]),
                          ("attack",["Default","First","Second","Third","Third","Second","First","Default"]),
                          ("death",["Default"]+["Death"+state for state in DEATH_STATES])]:
        pages=[]
        for state in sequence:
            page=Image.new("RGB",(1024,512),(63,66,73))
            for i,direction in enumerate(DIRECTIONS):
                im=frames[direction,state].resize((256,256),Image.Resampling.NEAREST)
                page.paste(im,(i%4*256,i//4*256),im)
            pages.append(page)
        durations = [140]*len(pages)
        if kind == "death": durations[-1] = 840
        pages[0].save(REVIEW/(canonical_file_name(kind+"-preview.gif")),save_all=True,append_images=pages[1:],duration=durations,loop=0,disposal=2)
    report=dict(frameCount=len(records),size=[128,128],commonBodyHeight=common_height,baselineY=120,
                outlineColor=list(STROKE),palette=[list(c) for c in COLORS],frames=records,
                unifier=Path(__file__).resolve().relative_to(ROOT).as_posix(),
                sourceDirectory=SOURCE.relative_to(ROOT).as_posix(),outputDirectory=OUT.relative_to(ROOT).as_posix(),
                actionFrameCounts=dict(idle=8,walk=32,attack=24,death=56),
                generationTool="Python: Pillow, NumPy, SciPy; existing generated sheets for idle/walk/attack",
                prompts=inputs["prompts"],
                note="Death uses original source poses with a fixed scale and horizontal origin per direction; fallen frames keep their natural height.")
    (REVIEW/"Manifest.json").write_text(json.dumps(report,indent=2)+"\n")
    expected = len(DIRECTIONS)*len(ALL_STATES)
    assert len(records)==expected and len(list(OUT.rglob('*.png')))==expected
    for record in records:
        assert hashlib.sha256((SOURCE/record['path']).read_bytes()).hexdigest()==record['sourceSha256']
    print(f'PASS: {expected} RGBA128 frames (56 death), shared palette, binary alpha, uniform2px outlines, baseline120, originals unchanged.')
    print('Output:',OUT)
    print('Review:',REVIEW/'Comparison.png')


if __name__ == "__main__": main()
