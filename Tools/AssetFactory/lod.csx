var dir="Assets/TripoModels/Mira/";
var names=new[]{"Mira","LOD1","LOD2"};
var materials=new[]{"PBR.mat"}; // In FBX slot order, shared by all levels
var cutouts=new bool[]{false};
var path=dir+"Mira.prefab";
var root=UnityEditor.PrefabUtility.LoadPrefabContents(path);
try{
if(root.transform.childCount!=0) return "Review existing hierarchy";
var lods=new UnityEngine.LOD[3];
var levels=new[]{.24f,.09f,.008f};
var sm=new UnityEngine.Material[materials.Length];
for(int j=0;j<sm.Length;j++){
var mat=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(dir+materials[j]);
if(mat.shader.name!="Universal Render Pipeline/Lit")throw new System.Exception("Expected URP Lit");
mat.enableInstancing=true;
if(cutouts[j]){
mat.SetFloat("_AlphaClip",1);mat.SetFloat("_Cutoff",.5f);mat.EnableKeyword("_ALPHATEST_ON");mat.renderQueue=2450;mat.SetOverrideTag("RenderType","TransparentCutout");}
UnityEditor.EditorUtility.SetDirty(mat);UnityEditor.AssetDatabase.SaveAssetIfDirty(mat);sm[j]=mat;
}
UnityEngine.Object.DestroyImmediate(root.GetComponent<UnityEngine.MeshRenderer>());
UnityEngine.Object.DestroyImmediate(root.GetComponent<UnityEngine.MeshFilter>());
root.transform.localRotation=UnityEngine.Quaternion.identity;
root.transform.localScale=UnityEngine.Vector3.one;
var group=root.AddComponent<UnityEngine.LODGroup>();
for(int i=0;i<3;i++){
var f=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(dir+names[i]+".fbx").GetComponentInChildren<UnityEngine.MeshFilter>();
if(f.sharedMesh.subMeshCount!=sm.Length)throw new System.Exception("Material count");
var child=new UnityEngine.GameObject("LOD"+i);
UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(child,root.scene);
child.transform.SetParent(root.transform,false);
child.transform.localRotation=f.transform.rotation;
child.transform.localScale=f.transform.lossyScale;
child.AddComponent<UnityEngine.MeshFilter>().sharedMesh=f.sharedMesh;
var r=child.AddComponent<UnityEngine.MeshRenderer>();r.sharedMaterials=sm;
lods[i]=new UnityEngine.LOD(levels[i],new UnityEngine.Renderer[]{r});
}
group.SetLODs(lods);group.RecalculateBounds();
return UnityEditor.PrefabUtility.SaveAsPrefabAsset(root,path)!=null;
}finally{UnityEditor.PrefabUtility.UnloadPrefabContents(root);}
