using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiverMarch.Editor
{
    // Bake the existing modular wardrobe into a single skinned body per field silhouette.
    // Only the authoring step needs readable source meshes. No model import settings change.
    public static class BattleUniformBaker
    {
        const string Output = "Assets/Resources/" + FieldUniforms.Folder;

        [MenuItem("RiverMarch/Art/Bake field uniforms")]
        public static void Bake()
        {
            var source = Resources.Load<GameObject>("ModularHero/CustomHero");
            if (!source) throw new FileNotFoundException("ModularHero/CustomHero");
            Directory.CreateDirectory(Output);
            AssetDatabase.Refresh();
            void Stock(string key, int head, int helmet, int torso, int sleeves, int legs, int shoulders, int palette, int quiver = 0)
            {
                var recipe = new ModularHeroRecipe
                {
                    headIndex = head, helmetIndex = Mathf.Max(0, helmet), torsoIndex = torso, hipsIndex = torso,
                    hairIndex = 0, armUpperIndex = sleeves, armLowerIndex = sleeves, handIndex = sleeves,
                    legIndex = legs, shoulderIndex = shoulders, paletteIndex = palette, extraBackIndex = quiver
                };
                BakeOne(source, key, recipe, Mathf.Max(0, -helmet));
            }
            // Negative codes are the complete helmet meshes, which already contain the head.
            Stock("Foot",        3,  3,  4,  4,  5,  0,  3);
            Stock("Guard",       2, -3, 15, 15, 15,  4,  3);
            Stock("Pike",        7, 17, 17,  5, 16, 12,  0);
            Stock("Raider",      9, 16, 12,  2, 11, 13,  6);
            Stock("Vanguard",    0, -5, 26,  9, 11, 10,  9);
            Stock("Rider",       4, 17, 14,  6,  6,  2,  4);
            Stock("Knight",      0,-12, 25, 15, 15, 11, 10);
            Stock("Archer",      8, 16,  3,  4,  4,  0,  4, 1);
            Stock("HorseArcher", 1,  3,  9,  7,  7,  5,  9, 1);
            Stock("Marksman",    5, -2, 21,  8, 13,  2,  0, 2);
            var defaults = new CustomTroopLibrary();
            defaults.ResetDefaults();
            // Match the Add Troop flow, including the three tier caps and mounted back slot.
            foreach (Branch branch in System.Enum.GetValues(typeof(Branch)))
                for (int tier = 1; tier <= 3; tier++)
                    defaults.AddTroop(null, branch, tier);
            var keys = new HashSet<string>();
            foreach (var entry in defaults.slots)
            {
                var recipe = entry.ToHeroRecipe();
                string key = FieldUniforms.BodyKey(recipe);
                if (!keys.Add(key)) continue;
                recipe.weaponIndex = recipe.shieldIndex = 0;
                recipe.heightScale = recipe.widthScale = 1f;
                BakeOne(source, key, recipe, 0);
            }
            BakeArrow(source.GetComponent<ModularHeroAppearance>());
            AssetDatabase.SaveAssets();
        }

        static void BakeArrow(ModularHeroAppearance library)
        {
            const string arrowPath = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Prefabs/Weapons/SM_Prop_Arrow_01.prefab";
            var arrow = AssetDatabase.LoadAssetAtPath<GameObject>(arrowPath);
            var bow = library.weapons.Length >= 19 ? library.weapons[18] : null;
            if (!arrow || !bow) return;
            var shaft = new GameObject("FieldArrow");
            try
            {
                shaft.AddComponent<MeshFilter>().sharedMesh = arrow.GetComponentInChildren<MeshFilter>().sharedMesh;
                var renderer = shaft.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = bow.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                PrefabUtility.SaveAsPrefabAsset(shaft, Output + "FieldArrow.prefab");
            }
            finally { Object.DestroyImmediate(shaft); }
        }

        static void BakeOne(GameObject source, string key, ModularHeroRecipe recipe, int helm)
        {
            string path = Output + key;
            var root = new GameObject("Uniform_" + key);
            try
            {
                GameObject visual = Object.Instantiate(source, root.transform);
                visual.name = "VisualRoot";
                foreach (var loose in visual.GetComponentsInChildren<MeshRenderer>(true))
                    if (loose.name == "Chr_Hair_29") Object.DestroyImmediate(loose.gameObject);
                var appearance = visual.GetComponent<ModularHeroAppearance>();
                appearance.Apply(recipe);
                var animator = visual.GetComponent<Animator>();
                animator.enabled = false;
                var parts = visual.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (helm != 0)
                {
                    foreach (var part in parts)
                    {
                        if (part.name.StartsWith("Chr_Head_Male") || part.name.Contains("Eyebrow")) part.gameObject.SetActive(false);
                        if (part.name == $"Chr_Head_No_Elements_Male_{helm:00}") part.gameObject.SetActive(true);
                    }
                }
                var selected = parts.Where(r => r.gameObject.activeInHierarchy && r.enabled).ToArray();
                if (selected.Length == 0) throw new System.InvalidOperationException("No wardrobe parts: " + key);
                var skin = new GameObject("UniformBody").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(visual.transform, false);
                skin.sharedMaterial = selected[0].sharedMaterial;
                skin.rootBone = visual.transform;
                var mesh = Combine(selected, skin, key);
                string meshPath = path + ".asset";
                Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (existing)
                {
                    EditorUtility.CopySerialized(mesh, existing);
                    Object.DestroyImmediate(mesh);
                    mesh = existing;
                }
                else AssetDatabase.CreateAsset(mesh, meshPath);
                skin.sharedMesh = mesh;
                skin.localBounds = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(2.65f, 2.65f, 2.55f));
                Object.DestroyImmediate(appearance);
                foreach (var part in parts)
                    if (part && part.transform.childCount == 0) Object.DestroyImmediate(part.gameObject);
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                PrefabUtility.SaveAsPrefabAsset(root, path + ".prefab");
                Debug.Log($"Field uniform {key}: {selected.Length} parts, {skin.bones.Length} bones, {mesh.vertexCount} vertices, {mesh.triangles.Length/3} triangles.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        static Mesh Combine(SkinnedMeshRenderer[] parts, SkinnedMeshRenderer skin, string key)
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            var weights = new List<BoneWeight>();
            var bones = new List<Transform>();
            var bindPoses = new List<Matrix4x4>();
            foreach (var part in parts)
            {
                var mesh = part.sharedMesh;
                var local = skin.transform.worldToLocalMatrix * part.transform.localToWorldMatrix;
                var inverse = local.inverse;
                var normalMatrix = inverse.transpose;
                var indices = new int[part.bones.Length];
                var bind = mesh.bindposes;
                var srcBones = part.bones;
                for (int i = 0; i < srcBones.Length; i++)
                {
                    int found = bones.IndexOf(srcBones[i]);
                    if (found < 0)
                    {
                        found = bones.Count;
                        bones.Add(srcBones[i]);
                        bindPoses.Add(bind[i] * inverse);
                    }
                    indices[i] = found;
                }
                int start = vertices.Count;
                foreach (int t in mesh.triangles) triangles.Add(t + start);
                foreach (var p in mesh.vertices) vertices.Add(local.MultiplyPoint3x4(p));
                foreach (var n in mesh.normals) normals.Add(normalMatrix.MultiplyVector(n).normalized);
                uv.AddRange(mesh.uv);
                foreach (var w in mesh.boneWeights)
                {
                    var v = w;
                    v.boneIndex0 = indices[w.boneIndex0];
                    v.boneIndex1 = indices[w.boneIndex1];
                    v.boneIndex2 = indices[w.boneIndex2];
                    v.boneIndex3 = indices[w.boneIndex3];
                    weights.Add(v);
                }
            }
            skin.bones = bones.ToArray();
            var result = new Mesh { name = key };
            result.SetVertices(vertices);
            result.SetUVs(0, uv);
            result.SetNormals(normals);
            result.SetTriangles(triangles, 0);
            result.boneWeights = weights.ToArray();
            result.bindposes = bindPoses.ToArray();
            result.RecalculateBounds();
            return result;
        }
    }
}
