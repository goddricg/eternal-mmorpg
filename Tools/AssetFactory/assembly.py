"""Create deterministic visual substitution plans for the pinned survey. No movement writes."""
from production import *
from placement import Survey, PIN, SCENE, SURVEY, PROFILE, HASH, DIGESTS
import numpy as np
import math

def model(anchor):
    kind=anchor[3:9]
    i=int(anchor[-3:])
    if kind=='MOD-02':return f'Residential_{i:03}'
    if kind=='MOD-03':return f'Shop_{i:03}'
    if kind=='MOD-04':return ['Fishmonger_001_Fresh','Fishmonger_002_Smoked','Fishmonger_001_Fresh'][i-1]
    if kind=='MOD-01':return ['Market_001_Produce','Market_002_Textiles','Market_003_FoodCart','Market_001_Produce'][i-1]
    return {'MOD-05':'Boathouse','UNI-02':'UNI-02_AcademyHall','UNI-03':'Blacksmith',
            'UNI-05':'Harbor_FreightWarehouse','UNI-06':'Harbor_TimberCrane','MOD-07':'RetainingWall'}.get(kind)

def load_map():
    require(sha(Path('Client',SCENE).read_bytes().replace(b'\r\n',b'\n'))==PIN,'scene drift')
    require(sha(PROFILE.read_bytes())==HASH,'movement drift')
    for file,digest in DIGESTS.items():require(sha((SURVEY/file).read_bytes())==digest,'survey drift')
    return Survey()

def slots():
    base=Path(os.environ['LOCALAPPDATA'])/'MewPlacementPilot'
    with (base/'Placement.csv').open(encoding='utf-8-sig') as f:
        rows=list(csv.DictReader(f))
    require(len(set((r['Instance'],r['Slot']) for r in rows))==len(rows),'ambiguous lock')
    return {r['Instance']:r for r in rows if r['Slot']=='ROOT'}

def shape(name,yaw):
    d=RUN/name
    if not (d/'imported.txt').exists():return None
    w,l,h=json.loads((d/'lod.json').read_text())[0]['dimensions']
    return np.array([l,h,w] if yaw%180 else [w,h,l])

def fit(b,cap):
    k=np.min(cap/b)
    return np.minimum(cap,b*k*[1.27,1.18,1.27])

def plan(s):
    plans=[]
    locks=slots()
    problems={}
    boxes=[]
    replaced=set()
    def clear(pos,size,exclude):
        low=pos-size*[.5,0,.5]
        high=pos+size*[.5,1,.5]
        for p,b,c in s.solids+boxes:
            if any('/'+a+'/' in p for a in replaced):continue
            if any('/'+a+'/' in p for a in exclude):continue
            if np.all(b<high+.015) and np.all(c>low+[0,.08,0]):return False
        return True
    def put(a,name,yaw,pos,size,count,kind):
        x,y,z=pos
        orig,angle=s.anchors[a]
        plans.append([a,name,*orig,angle,y,*size,count,x,z,yaw,kind])
        boxes.append((name,pos-size*[.5,0,.5],pos+size*[.5,1,.5]))
    def base(x,z,size,level):
        try:q=s.rect(x,z,size[0]+.025,size[2]+.025)
        except ValueError:return None
        if not s.free[q].all() or s.road[s.rect(x,z,size[0]+.5,size[2]+.5)].any():return None
        floor=s.surface[q]
        if np.max(abs(floor-level))>.18:return None
        if np.ptp(floor)>.118:return None
        return np.array([x,max(floor.min(),floor.max()-.059),z])
    def unlocked(a):
        t=locks[a]
        return not (t['TargetAsset'] or t['SAN_Lock'] != 'UNLOCKED' or t['LocalPoseOverride'] or t['LockReason'])
    for a,((x,y,z),yaw) in sorted(s.anchors.items(),key=lambda x:('UNI' not in x[0],x[0])):
        suffix=model(a)
        if a=='RW-UNI-01-001':continue
        if not unlocked(a):
            problems[a]='MANUAL_LOCK'
            continue
        if not suffix:
            problems[a]='TRAVERSABLE_OR_SPECIAL_GEOMETRY'
            continue
        name='Redweir_'+suffix
        old=[(p,lo,hi) for p,lo,hi in s.solids if '/'+a+'/' in p]
        plinth=next(((lo,hi) for p,lo,hi in old if p.split('/')[-1] in ('Plinth','Crane stone footing','Retaining stone','Market counter')),None)
        b=shape(name,yaw)
        if not plinth or b is None:
            problems[a]='BASE_OR_IMPORT'
            continue
        lo,hi=plinth
        w,h,d=hi-lo
        height=max(top[1] for _,_,top in old)-y
        if suffix.startswith('Market'):
            x,_,z=(lo+hi)/2
            if yaw%180:w=1.02
            else:d=1.02
        if suffix=='RetainingWall' or suffix.startswith('Market'):
            if (b[0]>b[2])!=(w>d):
                yaw=(yaw+90)%360
                b=shape(name,yaw)
        if suffix=='UNI-02_AcademyHall':height*=1.46
        if suffix in ('Blacksmith','Harbor_FreightWarehouse'):height*=1.18
        initial=fit(b,[w*.98,height,d*.98])
        for ratio in [1,.94,.88,.82,.76,.7]:
            size=initial*ratio
            pos=base(x,z,size,y)
            if pos is not None and clear(pos,size,[a]):break
        else:
            problems[a]='SUPPORT_OR_PASSAGE'
            continue
        if size[1]<height*.45 and suffix!='RetainingWall':
            problems[a]='LOW_PROFILE'
            continue
        put(a,name,yaw,pos,size,len(old),'ROOT')
        replaced.add(a)
    roots=list(plans)
    for a,name,*_ in roots:
        _,_,x,y,z,yaw,_,w,h,d,*_=next(p for p in roots if p[0]==a)
        if 'Market_' in name or 'Wall' in name or 'Crane' in name:continue
        group='garden'
        if 'Shop' in name or 'Fishmonger' in name:group='shop'
        if 'Blacksmith' in name:group='smith'
        if 'Harbor' in name or 'Boathouse' in name:group='dock'
        choices=dict(garden='TREE_004_Cypress TREE_005_Maple TREE_002_Cherry TREE_003_Willow BUSH_002_Azalea BUSH_001_Round BENCH_001_City FLOWER_001_Flowerpot FLOWER_003_RoundPlanter LIGHT_002_City',
            shop='SIGN_001_Shop BARREL_001_City CRATE_001_City FLOWER_004_FlowerBox',
            smith='SMITH_002_Forge SMITH_003_WeaponRack SMITH_004_Workbench SMITH_001_Anvil LIGHT_002_City',
            dock='CART_002_Harbor BENCH_002_Harbor HARBOR_003_FishingGear BARREL_002_Harbor CRATE_002_Harbor LIGHT_003_Harbor')
        labels=choices[group].split()
        i=int(a[-3:])%len(labels) if group in ('garden','shop') else 0
        used=0
        for label in labels[i:]+labels[:i]:
            n='Redweir_'+label
            b=shape(n,yaw)
            if b is None:continue
            size=b*(.67 if 'TREE' in n else .83)
            candidates=[]
            for sign in [-1,1]:
                for step in range(8):
                    for offset in (0,.27,-.27,.45,-.45):
                        gap=.13+.38*step
                        candidates.extend([(x+sign*((w+size[0])/2+gap),z+offset*d),(x+offset*w,z+sign*((d+size[2])/2+gap))])
            for cx,cz in candidates:
                pos=base(cx,cz,size,y)
                if pos is not None and clear(pos,size,[a]):
                    put(a,n,yaw,pos,size,0,'DECOR')
                    used+=1
                    break
            if used>=(5 if group in ('dock','smith') or 'Academy' in name else 3):break
    # Fill the remaining parts of the original closed foundations, without changing server occupancy.
    for a,name,x,y,z,yaw,*_ in roots:
        if 'Academy' in name:
            extras='TREE_001_Oak TREE_004_Cypress BENCH_001_City LIGHT_002_City BANNER_001_City SIGN_003_NoticeBoard BUSH_003_Hedge FLOWER_002_Wildflowers ROCK_002_Moss FENCE_001_Garden'
        elif 'Freight' in name:
            extras='HARBOR_002_Bollard FENCE_002_Harbor ROCK_003_Coastal BANNER_002_Festival'
        elif 'Blacksmith' in name:
            extras='CART_001_Merchant SIGN_002_Direction ROCK_001_Small'
        else:continue
        lo,hi=next((lo,hi) for p,lo,hi in s.solids if '/'+a+'/Plinth' in p)
        for label in extras.split():
            n='Redweir_'+label
            if any(r[0]==a and r[1]==n for r in plans):continue
            b=shape(n,yaw)
            if b is None:continue
            size=b*(.78 if 'TREE' in n else .91)
            candidates=[(cx,cz) for cx in np.arange(lo[0]+size[0]*.5+.2,hi[0]-size[0]*.5-.2,.5)
                        for cz in np.arange(lo[2]+size[2]*.5+.2,hi[2]-size[2]*.5-.2,.5)]
            candidates.sort(key=lambda p:min(((p[0]-r[11])**2+(p[1]-r[12])**2)**.5 for r in plans if r[0]==a),reverse=True)
            for cx,cz in candidates:
                pos=base(cx,cz,size,y)
                if pos is not None and clear(pos,size+[.24,0,.24],[a]):
                    put(a,n,yaw,pos,size,0,'DECOR')
                    break
    harbor='RW-UNI-05-001'
    if unlocked(harbor):
        for label,x,z,length in [('SHIP_003_Cargo',176,13,13),('SHIP_002_Passenger',160,10,10),('SHIP_001_Fishing',128,14,6)]:
            n='Redweir_'+label
            b=shape(n,0)
            if b is None:continue
            yaw=90 if b[2]>b[0] else 0
            b=shape(n,yaw)
            size=b*(length/b[0])
            for dz in (0,-1,1,-2,2,-3):
                try:q=s.rect(x,z+dz,size[0]+.1,size[2]+.1)
                except ValueError:continue
                pos=np.array([x,-.12-size[1]*.085,z+dz])
                if not s.road[s.rect(x,z+dz,size[0]+.5,size[2]+.5)].any() and s.water[q].all() and not (s.walk[q]|s.road[q]).any() and clear(pos,size,[]):
                    put(harbor,n,yaw,pos,size,0,'WATER')
                    break
            else:problems[label]='MOORING'
    return plans,problems

def output(s):
    plans,errors=plan(s)
    if not plans:
        print('No unlocked work',errors)
        return
    with (RUN/'proposed.tsv').open('w',newline='') as f:
        csv.writer(f,delimiter='\t').writerows(plans)
    writejson(RUN/'proposed-review.json',errors)
    table=Path(os.environ['LOCALAPPDATA'])/'MewPlacementPilot/Placement.csv'
    (RUN/'proposed.sha').write_text('\n'.join([PIN,sha(table.read_bytes()),sha((RUN/'proposed.tsv').read_bytes()),HASH]))
    print(len(plans),errors)

if __name__=='__main__':output(load_map())