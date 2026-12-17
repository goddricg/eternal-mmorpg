var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(s.isDirty||UnityEngine.Application.isPlaying||s.path!="Assets/Scenes/ECRV39LateralDryTie/Redweir_FullCity_Sandbox_R2.unity")return "unsafe";
var dir="D:/Eternal MMORPG/Builds/AssetFactory/new-survey/";
System.IO.Directory.CreateDirectory(dir);
int n=0;
using(var w=new System.IO.BinaryWriter(System.IO.File.Create(dir+"world.bin")))
using(var t=new System.IO.StreamWriter(dir+"world.tsv")){
foreach(var f in UnityEngine.Object.FindObjectsByType<UnityEngine.MeshFilter>(UnityEngine.FindObjectsSortMode.None)){
var m=f.sharedMesh;var r=f.GetComponent<UnityEngine.Renderer>();if(!m||!r||!r.enabled)continue;
string path=f.name;for(var p=f.transform.parent;p;p=p.parent)path=p.name+"/"+path;
t.WriteLine(path+"\t"+m.name+"\t"+r.bounds.center.ToString("F3")+"\t"+r.bounds.size.ToString("F3")+"\t"+f.gameObject.layer);n++;
using(var data=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(m))
using(var a=new Unity.Collections.NativeArray<UnityEngine.Vector3>(m.vertexCount,Unity.Collections.Allocator.Temp)){
data[0].GetVertices(a);w.Write(a.Length);
foreach(var v in a){var p=f.transform.TransformPoint(v);w.Write(p.x);w.Write(p.y);w.Write(p.z);}
w.Write(m.subMeshCount);
for(int k=0;k<m.subMeshCount;k++){
using(var idx=new Unity.Collections.NativeArray<int>((int)m.GetIndexCount(k),Unity.Collections.Allocator.Temp)){
data[0].GetIndices(idx,k);w.Write(idx.Length);foreach(int i in idx)w.Write(i);
}}}}}var l=new System.Collections.Generic.List<string>();
foreach(var t in UnityEngine.Object.FindObjectsByType<UnityEngine.Transform>(UnityEngine.FindObjectsSortMode.None))
if(t.name.StartsWith("RW-"))l.Add(t.name+"\t"+t.position.ToString("F4")+"\t"+t.eulerAngles.y);
System.IO.File.WriteAllLines(dir+"anchors.tsv",l);
return n+" meshes, "+l.Count+" anchors";
