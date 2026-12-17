using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Explicitly enabled for this Main editor session only.
[InitializeOnLoad]
public static class RedweirFactoryImport
{
    const string Queue = "D:/EternalAssetFactory/Redweir/Production";
    const string Key = "Eternal.Factory.008D.v12";
    const string Root = "Assets/TripoModels/";
    static double next {get=>SessionState.GetFloat(Key+".next",0);set=>SessionState.SetFloat(Key+".next",(float)value);}
    static string[] Files => new string[] {"Base.png","Metallic.png","Normal.png","LOD0.fbx","LOD1.fbx","LOD2.fbx"};
    static RedweirFactoryImport() { EditorApplication.update += Tick; }
    public static void Enable(bool value) => SessionState.SetBool(Key, value);
    static void Tick()
    {
        if (!SessionState.GetBool(Key,false) || EditorApplication.timeSinceStartup<next ||
            EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode ||
            BuildPipeline.isBuildingPlayer || Application.dataPath!="D:/Eternal MMORPG/Client/Assets" ||
            !Directory.Exists(Queue) || File.Exists(Queue+"/stop-local")) return;
        next=EditorApplication.timeSinceStartup+12;
        try {
            var items=Directory.GetDirectories(Queue,"Redweir_*").Select(Path.GetFileName)
                .Where(n=>Regex.IsMatch(n,@"^Redweir_[A-Za-z0-9_-]+$") && File.Exists(Q(n,"ready.json")) &&
                      !File.Exists(Q(n,"imported.txt")) && !File.Exists(Q(n,"import-error.txt")))
                .OrderBy(n=>n).Take(6).ToList();
            if(items.Count>0) Batch(items);
        } catch(Exception ex) { Enable(false); Debug.LogException(ex); }
    }
    static string Q(string n,string f)=>Queue+"/"+n+"/"+f;
    static void Each(List<string> names,Action<string> work)
    {
        foreach(var n in names.ToArray()) try { work(n); }
        catch(Exception e) { names.Remove(n);File.WriteAllText(Q(n,"import-error.txt"),e.Message); }
    }
    static void Batch(List<string> names)
    {
        AssetDatabase.StartAssetEditing();
        try {
            Each(names,n=>{
                string path=Root+n;
                if(!Directory.Exists(path)) AssetDatabase.CreateFolder("Assets/TripoModels",n);
                foreach(var file in Files){
                    string src=Q(n,"runtime/"+file), dest=path+"/"+file;
                    if(!File.Exists(dest)) File.Copy(src,dest);
                    else if(!File.ReadAllBytes(src).SequenceEqual(File.ReadAllBytes(dest))) {
                        var previous=Q(n,"prior/"+file);
                        if(!file.EndsWith(".fbx")||!File.Exists(previous)||!File.ReadAllBytes(previous).SequenceEqual(File.ReadAllBytes(dest))) throw new Exception("Existing file changed");
                        File.Copy(src,dest,true);
                    }
                    AssetDatabase.ImportAsset(dest);
                }
            });
        } finally { AssetDatabase.StopAssetEditing(); }
        AssetDatabase.StartAssetEditing();
        try {
            Each(names,n=>{
                foreach(var file in Files){
                    string p=Root+n+"/"+file;
                    var importer=AssetImporter.GetAtPath(p);
                    if(importer is TextureImporter tex) {
                        tex.textureType=file=="Normal.png"?TextureImporterType.NormalMap:TextureImporterType.Default;
                        tex.sRGBTexture=file=="Base.png";
                        tex.mipmapEnabled=true; tex.maxTextureSize=2048;
                        tex.textureCompression=TextureImporterCompression.Compressed;
                    } else if(importer is ModelImporter mesh) {
                        mesh.importAnimation=false; mesh.importCameras=false;mesh.importLights=false;
                        mesh.materialImportMode=ModelImporterMaterialImportMode.None;
                        mesh.addCollider=false;
                    } else throw new Exception("Importer missing "+p);
                    if(AssetDatabase.WriteImportSettingsIfDirty(p)) AssetDatabase.ImportAsset(p);
                }
            });
        } finally { AssetDatabase.StopAssetEditing(); }
        Each(names,Prefab);
    }
    static void Prefab(string n)
    {
        string dir=Root+n+"/",target=dir+n+".prefab";
        var mat=AssetDatabase.LoadAssetAtPath<Material>(dir+"PBR.mat");
        if(!mat){
            mat=new Material(Shader.Find("Universal Render Pipeline/Lit")) {enableInstancing=true};
            foreach(var field in new[]{("_BaseMap","Base"),("_MetallicGlossMap","Metallic"),("_BumpMap","Normal")}) {
                var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(dir+field.Item2+".png");
                if(!tex||tex.mipmapCount<2) throw new Exception("Invalid texture");
                mat.SetTexture(field.Item1,tex);
            }
            mat.SetFloat("_Smoothness",1f);
            mat.EnableKeyword("_NORMALMAP");mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            if(Regex.IsMatch(n,"_(TREE|BUSH|FLOWER)_") && ((TextureImporter)AssetImporter.GetAtPath(dir+"Base.png")).DoesSourceTextureHaveAlpha()){
                mat.SetFloat("_AlphaClip",1);mat.SetFloat("_Cutoff",.45f);mat.SetFloat("_Cull",0);
                mat.EnableKeyword("_ALPHATEST_ON");mat.SetOverrideTag("RenderType","TransparentCutout");
                mat.renderQueue=(int)RenderQueue.AlphaTest;
            }
            AssetDatabase.CreateAsset(mat,dir+"PBR.mat");
        }
        if(!File.Exists(target)){
            var preview=EditorSceneManager.NewPreviewScene();
            try {
                var root=new GameObject(n);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,preview);
                var group=root.AddComponent<LODGroup>();
                var levels=new LOD[3];
                for(int i=0;i<3;i++){
                    string id="LOD"+i;
                    var f=AssetDatabase.LoadAssetAtPath<GameObject>(dir+id+".fbx").GetComponentInChildren<MeshFilter>();
                    var m=f.sharedMesh;
                    if(!m||m.subMeshCount!=1||m.GetIndexCount(0)<3||!m.HasVertexAttribute(VertexAttribute.TexCoord0))throw new Exception("Bad mesh");
                    var o=new GameObject(id);
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(o,preview);
                    o.transform.SetParent(root.transform,false);
                    o.transform.localRotation=f.transform.rotation;o.transform.localScale=f.transform.lossyScale;
                    o.AddComponent<MeshFilter>().sharedMesh=m;
                    var r=o.AddComponent<MeshRenderer>();r.sharedMaterial=mat;
                    if(Mathf.Abs(r.bounds.min.y)>.02f||!float.IsFinite(r.bounds.size.sqrMagnitude)||r.bounds.size.y<.01f)throw new Exception("Invalid pivot or size");
                    GameObjectUtility.SetStaticEditorFlags(o,(StaticEditorFlags)0);
                    levels[i]=new LOD(new[]{.23f,.085f,.004f}[i],new Renderer[]{r});
                }
                group.SetLODs(levels);group.RecalculateBounds();
                if(!PrefabUtility.SaveAsPrefabAsset(root,target))throw new Exception("Prefab save failed");
            } finally {EditorSceneManager.ClosePreviewScene(preview);}
        }
        var saved=AssetDatabase.LoadAssetAtPath<GameObject>(target);
        if(!saved||saved.GetComponent<LODGroup>().lodCount!=3||saved.GetComponentsInChildren<MeshRenderer>().Any(r=>r.sharedMaterial!=mat)||
           saved.GetComponentsInChildren<MeshFilter>().Any(f=>!f.sharedMesh)||saved.GetComponentInChildren<Collider>())throw new Exception("Prefab verification");
        File.WriteAllText(Q(n,"imported.tmp"),target);
        File.Move(Q(n,"imported.tmp"),Q(n,"imported.txt"));
    }
}
