"""Preview the actual Unity-exported actor bindings without changing any sprite.

Run the local ActorAnimationMasteringValidation in the isolated Unity project,
copy its four JSON exports to outputs/actor-animation-mastering, then run this.
Frames use their original pivot, fixed world scale and one shared GIF palette.
"""
from __future__ import annotations

from AssetNaming import file_name as canonical_file_name
from functools import lru_cache
import json
from pathlib import Path
import re

from PIL import Image, ImageDraw, ImageOps

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / 'Tools/Outputs/ActorAnimationMastering'
CONFIG = json.loads((ROOT / 'Tools/ActorAnimationMastering.json').read_text())
CELL = 192
FPS = 50


def index(progress, count, weights=None):
    progress = min(1, max(0, progress))
    if not weights or len(weights) != count or any(w <= 0 for w in weights):
        return min(count-1, int(progress*count))
    position = progress*sum(weights)
    for i, weight in enumerate(weights[:-1]):
        if position < weight:
            return i
        position -= weight
    return count-1


def number(text, key, fallback):
    match = re.search(r'^  '+key+r': ([\d.]+)', text, re.M)
    return float(match[1]) if match else fallback


@lru_cache(maxsize=None)
def sprite(path, mirror, scale):
    source = ROOT/path
    art = Image.open(source).convert('RGBA')
    meta = Path(str(source)+'.meta').read_text()
    pivot = re.search(r'spritePivot: \{x: ([\d.]+), y: ([\d.]+)\}', meta)
    px, py = float(pivot[1])*art.width, (1-float(pivot[2]))*art.height
    ppu = number(meta, 'spritePixelsToUnits', 128)
    factor = scale * 48 / ppu
    if mirror:
        art = ImageOps.mirror(art)
        px = art.width-px
    size = (round(art.width*factor), round(art.height*factor))
    return art.resize(size, Image.Resampling.NEAREST), (round(px*factor), round(py*factor))


def draw_sheet(actor, poses, scale, label):
    sheet = Image.new('RGBA', (CELL*4, CELL*2), (44, 43, 40, 255))
    draw = ImageDraw.Draw(sheet)
    for i, (view, pose) in enumerate(zip(actor['views'], poses)):
        x, y = (i%4)*CELL, (i//4)*CELL
        ground = (x+CELL//2, y+150)
        draw.line((x+12, ground[1], x+CELL-12, ground[1]), fill=(66, 63, 53), width=1)
        draw.text((x+8, y+6), view['direction'], fill=(215, 210, 192))
        draw.text((x+8, y+CELL-18), label, fill=(160, 157, 145))
        art, pivot = sprite(pose['path'], pose['mirror'], scale)
        sheet.alpha_composite(art, (ground[0]-pivot[0], ground[1]-pivot[1]))
    return sheet.convert('RGB')


def save_gif(frames, path):
    # A single palette prevents independently quantized colours flickering.
    sample = Image.new('RGB', (frames[0].width, frames[0].height*len(frames)))
    for i, frame in enumerate(frames):
        sample.paste(frame, (0, i*frame.height))
    palette = sample.quantize(colors=256, method=Image.Quantize.MEDIANCUT)
    indexed = [f.quantize(palette=palette, dither=Image.Dither.NONE) for f in frames]
    indexed[0].save(path, save_all=True, append_images=indexed[1:], duration=1000//FPS, loop=0, disposal=2, optimize=False)


def review(name):
    actor = json.loads((OUTPUT/(canonical_file_name(name+'.json'))).read_text())
    prefab = (ROOT/CONFIG['actors'][name]['prefab']).read_text()
    scale = number(prefab, 'visualScale', 2)
    windup = number(prefab, 'windupDuration', .28)
    active = number(prefab, 'hitboxLifetime' if name in ('Player', 'TrowelManiac') else 'throwDuration' if name == 'PourGuy' else 'releaseDuration', .12)
    recovery = number(prefab, 'recoveryDuration', .24)
    for mode in ('walk', 'attack', 'death'):
        duration = 2 if mode == 'walk' else windup+active+recovery+.5 if mode == 'attack' else 1.5
        frames = []
        for tick in range(round(duration*FPS)):
            time = tick/FPS
            poses = []
            for view in actor['views']:
                pose = view['idle']
                if mode == 'walk' and .2 <= time < 1.6:
                    cycle = view['walk']
                    initial_phase = (view['plants'][0]+.5)/len(cycle)
                    phase = (initial_phase + (time-.2)*actor['walkFPS']/actor['referenceCount']) % 1
                    pose = cycle[index(phase, len(cycle), view['walkWeights'])]
                elif mode == 'death' and time >= .15:
                    cycle = view['death']
                    pose = cycle[index((time-.15)/(len(cycle)/10), len(cycle), view['deathWeights'])]
                elif mode == 'attack' and time >= .2:
                    elapsed = time-.2
                    cycle = view['attack']
                    contact = view['contact']
                    if name == 'Player':
                        if elapsed < windup:
                            pose = cycle[index(elapsed/windup, contact, view['attackWeights'][:contact])]
                        elif elapsed < windup+active:
                            pose = cycle[contact]
                        else:
                            following = cycle[contact+1:]
                            pose = following[index((elapsed-windup-active)/recovery, len(following), view['attackWeights'][contact+1:])]
                    elif elapsed < windup:
                        t, hold = elapsed/windup, actor['idleHold']
                        if t >= hold:
                            pose = cycle[index((t-hold)/(1-hold), contact, view['preparationWeights'])]
                    elif elapsed < windup+active:
                        pose = cycle[contact]
                    else:
                        step = index((elapsed-windup-active)/recovery, contact+1, view['recoveryWeights'])
                        pose = view['idle'] if step == contact else cycle[contact-1-step]
                poses.append(pose)
            frames.append(draw_sheet(actor, poses, scale, mode))
        save_gif(frames, OUTPUT/(canonical_file_name(name+'-'+mode+'-mastered.gif')))
        if mode == 'walk':
            frames[round(.6*FPS)].save(OUTPUT/(canonical_file_name(name+'-runtime-poses.png')))
    print('Reviewed fixed-pivot playback:', name)


if __name__ == '__main__':
    for actor_name in CONFIG['actors']:
        review(actor_name)
