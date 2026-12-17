"""Single Blender consumer. Intermediates are outside the runtime asset tree."""
import ctypes
from PIL import Image
from extract import extract
from pack import pack
from production import RUN, ROOT, TOOLS, MAIN, rows, change, open_live, queue, transaction, verify, writejson, require
import json, subprocess, time, msvcrt, os, shutil
from pathlib import Path

def preset(name,batch):
    key=name.split('_')[1]
    h={1:5,2:5,3:4,4:1,5:1,6:1.4,7:4}[batch]
    heights={'TREE':6,'BUSH':1.1,'FLOWER':.65,'ROCK':.8,'FENCE':1.3,'BANNER':3,'BENCH':1,
             'CART':2,'LIGHT':3.2,'SIGN':1.8,'SHIP':6,'Boathouse':4.6,'Blacksmith':4.6,
             'Market':2.7,'Gate':6,'RetainingWall':.8,'CityWall':3.1,'UNI-02':8.5,'BR01':3,'BR02':2}
    h=heights.get(key,h)
    if 'Lantern' in name:h=.65
    if 'Bollard' in name:h=.7
    if 'Crane' in name:h=7
    category={1:'specialBuildingOrBridge',2:'residentialOrShop',3:'residentialOrShop',
              4:'bushOrFlower',5:'generalProp',6:'generalProp',7:'generalProp'}[batch]
    if key in ('UNI-02','Gate','Blacksmith'):category='landmark'
    if key=='TREE':category='tree'
    if key=='SHIP':category='boat'
    if 'Crane' in name:category='specialBuildingOrBridge'
    if 'Bollard' in name:category='smallProp'
    targets=json.loads((TOOLS/'budgets.json').read_text())
    return targets['targetTriangles'][category][1],h,2048 if batch==1 else (512 if category=='smallProp' else 1024)

def process(db,r):
    name=r['id']
    d=RUN/name
    d.mkdir(exist_ok=True)
    master=Path(r['master'])
    expected=db.execute('select master_sha from deployments where asset=?',(name,)).fetchone()[0]
    require(verify(master.read_bytes())==expected,'digest')
    limit,height,size=preset(name,r['batch'])
    raw=d/'reduced.glb'
    temp=d/'intermediate.glb'
    dest=d/'runtime'
    dest.mkdir(exist_ok=True)
    with (d/'pipeline.log').open('a') as log:
        def run(*args):
            subprocess.run(list(map(str,args)),check=True,stdout=log,stderr=subprocess.STDOUT,timeout=360)
        reducer=TOOLS/'reduce.mjs' if (TOOLS/'node_modules').exists() else MAIN/'Builds/AssetFactory/reduce.mjs'
        if not raw.exists():
            if not temp.exists():
                run('node','--max-old-space-size=6144',reducer,master,temp,80000)
            verify(temp.read_bytes())
            run('node',reducer,temp,raw,limit)
        verify(raw.read_bytes())
        extract(raw,d)
        pack(d,dest)
        for kind in ('Base','Metallic','Normal'):
            file=dest/(kind+'.png')
            with Image.open(file) as im:
                im.load()
                if max(im.size)>size:
                    im.thumbnail((size,size),Image.Resampling.LANCZOS)
                    im.save(file)
        run('C:/Program Files/Blender Foundation/Blender 5.3/blender.exe','--background','--factory-startup',
            '--python-exit-code','1','--python',TOOLS/'lod.py','--',d,str(height),raw,limit)
    lod=json.loads((d/'lod.json').read_text())
    require(len(lod)==3 and all(0<x['triangles'] and len(x['slots'])==1 for x in lod),'mesh')
    require(lod[0]["triangles"]<=limit*1.02,"budget")
    for i in range(3):
        shutil.copyfile(d/f'LOD{i}.fbx',dest/f'LOD{i}.fbx')
    writejson(d/'ready.json',dict(name=name,triangles=[x['triangles'] for x in lod],height=height,
          target=limit,texture=size,review=lod[0]['triangles']>limit*1.2))
    with transaction(db):change(db,r,'OPTIMIZED')

def main():
    lock=(RUN/'blender.lock').open('a+b')
    msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
    db=queue(open_live())
    while not (RUN/'stop-local').exists():
        current=rows(db)
        job=next((r for r in current if r['stage']=='DOWNLOADED'),None)
        if not job and all(r['stage'] in ('OPTIMIZED','IMPORTED','VALIDATED','PLACED','REUSED','EXCEPTION') for r in current):break
        writejson(RUN/'local.json',dict(pid=os.getpid(),heartbeat=time.time(),job=job['id'] if job else None))
        memory=(ctypes.c_ulonglong*8)()
        memory[0]=64
        if not job or not ctypes.windll.kernel32.GlobalMemoryStatusEx(memory) or memory[2]<3500000000:
            time.sleep(5)
            continue
        try:process(db,job)
        except Exception as e:
            (RUN/job['id']/'local-error.txt').write_text(str(e)[:400],encoding='utf8')
            with transaction(db):change(db,job,'EXCEPTION','LOCAL_'+type(e).__name__)
    writejson(RUN/'local.json',dict(pid=None,heartbeat=time.time(),job=None))

if __name__=='__main__':main()
