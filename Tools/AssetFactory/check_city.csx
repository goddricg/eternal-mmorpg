var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();int count=0;var ids=new System.Collections.Generic.HashSet<UnityEngine.Transform>();
foreach(var line in System.IO.File.ReadAllLines("D:/EternalAssetFactory/Redweir/Production/placements.tsv")){
var a=line.Split('\t');var g=UnityEngine.GameObject.Find(a[0]);var o=g.transform.Find(a[1]);
if(!o||!ids.Add(o)||o.GetComponent<UnityEngine.LODGroup>().lodCount!=3||o.GetComponentInChildren<UnityEngine.Collider>()||!g.GetComponent<UnityEngine.BoxCollider>().isTrigger)return "bad "+a[0];
var p=new UnityEngine.Vector3(float.Parse(a[11]),float.Parse(a[6]),float.Parse(a[12]));
var b=new UnityEngine.Vector3(float.Parse(a[7]),float.Parse(a[8]),float.Parse(a[9]));
var box=new UnityEngine.Bounds(p+UnityEngine.Vector3.up*b.y*.5f,b+UnityEngine.Vector3.one*.015f);
foreach(var r in o.GetComponentsInChildren<UnityEngine.MeshRenderer>()){
if(!r.sharedMaterial||!r.sharedMaterial.GetTexture("_BaseMap")||!r.sharedMaterial.GetTexture("_BumpMap")||!r.sharedMaterial.GetTexture("_MetallicGlossMap")||!r.GetComponent<UnityEngine.MeshFilter>().sharedMesh||!box.Contains(r.bounds.min)||!box.Contains(r.bounds.max))return "ref "+o.name;
count++;}}
return ids.Count+" "+count+" dirty="+s.isDirty;