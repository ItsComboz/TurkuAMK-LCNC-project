"""Local weapon calibration; character pixels and source images stay untouched.

Landmarks describe the projected head, three pins and visible grip, rather than
assuming that a side view should have a front view's screen-space dimensions.
The reviewed layout covers Default/Walk/Death and all eight attacks, including the four-pose NorthWest swing.
"""
from functools import lru_cache
from pathlib import Path
import json

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.interpolate import RBFInterpolator

LAYOUT = Path(__file__).with_name("slab_mihail_weapon.layout.json")
WEAPON_WIDTH_SCALE = 1.10  # Body is 1.24; a rigid tool must not become as broad.
MAX_CORRECTION_PIXELS = 5.0
PIN_LENGTH_BLEND = .85
HEAD_SPAN_PIXELS = 33.5
HEAD_DEPTH_PIXELS = 16.0
PIN_LENGTH_PIXELS = 12.9
PIN_DIAMETER_PIXELS = 5.8
# Orthographic projection factors, not different physical weapons. Side views
# reveal more of the slab's thickness and shorten its broad face and pins.
PROJECTION = {
    "North": (1., 1., .92), "NorthEast": (.95, .9, .87),
    "East": (.78, .85, .70), "SouthEast": (1., 1., 1.),
    "South": (1., 1., 1.), "SouthWest": (.96, 1., .98),
    "West": (.85, .9, .85), "NorthWest": (1., .95, .92),
}


@lru_cache(maxsize=1)
def layout():
    return json.loads(LAYOUT.read_text())["frames"]


def unit(v):
    return v / max(np.linalg.norm(v), .001)


def mask_polygon(shape, vertices):
    image = Image.new("L", (shape[1], shape[0]))
    ImageDraw.Draw(image).polygon([tuple(p) for p in vertices], fill=255)
    return np.asarray(image) > 0


def normalize_pin_row(data, recipe):
    """Keep three painted cylinders, re-space them and repair only their old roots.

    This is a local tool-material correction. The character, hands, shaft and
    every original slab pixel outside the four pin footprints are untouched.
    """
    edge=np.asarray(recipe['edge'],float);row=unit(edge[1]-edge[0])
    inside=unit(np.asarray(recipe['inside'],float));roi=mask_polygon(data.shape,recipe['region'])
    head=mask_polygon(data.shape,recipe['preserveHead'])
    yy,xx=np.indices(data.shape[:2]);xy=np.stack((xx,yy),-1)
    r,g,b=np.moveaxis(data[:,:,:3].astype(float),-1,0)
    gold=(r>170)&(g>110)&(b<g*.42)&(r<g*2.2)&(data[:,:,3]>0)
    red=(r>85)&(g<r*.56)&(b<g*.9)&(data[:,:,3]>64)
    character=xx<=recipe.get('preserveCharacterLeftOf',-1)
    source=np.asarray([[p['base'],p['tip']]for p in recipe['pins']],float)
    centers=source[:,0]@row;nearest=np.argmin(abs((xy@row)[...,None]-centers),axis=2)
    component_ids=None
    if recipe.get('componentMasks',False):
        # Preserve each complete painted cap, including its highlights. Slanted
        # cylinders must not be sliced at a neighbouring root's projection.
        labels,count=ndimage.label(red&roi)
        candidates=[]
        for label in range(1,count+1):
            yy,xx=np.where(labels==label)
            if 20<=len(xx)<=400: candidates.append((label,np.array([xx.mean(),yy.mean()])))
        component_ids=[min(candidates,key=lambda item:np.sum((item[1]-(base+tip)*.5)**2))[0]for base,tip in source]
        assert len(set(component_ids))==len(source),'Pin components need landmark review'
        selected=np.isin(labels,component_ids)
        _,indices=ndimage.distance_transform_edt(~selected,return_indices=True)
        owners=labels[indices[0],indices[1]]
    masks=[]
    for i,(base,tip) in enumerate(source):
        axis=unit(tip-base);normal=np.array([-axis[1],axis[0]])
        delta=xy-base;along=delta@axis;across=delta@normal
        footprint=(along>=-2)&(along<=np.linalg.norm(tip-base)+2)&(abs(across)<=recipe['pins'][i]['diameter']/2+2)
        seeds=red&roi&footprint&(nearest==i)
        if component_ids is not None:
            core=labels==component_ids[i]
            mask=ndimage.binary_dilation(core,iterations=3)&roi&(owners==component_ids[i])&~gold&~character
        else:
            mask=ndimage.binary_dilation(seeds,iterations=3 if recipe.get('cleanShadows',False) else 2)&roi&footprint&(nearest==i)&~gold&~character
        masks.append(mask)
    removed=np.logical_or.reduce(masks)
    result=data.copy();result[removed&~head]=0
    # The cylinder roots painted over the slab need its own neighbouring
    # texture underneath, rather than a transparent hole or a flat colour.
    valid=head&~removed&~red&~gold&(data[:,:,3]==255)
    if recipe.get('cleanShadows',False): valid &= (r>70)&(g>45)&(b>30)
    assert valid.any(),'Missing concrete surface for local pin-root repair'
    _,indices=ndimage.distance_transform_edt(~valid,return_indices=True)
    repair=removed&head
    result[repair]=data[indices[0][repair],indices[1][repair]]
    canvas=Image.new('RGBA',(data.shape[1],data.shape[0]));pins=[]
    for selected,fraction in zip(recipe['keep'],recipe['fractions']):
        patch=data.copy();patch[~masks[selected]]=0
        base=edge[0]*(1-fraction)+edge[1]*fraction+inside*2
        axis=unit(source[selected,1]-source[selected,0]);length_scale=recipe.get('pinLengthScale',1.)
        inverse=np.eye(2)+np.outer(axis,axis)*(1/length_scale-1)
        shift=source[selected,0]-inverse@base
        moved=Image.fromarray(patch).convert('RGBa').transform((data.shape[1],data.shape[0]),Image.Transform.AFFINE,
            (inverse[0,0],inverse[0,1],shift[0],inverse[1,0],inverse[1,1],shift[1]),Image.Resampling.BICUBIC).convert('RGBA')
        canvas.alpha_composite(moved)
        pins.append(dict(base=base.tolist(),tip=(base+(source[selected,1]-source[selected,0])*length_scale).tolist(),diameter=recipe['pins'][selected]['diameter']))
    pin_pixels=np.asarray(canvas)[:,:,3]>0
    if recipe.get('pinsOnFace',False):
        composite=Image.fromarray(result);composite.alpha_composite(canvas);result=np.array(composite)
    else:
        canvas.alpha_composite(Image.fromarray(result));result=np.array(canvas)
    result[gold|character]=data[gold|character]
    escaped=np.any(result!=data,axis=2)&~roi
    assert not escaped.any(),('Pin normalization escaped its reviewed tool region',np.argwhere(escaped).tolist()[:12])
    untouched=head&~removed&(data[:,:,3]==255)
    if recipe.get('pinsOnFace',False): untouched &= ~pin_pixels
    assert np.array_equal(result[untouched],data[untouched]),'Pin repair changed an intact slab surface'
    assert np.all(result[repair,3]==255),'Transparent hole in repaired pin root'
    return result,pins


def calibrate(image, frame, project):
    """Warp only tool materials; protect the helmet, skin, hands and all legs.

    A small smooth inverse warp keeps the original painted texture and bevels.
    Nearest-neighbour palette conversion and the shared contour happen later.
    No overlay copy of a hand or of a whole character is ever introduced.
    """
    key = frame["sourceKey"]
    geo = layout()[key]
    if geo.get("occluded", False) or geo.get("preserveTool", False):
        return image, dict(weaponCalibration="occluded" if geo.get("occluded", False) else "reviewed-perspective", protectedBodyPixels=int((image[:,:,3]>=96).sum()))
    name = Path(key).stem if key.startswith("Default/") else Path(key).parent.name
    reference = layout()["Default/" + name + ".png"]
    current_scale = frame["weaponScale"]
    ref_scale = frame["defaultScale"]
    canvas = image.shape[0]
    raw_pins = np.array([[p["base"], p["tip"]] for p in geo["pins"]])
    pins = project(raw_pins.reshape(-1, 2)).reshape(-1, 2, 2) if len(raw_pins) else np.empty((0,2,2))
    raw_origin = np.mean(geo["frontEdge"],axis=0) if "frontEdge" in geo else np.mean(raw_pins[:,0],axis=0)
    origin = pins[:,0].mean(axis=0) if len(pins) and "frontEdge" not in geo else project(np.array([raw_origin]))[0]
    row = unit(project(np.array([geo["rowAxis"]]) + raw_origin)[0] - origin)
    inward = unit(project(np.array([geo["inwardAxis"]]) + raw_origin)[0] - origin)
    old_depth = np.linalg.norm(project(np.array([geo["attach"]]))[0] - origin)
    old_span = geo["span"] * np.linalg.norm(project(np.array([geo["rowAxis"]]) + raw_origin)[0] - origin)
    # Mild horizontal broadening is retained for style, independently of the
    # character's build. All four steps share their own Default's dimensions.
    width_gain = WEAPON_WIDTH_SCALE / frame["bodyWidthScale"]
    span_projection, depth_projection, pin_projection = PROJECTION[name]
    desired_span = HEAD_SPAN_PIXELS * span_projection
    desired_depth = HEAD_DEPTH_PIXELS * depth_projection
    if key.startswith("Attack/") or (key.startswith("Ultimate/") and ("pinRow" in geo or geo.get("overhead",False))):
        # The hammer itself rotates during a swing: an East-facing thrust
        # reveals its broad face, rather than the resting view's narrow edge.
        desired_span, desired_depth = HEAD_SPAN_PIXELS*.95, HEAD_DEPTH_PIXELS*.95
        pin_projection = .9
    if key.startswith("Death/"):
        # A dropped/rolling head reveals other faces. Correct conservative size
        # drift, retaining that frame's perspective and its original trajectory.
        desired_span = np.clip(desired_span, old_span * .92, old_span * 1.08)
        desired_depth = np.clip(desired_depth, old_depth * .92, old_depth * 1.08)
    minimum_size = geo.get("minimumHeadSizeRatio",.82)
    desired_span = np.clip(desired_span, old_span * minimum_size, old_span * 1.18)
    desired_depth = np.clip(desired_depth, old_depth * minimum_size, old_depth * 1.18)
    anchor = origin + inward * old_depth  # Held/near edge stays at the grip.
    new_origin = anchor - inward * desired_depth
    source, target = [], []
    head = [origin-row*old_span*.53, origin+row*old_span*.53,
            anchor+row*old_span*.53, anchor-row*old_span*.53]
    head_target = [new_origin-row*desired_span*.53, new_origin+row*desired_span*.53,
                   anchor+row*desired_span*.53, anchor-row*desired_span*.53]
    source.extend(head); target.extend(head_target)
    source.append(anchor); target.append(anchor)
    source.append(origin); target.append(new_origin)
    region = mask_polygon(image.shape, head)
    pin_length = PIN_LENGTH_PIXELS * pin_projection
    pin_width = PIN_DIAMETER_PIXELS
    ygrid, xgrid = np.indices(image.shape[:2]); xygrid = np.stack((xgrid, ygrid), -1)
    for i, (base, tip) in enumerate(pins):
        axis = unit(tip-base); normal = np.array([-axis[1], axis[0]])
        radius = max(1.3, geo["pins"][i]["diameter"] * current_scale / 2)
        length = np.linalg.norm(tip-base)
        desired_length = pin_length
        if key.startswith("Death/"):
            desired_length = np.clip(desired_length, length*.88, length*1.12)
        if key == "Attack/North/Third.png":
            desired_length = np.clip(desired_length, length*.88, length*1.12)
        desired_length = np.clip(desired_length, length*.60, length*1.28)
        desired_length = length*(1-PIN_LENGTH_BLEND)+desired_length*PIN_LENGTH_BLEND
        desired_radius = np.clip(pin_width/2, radius*.7, radius*1.2)
        new_base = new_origin + row * np.dot(base-origin, row) * desired_span/max(old_span,.01)
        new_tip = new_base + axis * desired_length
        for endpoint, new_endpoint in ((base,new_base), ((base+tip)/2,(new_base+new_tip)/2), (tip,new_tip)):
            for sign in (-1,1):
                source.append(endpoint+normal*radius*sign)
                target.append(new_endpoint+normal*desired_radius*sign)
        source.append(tip+axis*1.3);target.append(new_tip+axis*1.3)
        delta=xygrid-base;along=delta@axis;across=delta@normal
        region |= (along>=-2)&(along<=length+2)&(abs(across)<=radius+2)
    shaft=geo["shaft"]
    shaft_ratio=1.
    if shaft and reference["shaft"]:
        endpoints=project(np.array([shaft["attach"],shaft["tip"]]));first,tail=endpoints
        axis=unit(tail-first);normal=np.array([-axis[1],axis[0]])
        length=np.linalg.norm(tail-first)
        ref_length=np.linalg.norm(np.array(reference["shaft"]["tip"])-reference["shaft"]["attach"])*ref_scale
        desired_length=np.clip(ref_length,length*.88,length*1.12)
        if key.startswith("Default/"):desired_length=length*np.linalg.norm(axis*[width_gain,1])
        shaft_ratio=desired_length/max(length,.01)
        # The shaft's head attachment stays fixed, and the hands are restored
        # unchanged over it. Only exposed red metal can move.
        for point, destination in ((first,first),(tail,first+axis*desired_length)):
            for sign in (-1,1):
                radius=shaft["diameter"]*current_scale/2
                source.append(point+normal*radius*sign);target.append(destination+normal*radius*sign)
        delta=xygrid-first;along=delta@axis;across=delta@normal
        shaft_region=(along>=-1)&(along<=length+2)&(abs(across)<=shaft["diameter"]*current_scale/2+2)
    else:shaft_region=np.zeros(region.shape,bool)
    # Protect anatomy by material and exact original pixels, including outlines.
    rgb=image[:,:,:3].astype(float);r,g,b=np.moveaxis(rgb,-1,0)
    red=(r>140)&(g<r*.57)&(g>25)&(b<g*1.08)&(b>g*.35)
    concrete=(g>25)&(b>=g*.70)&(r<=g*1.8+8)
    tool=(region&(concrete|red))|(shaft_region&red)
    tool=ndimage.binary_dilation(tool,iterations=3)
    affected=ndimage.binary_dilation(region|shaft_region,iterations=3)
    solid=image[:,:,3]>=96
    # The extremities live nowhere near this region; hands/yellow/skin here
    # remain fixed while the rigid tool is adjusted behind them.
    body=(solid & ~tool) | frame["protectedMaterials"]
    fixed=~affected | body
    mobile=np.array(source,float);dest=np.array(target,float)
    correction=dest-mobile
    correction*=np.minimum(1,geo.get("maximumCorrectionPixels",MAX_CORRECTION_PIXELS)/np.maximum(np.linalg.norm(correction,axis=1),.001))[:,None]
    dest=mobile+correction
    # Remove controls covered by hands. A foreground hand is not a tool vertex.
    ix=np.clip(np.rint(mobile).astype(int),0,canvas-1)
    keep=~body[ix[:,1],ix[:,0]]
    mobile,dest=mobile[keep],dest[keep]
    if len(mobile)<4:return image,dict(weaponCalibration="occluded",weaponControls=len(mobile))
    ys,xs=np.where(affected);x0,x1=max(0,xs.min()-6),min(canvas,xs.max()+7);y0,y1=max(0,ys.min()-6),min(canvas,ys.max()+7)
    yy,xx=np.mgrid[y0:y1:4,x0:x1:4];points=np.stack((xx.ravel(),yy.ravel()),1)
    points=points[fixed[points[:,1],points[:,0]]]
    mobile=np.concatenate((mobile,points));dest=np.concatenate((dest,points))
    # Coincident constrained vertices can occur where three pins meet the head.
    unique=np.unique(np.round(dest,3),axis=0,return_index=True)[1]
    mobile,dest=mobile[unique],dest[unique]
    coords=xygrid[y0:y1,x0:x1].reshape(-1,2)
    inverse=RBFInterpolator(dest,mobile-dest,kernel="thin_plate_spline",smoothing=.35,neighbors=min(28,len(dest)))
    query=coords+inverse(coords)
    query=np.clip(query,0,canvas-1)
    premul=image.astype(float);premul[:,:,:3]*=premul[:,:,3:4]/255
    sampled=np.stack([ndimage.map_coordinates(premul[:,:,c],[query[:,1],query[:,0]],order=1,mode="constant")for c in range(4)],1).reshape(y1-y0,x1-x0,4)
    sampled[:,:,:3]=np.divide(sampled[:,:,:3]*255,sampled[:,:,3:4],out=np.zeros_like(sampled[:,:,:3]),where=sampled[:,:,3:4]>0)
    result=image.copy();local=result[y0:y1,x0:x1];editable=affected[y0:y1,x0:x1]&~body[y0:y1,x0:x1]
    local[editable]=np.clip(np.rint(sampled[editable]),0,255).astype(np.uint8)
    assert np.array_equal(result[fixed],image[fixed]),"Weapon correction touched protected character pixels"
    return result,dict(weaponCalibration="local-perspective",weaponControls=int(len(dest)),weaponMaxCorrection=float(np.linalg.norm(correction,axis=1).max()),
        weaponHeadSpan=float(desired_span),weaponHeadDepth=float(desired_depth),weaponPinLength=float(pin_length),weaponPinDiameter=float(pin_width),weaponShaftRatio=float(shaft_ratio),protectedBodyPixels=int(body.sum()))
