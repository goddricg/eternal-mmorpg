"""Generate undoable Unity MCP placement commands, guarded by the Main hotfix survey."""
from pathlib import Path
import csv,hashlib,math,re,struct,os
import numpy as np

HASH='e90289c67b67e9ba0f7da5eabb6a277483f30850edc7cb601cae33bd13b0ab81'
SCENE='Assets/Scenes/ECRV39LateralDryTie/Redweir_FullCity_Sandbox_R2.unity'
PIN='3f165591ff82d2b7952dc97aa3b313206364301cf905a9344fd76c4bc787393e'
SURVEY=Path('D:/EternalAssetFactory/Redweir/survey-fit12')
DIGESTS={'world.bin':'4918dbe8aa6d63c5f98bd5cd9ec1f9f4013409226c4e24f38f9eeeb0c8e0629f',
         'world.tsv':'05367d4c718b2774c2abb03b8183ca7dc6e714bae2fd96b6568997c3b5d8c81d',
         'anchors.tsv':'e34e59279391728940a9b48e5cf20da754c1d4ac9978d73bde54124214cbfb31'}
PROFILE=Path('Shared/Data/Maps/Redweir_C4b.re003')


def vector(text):
    return tuple(map(float,text.strip('()').split(',')))


def footprint(size,yaw):
    w,h,d=size
    if not all(math.isfinite(t) and t>0 for t in size) or yaw not in (0,90,180,270):
        raise ValueError('Invalid dimensions or front direction')
    return (d,h,w) if yaw%180 else size


def rectangle_count(grid,w,d):
    # Optimistic scan: a continuous footprint must contain at least this many cell centers.
    a=np.pad(grid.astype(np.int32),((1,0),(1,0))).cumsum(0).cumsum(1)
    return int(((a[d:,w:]-a[:-d,w:]-a[d:,:-w]+a[:-d,:-w])==w*d).sum())


def decoration_order(asset,anchor,candidates):
    """Stable order, independent of caller enumeration and the process hash salt."""
    return sorted(candidates,key=lambda row:hashlib.sha256(repr((asset,anchor,row)).encode()).digest())


class Survey:
    def __init__(self):
        if hashlib.sha256(Path('Client',SCENE).read_bytes().replace(b'\r\n',b'\n')).hexdigest()!=PIN:
            raise ValueError('Scene changed, new survey required')
        for name,sha in DIGESTS.items():
            if hashlib.sha256((SURVEY/name).read_bytes()).hexdigest()!=sha:
                raise ValueError('Survey mismatch: '+name)
        self.anchors={k:(vector(pos),float(yaw)) for k,pos,yaw in csv.reader(
            (SURVEY/'anchors.tsv').read_text(encoding='utf-8-sig').splitlines(),delimiter='\t')}
        data=PROFILE.read_bytes()
        if hashlib.sha256(data).hexdigest()!=HASH: raise ValueError('Wrong profile')
        nx,nz,self.x,self.z,self.s=struct.unpack_from('<ii3f',data,5)
        bits=np.frombuffer(data,np.uint8,nx*nz,33+4*(nx+1)*(nz+1)).reshape(nz,nx)
        self.walk=bits&64!=0
        self.road=bits&32!=0
        if self.walk.sum()!=1039421: raise ValueError('Walkability changed')
        self.surface=np.full(bits.shape,-np.inf)
        self.water=np.zeros_like(self.walk)
        self.solids=[]
        with (SURVEY/'world.bin').open('rb') as f:
            def count():return struct.unpack('<i',f.read(4))[0]
            for line in (SURVEY/'world.tsv').read_text(encoding='utf-8-sig').splitlines():
                path,mesh,*_=line.split('\t')
                name=path.split('/')[-1]
                pts=np.fromfile(f,'<f4',3*count()).reshape(-1,3).astype(float)
                indices=np.concatenate([np.fromfile(f,'<i4',count()) for _ in range(count())])
                water=mesh in ('W-RIVER','W-EAST-SEA') or name=='Water'
                if water or mesh.startswith(('DryFill_','Pad_')) or 'Paving' in mesh or name=='Inset paving':
                    for tri in pts[indices.reshape(-1,3)]:self.stamp(tri,water)
                elif name!='Regional land':
                    self.solids.append((path,pts.min(0),pts.max(0)))
            if f.read():raise ValueError('Survey parse error')
        self.free=np.isfinite(self.surface)&~(self.water|self.walk|self.road)

    def stamp(self,tri,water):
        a,b,c=tri
        b=b-a
        c=c-a
        det=b[0]*c[2]-c[0]*b[2]
        if abs(det)<1e-9:return
        origin=np.array([self.x,self.z])
        i,j=np.maximum(0,np.floor((tri.min(0)[[0,2]]-origin)/self.s).astype(int))
        k,l=np.minimum(self.surface.shape[::-1],np.ceil((tri.max(0)[[0,2]]-origin)/self.s).astype(int))
        if k<=i or l<=j:return
        dx=self.x+self.s*(np.arange(i,k)+.5)-a[0]
        dz=self.z+self.s*(np.arange(j,l)[:,None]+.5)-a[2]
        u=(dx*c[2]-dz*c[0])/det
        v=(dz*b[0]-dx*b[2])/det
        inside=(u>=-1e-6)&(v>=-1e-6)&(u+v<=1.000001)
        if water:self.water[j:l,i:k]|=inside
        else:
            view=self.surface[j:l,i:k]
            np.maximum(view,a[1]+b[1]*u+c[1]*v,out=view,where=inside)

    def rect(self,x,z,w,d):
        i,k=[math.floor((x+sign*w*.5-self.x)/self.s) for sign in (-1,1)]
        j,l=[math.floor((z+sign*d*.5-self.z)/self.s) for sign in (-1,1)]
        nz,nx=self.surface.shape
        if i<0 or j<0 or k>=nx or l>=nz:raise ValueError('Outside map')
        return np.s_[j:l+1,i:k+1]

    def protected(self):
        # Keep the whole locked group reserved even when a smaller visual replaces a plinth.
        root=Path(os.environ['LOCALAPPDATA'])/'MewPlacementPilot'
        source=(root/'Scene-41.csv').read_bytes()
        if hashlib.sha256(source).hexdigest()!='749363d76b2c39155bb1e2ffc04e1a5fb72c9c315bccd8814112e2438366de67':
            raise ValueError('Anchor table drift')
        with (root/'Placement.csv').open(encoding='utf-8-sig',newline='') as f:
            locks=[r for r in csv.DictReader(f) if r['Slot']=='ROOT']
        if len(locks)!=len(self.anchors) or {r['Instance'] for r in locks}!=set(self.anchors):
            raise ValueError('Invalid placement locks')
        reserved={r['Instance'] for r in locks if r['SAN_Lock']=='LOCKED' or r['TargetAsset'] or r['LocalPoseOverride']}
        mask=np.zeros_like(self.walk)
        for r in csv.DictReader(source.decode('utf-8-sig').splitlines()):
            if r['Instance'] in reserved:
                x,z,w,d=(float(r[k]) for k in ('X','Z','BoxX','BoxZ'))
                i=max(0,math.floor((x-w/2-self.x)/self.s))
                j=max(0,math.floor((z-d/2-self.z)/self.s))
                k=max(0,math.floor((x+w/2-self.x)/self.s)+1)
                l=max(0,math.floor((z+d/2-self.z)/self.s)+1)
                mask[j:l,i:k]=True
        return mask

    def vacant(self):
        # Exclude projected floor-level boxes. Overhead meshes checked separately at placement.
        out=self.free & ~self.protected()
        for path,lo,hi in self.solids:
            try:q=self.rect(*((hi+lo)*.5)[[0,2]],*(hi-lo)[[0,2]])
            except ValueError:continue
            y=self.surface[q]
            out[q]&=~((lo[1]<=y+2)&(hi[1]>=y))
        return out

    def check(self,center,size,yaw,anchor,replace=None,entrance=True):
        if not all(map(math.isfinite,center)):raise ValueError('Bad pose')
        w,h,d=footprint(size,yaw)
        x,y,z=center
        q=self.rect(x,z,w,d)
        if self.protected()[q].any():raise ValueError("Locked group")
        if not self.free[q].all():raise ValueError('Road, water, walkable or unsupported')
        if np.abs(self.surface[q]-y).max()>.06:raise ValueError('Uneven ground or wrong pivot')
        if self.road[self.rect(x,z,w+.5,d+.5)].any():raise ValueError('Road clearance')
        hits=0
        for path,lo,hi in self.solids:
            if replace and path.endswith('/'+anchor+'/'+replace):
                hits+=1
                continue
            if np.all(lo<[x+w/2,y+h,z+d/2]) and np.all(hi>[x-w/2,y,z-d/2]):
                raise ValueError('Obstacle '+path)
        if replace and hits!=1:raise ValueError('Missing or ambiguous placeholder')
        if entrance:
            dx,dz={0:(0,1),90:(1,0),180:(0,-1),270:(-1,0)}[yaw]
            front=self.rect(x+dx*(w/2+1),z+dz*(d/2+1),1.2,1.2)
            if not self.walk[front].all() or self.water[front].any():raise ValueError('No entrance')


def verify_slot(anchor,slot):
    table=Path(os.environ['LOCALAPPDATA'])/'MewPlacementPilot/Placement.csv'
    with table.open(encoding='utf-8-sig',newline='') as f:
        rows=[r for r in csv.DictReader(f) if r['Instance']==anchor]
    for name in ('root',slot.casefold()):
        matches=[r for r in rows if r['Slot'].casefold()==name]
        if len(matches)!=1 or matches[0]['SAN_Lock']!='UNLOCKED' or matches[0]['TargetAsset']:
            raise ValueError('Slot occupied or locked')


def plan(db,asset,anchor,prefab,center,size,replace=None,apply=False,*,yaw=0,slot="root",survey=None,entrance=True):
    if not re.fullmatch('[a-zA-Z0-9_-]+',asset) or not re.fullmatch('[a-zA-Z0-9_-]+',slot):raise ValueError('Bad id')
    if not re.fullmatch('RW-(UNI|MOD)-[0-9]{2}-[0-9]{3}',anchor): raise ValueError('Unknown anchor')
    if not re.fullmatch(r'Assets/TripoModels/[A-Za-z0-9_-]+/[A-Za-z0-9_-]+\.prefab',prefab): raise ValueError('Bad path')
    if replace and not re.fullmatch('[A-Za-z0-9 _-]+',replace): raise ValueError('Bad placeholder')
    locked,model=db.execute('select locked,model from assets join jobs on job=key where id=?',(asset,)).fetchone()
    if model!=prefab or not Path('Client',prefab).is_file(): raise ValueError('Unverified prefab')
    if apply and locked: raise ValueError('Manual lock')
    if apply:verify_slot(anchor,slot)
    survey=survey or Survey()
    if anchor not in survey.anchors:raise ValueError("Unknown instance")
    survey.check(center,size,yaw,anchor,replace,entrance)
    (ax,ay,az),angle=survey.anchors[anchor]
    x,y,z=center
    w,h,d=footprint(size,yaw)
    if math.dist(center,(ax,ay,az))>max(w,d)+2:raise ValueError("Detached placement")
    name=f'Factory_{asset}_{slot}'
    return f"""
var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(s.path!="{SCENE}"||s.isDirty||UnityEditor.EditorApplication.isPlaying)return "STOP scene";
var root=UnityEngine.GameObject.Find("{anchor}");
if(!root||root.scene!=s)return "STOP anchor";
if(root.transform.Find("{name}"))return "EXISTING LOCKED";
if(UnityEngine.Vector3.Distance(root.transform.position,new UnityEngine.Vector3({ax}f,{ay}f,{az}f))>.001f||UnityEngine.Mathf.Abs(UnityEngine.Mathf.DeltaAngle(root.transform.eulerAngles.y,{angle}f))>.001f)return "STOP anchor changed";
var pos=new UnityEngine.Vector3({x}f,{y}f,{z}f);
var bounds=new UnityEngine.Bounds(pos+UnityEngine.Vector3.up*{h}f*.5f,new UnityEngine.Vector3({w}f,{h}f,{d}f));

var p=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("{prefab}");
if(!p||p.GetComponentsInChildren<UnityEngine.Rigidbody>(true).Length>0||p.GetComponentsInChildren<UnityEngine.Collider>(true).Length>0||p.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Length>0)return "STOP physics/script";
var leaf=root.transform.Find("{replace or '__none__'}");
if({str(bool(replace)).lower()}&&(!leaf||leaf.childCount>0||!leaf.GetComponent<UnityEngine.MeshRenderer>()||leaf.GetComponents<UnityEngine.Component>().Length!=3))return "STOP placeholder";
if(!{str(apply).lower()})return "DRY RUN";
var go=(UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(p,s);
go.transform.position=pos;
go.transform.rotation=UnityEngine.Quaternion.AngleAxis({yaw}f,UnityEngine.Vector3.up)*go.transform.rotation;
go.transform.SetParent(root.transform,true);
var renderers=go.GetComponentsInChildren<UnityEngine.Renderer>(true);
bool ok=renderers.Length>0;
foreach(var r in renderers)ok &= bounds.Contains(r.bounds.min)&&bounds.Contains(r.bounds.max);
if(!ok){{UnityEngine.Object.DestroyImmediate(go);return "STOP exceeds envelope";}}
go.name="{name}";
UnityEditor.Undo.RegisterCreatedObjectUndo(go,"Factory placement");
if({str(bool(replace)).lower()}){{var mr=leaf.GetComponent<UnityEngine.MeshRenderer>();UnityEditor.Undo.RecordObject(mr,"Replace visual");mr.enabled=false;}}
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(s);
return "PLACED UNSAVED";
"""
