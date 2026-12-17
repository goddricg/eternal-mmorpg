var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(s.path!="Assets/Scenes/ECRV39LateralDryTie/Redweir_FullCity_Sandbox_R2.unity"||s.isDirty||UnityEditor.EditorApplication.isPlaying)return "STOP scene";
var g=UnityEngine.GameObject.Find("RW-UNI-01-001");
if(g.transform.Find("HeronFountain"))return "EXISTING LOCKED";
var box=g.GetComponent<UnityEngine.BoxCollider>();
if(!box.enabled||!box.isTrigger||g.transform.childCount!=10||(g.transform.position-new UnityEngine.Vector3(64.56f,0,53.0157f)).magnitude>.001f)return "STOP anchor";
var names=new[]{"Bronze heron plinth","UNI-01-ART-01 Bronze Heron"};
var old=new System.Collections.Generic.List<UnityEngine.MeshRenderer>();
foreach(var n in names){
var f=g.transform.Find(n);
if(!f||f.childCount>0||!f.GetComponent<UnityEngine.MeshRenderer>()||!f.GetComponent<UnityEngine.MeshRenderer>().enabled||f.GetComponents<UnityEngine.Component>().Length!=3)return "STOP leaf";
old.Add(f.GetComponent<UnityEngine.MeshRenderer>());
}
var p=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/TripoModels/HeronFountain/HeronFountain.prefab");
if(!p||p.GetComponentsInChildren<UnityEngine.Collider>(true).Length!=0||p.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Length!=0||p.GetComponent<UnityEngine.LODGroup>().lodCount!=3)return "STOP prefab";
var surface=g.transform.Find("Water").GetComponent<UnityEngine.MeshRenderer>().bounds.max.y;
var pos=g.transform.position+UnityEngine.Vector3.up*.36f;
var envelope=new UnityEngine.Bounds(pos+UnityEngine.Vector3.up*3.1f,new UnityEngine.Vector3(8f,6.22f,8f));
if(surface<.49f||surface>.52f||!box.bounds.Contains(pos)||box.bounds.extents.z<6.9f)return "STOP basin";
UnityEditor.Undo.IncrementCurrentGroup();
int id=UnityEditor.Undo.GetCurrentGroup();
var go=(UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(p,s);
UnityEditor.Undo.RegisterCreatedObjectUndo(go,"Heron Fountain");
UnityEditor.Undo.SetTransformParent(go.transform,g.transform,"Attach artwork");
go.transform.position=pos;
go.transform.rotation=UnityEngine.Quaternion.Euler(0,0,0);
foreach(var r in go.GetComponentsInChildren<UnityEngine.Renderer>(true)){
if(!envelope.Contains(r.bounds.min)||!envelope.Contains(r.bounds.max)){UnityEditor.Undo.RevertAllDownToGroup(id);return "STOP envelope";}
}
foreach(var r in old){UnityEditor.Undo.RecordObject(r,"Replace original heron");r.enabled=false;}
UnityEditor.Undo.CollapseUndoOperations(id);
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(s);
return go.GetComponentInChildren<UnityEngine.Renderer>().bounds.ToString("F3")+" undo="+id;
