"""Reviewed jump-ultimate normalization. Source pixels and other cycles are read only."""
from __future__ import annotations

from AssetNaming import file_name as canonical_file_name
import hashlib
import json
from pathlib import Path
import re

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.spatial import cKDTree

from SlabMihailUnifier import (ACTOR, ROOT, PREFAB, DIRECTIONS, BODY_HEIGHT,
    BODY_WIDTH_SCALE, PIXELS_PER_UNIT, STROKE, NEIGHBOURS, load, prepare,
    reference_palette, common_palette, metadata, folder_metadata)
from SlabMihailWeapon import layout, unit
from SlabMihailAnimationAdditions import array as yaml_array
from NailGunnerUnifier import lab
from SlabMihailUltimateProfiles import PROFILES as OTHER_PROFILES, REVIEWED_RGBA as OTHER_RGBA

CANVAS = 320
BASELINE = CANVAS - 32  # Keep the painted falling dirt, below the boot plane.
PIVOT_Y = (32 - 7) / CANVAS
REVIEW = ROOT/'Tools/Outputs/SlabMihailUltimateEast'
NAMES = ('First','Second','Third','Fourth','Fifth','Sixth','Seventh','Eighth')
REVIEWED_RGBA = {
    'First': '589aeb61f6b916fe51b833a9791aa1224eab3240507eb026d4493bec9cdd1f32',
    'Second': 'c40bb7e80a4318a08ab7197b4529a4819979d9db6408f5b1e7ae6a1b0085cfc1',
    'Third': 'acde2a0f79733d0f510e3f6a6c56f5726a7302df9e38e6f0ddae77c869d06e68',
    'Fourth': '00ef28028209adb06dd587b0c5e1498209c190ed156cdd85d38e7b1796e12127',
    'Fifth': '67bff558c7e1651dd28455b0c8844b2c0035eba1df45975d04927bb33f709e9c',
    'Sixth': '8bfc1ad51b3f47d9a225ed33da1aaa71771e74b3b45c9be0926dce83d18146b1',
    'Seventh': '965fdbc9fcc715958a1bcc4ce044fd45db21e06ca1d4425051bb2938c3180af8',
    'Eighth': 'db6f11bb2b6802854d44acc2eaa7e7a2b39bb7fc2af72b96a685ed95a51ec014',
}
# Full helmet silhouettes, paired with the original sole plane. Matching a
# weapon-inclusive bounding box would stretch crouches and compress the leap.
HELMETS = {'Default':(84,4,168,65),'First':(117,110,167,141),
    'Second':(130,121,178,149),'Third':(107,73,157,109),
    'Fourth':(99,79,142,118),'Fifth':(111,52,153,92),
    'Sixth':(94,86,142,126),'Seventh':(135,90,182,124),'Eighth':(135,116,183,149)}
SOLES = {'First':(125.5,240),'Second':(127,238),'Third':(123,207),
    'Fourth':(124,204),'Fifth':(132,173),'Sixth':(120.5,217),
    'Seventh':(117,229),'Eighth':(126,246)}
# Projected tool landmarks: front edge, shaft attachment, exposed shaft end,
# and each painted pin's root/tip. The five overhead/contact images have four
# generated pins; normalize those locally to the canonical three.
TOOLS = {
 'First':(((153,150),(170,164)),(157,171),(150,194),
    (((153,150),(149,146)),((160,155),(155,150)),((167,161),(163,156)))),
 'Second':(((159,160),(175,175)),(162,181),(155,202),
    (((159,160),(155,155)),((166,166),(161,161)),((172,172),(167,167)))),
 'Third':(((155,117),(173,132)),(157,141),(153,166),
    (((155,117),(150,112)),((162,122),(157,117)),((169,128),(164,123)))),
 'Fourth':(((100,60),(119,43)),(125,72),(148,88),
    (((100,59),(94,53)),((106,54),(100,48)),((112,49),(106,43)),((117,44),(111,38)))),
 'Fifth':(((104,16),(95,39)),(119,35),(146,46),
    (((104,17),(94,13)),((101,24),(91,20)),((98,31),(88,27)),((95,38),(85,34)))),
 'Sixth':(((118,72),(139,57)),(141,82),(165,111),
    (((119,72),(111,65)),((126,66),(118,59)),((132,61),(124,54)),((139,57),(131,50)))),
 'Seventh':(((207,198),(192,221)),(188,194),(174,181),
    (((207,198),(215,205)),((202,205),(210,212)),((198,212),(206,219)),((193,219),(201,226)))),
 'Eighth':(((210,215),(198,239)),(190,219),(174,209),
    (((209,215),(218,222)),((205,222),(214,229)),((201,229),(210,235)),((197,235),(205,241))))}
PROFILES = {
 'ultimateWindup':('Default','First','Second','First'),
 'ultimateWindupWeights':(.18,.29,.26,.27),
 'ultimateFlight':('Third','Fourth','Fifth','Sixth','Seventh'),
 'ultimateFlightWeights':(.16,.23,.22,.21,.18),
 'ultimateRecovery':('Eighth','Second','First','Default'),
 'ultimateRecoveryWeights':(.32,.22,.26,.20)}


def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest()


def profile(direction):
    if direction == 'East':
        return dict(names=NAMES,helmets=HELMETS,soles=SOLES,tools=TOOLS,pinDiameter=8,
            phases=PROFILES,hashes=REVIEWED_RGBA,impact=('Eighth',(207,243)))
    result=dict(OTHER_PROFILES[direction]);result['hashes']=OTHER_RGBA[direction]
    return result


def tool_geometry(name, data, spec=None):
    spec=spec or profile('East')
    edge, attach, tail, points = spec['tools'][name]
    edge=np.asarray(edge,float);origin=edge.mean(axis=0);attach=np.asarray(attach,float)
    inward=unit(attach-origin);row=unit(edge[1]-edge[0])
    pins=[dict(base=list(a),tip=list(b),diameter=spec.get('pinDiameters',{}).get(name,spec['pinDiameter']))for a,b in points]
    geo=dict(frontEdge=edge.tolist(),rowAxis=row.tolist(),inwardAxis=inward.tolist(),
        span=float(np.linalg.norm(edge[1]-edge[0])),depth=float(np.linalg.norm(attach-origin)),
        attach=attach.tolist(),shaft=dict(attach=attach.tolist(),tip=list(tail),diameter=spec.get('shaftDiameters',{}).get(name,7)),
        pins=pins,maximumCorrectionPixels=spec.get('maximumCorrectionPixels',{}).get(name,3.),
        minimumHeadSizeRatio=spec.get('minimumHeadSizeRatios',{}).get(name,.88),
        occluded=name in spec.get('occludedTool',()), preserveTool=name in spec.get('preserveTool',()),
        rgbaSha256=spec['hashes'][name],overhead=('sharedHelmetWidth' in spec or spec.get('calibrateOverhead',False)) and (name in spec.get('overheadPoses',spec['phases']['ultimateFlight']) or name==spec['impact'][0]))
    if len(pins)==4:
        # A narrowly bounded tool-only region, away from the head, boots and
        # hands. Existing concrete below the pin roots is restored in-place.
        all_points=np.asarray([p for pair in points for p in pair]);left,top=all_points.min(axis=0)-10;right,bottom=all_points.max(axis=0)+10
        depth=np.linalg.norm(attach-origin)
        head=np.array([edge[0]-row*2,edge[1]+row*2,edge[1]+row*2+inward*depth,edge[0]-row*2+inward*depth])
        recipe=dict(edge=edge.tolist(),inside=inward.tolist(),region=[[left,top],[right,top],[right,bottom],[left,bottom]],
            preserveHead=head.tolist(),pinsOnFace=spec.get('pinsOnFace',False),
            cleanShadows=spec.get('cleanPinShadows',False),
            componentMasks=spec.get('componentPinMasks',False),pins=pins,keep=[0,1,3],fractions=[.14,.5,.86],pinLengthScale=1.,
            preserveCharacterLeftOf=184 if name in ('Seventh','Eighth') else -1)
        geo['pinRow']=recipe
        normalized=[]
        for selected,fraction in zip(recipe['keep'],recipe['fractions']):
            pin=pins[selected];base=edge[0]*(1-fraction)+edge[1]*fraction+inward*2
            normalized.append(dict(base=base.tolist(),tip=(base+np.asarray(pin['tip'])-pin['base']).tolist(),diameter=pin['diameter']))
        geo['pins']=normalized
    return geo


def wire(guids,direction='East',spec=None,impact=None):
    spec=spec or profile(direction)
    text=PREFAB.read_text();start=text.index('  - direction: '+str(DIRECTIONS.index(direction))+'\n');end=text.find('  - direction: ',start+1)
    if end<0:end=text.index('  directionCamera:',start)
    block=text[start:end]
    default=re.search(r'^guid: (\w+)',Path(str(ACTOR/'SpriteFrames/Default'/(canonical_file_name(direction+'.png')))+'.meta').read_text(),re.M)[1]
    for key,values in spec['phases'].items():
        if key.endswith('Weights'): entries=[str(v)for v in values]
        else:entries=['{fileID: 21300000, guid: '+(default if v=='Default' else guids[v])+', type: 3}'for v in values]
        block=yaml_array(block,key,entries)
    if impact is not None:
        block=re.sub(r'^    ultimateImpactPixel: [^\n]*\n','',block,flags=re.M)
        block+=f'    ultimateImpactPixel: {{x: {impact[0]:.6f}, y: {impact[1]:.6f}}}\n'
    PREFAB.write_text(text[:start]+block+text[end:])


def render_review(images, records, spec=None, direction='East', review=REVIEW):
    spec=spec or profile(direction);phases=spec['phases']
    sheet=Image.new('RGB',(CANVAS*5,CANVAS*((len(spec['names'])+5)//5)),(48,47,43));draw=ImageDraw.Draw(sheet)
    for i,name in enumerate(('Default',)+spec['names']):
        x=i%5*CANVAS;y=i//5*CANVAS;draw.line((x,y+BASELINE,x+CANVAS,y+BASELINE),fill=(83,75,60))
        sheet.paste(images[name],(x,y),images[name]);draw.text((x+8,y+7),name,fill='white')
    sheet.save(review/'RegisteredPoses.png')
    pages=[]
    def pick(values,weights,t):
        t=max(0,min(1,t))*sum(weights)
        for pose,w in zip(values,weights):
            if t<w:return pose
            t-=w
        return values[-1]
    # Fixed world scale and origin; only the leap's existing sine lift moves.
    for tick in range(140):
        t=tick/50;pose='Default';lift=0
        if .2<=t<1.1:pose=pick(phases['ultimateWindup'],phases['ultimateWindupWeights'],(t-.2)/.9)
        elif 1.1<=t<1.8:
            progress=(t-1.1)/.7;pose=pick(phases['ultimateFlight'],phases['ultimateFlightWeights'],progress);lift=round(np.sin(progress*np.pi)*1.8*PIXELS_PER_UNIT/2.5)
        elif 1.8<=t<2.45:pose=pick(phases['ultimateRecovery'],phases['ultimateRecoveryWeights'],(t-1.8)/.65)
        page=Image.new('RGBA',(400,400),(48,47,43));d=ImageDraw.Draw(page);d.line((0,370,400,370),fill=(83,75,60));d.text((8,8),pose,fill='white')
        page.alpha_composite(images[pose],(40,370-BASELINE-lift));pages.append(page.convert('RGB'))
    atlas=Image.new('RGB',(400,400*len(pages)))
    for i,page in enumerate(pages):atlas.paste(page,(0,i*400))
    palette=atlas.quantize(colors=256,method=Image.Quantize.MEDIANCUT)
    indexed=[p.quantize(palette=palette,dither=Image.Dither.NONE)for p in pages]
    indexed[0].save(review/(canonical_file_name('ultimate-'+direction.lower()+'.gif')),save_all=True,append_images=indexed[1:],duration=20,loop=0,disposal=2,optimize=False)


def run_direction(direction,wire_prefab=False):
    spec=profile(direction);review=REVIEW.with_name(canonical_file_name('slab-mihail-ultimate-'+direction.lower()))
    source=ACTOR/'SourceSpriteFrames/Ultimate'/direction;output=ACTOR/'SpriteFrames/Ultimate'/direction
    originals={p:sha(p)for p in (ACTOR/'SourceSpriteFrames').rglob('*.png')}
    review.mkdir(parents=True,exist_ok=True);folder_metadata(output.parent);folder_metadata(output)
    reference,_=reference_palette();palette=common_palette([]);tree=cKDTree(lab(palette))
    default=load(ACTOR/'SourceSpriteFrames/Default'/(canonical_file_name(direction+'.png')));scale=BODY_HEIGHT/(default['bounds'][3]-default['bounds'][1])
    if default['sourceRgbaSha256'] != layout()['Default/'+direction+'.png']['rgbaSha256']:
        raise ValueError('Default '+direction+' changed: review the ultimate body-size reference before processing.')
    helmets=spec['helmets'];helmet_width=helmets['Default'][2]-helmets['Default'][0]
    images={};default_image=Image.open(ACTOR/'SpriteFrames/Default'/(canonical_file_name(direction+'.png'))).convert('RGBA');canvas=Image.new('RGBA',(CANVAS,CANVAS));canvas.paste(default_image,((CANVAS-default_image.width)//2,BASELINE-default_image.height+7));images['Default']=canvas
    records=[];guids={};impact=None
    for name in spec['names']:
        path=source/(canonical_file_name(name+'.png'));frame=load(path,False);data=frame['data'];data[data[:,:,3]==0]=0;solid=data[:,:,3]>=128
        data[solid,3]=255  # Eighth's painted interior is uniformly 252-254 alpha.
        labels,_=ndimage.label(solid,NEIGHBOURS);areas=np.bincount(labels.ravel());areas[0]=0;body=labels==areas.argmax()
        # Remove only the faint baked ellipse outside the painted figure. The
        # character and all opaque dirt fragments survive unchanged.
        exterior=~ndimage.binary_dilation(body,NEIGHBOURS,iterations=2)
        shadow=exterior&(data[:,:,3]>0)&(data[:,:,3]<128)&(np.max(data[:,:,:3],axis=2)<40)
        data[shadow]=0
        assert np.all(data[body,3]>=128),'Removed opaque anatomy'
        anchor,sole=spec['soles'][name];yy,xx=np.where(body);frame['bounds']=(int(xx.min()),int(yy.min()),int(xx.max()+1),sole)
        x0,y0,x1,y1=helmets[name];rgb=data[y0:y1,x0:x1,:3].astype(float);r,g,b=np.moveaxis(rgb,-1,0)
        gold=(r>170)&(g>110)&(b<g*.42)&(r<g*2.2);assert gold.sum()>30,(name,'helmet review')
        frame['exposure']=float(np.median(rgb[gold]@[.2126,.7152,.0722]));frame['anchor']=anchor
        geometry=tool_geometry(name,frame['data'],spec)
        layout()[frame['sourceKey']]=geometry
        effective_width=spec.get('scaleHelmetWidths',{}).get(name,spec.get('sharedHelmetWidth',x1-x0))
        local_scale=scale*helmet_width/effective_width
        if name==spec['impact'][0]:
            px,py=spec['impact'][1];impact=(CANVAS/2+(px-anchor)*local_scale*BODY_WIDTH_SCALE,BASELINE+(py-sole)*local_scale)
        try:
            prepared,_,core,ring,metrics=prepare(frame,default['exposure'],reference,(local_scale,CANVAS,BASELINE,anchor))
        except (AssertionError,ValueError) as error:
            raise ValueError(f'Ultimate {direction} {name}: {error}') from error
        _,closest=tree.query(lab(prepared[core,:3]));prepared[core,:3]=palette[closest]
        image=Image.fromarray(prepared);bounds=image.getbbox()
        assert min(bounds[0],bounds[1],CANVAS-bounds[2],CANVAS-bounds[3])>=3,(name,'clipped',bounds)
        assert np.all(prepared[ring,:3]==STROKE) and set(np.unique(prepared[:,:,3]))=={0,255}
        target=output/(canonical_file_name(name+'.png'));image.save(target);guids[name]=metadata(path,target,maximum=512);images[name]=image
        meta=Path(str(target)+'.meta');text=meta.read_text();text=re.sub(r'spritePivot: \{[^}]+\}',f'spritePivot: {{x: 0.5, y: {PIVOT_Y}}}',text);meta.write_text(text)
        records.append(dict(name=name,sourceSha256=originals[path],outputSha256=sha(target),bounds=bounds,
            helmetSourceBounds=helmets[name],soleSourcePoint=spec['soles'][name],sourceShadowPixelsRemoved=int(shadow.sum()),
            canonicalPinCount=len(layout()[frame['sourceKey']]['pins']),**metrics))
    from SlabMihailUltimateMastery import install as install_mastery
    spec,impact=install_mastery(direction,spec,images,guids,records,impact)
    if wire_prefab:wire(guids,direction,spec,impact)
    render_review(images,records,spec,direction,review)
    assert all(sha(p)==old for p,old in originals.items()),'Source artwork changed'
    report=dict(frameSize=CANVAS,pixelsPerUnit=PIXELS_PER_UNIT,baseline=BASELINE,pivotY=PIVOT_Y,
        contourPixels=2,contourColor=STROKE,profiles=spec['phases'],frames=records,impactPixel=impact,
        policy='Reviewed full helmet size, preserved crouching anatomy, sole registration, local three-pin tool calibration, shared canonical palette.')
    (review/'Manifest.json').write_text(json.dumps(report,indent=2)+'\n')
    print(f'PASS: {len(records)} Ultimate {direction} poses, preserved anatomy, canonical density and source PNGs unchanged.')


def run(wire_prefab=False,selected=None):
    for direction in selected or ('East','North','South','West','SouthWest','SouthEast','NorthWest','NorthEast'):run_direction(direction,wire_prefab)


if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--wire-prefab',action='store_true');parser.add_argument('--directions',nargs='+',choices=('North','East','South','West','SouthWest','SouthEast','NorthWest','NorthEast'));args=parser.parse_args();run(args.wire_prefab,args.directions)
