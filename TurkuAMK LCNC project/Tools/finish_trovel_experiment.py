"""Finish imagegen's eight directional sheets as a consistent Unity sprite set.

Requires Pillow, NumPy and SciPy. Inputs: Tools/outputs/trovel-unified-v1/inputs.json.
Original artwork is read only. Each generated cell keeps its own action pose.
"""
from pathlib import Path
import hashlib
import json
import shutil
import uuid

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "Assets/Enemys/Stage1/TrovelManiac/SpriteFrames"
REVIEW = ROOT / "Tools/outputs/trovel-unified-v1"
OUT = SOURCE.parent / "Experiments/UnifiedFrames_v1"
DIRECTIONS = ["South", "SouthWest", "West", "NorthWest", "North", "NorthEast", "East", "SouthEast"]
STATES = ["Default", "LeftFirst", "LeftSecond", "RightFirst", "RightSecond", "First", "Second", "Third"]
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
    if state == "Default": return Path("Default") / (direction + ".png")
    return Path("Walk" if state in STATES[1:5] else "Attack") / direction / (state + ".png")


def meta(path, folder=False):
    target = Path(str(path) + ".meta")
    if target.exists():
        previous = target.read_text()
        corrected = previous.replace("spriteAlignment: 9", "alignment: 9")
        if corrected != previous: target.write_text(corrected, encoding="utf-8")
        return
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "lcnc/trovel-unified-v1/" + path.relative_to(ROOT).as_posix()).hex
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


def clean_cell(image):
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
    return Image.fromarray(data).crop((xx.min(), yy.min(), xx.max()+1, yy.max()+1))


def material_masks(rgb, mask):
    r,g,b = np.moveaxis(rgb.astype(float), -1, 0)
    yy = np.indices(mask.shape)[0]
    helmet = mask & (yy < 40) & (g > r*.55) & (b < g*.65) & (r > 100)
    orange = mask & (yy >= 40) & (r > 95) & (g < r*.66) & (b < g*.7)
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
    data = np.asarray(canvas).copy()
    mask = data[:,:,3] > 0
    rgb = data[:,:,:3].astype(float)
    materials = material_masks(rgb,mask)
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
    interior = ndimage.binary_erosion(mask, structure=np.ones((3,3)), iterations=2)
    ring = mask & ~interior
    # Keep the outline color exclusive to the two-pixel contour. Interior
    # dark areas use a distinct dark-brown fill, avoiding variable-width black.
    colors[interior & np.all(colors==STROKE,axis=-1)] = COLORS[1]
    colors[ring] = STROKE
    data[:,:,:3] = colors
    data[:,:,3] = mask*255
    data[~mask] = 0
    result = Image.fromarray(data)
    assert result.size == (128,128)
    assert set(np.unique(data[:,:,3])) == {0,255}
    assert np.all(data[ring,:3] == STROKE)
    assert not np.any(np.all(data[interior,:3]==STROKE,axis=-1))
    assert result.getbbox()[3] == 121
    return result, dict(bounds=list(result.getbbox()), baselineY=120, outlinePixels=2,
                        outlineMetric="two inward 8-neighbour pixel rings", opaquePixels=int(mask.sum()))


def main():
    inputs = json.loads((REVIEW/"inputs.json").read_text())
    OUT.mkdir(parents=True,exist_ok=True)
    sheets = REVIEW/"SourceSheets"
    sheets.mkdir(parents=True,exist_ok=True)
    cells = {}
    for direction in DIRECTIONS:
        source_sheet = Path(inputs["sheets"][direction])
        if not source_sheet.is_absolute(): source_sheet = REVIEW/source_sheet
        sheet = Image.open(source_sheet).convert("RGBA")
        if source_sheet.resolve() != (sheets/(direction+".png")).resolve():
            shutil.copyfile(source_sheet,sheets/(direction+".png"))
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
    atlas = Image.new("RGBA",(1024,1024))
    before = Image.new("RGBA",atlas.size)
    records = []
    frames = {}
    for row,direction in enumerate(DIRECTIONS):
        for col,state in enumerate(STATES):
            relative = relative_frame(direction,state)
            source = SOURCE/relative
            output = OUT/relative
            output.parent.mkdir(parents=True,exist_ok=True)
            result,metrics = finish(cells[direction,state],common_height,reference_materials)
            result.save(output)
            meta(output)
            frames[direction,state] = result
            atlas.paste(result,(col*128,row*128))
            before.paste(Image.open(source),(col*128,row*128))
            records.append(dict(path=relative.as_posix(),sourceSha256=hashlib.sha256(source.read_bytes()).hexdigest(),
                                outputSha256=hashlib.sha256(output.read_bytes()).hexdigest(),**metrics))
    for folder in [OUT.parent,OUT]+sorted([p for p in OUT.rglob('*') if p.is_dir()]): meta(folder,folder=True)
    atlas.save(REVIEW/"unified-atlas.png")
    # Review artifact: consistent order, original on left, experiment on right.
    comparison = Image.new("RGB",(2080,1060),(63,66,73))
    comparison.paste(before,(8,30),before)
    comparison.paste(atlas,(1048,30),atlas)
    draw = ImageDraw.Draw(comparison)
    draw.text((12,8),"ORIGINAL | rows S, SW, W, NW, N, NE, E, SE",fill="white")
    draw.text((1052,8),"UNIFIED v1 | idle, walk L1 L2 R1 R2, attack 1 2 3",fill="white")
    comparison.save(REVIEW/"comparison.png")
    # Each preview shows all directions together at a readable 2x pixel scale.
    for kind,sequence in [("walk",["Default","LeftFirst","LeftSecond","Default","RightFirst","RightSecond"]),
                          ("attack",["Default","First","Second","Third","Third","Second","First","Default"])]:
        pages=[]
        for state in sequence:
            page=Image.new("RGB",(1024,512),(63,66,73))
            for i,direction in enumerate(DIRECTIONS):
                im=frames[direction,state].resize((256,256),Image.Resampling.NEAREST)
                page.paste(im,(i%4*256,i//4*256),im)
            pages.append(page)
        pages[0].save(REVIEW/(kind+"-preview.gif"),save_all=True,append_images=pages[1:],duration=140,loop=0,disposal=2)
    report=dict(frameCount=len(records),size=[128,128],commonBodyHeight=common_height,baselineY=120,
                outlineColor=list(STROKE),palette=[list(c) for c in COLORS],frames=records,
                generationTool="built-in image_gen",prompts=inputs["prompts"],
                note="Experimental edited variants. Source poses were imagegen edit constraints; inspect animation before adopting.")
    (REVIEW/"manifest.json").write_text(json.dumps(report,indent=2)+"\n")
    assert len(records)==64 and len(list(OUT.rglob('*.png')))==64
    for record in records:
        assert hashlib.sha256((SOURCE/record['path']).read_bytes()).hexdigest()==record['sourceSha256']
    print('PASS: 64 RGBA128 frames, shared palette, binary alpha, uniform2px outlines, baseline120, originals unchanged.')
    print('Output:',OUT)
    print('Review:',REVIEW/'comparison.png')


if __name__ == "__main__": main()
