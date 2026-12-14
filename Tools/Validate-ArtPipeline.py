"""Run from repo root after Unity import. --export reproduces the five source drawings."""
from pathlib import Path
import hashlib, json, re, subprocess, sys
from PIL import Image

root=Path("Client/Assets")
art=root/"Art"
if '--export' in sys.argv:
    subprocess.run([sys.executable,'AssetsSource/Sprites/Characters/Adventure.py'],check=True)
scene=(root/'Scenes/Redweir_MarketSlice.unity').read_text(encoding='utf8')
def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
assets={}
for p in [art,*art.rglob('*'),root/'Scenes/Redweir_MarketSlice.unity',root/'Editor/MarketBuild.cs']:
    if p.suffix=='.meta':continue
    meta=Path(str(p)+'.meta')
    assert meta.is_file(),meta
    guid=re.search(r'guid: (\w+)',meta.read_text()).group(1)
    assert guid not in assets
    assets[guid]=p
for guid in re.findall(r'guid: (\w+)',scene):
    assert guid in assets or guid.startswith('00000000'),guid
for mat in art.rglob("*.mat"):
    assert re.search(r'm_Shader: .*guid: (\w+)',mat.read_text()).group(1) in assets
frames=set()
for n in range(5):
    f=art/f'Sprites/Adventure{n}.png'
    im=Image.open(f)
    assert im.mode=='RGBA' and im.size==(128,128)
    l,t,r,b=im.getbbox()
    assert 0<l<64<r<128 and t>0 and b==128
    meta=Path(str(f)+'.meta').read_text()
    for setting in ['spritePivot: {x: 0.5, y: 0}','spritePixelsToUnits: 64','filterMode: 0','enableMipMap: 0']:
        assert setting in meta,(f,setting)
    frames.add(digest(f))
assert len(frames)==5
grid=Path('Shared/Data/Maps/Redweir_MarketSlice.json')
g=json.loads(grid.read_text())
assert g['safe'] and not g['warpGates'] and g['id']=='Redweir_MarketSlice'
cell=g['cellSize']
assert cell==.5 and g['width']%cell==g['depth']%cell==0
for reg in g['regions']:
    x,z,X,Z=reg['bounds']
    assert all(v%cell==0 for v in reg['bounds'])
    assert -g['width']/2<=x<X<=g['width']/2 and -g['depth']/2<=z<Z<=g['depth']/2
    assert not (x<=g['spawn'][0]<=X and z<=g['spawn'][1]<=Z)
    if reg['kind']=='house': assert (X-x,Z-z)==(4,5)
    if reg['kind']=='stall': assert (X-x,Z-z)==(2,3.5)
    if reg['kind']=='tree': assert (X-x,Z-z)==(1,1)
    assert reg['kind'] in {'quay','water','house','stall','tree'}
assert grid.name in Path("Shared/Eternal.Shared.csproj").read_text()
assert digest(root/'Eternal.Shared.dll')==digest(Path('Builds/Server/Eternal.Shared.dll'))
print('PASS 5 distinct RGBA frames, sole bounds, imports, scene references, meta, footprint dimensions, Shared parity',digest(grid))
