from AssetNaming import file_name as canonical_file_name
from pathlib import Path
from itertools import combinations
import numpy as np
from scipy import ndimage
from PIL import Image,ImageDraw
ROOT=Path(__file__).resolve().parents[1]
BASE=ROOT/'Assets/Stage1/SlabMihail/SourceSpriteFrames'
OUT=ROOT/'Tools/Outputs/SlabMihailPolish';OUT.mkdir(parents=True,exist_ok=True)
DIRS=['North','NorthEast','East','SouthEast','South','SouthWest','West','NorthWest']
ORDER=['First','Second','Third','Fourth','Fifth','Sixth','Seventh','Eighth']
WALK=['LeftFirst','LeftSecond','RightFirst','RightSecond']
ROIS={'North':(40,20,115,105),'NorthEast':(40,35,115,115),'East':(150,75,193,124),'SouthEast':(130,5,225,95),'South':(130,5,220,95),'SouthWest':(125,5,220,105),'West':(118,58,174,116),'NorthWest':(30,20,125,140)}

OVERRIDES={
 'Attack/SouthWest/Second.png':(181,91,216,140),'Attack/SouthWest/Third.png':(164,121,217,172),
 'Attack/South/First.png':(160,20,208,55),'Attack/South/Second.png':(189,76,210,120),'Attack/South/Third.png':(190,100,213,154),
 'Attack/NorthEast/First.png':(60,25,103,60),'Attack/NorthEast/Second.png':(184,78,224,107),'Attack/NorthEast/Third.png':(202,85,248,116),
 'Attack/West/First.png':(170,52,209,87),'Attack/West/Second.png':(147,90,175,131),'Attack/West/Third.png':(5,86,30,125),
 'Attack/North/First.png':(32,75,77,112),'Attack/North/Second.png':(60,90,94,124),'Attack/North/Third.png':(67,91,94,121),
 'Attack/East/First.png':(160,92,188,140),'Attack/East/Second.png':(196,90,224,140),'Attack/East/Third.png':(216,103,240,153),
 'Death/NorthEast/First.png':(65,65,103,105),'Death/NorthEast/Fourth.png':(139,4,183,34),'Death/NorthEast/Eighth.png':(132,105,173,140),
 'Death/East/First.png':(151,75,193,117),'Death/East/Second.png':(159,73,194,109),'Death/East/Third.png':(150,72,187,101),'Death/East/Fourth.png':(139,91,170,121),
 'Death/East/Fifth.png':(134,111,174,144),'Death/East/Sixth.png':(126,127,168,158),'Death/East/Seventh.png':(128,133,173,162),'Death/East/Eighth.png':(106,141,163,178),
 'Death/SouthEast/Second.png':(167,27,217,72),'Death/SouthEast/Third.png':(166,33,216,78),'Death/SouthEast/Fourth.png':(157,57,216,99),'Death/SouthEast/Fifth.png':(157,69,216,113),
 'Death/SouthEast/Eighth.png':(150,104,210,149),'Death/SouthWest/Eighth.png':(192,148,229,202),
 'Death/West/First.png':(124,67,171,120),'Death/West/Second.png':(111,94,157,143),'Death/West/Fifth.png':(110,174,157,218)}

SEEDS={
 'Default/East.png':[(163,78),(175,84),(184,91)],
 'Death/NorthEast/Fourth.png':[(148,23),(156,18),(164,13)],
 'Death/East/First.png':[(164,86),(172,94),(180,101)],
 'Death/East/Second.png':[(167,83),(175,91),(185,101)],
 'Death/East/Third.png':[(159,81),(168,85),(175,90)],
 'Death/East/Fourth.png':[(148,101),(154,106),(161,111)],
 'Death/East/Fifth.png':[(144,119),(155,123),(166,129)],
 'Death/East/Seventh.png':[(139,142),(150,142),(162,144)],
 'Death/East/Eighth.png':[(119,163),(134,156),(150,150)],
 'Death/SouthEast/Second.png':[(178,45),(190,53),(200,61)],
 'Death/SouthEast/Third.png':[(181,54),(191,61),(202,69)],
 'Death/SouthEast/Fourth.png':[(175,72),(187,79),(199,87)],
 'Death/SouthEast/Fifth.png':[(173,84),(186,93),(198,102)],
 'Death/SouthEast/Eighth.png':[(167,119),(181,126),(194,134)],
 'Death/SouthWest/Eighth.png':[(208,166),(213,179),(220,190)],
 'Default/West.png':[(142,73),(144,85),(146,98)],
 'Death/West/First.png':[(147,83),(149,95),(151,108)],
}


def detect(path):
 a=np.array(Image.open(path).convert('RGBA'));r,g,b=np.moveaxis(a[:,:,:3].astype(float),-1,0)
 m=(a[:,:,3]>128)&(r>145)&(g<r*.58)&(b>g*.38)&(b<g*1.05)&(g>25)
 roi_box=OVERRIDES.get(path.relative_to(BASE).as_posix())
 if roi_box is None and path.parent.parent.name!='Death':
  name=path.parent.name if path.parent.name in DIRS else path.stem
  roi_box=ROIS[name]
  if path.parent.parent.name=='Walk':
   import SlabMihailUnifier as unifier
   df=unifier.load(BASE/'Default'/(canonical_file_name(name+'.png')));pf=unifier.load(path)
   front=name in ('NorthEast','South','SouthEast','SouthWest')
   dx,_,dy,_=unifier.helmet_anchor(df,front);px,_,py,_=unifier.helmet_anchor(pf,front)
   shift=np.array([px-dx,py-dy,px-dx,py-dy]);roi_box=np.rint(np.array(roi_box)+shift+[-4,-4,4,4]).astype(int)
 if roi_box is not None:
  x0,y0,x1,y1=roi_box;roi=np.zeros(m.shape,bool);roi[max(0,y0):y1,max(0,x0):x1]=1;m &=roi
 labels,n=ndimage.label(m,np.ones((3,3)));parts=[]
 key=path.relative_to(BASE).as_posix()
 seeds=SEEDS.get(key)
 if seeds is None and path.parent.parent.name=='Walk' and path.parent.name=='West':
  import SlabMihailUnifier as u
  a0=u.load(BASE/'Default/West.png');b0=u.load(path)
  hx,_,hy,_=u.helmet_anchor(a0);px,_,py,_=u.helmet_anchor(b0)
  seeds=np.array(SEEDS['Default/West.png'])+[px-hx,py-hy]
 if seeds is not None:
  seeds=np.array(seeds,float);row=seeds[-1]-seeds[0];row/=np.linalg.norm(row);axis=np.array([-row[1],row[0]])
  yy,xx=np.where(m);xy=np.stack((xx,yy),axis=1).astype(float);closest=np.argmin(abs(xy@row-seeds@row[:,None]) if False else abs((xy@row)[:,None]-seeds@row),axis=1)
  manual=[]
  for i,seed in enumerate(seeds):
   pix=xy[(closest==i)&(abs((xy-seed)@axis)<14)&(abs((xy-seed)@row)<6)]
   if len(pix)<6:continue
   u0=pix@axis;v0=pix@row;center=axis*((u0.min()+u0.max())/2)+row*((v0.min()+v0.max())/2)
   manual.append(dict(area=len(pix),center=center,axis=axis.copy(),length=u0.max()-u0.min()+1,width=v0.max()-v0.min()+1,xy=pix))
  if len(manual)==3:return a,(0,manual),len(manual)
 for i in range(1,n+1):
  y,x=np.where(labels==i);area=len(x)
  if area<9 or area>380:continue
  xy=np.stack((x,y),axis=1).astype(float);center=xy.mean(axis=0)
  val,vec=np.linalg.eigh(np.cov(xy.T));axis=vec[:,-1];normal=np.array([-axis[1],axis[0]])
  u=xy@axis;v=xy@normal;length=u.max()-u.min()+1;width=v.max()-v.min()+1
  if length/width<.8 or length<5 or width<2 or width>19 or length>44:continue
  parts.append(dict(area=area,center=center,axis=axis,length=length,width=width,xy=xy))
 best=None
 for triple in combinations(parts,3):
  centers=np.array([p['center'] for p in triple]);v=centers-centers.mean(axis=0);_,s,vec=np.linalg.svd(v,full_matrices=False)
  if s[0]<8 or s[0]>37 or s[1]>5:continue
  row=vec[0];projections=centers@row;ix=np.argsort(projections);sp=np.diff(np.sort(projections))
  if sp.min()<4 or sp.max()>27 or sp.max()/sp.min()>2.4:continue
  long=[p for p in triple if p['length']/p['width']>1.5];align=sum(1-abs(np.dot(long[0]['axis'],p['axis'])) for p in long) if long else 0
  if align>.5:continue
  lengths=[p['length'] for p in triple];widths=[p['width'] for p in triple]
  if max(lengths)/min(lengths)>2.1 or max(widths)/min(widths)>2:continue
  axis=long[0]['axis'] if long else np.array([-row[1],row[0]]);axis=np.sum([p['axis']*np.sign(np.dot(axis,p['axis'])) for p in long],axis=0) if long else axis;axis/=np.linalg.norm(axis)
  if abs(np.dot(axis,row))>.87:continue
  score=s[1]*2+align*20+np.std(lengths)*.4+np.std(widths)*.6+abs(sp[0]-sp[1])*.3
  if roi_box is not None:score+=np.linalg.norm(centers.mean(axis=0)-(np.array(roi_box[:2])+np.array(roi_box[2:]))/2)*.2
  else:score-=sum(p['area'] for p in triple)*.006
  if best is None or score<best[0]:best=(score,[triple[i] for i in ix])
 return a,best,len(parts)

def main():
 sheet=Image.new('RGB',(13*192,8*216),(55,57,62));draw=ImageDraw.Draw(sheet);miss=[];rows=[]
 for ri,d in enumerate(DIRS):
  paths=[BASE/'Default'/(canonical_file_name(d+'.png'))]+[BASE/'Walk'/d/(canonical_file_name(s+'.png')) for s in WALK]+[BASE/'Death'/d/(canonical_file_name(s+'.png')) for s in ORDER]
  for ci,p in enumerate(paths):
   a,result,n=detect(p);im=Image.fromarray(a);mark=ImageDraw.Draw(im)
   if result:
    for i,part in enumerate(result[1]):
     x,y=part['center'];axis=part['axis']*part['length']/2
     mark.line([tuple(np.array([x,y])-axis),tuple(np.array([x,y])+axis)],fill=(30,245,245,255),width=2)
     mark.ellipse((x-2,y-2,x+2,y+2),fill=(255,0,255,255))
    rows.append((p.relative_to(BASE).as_posix(),round(result[0],2)))
   else:miss.append(p.relative_to(BASE).as_posix())
   small=im.resize((192,192),Image.Resampling.NEAREST);sheet.paste(small,(ci*192,ri*216+24),small)
   draw.text((ci*192+2,ri*216+3),d+' '+('D' if ci==0 else p.stem[:7])+(' MISS' if not result else ''),fill='white' if result else '#ff7777')
 sheet.save(OUT/'WeaponDetection.png')
 print('Detected',len(rows),'missing',len(miss));print('\n'.join(miss))
 if __name__=='__main__':pass
if __name__=='__main__':main()
