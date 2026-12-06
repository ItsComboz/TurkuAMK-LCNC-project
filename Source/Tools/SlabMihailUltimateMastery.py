"""Reviewed extra ultimate poses; originals and other animation families are immutable."""
from __future__ import annotations

from AssetNaming import file_name as canonical_file_name
import hashlib
import json
import re
import uuid
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.spatial import cKDTree

from SlabMihailUnifier import ACTOR, ROOT, STROKE, NEIGHBOURS, common_palette, metadata, folder_metadata
from NailGunnerUnifier import lab

RECIPE = Path(__file__).with_suffix('.json')
REVIEW = ROOT/'Tools/Outputs/SlabMihailUltimateMastering'
CANVAS, BASELINE = 320, 288


def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest()


def cap(data, maximum_y=None):
    r,g,b=np.moveaxis(data[:,:,:3].astype(float),-1,0)
    gold=(data[:,:,3]>=128)&(r>170)&(g>110)&(b<g*.42)&(r<g*2.2)
    if maximum_y is not None: gold[int(maximum_y):]=False
    labels,count=ndimage.label(ndimage.binary_closing(gold,NEIGHBOURS))
    candidates=[]
    for i in range(1,count+1):
        y,x=np.where(labels==i)
        if len(x)>=max(12,gold.sum()*.06):
            candidates.append((y.min(),len(x),(x.min(),y.min(),x.max()+1,y.max()+1),i))
    if not candidates: raise ValueError('Missing intact yellow helmet')
    _,_,bounds,index=min(candidates,key=lambda v:v[0])
    return tuple(int(v)for v in bounds),gold&(labels==index)


def normalize(entry, images):
    source=ROOT/entry['source']
    if sha(source)!=entry['sourceSha256']:raise ValueError('Reviewed source changed: '+entry['id'])
    data=np.array(Image.open(source).convert('RGBA'));solid=data[:,:,3]>=128
    # Imagegen may leave an extremely faint external matte. Only its opaque
    # painted silhouette is retained; no opaque anatomy is erased or patched.
    data[~solid]=0;data[:,:,3]=solid*255
    y,x=np.where(solid);bounds=(int(x.min()),int(y.min()),int(x.max()+1),int(y.max()+1))
    helmet,helmet_mask=cap(data)
    reference=np.array(images['Default']);reference_y=np.where(reference[:,:,3]>=128)[0]
    target_cap,target_mask=cap(reference,reference_y.min()+(reference_y.max()-reference_y.min())*.27)
    target_width=target_cap[2]-target_cap[0]
    source_width=helmet[2]-helmet[0]
    # Match the exact body pose being edited. Default's visible brim differs
    # under perspective and can be partly hidden by raised hands.
    # Detect at reference-edit resolution: at native resolution closing can
    # accidentally join the helmet and vest across a one-pixel neck gap.
    body_reference=np.array(images[entry['bodyReference']].resize((CANVAS*3,CANVAS*3),Image.Resampling.NEAREST))
    pose_cap,_=cap(body_reference)
    pose_width=(pose_cap[2]-pose_cap[0])/3
    scale=entry.get('scaleOverride',pose_width/source_width)
    r,g,b=np.moveaxis(data[:,:,:3].astype(float),-1,0)
    rows,columns=np.indices(solid.shape)
    trousers=solid&(r>160)&(g>65)&(g<165)&(r>g*1.5)&(g>r*.30)&(b<g*.72)
    trouser_labels,count=ndimage.label(trousers,NEIGHBOURS);trouser_areas=np.bincount(trouser_labels.ravel());trouser_areas[0]=0
    py,px=np.where(trouser_labels==trouser_areas.argmax())
    leg_width=max(1,int(px.max()-px.min()+1))
    # A descending hammer can be lower and larger than a boot. Restrict foot
    # detection to the trouser footprint, so its head never shifts the actor.
    foot_region=(columns>=px.min()-leg_width*.15)&(columns<=px.max()+leg_width*.15)
    foot_region&=rows>=py.min()+(py.max()-py.min())*.48
    boots=solid&foot_region&(r<180)&(g<150)&(b<125)&(r>g+3)&(g>b)
    labels,count=ndimage.label(boots,NEIGHBOURS);areas=np.bincount(labels.ravel());areas[0]=0
    selected=np.argsort(areas)[-2:] if count>=2 else [areas.argmax()]
    by,bx=np.where(np.isin(labels,selected)&(labels>0))
    if len(bx)<50:raise ValueError('Boots need review: '+entry['id'])
    anchor,sole=entry.get('sole',((int(bx.min())+int(bx.max())+1)/2,int(by.max())+1))
    ref=np.array(images['Default']);weights=np.array([.2126,.7152,.0722])
    gain=float(np.clip(np.median(ref[target_mask,:3]@weights)/np.median(data[helmet_mask,:3]@weights),.90,1.10))
    data[:,:,:3]=np.rint(np.clip(data[:,:,:3]*gain,0,255)).astype(np.uint8)
    transform=(1/scale,0,anchor-CANVAS/(2*scale),0,1/scale,sole-BASELINE/scale)
    image=Image.fromarray(data).convert('RGBa').transform((CANVAS,CANVAS),Image.Transform.AFFINE,transform,Image.Resampling.BICUBIC).convert('RGBA')
    result=np.array(image);opaque=result[:,:,3]>=128
    palette=common_palette([]);_,closest=cKDTree(lab(palette)).query(lab(result[opaque,:3]));result[opaque,:3]=palette[closest]
    core=ndimage.binary_erosion(opaque,NEIGHBOURS);outer=ndimage.binary_dilation(opaque,NEIGHBOURS);ring=outer&~core
    result[:,:,3]=outer*255;result[ring,:3]=STROKE;result[~outer]=0
    image=Image.fromarray(result);box=image.getbbox()
    assert min(box[0],box[1],CANVAS-box[2],CANVAS-box[3])>=3,(entry['id'],'clipped',box)
    assert set(np.unique(result[:,:,3]))=={0,255}
    return image,dict(sourceSha256=sha(source),sourceSize=list(data.shape[1::-1]),bounds=box,
        helmetSourceBounds=helmet,sourceSole=[anchor,sole],scale=float(scale),exposureGain=gain,
        contourPixels=2,policy='Isotropic helmet-size match and boot registration; no limb warping or crossfades')


def review_available():
    config=json.loads(RECIPE.read_text());REVIEW.mkdir(parents=True,exist_ok=True)
    for direction in {e['direction']for e in config['frames']}:
        # Review reads the currently installed canonical sprites only.
        images={}
        default=Image.open(ACTOR/'SpriteFrames/Default'/(canonical_file_name(direction+'.png'))).convert('RGBA')
        canvas=Image.new('RGBA',(CANVAS,CANVAS));canvas.alpha_composite(default,((CANVAS-default.width)//2,BASELINE-default.height+7));images['Default']=canvas
        for path in (ACTOR/'SpriteFrames/Ultimate'/direction).glob('*.png'):images[path.stem]=Image.open(path).convert('RGBA')
        entries=[e for e in config['frames']if e['direction']==direction and (ROOT/e['source']).exists()]
        for entry in entries:
            try: image,record=normalize(entry,images)
            except (AssertionError,ValueError) as error:
                print('REVIEW REQUIRED',entry['id'],error)
                continue
            image.save(REVIEW/(canonical_file_name(entry['id']+'.png')))
            sheet=Image.new('RGB',(CANVAS*3,CANVAS+24),(47,46,43));draw=ImageDraw.Draw(sheet)
            for i,(im,label)in enumerate([(images[entry['between'][0]],'Before'),(image,entry['name']),(images[entry['between'][1]],'After')]):
                sheet.paste(im,(i*CANVAS,24),im);draw.text((i*CANVAS+6,5),label,fill='white')
            sheet.save(REVIEW/(canonical_file_name(entry['id']+'-Comparison.png')))
            (REVIEW/(canonical_file_name(entry['id']+'.json'))).write_text(json.dumps(record,indent=2)+'\n')
            print(entry['id'],record['bounds'],'helmet',record['helmetSourceBounds'],'scale',round(record['scale'],3))


def install(direction, spec, images, guids, records, impact):
    """Install reviewed additions without modifying any original source pose."""
    config=json.loads(RECIPE.read_text())
    entries=[e for e in config['frames'] if e['direction']==direction and e.get('approved')]
    if not entries:return spec,impact
    output=ACTOR/'SpriteFrames/Ultimate'/direction
    for entry in entries:
        source=ROOT/entry['source'];target=ACTOR/'SpriteFrames'/entry['output']
        for folder in (source.parent.parent,source.parent):folder_metadata(folder)
        image,record=normalize(entry,images)
        image.save(target)
        guids[entry['name']]=metadata(source,target,maximum=512)
        meta=Path(str(target)+'.meta')
        meta.write_text(re.sub(r'spritePivot: \{[^}]+\}',f'spritePivot: {{x: 0.5, y: {25/CANVAS}}}',meta.read_text()))
        # Source artwork is preserved at full resolution and has its own GUID.
        source_meta=Path(str(source)+'.meta')
        if not source_meta.exists():
            metadata(source,source,maximum=2048)
            source_guid=uuid.uuid5(uuid.NAMESPACE_URL,'lcnc/slab-mihail/raw-addition/'+entry['source']).hex
            source_meta.write_text(re.sub(r'(?m)^guid: \w+','guid: '+source_guid,source_meta.read_text()))
        images[entry['name']]=image
        records.append(dict(name=entry['name'],outputSha256=sha(target),addition=True,**record))
    phases=config['bindings'][direction]
    for phase in ('ultimateWindup','ultimateFlight','ultimateRecovery'):
        assert len(phases[phase])==len(phases[phase+'Weights'])
        assert all(w>0 for w in phases[phase+'Weights'])
        assert all(name in images for name in phases[phase])
    spec=dict(spec,names=tuple(n for n in images if n!='Default'),phases=phases)
    return spec,config.get('impactOverrides',{}).get(direction,impact)


if __name__=='__main__': review_available()
