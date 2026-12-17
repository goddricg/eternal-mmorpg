var c=0;var bad=new System.Collections.Generic.List<string>();long tris=0;
foreach(var l in System.IO.File.ReadAllLines("D:/EternalAssetFactory/Redweir/Production/queue.csv")){
if(l.StartsWith("id,"))continue;
var p=l.Split(',')[11];var o=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(p);
if(!o||!o.GetComponent<UnityEngine.LODGroup>()||o.GetComponent<UnityEngine.LODGroup>().lodCount!=3){bad.Add(p);continue;}
int last=int.MaxValue;
foreach(var lv in o.GetComponent<UnityEngine.LODGroup>().GetLODs()){
int t=0;foreach(var r in lv.renderers){
if(!r||!r.sharedMaterial||!r.sharedMaterial.shader.isSupported||!r.sharedMaterial.GetTexture("_BaseMap")||!r.GetComponent<UnityEngine.MeshFilter>().sharedMesh){bad.Add(p);continue;}
var mesh=r.GetComponent<UnityEngine.MeshFilter>().sharedMesh;
for(int j=0;j<mesh.subMeshCount;j++)t+=(int)mesh.GetIndexCount(j)/3;
}
if(t<=0||t>=last)bad.Add(p);if(last==int.MaxValue)tris+=t;last=t;
}c++;}
return c+" prefabs LOD0 "+tris+" errors "+bad.Count+" "+string.Join(",",bad.ToArray());