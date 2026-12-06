"""Normalize reviewed imagegen in-betweens, then optionally install their sprite bindings.

python Tools/SlabMihailAnimationAdditions.py --install

Original SourceSpriteFrames and canonical SpriteFrames are never rewritten.
--install only installs entries explicitly approved in the companion recipe.
"""
from __future__ import annotations

from AssetNaming import file_name as canonical_file_name
import argparse
import hashlib
import json
from pathlib import Path
import re

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.spatial import cKDTree

from SlabMihailUnifier import (ACTOR, ROOT, PREFAB, DIRECTIONS, BODY_HEIGHT,
    STROKE, NEIGHBOURS, common_palette, helmet_anchor, metadata, folder_metadata)
from NailGunnerUnifier import lab

RECIPE = Path(__file__).with_suffix('.json')
REVIEW = ROOT/'Tools/Outputs/SlabMihailAnimationExpansion'


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def frame(image):
    data = np.array(image.convert('RGBA'))
    solid = data[:,:,3] >= 128
    y,x = np.where(solid)
    if not len(x): raise ValueError('Missing opaque artwork')
    # The generator's very faint outer matte is not part of the silhouette.
    # No opaque character pixels or internal anatomy are removed.
    data[~solid] = 0
    data[:,:,3] = solid*255
    return dict(data=data,bounds=(int(x.min()),int(y.min()),int(x.max()+1),int(y.max()+1)))


def normalize(entry, source):
    original = frame(Image.open(source))
    references = [frame(Image.open(ACTOR/'SpriteFrames'/p)) for p in entry['between']]
    target_x = np.mean([helmet_anchor(f,True)[0] for f in references])
    target_width = np.mean([helmet_anchor(f,True)[1] for f in references])
    x,width,_,helmet_bottom = helmet_anchor(original,True)
    scale = target_width/width
    canvas = Image.open(ACTOR/'SpriteFrames'/entry['between'][0]).width
    baseline = canvas-7
    top = baseline-BODY_HEIGHT
    source_top,source_bottom = original['bounds'][1],original['bounds'][3]
    neck = min(source_bottom-35,helmet_bottom+.09*(source_bottom-source_top))
    split = round(top+(neck-source_top)*scale)
    body_scale = (baseline-split)/(source_bottom-neck)
    x0 = x-target_x/scale; x1 = x0+canvas/scale
    y0 = source_top-top/scale; y2 = neck+(canvas-split)/body_scale
    mesh=[((0,0,canvas,split),(x0,y0,x0,neck,x1,neck,x1,y0)),
        ((0,split,canvas,canvas),(x0,neck,x0,y2,x1,y2,x1,neck))]
    image = Image.fromarray(original['data']).convert('RGBa').transform((canvas,canvas),
        Image.Transform.MESH,mesh,Image.Resampling.BICUBIC).convert('RGBA')
    data=np.array(image); solid=data[:,:,3]>=128
    palette=common_palette([]); tree=cKDTree(lab(palette))
    _,closest=tree.query(lab(data[solid,:3])); data[solid,:3]=palette[closest]
    outer=ndimage.binary_dilation(solid,NEIGHBOURS); core=ndimage.binary_erosion(solid,NEIGHBOURS)
    contour=outer&~core
    data[:,:,3]=outer*255; data[contour,:3]=STROKE; data[~outer]=0
    result=Image.fromarray(data); bounds=result.getbbox()
    assert min(bounds[0],bounds[1],canvas-bounds[2],canvas-bounds[3])>=3,(entry['id'],bounds)
    assert set(np.unique(data[:,:,3]))=={0,255}
    assert np.all(data[contour,:3]==STROKE)
    return result,dict(bounds=bounds,helmetCentre=float(target_x),helmetWidth=float(target_width),
        headScale=float(scale),bodyScale=float(body_scale),nativeSize=canvas,outlinePixels=2,
        sourceSha256=sha(source),colors=int(len(np.unique(data[outer,:3],axis=0))))


def guid(path):
    return re.search(r'^guid: (\w+)',Path(str(path)+'.meta').read_text(),re.M)[1]


def array(block,key,values):
    block=re.sub(r'^    '+re.escape(key)+r':(?: \[\]\n|\n(?:    - [^\n]+\n)*)','',block,flags=re.M)
    return block+'    '+key+':\n'+''.join('    - '+v+'\n'for v in values)


def wire_bindings(config=None):
    config=config or json.loads(RECIPE.read_text())
    text=PREFAB.read_text()
    for direction,profile in config.get('bindings',{}).items():
        start=text.index('  - direction: '+str(DIRECTIONS.index(direction))+'\n')
        end=text.find('  - direction: ',start+1)
        if end<0:end=text.index('  directionCamera:',start)
        block=text[start:end]
        for key in ('walk','walkSettleFrames','attackPreparation','attackRecovery'):
            if key not in profile:continue
            files=[ACTOR/'SpriteFrames'/p for p in profile[key]]
            if not all(p.exists()for p in files):raise ValueError('Missing approved '+direction+' '+key)
            values=['{fileID: 21300000, guid: '+guid(p)+', type: 3}'for p in files]
            block=array(block,key,values)
        for key in ('walkPoseWeights','attackPreparationWeights','attackRecoveryWeights'):
            if key in profile:block=array(block,key,[str(x)for x in profile[key]])
        text=text[:start]+block+text[end:]
    PREFAB.write_text(text)


def run(install=False, wire_prefab=True):
    config=json.loads(RECIPE.read_text()); REVIEW.mkdir(parents=True,exist_ok=True)
    # Validate the whole recipe before installing anything. New artwork cannot
    # target a canonical pose, even if a recipe path is edited accidentally.
    outputs=set()
    canonical={'Default','First','Second','Third','Fourth','Fifth','Sixth','Seventh','Eighth',
        'LeftFirst','LeftSecond','RightFirst','RightSecond'}
    for entry in config['frames']:
        source=(ROOT/entry['source']).resolve()
        destination=(ACTOR/'SpriteFrames'/entry['output']).resolve()
        if not source.is_relative_to(ACTOR/'SourceSpriteFrames/Additions'):
            raise ValueError('Additional sources must be kept separate from the originals')
        if not destination.is_relative_to(ACTOR/'SpriteFrames') or destination.stem in canonical:
            raise ValueError('Cannot replace canonical artwork: '+entry['output'])
        parts=destination.relative_to(ACTOR/'SpriteFrames').parts
        if len(parts)!=3 or parts[0] not in ('Walk','Attack') or parts[1] not in DIRECTIONS or destination.suffix!='.png':
            raise ValueError('Expected an additional Walk/Attack directional PNG')
        if destination in outputs:raise ValueError('Duplicate output: '+entry['output'])
        outputs.add(destination)
        if sha(source)!=entry['sourceSha256']:raise ValueError('Reviewed source changed: '+entry['id'])
    records=[]
    for entry in config['frames']:
        source=ROOT/entry['source']; before=sha(source)
        if entry.get('sourceSha256') and before != entry['sourceSha256']:
            raise ValueError('Reviewed source changed: '+entry['id'])
        image,record=normalize(entry,source)
        image.save(REVIEW/(canonical_file_name(entry['id']+'.png')))
        if install and entry.get('approved'):
            destination=ACTOR/'SpriteFrames'/entry['output']
            if source.resolve()==destination.resolve():raise ValueError('Cannot overwrite a source')
            folder_metadata(destination.parent)
            image.save(destination); metadata(source,destination,maximum=512 if image.width>256 else 256)
        assert sha(source)==before,'Raw generated art changed'
        frames=[Image.open(ACTOR/'SpriteFrames'/entry['between'][0]).convert('RGBA'),image,
            Image.open(ACTOR/'SpriteFrames'/entry['between'][1]).convert('RGBA')]
        cell=max(f.width for f in frames)
        sheet=Image.new('RGB',(cell*2*3,cell*2+24),(48,50,54));draw=ImageDraw.Draw(sheet)
        for col,(pose,label)in enumerate(zip(frames,('Before',entry['id'],'After'))):
            canvas=Image.new('RGBA',(cell,cell));canvas.alpha_composite(pose,((cell-pose.width)//2,cell-pose.height))
            large=canvas.resize((cell*2,cell*2),Image.Resampling.NEAREST)
            sheet.paste(large,(col*cell*2,24),large);draw.text((col*cell*2+5,5),label,fill='white')
        sheet.save(REVIEW/(canonical_file_name(entry['id']+'-Comparison.png')))
        records.append(dict(id=entry['id'],approved=bool(entry.get('approved')),**record))
    if install and wire_prefab:wire_bindings(config)
    (REVIEW/'Manifest.json').write_text(json.dumps(records,indent=2))
    print('Reviewed',len(records),'candidates; installed',sum(bool(e.get('approved'))for e in config['frames'])if install else 0)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--install',action='store_true')
    run(parser.parse_args().install)
