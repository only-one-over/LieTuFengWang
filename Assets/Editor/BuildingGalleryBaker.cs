using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Renders labeled 6x5 visual contact sheets (1920x1200 PNGs) of all major building models
    /// across PolygonFantasyKingdom (Presets + Castle Modular), PolygonKnights, PolygonAdventure,
    /// and PolygonWesternFrontier into Artifacts/BuildingGallery/ so the user can inspect every asset!
    /// </summary>
    public static class BuildingGalleryBaker
    {
        private const int CellW = 320;
        private const int CellH = 240;
        private const int Cols = 6;
        private const int Rows = 5;
        private const string OutDir = "Artifacts/BuildingGallery";

        private const string PfkDir = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models";
        private const string KnightsDir = "Assets/ThirdParty/Synty/Packs/PolygonKnights/Models";
        private const string AdvDir = "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models";
        private const string WestDir = "Assets/ThirdParty/Synty/Packs/PolygonWesternFrontier/Models";
        private const string CityPrefabDir = "Assets/Prefabs/CityBuildings";

        private sealed class Item
        {
            public string Label;
            public string AssetPath;
            public Material Mat;
            public bool KeepMaterials;
        }

        [MenuItem("RiverMarch/City/Render Building Gallery Sheets")]
        public static void RenderAllSheets()
        {
            Directory.CreateDirectory(OutDir);

            // Reuse saved URP material assets (and persist temporary pack mats briefly so Unity 6.7 URP binds _BaseMap reliably!)
            var pfkAtlas = AssetDatabase.LoadAssetAtPath<Material>("Assets/Prefabs/CityBuildings/CityPFK_URP.mat");
            var pfkWall = AssetDatabase.LoadAssetAtPath<Material>("Assets/Prefabs/CityBuildings/CityCastleWall_URP.mat");
            var pfkRoof = GetOrCreateGalleryMat("Assets/Prefabs/CityBuildings/_Gallery_PFKRoof.mat",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Roof_Tile_01.png", new Color(0.94f, 0.90f, 0.86f, 1f), 0.14f);
            var knightsMat = GetOrCreateGalleryMat("Assets/Prefabs/CityBuildings/_Gallery_Knights.mat",
                "Assets/ThirdParty/Synty/Packs/PolygonKnights/Textures/Texture_Alt_02.png", new Color(0.96f, 0.95f, 0.92f, 1f), 0.14f);
            var advMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Prefabs/CityBuildings/CityPA_Road_URP.mat");
            var westMat = GetOrCreateGalleryMat("Assets/Prefabs/CityBuildings/_Gallery_West.mat",
                "Assets/ThirdParty/Synty/Packs/PolygonWesternFrontier/Textures/PolygonWesternFrontier_Texture_01_A.png", new Color(0.96f, 0.95f, 0.92f, 1f), 0.14f);
            AssetDatabase.SaveAssets();

            // Setup isolated preview scene
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.64f, 0.78f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.44f, 0.46f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.25f, 0.26f, 1f);

            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.25f;
            sun.color = new Color(1.0f, 0.96f, 0.89f, 1f);
            sunGo.transform.rotation = Quaternion.Euler(42f, -35f, 0f);

            var fillGo = new GameObject("Fill");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.72f, 0.84f, 1.0f, 1f);
            fillGo.transform.rotation = Quaternion.Euler(28f, 145f, 0f);

            var camGo = new GameObject("GalleryCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.16f, 0.20f, 1f);
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;

            // Pedestal floor disc for visual grounding
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            floor.name = "StageFloor";
            var floorMat = MakeSolidMat(new Color(0.24f, 0.27f, 0.30f, 1f), 0.1f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

            // Sheet 1: PFK Preset & Standalone Buildings (30)
            var sheet1 = new List<Item>();
            string[] pfkPresets =
            {
                "SM_Bld_Preset_Blacksmith_01_Optimized.fbx", "SM_Bld_Preset_Church_01_A_Optimized.fbx", "SM_Bld_Preset_Church_01_B_Optimized.fbx",
                "SM_Bld_Preset_House_02_A_Optimized.fbx", "SM_Bld_Preset_House_03_Optimized.fbx", "SM_Bld_Preset_House_04_Optimized.fbx",
                "SM_Bld_Preset_House_05_Optimized.fbx", "SM_Bld_Preset_House_06_Optimized.fbx", "SM_Bld_Preset_House_07_Optimized.fbx",
                "SM_Bld_Preset_House_08_Optimized.fbx", "SM_Bld_Preset_House_09_A_Optimized.fbx", "SM_Bld_Preset_House_09_B_Optimized.fbx",
                "SM_Bld_Preset_House_09_C_Optimized.fbx", "SM_Bld_Preset_House_10_Optimized.fbx", "SM_Bld_Preset_House_Archway_01_Optimized.fbx",
                "SM_Bld_Preset_House_Archway_02_Optimized.fbx", "SM_Bld_Preset_House_Windmill_01_Optimized.fbx", "SM_Bld_Preset_Hut_01_Optimized.fbx",
                "SM_Bld_Preset_Hut_02_Optimized.fbx", "SM_Bld_Preset_Shelter_01_Optimized.fbx", "SM_Bld_Preset_Shelter_02_Optimized.fbx",
                "SM_Bld_Preset_Stables_01_Optimized.fbx", "SM_Bld_Preset_Tavern_01_Optimized.fbx", "SM_Bld_Tent_Large_01.fbx",
                "SM_Bld_Tent_Open_01.fbx", "SM_Bld_Tent_Single_01.fbx", "SM_Bld_Tent_Square_01.fbx",
                "SM_Bld_Wooden_Tower_02.fbx", "SM_Bld_Bridge_01.fbx", "SM_Bld_Bridge_Roof_01.fbx"
            };
            foreach (var n in pfkPresets)
                sheet1.Add(new Item { Label = ShortName(n), AssetPath = $"{PfkDir}/{n}", Mat = pfkAtlas });
            RenderSheet(cam, floor, sheet1, $"{OutDir}/gallery_01_pfk_presets.png");

            // Sheet 2: PFK Castle Modular + Assembled City Prefabs (30)
            var sheet2 = new List<Item>
            {
                new() { Label = "CUR_GATEHOUSE", AssetPath = $"{CityPrefabDir}/Gatehouse_TwinTower.prefab", KeepMaterials = true },
                new() { Label = "CUR_WALL_LV1", AssetPath = $"{CityPrefabDir}/CB_wall_stone_Lv1.prefab", KeepMaterials = true },
                new() { Label = "CUR_WALL_CORNER", AssetPath = $"{CityPrefabDir}/Wall_Corner_Stone.prefab", KeepMaterials = true },
                new() { Label = "CUR_WALL_TEE", AssetPath = $"{CityPrefabDir}/Wall_TeeCap_Tower.prefab", KeepMaterials = true },
                new() { Label = "CUR_SOLO_GATE", AssetPath = $"{CityPrefabDir}/CB_gate_main_Lv1.prefab", KeepMaterials = true },
                new() { Label = "CUR_HQ_KEEP", AssetPath = $"{CityPrefabDir}/CB_hq_keep_Lv1.prefab", KeepMaterials = true },
            };
            string[] pfkCastle =
            {
                "SM_Bld_Castle_Wall_Block_01.fbx", "SM_Bld_Castle_Wall_Block_04.fbx", "SM_Bld_Castle_Wall_Archway_01.fbx",
                "SM_Bld_Castle_Wall_Archway_02.fbx", "SM_Bld_Castle_Wall_Gate_01.fbx", "SM_Bld_Castle_Wall_Gate_L_01.fbx",
                "SM_Bld_Castle_Wall_Door_Big_01.fbx", "SM_Bld_Castle_Wall_Arrowslit_01.fbx", "SM_Bld_Castle_Wall_Tower_S_01.fbx",
                "SM_Bld_Castle_Wall_Tower_M_01.fbx", "SM_Bld_Castle_Wall_Tower_L_01.fbx", "SM_Bld_Castle_Wall_Corner_S_01.fbx",
                "SM_Bld_Castle_Wall_Corner_L_01.fbx", "SM_Bld_Castle_Battlements_02.fbx", "SM_Bld_Castle_Battlements_03.fbx",
                "SM_Bld_Castle_Battlements_05.fbx", "SM_Bld_Castle_Hoarding_Wood_Roof_01.fbx", "SM_Bld_Castle_Drawbridge_01.fbx",
                "SM_Bld_Castle_Roof_Cap_Round_01.fbx", "SM_Bld_Castle_Roof_Cap_Round_05.fbx", "SM_Bld_Castle_Roof_Cap_Square_01.fbx",
                "SM_Bld_Castle_Roof_Cap_Square_05.fbx", "SM_Bld_Castle_DestroyedWall_Top_01.fbx", "SM_Bld_Castle_Archway_Small_01.fbx"
            };
            foreach (var n in pfkCastle)
                sheet2.Add(new Item { Label = ShortName(n), AssetPath = $"{PfkDir}/{n}", Mat = n.Contains("Roof_Cap") ? pfkRoof : pfkWall });
            RenderSheet(cam, floor, sheet2, $"{OutDir}/gallery_02_pfk_castle.png");

            // Sheet 3: PolygonKnights Buildings (30)
            var sheet3 = new List<Item>();
            string[] knights =
            {
                "SM_Bld_Castle_Tower_01.fbx", "SM_Bld_Castle_Tower_02.fbx", "SM_Bld_Castle_Tower_03.fbx",
                "SM_Bld_Castle_Tower_04.fbx", "SM_Bld_Castle_Tower_Round_01.fbx", "SM_Bld_Castle_Tower_Round_02.fbx",
                "SM_Bld_Castle_Tower_Round_Top_01.fbx", "SM_Bld_Castle_Tower_Top_01.fbx", "SM_Bld_Castle_Tower_Wall_Top_01.fbx",
                "SM_Bld_Castle_Tower_Mini_01.fbx", "SM_Bld_Castle_Tower_Mini_02.fbx", "SM_Bld_Castle_Roof_Spire_01.fbx",
                "SM_Bld_Castle_Wall_01.fbx", "SM_Bld_Castle_Wall_Gate_01.fbx", "SM_Bld_Castle_Iron_Gate_01.fbx",
                "SM_Bld_Castle_Wood_Battlement_01.fbx", "SM_Bld_Castle_Wood_Battlement_02.fbx", "SM_Bld_Castle_Door_01.fbx",
                "SM_Bld_Church_Tower_01.fbx", "SM_Bld_Church_Tower_02.fbx", "SM_Bld_Church_Room_01.fbx",
                "SM_Bld_House_Tower_01.fbx", "SM_Bld_House_RoomTall_01.fbx", "SM_Bld_House_RoomRound_01.fbx",
                "SM_Bld_House_Room_01.fbx", "SM_Bld_Rockwall_Archway_01.fbx", "SM_Bld_Tent_01.fbx",
                "SM_Bld_Tent_02.fbx", "SM_Bld_Tent_03.fbx", "SM_Bld_Well_01.fbx"
            };
            foreach (var n in knights)
                sheet3.Add(new Item { Label = ShortName(n), AssetPath = $"{KnightsDir}/{n}", Mat = knightsMat });
            RenderSheet(cam, floor, sheet3, $"{OutDir}/gallery_03_knights.png");

            // Sheet 4: PolygonAdventure + PolygonWesternFrontier (30)
            var sheet4 = new List<Item>();
            string[] adv =
            {
                "SM_Bld_Village_01.fbx", "SM_Bld_Village_02.fbx", "SM_Bld_Village_03.fbx",
                "SM_Bld_Village_04.fbx", "SM_Bld_Village_05.fbx", "SM_Bld_Village_06.fbx",
                "SM_Bld_Village_07.fbx", "SM_Bld_Hut_01.fbx", "SM_Bld_Stall_01.fbx",
                "SM_Bld_Stall_02.fbx", "SM_Bld_Stall_03.fbx", "SM_Bld_Stall_04.fbx",
                "SM_Bld_Well_01.fbx", "SM_Bld_Wall_01.fbx", "SM_Bld_Fence_01.fbx"
            };
            foreach (var n in adv)
                sheet4.Add(new Item { Label = "ADV_" + ShortName(n), AssetPath = $"{AdvDir}/{n}", Mat = advMat });
            string[] west =
            {
                "SM_Bld_Fort_Entrance_01.fbx", "SM_Bld_Fort_Entrance_02.fbx", "SM_Bld_Fort_Tower_01.fbx",
                "SM_Bld_Fort_TowerCorner_01.fbx", "SM_Bld_Fort_Wall_01.fbx", "SM_Bld_Fort_Walkway_01.fbx",
                "SM_Bld_Barn_01.fbx", "SM_Bld_Cabin_01.fbx", "SM_Bld_Quarry_01.fbx",
                "SM_Bld_Quarry_02.fbx", "SM_Bld_Quarry_03.fbx", "SM_Bld_Mexican_01.fbx",
                "SM_Bld_Mexican_02.fbx", "SM_Bld_Mexican_03.fbx", "SM_Bld_Mexican_Entrance_01.fbx"
            };
            foreach (var n in west)
                sheet4.Add(new Item { Label = "WST_" + ShortName(n), AssetPath = $"{WestDir}/{n}", Mat = westMat });
            RenderSheet(cam, floor, sheet4, $"{OutDir}/gallery_04_adventure_western.png");

            AssetDatabase.DeleteAsset("Assets/Prefabs/CityBuildings/_Gallery_PFKRoof.mat");
            AssetDatabase.DeleteAsset("Assets/Prefabs/CityBuildings/_Gallery_Knights.mat");
            AssetDatabase.DeleteAsset("Assets/Prefabs/CityBuildings/_Gallery_West.mat");
            UnityEngine.Object.DestroyImmediate(floorMat);
            Debug.Log($"[BuildingGalleryBaker] DONE: Rendered 4 contact sheets to {Path.GetFullPath(OutDir)}");
        }

        private static string ShortName(string file)
        {
            string s = file.Replace("SM_Bld_", "").Replace("Preset_", "").Replace("_Optimized", "").Replace(".fbx", "").Replace(".prefab", "");
            return s.Length > 20 ? s.Substring(0, 20) : s;
        }

        private static Material GetOrCreateGalleryMat(string matPath, string texPath, Color tint, float smoothness)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, matPath); }
            m.enableInstancing = false;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Material MakeMat(string texPath, Color tint, float smoothness, string normalPath = null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            var m = new Material(sh) { enableInstancing = false };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (!string.IsNullOrEmpty(normalPath))
            {
                var nTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
                if (nTex != null && m.HasProperty("_BumpMap")) { m.SetTexture("_BumpMap", nTex); m.SetFloat("_BumpScale", 0.7f); m.EnableKeyword("_NORMALMAP"); }
            }
            return m;
        }

        private static Material MakeSolidMat(Color c, float smoothness)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            var m = new Material(sh) { enableInstancing = false };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        private static void RenderSheet(Camera cam, GameObject floor, List<Item> items, string outPath)
        {
            int fullW = Cols * CellW;
            int fullH = Rows * CellH;
            var atlas = new Texture2D(fullW, fullH, TextureFormat.RGB24, false);
            var rt = new RenderTexture(CellW, CellH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var cellTex = new Texture2D(CellW, CellH, TextureFormat.RGB24, false);

            var bgCols = new Color[fullW * fullH];
            for (int i = 0; i < bgCols.Length; i++) bgCols[i] = new Color(0.11f, 0.13f, 0.16f);
            atlas.SetPixels(bgCols);

            var prevActive = RenderTexture.active;
            int ok = 0;
            for (int i = 0; i < Mathf.Min(items.Count, Cols * Rows); i++)
            {
                var it = items[i];
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(it.AssetPath);
                if (src == null)
                {
                    Debug.LogWarning($"[BuildingGalleryBaker] Missing: {it.AssetPath}");
                    continue;
                }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
                go.transform.position = Vector3.zero;
                go.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
                if (!it.KeepMaterials && it.Mat != null)
                {
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                        for (int mi = 0; mi < mats.Length; mi++) mats[mi] = it.Mat;
                        r.sharedMaterials = mats;
                    }
                }

                Bounds b = GetBounds(go);
                if (b.size.sqrMagnitude < 0.0001f) { UnityEngine.Object.DestroyImmediate(go); continue; }
                Vector3 center = b.center;
                float radius = Mathf.Max(0.8f, b.extents.magnitude);
                floor.transform.position = new Vector3(center.x, b.min.y - 0.06f, center.z);
                float fScale = Mathf.Max(b.size.x, b.size.z) * 1.15f;
                floor.transform.localScale = new Vector3(fScale, 0.06f, fScale);

                float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.06f;
                Vector3 dir = new Vector3(0.55f, 0.42f, -0.78f).normalized;
                cam.transform.position = center + dir * dist;
                cam.transform.LookAt(center + Vector3.up * (b.size.y * 0.04f));

                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                cellTex.ReadPixels(new Rect(0, 0, CellW, CellH), 0, 0);
                cellTex.Apply();
                cam.targetTexture = null;

                // Dark bottom banner + crisp bitmap label
                DrawLabelBar(cellTex, it.Label.ToUpperInvariant());

                int col = i % Cols;
                int row = (Rows - 1) - (i / Cols);
                atlas.SetPixels(col * CellW, row * CellH, CellW, CellH, cellTex.GetPixels());
                UnityEngine.Object.DestroyImmediate(go);
                ok++;
            }

            RenderTexture.active = prevActive;
            atlas.Apply();
            File.WriteAllBytes(outPath, atlas.EncodeToPNG());
            Debug.Log($"[BuildingGalleryBaker] Saved {outPath} ({ok}/{items.Count} models)");

            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(cellTex);
            UnityEngine.Object.DestroyImmediate(atlas);
        }

        private static Bounds GetBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in rs)
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private static void DrawLabelBar(Texture2D tex, string text)
        {
            const int barH = 26;
            for (int y = 0; y < barH; y++)
                for (int x = 0; x < CellW; x++)
                    tex.SetPixel(x, y, Color.Lerp(tex.GetPixel(x, y), new Color(0.05f, 0.06f, 0.08f), 0.84f));

            // 1px frame border
            var brd = new Color(0.28f, 0.32f, 0.38f);
            for (int x = 0; x < CellW; x++) { tex.SetPixel(x, 0, brd); tex.SetPixel(x, CellH - 1, brd); }
            for (int y = 0; y < CellH; y++) { tex.SetPixel(0, y, brd); tex.SetPixel(CellW - 1, y, brd); }

            // Draw scaled 5x7 crisp bitmap font (2x scale = 10x14 px)
            int scale = 2;
            int step = 6 * scale;
            int totalW = text.Length * step;
            int startX = Mathf.Max(6, (CellW - totalW) / 2);
            int startY = 6;
            var fg = new Color(0.98f, 0.94f, 0.82f);

            for (int ci = 0; ci < text.Length; ci++)
            {
                int cx = startX + ci * step;
                if (cx + 5 * scale >= CellW - 2) break;
                string[] rows = Glyph(text[ci]);
                for (int gy = 0; gy < 7; gy++)
                {
                    for (int gx = 0; gx < 5; gx++)
                    {
                        if (rows[gy][gx] != '#') continue;
                        for (int sy = 0; sy < scale; sy++)
                            for (int sx = 0; sx < scale; sx++)
                                tex.SetPixel(cx + gx * scale + sx, startY + (6 - gy) * scale + sy, fg);
                    }
                }
            }
            tex.Apply();
        }

        private static string[] Glyph(char c) => c switch
        {
            'A' => new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            'B' => new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
            'C' => new[] { ".####", "#....", "#....", "#....", "#....", "#....", ".####" },
            'D' => new[] { "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####." },
            'E' => new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
            'F' => new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#...." },
            'G' => new[] { ".####", "#....", "#....", "#.###", "#...#", "#...#", ".####" },
            'H' => new[] { "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            'I' => new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####" },
            'J' => new[] { "..###", "...#.", "...#.", "...#.", "#..#.", "#..#.", ".##.." },
            'K' => new[] { "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#" },
            'L' => new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
            'M' => new[] { "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#" },
            'N' => new[] { "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#" },
            'O' => new[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            'P' => new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
            'Q' => new[] { ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#" },
            'R' => new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" },
            'S' => new[] { ".####", "#....", "#....", ".###.", "....#", "....#", "####." },
            'T' => new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." },
            'U' => new[] { "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            'V' => new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." },
            'W' => new[] { "#...#", "#...#", "#...#", "#...#", "#.#.#", "##.##", "#...#" },
            'X' => new[] { "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#" },
            'Y' => new[] { "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." },
            'Z' => new[] { "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####" },
            '0' => new[] { ".###.", "#..##", "#.#.#", "#.#.#", "##..#", "#...#", ".###." },
            '1' => new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
            '2' => new[] { ".###.", "#...#", "....#", "..##.", ".#...", "#....", "#####" },
            '3' => new[] { "####.", "....#", "....#", ".###.", "....#", "....#", "####." },
            '4' => new[] { "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#." },
            '5' => new[] { "#####", "#....", "####.", "....#", "....#", "#...#", ".###." },
            '6' => new[] { ".###.", "#....", "####.", "#...#", "#...#", "#...#", ".###." },
            '7' => new[] { "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..." },
            '8' => new[] { ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###." },
            '9' => new[] { ".###.", "#...#", "#...#", ".####", "....#", "....#", ".###." },
            '_' => new[] { ".....", ".....", ".....", ".....", ".....", ".....", "#####" },
            '-' => new[] { ".....", ".....", ".....", "#####", ".....", ".....", "....." },
            _ => new[] { ".....", ".....", ".....", ".....", ".....", ".....", "....." }
        };
    }
}
