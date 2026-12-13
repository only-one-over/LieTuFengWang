using UnityEditor;
using UnityEngine;
using System;
using System.IO;
using System.Linq;

public sealed class RiverMarchImport : AssetPostprocessor
{
    const string Folder = "Assets/RiverMarch/";
    [Serializable] class Shape { public string name; public float radius, height; }
    [Serializable] class Manifest { public Shape[] entries; }

    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(Folder)) return;
        var importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = true;
        importer.addCollider = false;
    }

    static void OnPostprocessAllAssets(string[] imported, string[] removed, string[] moved, string[] old)
    {
        if (imported.Any(p => p.StartsWith(Folder) && (p.EndsWith(".fbx") || p.EndsWith("collisions.json"))))
        {
            EditorApplication.delayCall -= Import;
            EditorApplication.delayCall += Import;
        }
    }

    [MenuItem("Tools/River March/Rebuild prefabs")]
    static void Import()
    {
        string file = Folder+"collisions.json";
        if (!File.Exists(file)) return;
        var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(file));
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (!shader) shader = Shader.Find("Standard");
        if (!shader) { Debug.LogWarning("River March requires URP Lit or Standard"); return; }
        foreach (var shape in manifest.entries)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Folder+shape.name+".fbx");
            if (!model) continue;
            var go = UnityEngine.Object.Instantiate(model);
            try
            {
                go.name = shape.name;
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers)
                {
                    r.gameObject.SetActive(true);
                    r.enabled = true;
                    r.sharedMaterials = r.sharedMaterials.Select(m =>
                    {
                        if (!m) return m;
                        var path = Folder + "Dye_" + m.name + ".mat";
                        var dye = AssetDatabase.LoadAssetAtPath<Material>(path);
                        if (!dye)
                        {
                            dye = new Material(shader) { enableInstancing = true };
                            if (m.HasProperty("_Color")) dye.color = m.GetColor("_Color");
                            AssetDatabase.CreateAsset(dye,path);
                        }
                        return dye;
                    }).ToArray();
                }
                var near = renderers.Where(r => r.name.Contains("_LOD0")).ToArray();
                var far = renderers.Where(r => r.name.Contains("_LOD1")).ToArray();
                if (near.Length>0 && far.Length>0)
                {
                    var lod = go.GetComponent<LODGroup>() ?? go.AddComponent<LODGroup>();
                    lod.SetLODs(new[]{new LOD(.12f,near),new LOD(.004f,far)});
                    lod.RecalculateBounds();
                }
                if (shape.name=="gatehouse")
                {
                    foreach (var x in new[]{-8f,8f})
                    {
                        var side=go.AddComponent<BoxCollider>();
                        side.center=new Vector3(x,2.5f,0);
                        side.size=new Vector3(4,7,4);
                    }
                    var top=go.AddComponent<BoxCollider>();
                    top.size=new Vector3(20,shape.height-6,4);
                    top.center=Vector3.up*((shape.height+6)*.5f);
                }
                else if (shape.name=="rampart" || shape.name=="portcullis")
                {
                    var box=go.AddComponent<BoxCollider>();
                    box.size=shape.name=="rampart" ? new Vector3(6,8,4) : new Vector3(12,7.2f,.46f);
                    box.center=Vector3.up*(box.size.y*.5f-1);
                }
                else if (shape.name=="fort" || shape.name=="house" || shape.name=="crate")
                {
                    var box=go.AddComponent<BoxCollider>();
                    box.size=new Vector3(shape.radius*2,shape.height,shape.radius*2);
                    box.center=Vector3.up*shape.height*.5f;
                }
                else
                {
                    var cap=go.AddComponent<CapsuleCollider>();
                    cap.radius=Mathf.Min(shape.radius,shape.height*.5f);
                    cap.height=shape.height;
                    cap.center=Vector3.up*shape.height*.5f;
                }
                PrefabUtility.SaveAsPrefabAsset(go,Folder+shape.name+".prefab");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
