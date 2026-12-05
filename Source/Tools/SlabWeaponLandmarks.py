"""Reviewed landmark extraction for Mihail's existing weapon views.
Run explicitly after source art changes; includes each complete reviewed attack.
"""
from AssetNaming import file_name as canonical_file_name
from pathlib import Path
import hashlib,json
import numpy as np
from scipy import ndimage
from PIL import Image,ImageDraw
from SlabWeaponReview import detect,BASE,DIRS,ORDER,WALK,OUT
from SlabMihailWeapon import normalize_pin_row,unit


def northwest_geometry(path):
 # Reviewed directly against all four originals. In Third the material
 # detector mistakes the red handle for three pins; Fourth hides its pins
 # behind the side-on head. Never turn either into extra visible spikes.
 data=np.array(Image.open(path).convert('RGBA'));step=path.stem
 measurements={
  'First':dict(edge=[[75,75],[41,114]],inside=[.94,.34],depth=19.,
   pins=[([73,80],[61,73],12),([57,96],[45,88],13),([52,109],[39,102],13)]),
  'Second':dict(edge=[[20,109],[47,140]],inside=[.74,-.67],depth=28.,
   pins=[([22,115],[10,122],12),([28,128],[16,135],12),([39,140],[26,147],12)]),
  'Third':dict(edge=[[24,93],[51,126]],inside=[.76,-.65],depth=28.,
   pins=[([28,100],[15,108],12),([35,113],[22,121],13),([44,125],[31,133],13)]),
  'Fourth':dict(edge=[[14,102],[14,136]],inside=[1,0],depth=36.,pins=[]),
 }
 spec=measurements[step];edge=np.asarray(spec['edge'],float);inside=unit(np.asarray(spec['inside'],float))
 return data,dict(pins=[dict(base=base,tip=tip,diameter=diameter)for base,tip,diameter in spec['pins']],
  frontEdge=edge.tolist(),rowAxis=unit(edge[1]-edge[0]).tolist(),inwardAxis=inside.tolist(),
  span=float(np.linalg.norm(edge[1]-edge[0])),depth=spec['depth'],
  attach=(edge.mean(axis=0)+inside*spec['depth']).tolist(),shaft=None,
  rgbaSha256=hashlib.sha256(data.tobytes()).hexdigest())


def southeast_geometry(path):
 data=np.array(Image.open(path).convert('RGBA'));step=path.stem
 if step in ('First','Second'):
  if step=='First':
   edge=[[158,53],[200,78]];inside=[-.481,.877];depth=21.
   raw=[([155.5,55],[163,43],10),([168,60],[177,49],10),([178.5,65],[186,55],9),([187,71],[193,62],9)]
   region=[[145,30],[181,40],[207,58],[207,82],[190,88],[143,62]]
   head=[[145,53],[158,53],[200,78],[199,113],[186,113],[154,89]]
   shaft=dict(attach=[170,88],tip=[133,139],diameter=11.)
  else:
   edge=[[208,71],[237,106]];inside=[-.718,.697];depth=34.
   raw=[([211,83],[216,77],7),([218,89],[224,83],7),([224,96],[230,90],7),([230,103],[235,97],7)]
   region=[[198,58],[239,63],[252,90],[252,123],[230,125],[195,84]]
   head=[[191,74],[208,71],[237,106],[233,145],[216,151],[184,123]]
   shaft=dict(attach=[195,114],tip=[144,125],diameter=11.)
  recipe=dict(edge=edge,inside=inside,region=region,preserveHead=head,keep=[0,1,2],fractions=[.2,.5,.8],
   pins=[dict(base=base,tip=tip,diameter=diameter)for base,tip,diameter in raw])
  if step=='First':recipe['preserveCharacterLeftOf']=151
  else:recipe['pinLengthScale']=1.45
  _,pins=normalize_pin_row(data,recipe)
  extra=dict(pinRow=recipe,minimumHeadSizeRatio=.65 if step=='Second' else .82,
   maximumCorrectionPixels=7. if step=='Second' else 5.)
 else:
  # Three cylinders: their rear shafts and front caps are separate red islands,
  # not five pins. Preserve those complete projected axes and recolour the collar.
  edge=[[183,117],[145,148]];inside=[-.91,-.415];depth=25.
  raw=[([176,123],[199,133],10),([163,132],[186,142],11),([153,141],[173,151],13)]
  pins=[dict(base=base,tip=tip,diameter=diameter)for base,tip,diameter in raw]
  shaft=dict(attach=[133,123],tip=[86,111],diameter=11.)
  extra=dict(neutralConcretePolygon=[[149,134],[161,130],[167,142],[167,160],[157,165],[149,152]])
 edge=np.array(edge,float);inside=unit(np.array(inside,float));origin=edge.mean(axis=0)
 return data,dict(pins=pins,frontEdge=edge.tolist(),rowAxis=unit(edge[1]-edge[0]).tolist(),inwardAxis=inside.tolist(),
  span=float(np.linalg.norm(edge[1]-edge[0])),depth=depth,attach=(origin+inside*depth).tolist(),shaft=shaft,
  rgbaSha256=hashlib.sha256(data.tobytes()).hexdigest(),**extra)

def metal(data):
 r,g,b=np.moveaxis(data[:,:,:3].astype(float),-1,0)
 return (data[:,:,3]>128)&(r>145)&(g<r*.58)&(b>g*.38)&(b<g*1.05)&(g>25)

def geometry(path):
 if path.relative_to(BASE).parts[:2]==('Attack','NorthWest'):
  return northwest_geometry(path)
 if path.relative_to(BASE).parts[:2]==('Attack','SouthEast'):
  return southeast_geometry(path)
 if path.relative_to(BASE).as_posix()=='Attack/SouthWest/First.png':
  # The head is turned away in this pose: only tiny tips peek over its rim.
  # Use the visible slab edge instead of inventing three exposed pins.
  data=np.array(Image.open(path).convert('RGBA'));edge=np.array(((146.,61.),(191.,72.)))
  row=edge[1]-edge[0];row/=np.linalg.norm(row);inside=np.array((-.24,.97));inside/=np.linalg.norm(inside)
  depth=22.;attach=edge.mean(axis=0)+inside*depth
  return data,dict(pins=[],frontEdge=edge.tolist(),rowAxis=row.tolist(),inwardAxis=inside.tolist(),
   span=float(np.linalg.norm(edge[1]-edge[0])),depth=depth,attach=attach.tolist(),
   shaft=dict(attach=[160,88],tip=[154,141],diameter=12.),
   rgbaSha256=hashlib.sha256(data.tobytes()).hexdigest())
 data,result,_=detect(path);assert result is not None,path
 parts=result[1];centers=np.array([p['center'] for p in parts]);_,_,vv=np.linalg.svd(centers-centers.mean(axis=0),full_matrices=False)
 v=vv[0]
 if np.dot(v,centers[-1]-centers[0])<0:v=-v
 axes=[]
 ref=parts[0]['axis']
 for p in parts:axes.append(p['axis']*np.sign(np.dot(ref,p['axis'])))
 out=np.sum(axes,axis=0);out/=np.linalg.norm(out)
 r,g,b=np.moveaxis(data[:,:,:3].astype(float),-1,0)
 yy,xx=np.where((data[:,:,3]>128)&(r>160)&(g>65)&(g<r*.65)&(b<g*.35))
 torso=np.array([xx.mean(),yy.mean()]) if len(xx) else np.array([128,160])
 if np.dot(out,centers.mean(axis=0)-torso)<0:out=-out
 if path.relative_to(BASE).as_posix()=='Default/East.png':out=np.array([.63,-.78]);out/=np.linalg.norm(out)
 u=-out;pins=[]
 for p in parts:
  xy=p['xy'];normal=np.array([-out[1],out[0]]);pu=xy@out;pv=xy@normal
  base=out*(pu.min()-1)+normal*((pv.min()+pv.max())/2)
  tip=out*(pu.max()+1)+normal*((pv.min()+pv.max())/2)
  pins.append(dict(base=base.tolist(),tip=tip.tolist(),diameter=float(pv.max()-pv.min()+2)))
 bases=np.array([p['base'] for p in pins]);origin=bases.mean(axis=0)
 projections=bases@v;span=float(projections.max()-projections.min()+np.mean([p['diameter'] for p in pins])*1.6)
 concrete=(data[:,:,3]>128)&(g>34)&(b>=g*.76)&(r<=g*1.65+8)
 distances=[]
 for offset in [-.4,-.2,0,.2,.4]:
  points=origin+v*span*offset+np.arange(0,int(span*.85)+1)[:,None]*u
  ix=np.rint(points).astype(int);valid=(ix[:,0]>=0)&(ix[:,0]<256)&(ix[:,1]>=0)&(ix[:,1]<256)
  values=np.zeros(len(ix),bool);values[valid]=concrete[ix[valid,1],ix[valid,0]]
  end=8
  for t in range(8,len(values)):
   if np.any(values[max(0,t-3):t+1]):end=t
   else:break
  distances.append(end)
 depth=float(np.clip(np.median(distances),span*.25,span*.85))
 attach=origin+u*depth
 # Visible red handle pieces define a common straight axis even when a source
 # pin was drawn at a slightly different angle. Hands remain foreground.
 mask=metal(data);y,x=np.where(mask);xy=np.stack((x,y),axis=1).astype(float);delta=xy-attach
 shaft=None;best=-1
 for angle in range(-9,10,3):
  a=np.deg2rad(angle);axis=np.array([[np.cos(a),-np.sin(a)],[np.sin(a),np.cos(a)]])@u
  normal=np.array([-axis[1],axis[0]]);p=delta@axis;n=delta@normal
  take=(p>depth*.65+4)&(p<160)&(abs(n)<5)
  if take.sum()<10:continue
  length=float(np.percentile(p[take],99));score=take.sum()+length*.08-abs(angle)*.15
  if score>best:
   best=score;tip=attach+axis*(length+1);width=float(np.clip(np.percentile(n[take],95)-np.percentile(n[take],5)+2,6,16))
   shaft=dict(tip=tip.tolist(),diameter=width)
 # Reviewed resting grip axes. The head's projecting pins and the shaft need
 # not have identical screen directions in a perspective view.
 grips={'NorthEast':((106,94),(194,157)), 'East':((173,112),(171,168)),
  'SouthEast':((170,94),(101,163)), 'South':((166,79),(84,150)),
  'SouthWest':((166,73),(79,150)), 'West':((127,121),(74,146))}
 direction=path.stem if path.parent.name=='Default' else path.parent.name
 if path.parent.name=='Default' or path.parent.parent.name=='Walk':
  if direction in grips:
   first,tail=np.array(grips[direction],float)
   if path.parent.parent.name=='Walk':
    _,refgeo=geometry(BASE/'Default'/(canonical_file_name(direction+'.png')))
    v0=np.array(refgeo['rowAxis']);rotation=np.array([[v[0],-v[1]],[v[1],v[0]]])@np.array([[v0[0],v0[1]],[-v0[1],v0[0]]])
    oldorigin=np.mean([p['base'] for p in refgeo['pins']],axis=0)
    first=origin+rotation@(first-oldorigin);tail=origin+rotation@(tail-oldorigin)
   shaft=dict(attach=first.tolist(),tip=tail.tolist(),diameter=10.)
  else:shaft=None
 elif path.parent.parent.name=='Attack':
  attack_grips={'First':((151,119),(67,154)), 'Second':((184,120),(85,148)), 'Third':((205,128),(158,127))}
  if direction=='East':
   first,tail=attack_grips[path.stem];shaft=dict(attach=list(first),tip=list(tail),diameter=10.)
  elif direction=='West':
   west_grips={'First':((171,96),(115,125)), 'Third':((41,111),(94,113))}
   if path.stem in west_grips:
    first,tail=west_grips[path.stem];shaft=dict(attach=list(first),tip=list(tail),diameter=10.)
   else:shaft=None
  elif direction in ('South','NorthEast','SouthWest'):
   # These pink slab faces extend beyond the material detector's narrow
   # concrete stripe. Reviewed projected depths include the whole rigid head.
   depths={'South':{'First':25.,'Second':20.,'Third':21.},
           'NorthEast':{'First':30.,'Second':27.,'Third':26.},
           'SouthWest':{'Second':23.,'Third':27.}}
   depth=depths[direction][path.stem];attach=origin+u*depth
   grips={('South','First'):((169,66),(131,138)),
          ('NorthEast','First'):((102,80),(193,124)),
          ('SouthWest','Second'):((174,119),(48,124)),
          ('SouthWest','Third'):((171,141),(63,124))}
   if (direction,path.stem) in grips:
    first,tail=grips[direction,path.stem];shaft=dict(attach=list(first),tip=list(tail),diameter=10.)
   else:shaft=None  # The remaining handle is hidden by the foreground hands.
  else:shaft=None
 elif shaft:
  shaft['attach']=attach.tolist()
 return data,dict(pins=pins,rowAxis=v.tolist(),inwardAxis=u.tolist(),span=span,depth=depth,attach=attach.tolist(),shaft=shaft,
  rgbaSha256=hashlib.sha256(data.tobytes()).hexdigest())

def main():
 records={};sheet=Image.new('RGB',(17*192,8*216),(55,57,62));dr=ImageDraw.Draw(sheet)
 for row,d in enumerate(DIRS):
  paths=[BASE/'Default'/(canonical_file_name(d+'.png'))]+[BASE/'Walk'/d/(canonical_file_name(s+'.png')) for s in WALK]+[BASE/'Death'/d/(canonical_file_name(s+'.png')) for s in ORDER]
  attack_order=('First','Second','Third','Fourth') if d=='NorthWest' else ('First','Second','Third')
  if all((BASE/'Attack'/d/(canonical_file_name(s+'.png'))).exists() for s in attack_order):
   paths += [BASE/'Attack'/d/(canonical_file_name(s+'.png'))for s in attack_order]
  for col,p in enumerate(paths):
   data,geo=geometry(p);key=p.relative_to(BASE).as_posix();records[key]=geo
   im=Image.fromarray(data);draw=ImageDraw.Draw(im);o=np.mean([p['base'] for p in geo['pins']] if geo['pins'] else geo['frontEdge'],axis=0);u=np.array(geo['inwardAxis']);v=np.array(geo['rowAxis']);h=geo['span']/2
   quad=[o-v*h,o+v*h,o+v*h+u*geo['depth'],o-v*h+u*geo['depth']]
   draw.line([tuple(p) for p in quad+[quad[0]]],fill='#55eeee',width=2)
   for pin in geo['pins']:draw.line([tuple(pin['base']),tuple(pin['tip'])],fill='#ff55ee',width=2)
   if geo['shaft']:draw.line([tuple(geo['attach']),tuple(geo['shaft']['tip'])],fill='#55ff55',width=2)
   small=im.resize((192,192),Image.Resampling.NEAREST);sheet.paste(small,(col*192,row*216+24),small);dr.text((col*192+2,row*216+3),d+' '+('D' if col==0 else p.stem[:7]),fill='white')
 target=BASE.parents[3]/'Tools/SlabMihailWeaponLayout.json'
 previous=json.loads(target.read_text())['frames'] if target.exists() else {}
 ordered={key:records[key] for key in previous if key in records};ordered.update(records)
 target.write_text(json.dumps(dict(version=1,sourceSize=256,
  note='Reviewed projected axes and visible material landmarks; source art unchanged; Default/Walk/Death and all eight attacks, including four NorthWest poses.',frames=ordered),indent=2))
 sheet.save(OUT/'WeaponLandmarks.png');print('Saved',len(records),'weapon layouts')
if __name__=='__main__':main()
