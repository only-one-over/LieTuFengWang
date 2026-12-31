using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Surveys exact raw sharedMesh.bounds of every Synty FBX referenced by CityBuildingAssetSetup.cs.
    /// Exposes size (X/Y/Z), pivot center offset (X/Y/Z), min/max Y, and horizontal longAxis ("X" / "Z" / "Square").
    /// Outputs Artifacts/CityFbxBoundsSurvey.json and logs a readable table.
    /// </summary>
    public static class CityFbxBoundsSurvey
    {
        public const string OutputJsonPath = "Artifacts/CityFbxBoundsSurvey.json";

        [Serializable]
        public sealed class FbxEntry
        {
            public string path;
            public string fileName;
            public int meshCount;
            public float sizeX, sizeY, sizeZ;
            public float centerX, centerY, centerZ;
            public float minY, maxY;
            public string longAxis;
            public bool pivotOffCenterXZ;
            public bool pivotOffGroundY;
        }

        [Serializable]
        private sealed class SurveyReport
        {
            public string generatedAt;
            public int totalFound;
            public int totalMissing;
            public List<FbxEntry> entries = new();
        }

        [MenuItem("RiverMarch/City/Survey FBX Bounds")]
        public static void RunSurvey()
        {
            var paths = CollectReferencedFbxPaths();
            var report = new SurveyReport
            {
                generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            };

            foreach (string path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    Debug.LogWarning($"[FbxSurvey] MISSING: {path}");
                    report.totalMissing++;
                    continue;
                }

                // Instantiate temporarily at world origin with zero rotation & unit scale
                // to aggregate sharedMesh.bounds across all child MeshFilters in true root space.
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.transform.localScale = Vector3.one;

                Bounds agg = default;
                bool hasAny = false;
                int meshCount = 0;

                foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    meshCount++;
                    Bounds mb = mf.sharedMesh.bounds;
                    // Transform all 8 corners of sharedMesh.bounds into root space
                    Vector3 c = mb.center;
                    Vector3 e = mb.extents;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                            for (int sz = -1; sz <= 1; sz += 2)
                            {
                                Vector3 wp = mf.transform.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                                if (!hasAny) { agg = new Bounds(wp, Vector3.zero); hasAny = true; }
                                else agg.Encapsulate(wp);
                            }
                }
                UnityEngine.Object.DestroyImmediate(inst);

                if (!hasAny)
                {
                    Debug.LogWarning($"[FbxSurvey] NO MESH: {path}");
                    continue;
                }

                string longAxis = agg.size.x > agg.size.z * 1.12f ? "X"
                                : (agg.size.z > agg.size.x * 1.12f ? "Z" : "Square");
                bool offXZ = Mathf.Abs(agg.center.x) > 0.08f || Mathf.Abs(agg.center.z) > 0.08f;
                bool offY = Mathf.Abs(agg.min.y) > 0.05f;

                var entry = new FbxEntry
                {
                    path = path,
                    fileName = Path.GetFileName(path),
                    meshCount = meshCount,
                    sizeX = Round3(agg.size.x),
                    sizeY = Round3(agg.size.y),
                    sizeZ = Round3(agg.size.z),
                    centerX = Round3(agg.center.x),
                    centerY = Round3(agg.center.y),
                    centerZ = Round3(agg.center.z),
                    minY = Round3(agg.min.y),
                    maxY = Round3(agg.max.y),
                    longAxis = longAxis,
                    pivotOffCenterXZ = offXZ,
                    pivotOffGroundY = offY
                };
                report.entries.Add(entry);
                report.totalFound++;

                Debug.Log($"[FbxSurvey] {entry.fileName,-44} size=({entry.sizeX:F2}, {entry.sizeY:F2}, {entry.sizeZ:F2}) center=({entry.centerX:F2}, {entry.centerY:F2}, {entry.centerZ:F2}) minY={entry.minY:F2} long={entry.longAxis,-6} {(offXZ ? "PIVOT_XZ" : "")} {(offY ? "PIVOT_Y" : "")}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(OutputJsonPath));
            File.WriteAllText(OutputJsonPath, JsonUtility.ToJson(report, true));
            Debug.Log($"[FbxSurvey] DONE: found={report.totalFound}, missing={report.totalMissing}, wrote {OutputJsonPath}");
        }

        private static float Round3(float v) => Mathf.Round(v * 1000f) / 1000f;

        private static List<string> CollectReferencedFbxPaths()
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            const string setupFile = "Assets/Editor/CityBuildingAssetSetup.cs";
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "PfkModels", "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models" },
                { "PaModels", "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models" },
                { "WorldCc0Props", "Assets/Art/WorldMap_CC0/Props" },
                { "worldNatureDir", "Assets/Art/WorldMap_CC0/Nature" },
                { "ultraDir", "Assets/ThirdParty/CityGroundFX" },
            };

            string src = File.Exists(setupFile) ? File.ReadAllText(setupFile) : "";
            // Match interpolated paths like $"{PfkModels}/SM_xxx.fbx" or literal paths
            var rx = new Regex("\"(?:\\$\\{([^}]+)\\}/|)(Assets/[^\"]+\\.fbx|[A-Za-z0-9_]+\\.fbx)\"");
            foreach (Match m in rx.Matches(src))
            {
                string prefix = m.Groups[1].Value;
                string tail = m.Groups[2].Value;
                if (!string.IsNullOrEmpty(prefix) && map.TryGetValue(prefix, out string dir))
                    set.Add($"{dir}/{tail}");
                else if (tail.StartsWith("Assets/", StringComparison.Ordinal))
                    set.Add(tail);
            }

            // Explicit extra FBXs assembled dynamically via string variables in BuildCatalog
            string[] extras =
            {
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Battlements_02.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Battlements_03.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Battlements_05.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Roof_Cap_Round_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Roof_Cap_Square_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Wall_Block_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Wall_Tower_S_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Wall_Tower_M_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Wall_Archway_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Wall_Gate_L_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Castle_Hoarding_Wood_Roof_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Stairs_Straight_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Stairs_Straight_Wide_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Bld_Stairs_Wood_Straight_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Wep_Catapult_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models/SM_Wep_Trebuchet_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonKnights/Models/SM_Bld_Castle_Iron_Gate_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models/SM_Env_Road_Straight_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models/SM_Env_Road_Corner_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models/SM_Env_Road_T_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models/SM_Env_Road_Cross_01.fbx",
                "Assets/Art/WorldMap_CC0/Nature/SM_Tree_01.fbx",
                "Assets/Art/WorldMap_CC0/Nature/SM_Tree_02.fbx",
                "Assets/Art/WorldMap_CC0/Nature/SM_Plant_Bush_01.fbx",
                "Assets/Art/WorldMap_CC0/Nature/SM_Env_Rock_Alt_01.fbx",
                "Assets/Art/WorldMap_CC0/Nature/SM_Rock_Cluster_Large_01.fbx",
                "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models/SM_Bld_Well_01.fbx",
            };
            foreach (string e in extras) set.Add(e);

            // Also capture `{PfkModels}/SM_...fbx` using simpler brace regex
            var rx2 = new Regex("\\{\\s*([A-Za-z0-9_]+)\\s*\\}/([^\"'{}]+\\.fbx)");
            foreach (Match m in rx2.Matches(src))
            {
                if (map.TryGetValue(m.Groups[1].Value, out string dir))
                    set.Add($"{dir}/{m.Groups[2].Value}");
            }

            return new List<string>(set);
        }
    }
}
