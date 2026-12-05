"""Install reviewed playback settings; never rewrite source or processed PNGs.

python Tools/ActorAnimationMastering.py --install
Settings remain editable on each actor's Animator in the Unity Inspector.
"""
from __future__ import annotations

from AssetNaming import file_name as canonical_file_name
import argparse
import json
from pathlib import Path
import re
import struct

ROOT = Path(__file__).resolve().parents[1]
CONFIG = Path(__file__).with_suffix('.json')
COMPASS = ('North','NorthEast','East','SouthEast','South','SouthWest','West','NorthWest')


def field(block, name, value, indent=4):
    pad = ' '*indent
    pattern = r'(?m)^'+pad+re.escape(name)+r':[^\n]*\n(?:'+pad+r'  [^\n]*\n|'+pad+r'- [^\n]*\n)*'
    if isinstance(value,list):
        entry = pad+name+':'+ ('\n'+''.join(pad+'- '+str(v)+'\n'for v in value) if value else ' []\n')
    elif isinstance(value,dict):
        entry=pad+name+':\n'+''.join(pad+'  '+k+': '+str(v)+'\n'for k,v in value.items())
    else:entry=pad+name+': '+str(value)+'\n'
    updated,count = re.subn(pattern,lambda _:entry,block)
    return updated if count else block+entry


def view_end(block, start):
    tail=block[start+1:]
    next_view=re.search(r'(?m)^  - direction: ',tail)
    next_field=re.search(r'(?m)^  [A-Za-z_]',tail)
    return start+1+min(m.start() for m in (next_view,next_field) if m) if next_view or next_field else len(block)


def sprite(path):
    guid=re.search(r'^guid: (\w+)',Path(str(path)+'.meta').read_text(),re.M)[1]
    return '{fileID: 21300000, guid: '+guid+', type: 3}'


def install(config):
    for actor, settings in config['actors'].items():
        prefab=ROOT/settings['prefab'];text=prefab.read_text()
        start=text.index('  m_EditorClassIdentifier: Assembly-CSharp::'+actor+'Animator\n')
        end=text.find('--- !u!',start)
        if end<0:end=len(text)
        block=text[start:end]
        for key,value in settings['global'].items():block=field(block,key,value,2)
        for direction,profile in settings['directions'].items():
            at=block.index('  - direction: '+str(COMPASS.index(direction))+'\n');until=view_end(block,at);view=block[at:until]
            for key,value in profile.items():
                # Unity stores int[] as little-endian bytes in text prefabs.
                if key=='walkPlantFrames':value=b''.join(struct.pack('<i',v)for v in value).hex()
                view=field(view,key,value)
            if actor=='Player' and direction in config['playerBookends']:
                data=config['playerBookends'][direction];folder=ROOT/'Assets/Player/SpriteFrames'
                paths=[folder/'Default'/(canonical_file_name(direction+'.png'))]+[folder/'Attack'/direction/(canonical_file_name(name+'.png'))for name in data['poses']]+[folder/'Default'/(canonical_file_name(direction+'.png'))]
                old_contact=int(re.search(r'^    attackContactFrame: (\d+)',view,re.M)[1])
                refs=re.findall(r'guid: (\w+)',re.search(r'(?ms)^    attack:(.*?)(?=^    [A-Za-z]|\Z)',view)[1])
                if len(refs)==len(data['poses']):old_contact+=1
                elif len(refs)!=len(paths):raise ValueError('Unexpected attack binding '+direction)
                view=field(view,'attack',[sprite(p)for p in paths])
                view=field(view,'attackFrameWeights',data['weights'])
                view=field(view,'attackContactFrame',old_contact)
            block=block[:at]+view+block[until:]
        prefab.write_text(text[:start]+block+text[end:])
        print('Installed grounded playback:',actor)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--install',action='store_true');args=parser.parse_args()
    config=json.loads(CONFIG.read_text())
    if args.install:install(config)
    else:print('Reviewed actors:',', '.join(config['actors']))
