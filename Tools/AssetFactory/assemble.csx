var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
var dir="D:/EternalAssetFactory/Redweir/Production/";
if(UnityEngine.Application.dataPath!="D:/Eternal MMORPG/Client/Assets"||scene.isDirty||scene.path!="Assets/Scenes/ECRV39LateralDryTie/Redweir_FullCity_Sandbox_R2.unity"||UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode||UnityEditor.EditorApplication.isCompiling)return "STOP scene";
var checks=System.IO.File.ReadAllLines(dir+"proposed.sha");
var pilot=System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData)+"/MewPlacementPilot/Placement.csv";
using(var hash=System.Security.Cryptography.SHA256.Create()){
var sources=new byte[][]{System.Text.Encoding.UTF8.GetBytes(System.IO.File.ReadAllText(scene.path).Replace("\r\n","\n")),System.IO.File.ReadAllBytes(pilot),System.IO.File.ReadAllBytes(dir+"proposed.tsv"),System.IO.File.ReadAllBytes("D:/Eternal MMORPG/Shared/Data/Maps/Redweir_C4b.re003")};
for(int i=0;i<4;i++)if(System.BitConverter.ToString(hash.ComputeHash(sources[i])).Replace("-","").ToLowerInvariant()!=checks[i])return "STOP drift";
}
var log=new System.Collections.Generic.List<string>();
var culture=System.Globalization.CultureInfo.InvariantCulture;
foreach(var line in System.IO.File.ReadAllLines(dir+"proposed.tsv")){
var a=line.Split('\t');
var anchor=UnityEngine.GameObject.Find(a[0]);
var model=a[1];
if(!anchor||anchor.scene!=scene||anchor.transform.Find(model)){log.Add(a[0]+" LOCKED");continue;}
var path="Assets/TripoModels/"+model+"/"+model+".prefab";
var prefab=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(path);
if(!prefab||!System.IO.File.Exists(dir+model+"/imported.txt")){log.Add(a[0]+" PENDING");continue;}
var pos=new UnityEngine.Vector3(float.Parse(a[2],culture),float.Parse(a[3],culture),float.Parse(a[4],culture));
var yaw=float.Parse(a[5],culture);
var box=anchor.GetComponent<UnityEngine.BoxCollider>();
if(!box||!box.isTrigger||UnityEngine.Vector3.Distance(anchor.transform.position,pos)>.002f||UnityEngine.Mathf.Abs(UnityEngine.Mathf.DeltaAngle(anchor.transform.eulerAngles.y,yaw))>.01f){log.Add(a[0]+" MOVED");continue;}
var old=System.Array.FindAll(anchor.GetComponentsInChildren<UnityEngine.MeshRenderer>(),r=>r.enabled);
bool root=a[14]=="ROOT";
if(!root){if(a[14]=="DECOR"&&!System.Array.Exists(old,r=>r.GetComponentInParent<UnityEngine.LODGroup>())){log.Add(a[0]+" NO_ROOT");continue;}old=new UnityEngine.MeshRenderer[0];}
if(old.Length!=int.Parse(a[10])||System.Array.Exists(old,r=>r.transform.parent!=anchor.transform||r.GetComponents<UnityEngine.Component>().Length!=3)){log.Add(a[0]+" CUSTOM");continue;}
if(prefab.GetComponentsInChildren<UnityEngine.Collider>(true).Length!=0||prefab.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Length!=0||!prefab.GetComponent<UnityEngine.LODGroup>()){log.Add(a[0]+" COMPONENTS");continue;}
pos=new UnityEngine.Vector3(float.Parse(a[11],culture),float.Parse(a[6],culture),float.Parse(a[12],culture));yaw=float.Parse(a[13],culture);
var bounds=new UnityEngine.Vector3(float.Parse(a[7],culture),float.Parse(a[8],culture),float.Parse(a[9],culture));
var allowed=new UnityEngine.Bounds(pos+UnityEngine.Vector3.up*bounds.y*.5f,bounds+UnityEngine.Vector3.one*.015f);
UnityEditor.Undo.IncrementCurrentGroup();
var id=UnityEditor.Undo.GetCurrentGroup();
try{
var obj=(UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab,scene);
UnityEditor.Undo.RegisterCreatedObjectUndo(obj,"Replace Redweir building");
UnityEditor.Undo.SetTransformParent(obj.transform,anchor.transform,"Bind to Redweir anchor");
UnityEditor.Undo.RecordObject(obj.transform,"Fit envelope");
obj.transform.position=pos;
obj.transform.rotation=UnityEngine.Quaternion.Euler(0,yaw,0);
var renders=obj.GetComponentsInChildren<UnityEngine.MeshRenderer>();
var full=renders[0].bounds;
foreach(var r in renders)full.Encapsulate(r.bounds);
var b=full.size;
float sx=bounds.x/b.x,sy=bounds.y/b.y,sz=bounds.z/b.z;
if(UnityEngine.Mathf.Max(sx,sy,sz)>1.32f*UnityEngine.Mathf.Min(sx,sy,sz))throw new System.Exception("ASPECT");
obj.transform.localScale=(yaw==90||yaw==270)?new UnityEngine.Vector3(sz,sy,sx):new UnityEngine.Vector3(sx,sy,sz);
if(b.y*sy<bounds.y*.46f||b.x*sx*b.z*sz<bounds.x*bounds.z*.18f)throw new System.Exception("SHAPE");
foreach(var r in renders)if(!allowed.Contains(r.bounds.min)||!allowed.Contains(r.bounds.max)||!r.sharedMaterial)throw new System.Exception("ENVELOPE");
UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(obj.transform);
foreach(var r in old){UnityEditor.Undo.RecordObject(r,"Keep authored placeholder");r.enabled=false;}
UnityEditor.Undo.FlushUndoRecordObjects();
UnityEditor.Undo.CollapseUndoOperations(id);
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
log.Add(a[0]+" PLACED "+model+" "+a[14]);
}catch(System.Exception e){UnityEditor.Undo.RevertAllDownToGroup(id);log.Add(a[0]+" "+e.Message);}
}
System.IO.File.WriteAllLines(dir+"proposed-result.txt",log);
return string.Join("\n",log.ToArray());