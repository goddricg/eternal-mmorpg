"""Emit an MCP execute_code payload for anchored, visual-only placement. Default is a dry run."""
import hashlib,math,struct,sqlite3,json
from pathlib import Path
HASH='e90289c67b67e9ba0f7da5eabb6a277483f30850edc7cb601cae33bd13b0ab81'
SCENE='Assets/Scenes/ECRV39LateralDryTie/Redweir_FullCity_Sandbox_R2.unity'
PIN='de5093cd8a47f0fe506efea5e2af8bf60b1e5c9b1876aa30e8ae9a67857d71ab'

def blocked_box(profile,x,z,w,d):
    if not all(math.isfinite(v) for v in (x,z,w,d)) or min(w,d)<=0: raise ValueError('Bad bounds')
    if hashlib.sha256(profile).hexdigest()!=HASH: raise ValueError('Wrong profile')
    nx,nz,x0,z0,s=struct.unpack_from('<ii3f',profile,5)
    start=33+4*(nx+1)*(nz+1)
    x1,x2=[math.floor((x+a*w*.5-x0)/s) for a in (-1,1)]
    z1,z2=[math.floor((z+a*d*.5-z0)/s) for a in (-1,1)]
    if x1<0 or z1<0 or x2>=nx or z2>=nz: return False
    return not any(profile[start+j*nx+i]&64 for j in range(z1,z2+1) for i in range(x1,x2+1))

def plan(db,asset,anchor,prefab,center,size,replace=None,apply=False):
    import re
    if not re.fullmatch('RW-(UNI|MOD)-[0-9]{2}-[0-9]{3}',anchor): raise ValueError('Unknown anchor')
    if not re.fullmatch(r'Assets/TripoModels/[A-Za-z0-9_-]+/[A-Za-z0-9_-]+\.prefab',prefab): raise ValueError('Bad path')
    if replace and not re.fullmatch('[A-Za-z0-9 _-]+',replace): raise ValueError('Bad placeholder')
    if hashlib.sha256(Path('Client',SCENE).read_bytes().replace(b'\r\n',b'\n')).hexdigest()!=PIN: raise ValueError('Re-survey scene')
    locked,model=db.execute('select locked,model from assets join jobs on job=key where id=?',(asset,)).fetchone()
    if model!=prefab or not Path('Client',prefab).is_file(): raise ValueError('Unverified prefab')
    if apply and locked: raise ValueError('Manual lock')
    x,y,z=center
    w,h,d=size
    if not math.isfinite(y) or not math.isfinite(h) or h<=0: raise ValueError('Bad height')
    if not blocked_box(Path('Shared/Data/Maps/Redweir_C4b.re003').read_bytes(),x,z,w,d): raise ValueError('Walkable overlap or outside')
    # Editor validates the live anchor, not just the CSV, and limits changes to visual mesh leaves.
    return f"""
var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(s.path!="{SCENE}"||s.isDirty||UnityEditor.EditorApplication.isPlaying)return "STOP scene";
var root=UnityEngine.GameObject.Find("{anchor}");
if(!root||root.scene!=s||root.transform.Find("Factory_{asset}"))return "STOP anchor";
var pos=new UnityEngine.Vector3({x}f,{y}f,{z}f);
var bounds=new UnityEngine.Bounds(pos+UnityEngine.Vector3.up*{h}f*.5f,new UnityEngine.Vector3({w}f,{h}f,{d}f));
if(!bounds.Contains(root.transform.position))return "STOP detached";
var p=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("{prefab}");
if(!p||p.GetComponentsInChildren<UnityEngine.Collider>(true).Length>0||p.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Length>0)return "STOP physics/script";
var leaf=root.transform.Find("{replace or '__none__'}");
if({str(bool(replace)).lower()}&&(!leaf||leaf.childCount>0||!leaf.GetComponent<UnityEngine.MeshRenderer>()||leaf.GetComponents<UnityEngine.Component>().Length!=3))return "STOP placeholder";
if(!{str(apply).lower()})return "DRY RUN";
var go=(UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(p,s);
go.transform.position=pos;
go.transform.SetParent(root.transform,true);
var renderers=go.GetComponentsInChildren<UnityEngine.Renderer>(true);
bool ok=renderers.Length>0;
foreach(var r in renderers)ok &= bounds.Contains(r.bounds.min)&&bounds.Contains(r.bounds.max);
if(!ok){{UnityEngine.Object.DestroyImmediate(go);return "STOP exceeds envelope";}}
go.name="Factory_{asset}";
UnityEditor.Undo.RegisterCreatedObjectUndo(go,"Factory placement");
if({str(bool(replace)).lower()}){{var mr=leaf.GetComponent<UnityEngine.MeshRenderer>();UnityEditor.Undo.RecordObject(mr,"Replace visual");mr.enabled=false;}}
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(s);
return "PLACED UNSAVED";
"""
