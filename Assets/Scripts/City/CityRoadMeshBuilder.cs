using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.City
{
    /// <summary>
    /// Builds seamless, world-UV-mapped city road networks in just 3 draw calls total:
    /// 1. DirtRoadMesh  (y = 0.016m) — warm cracked-pebble packed earth (zero tile gaps)
    /// 2. StoneRoadMesh (y = 0.034m) — wide warm flagstone avenues, gate boulevards & HQ plaza
    /// 3. RoadCurbMesh  (y = 0.00..0.105m) — raised cut-stone curbs framing every exposed stone road edge
    /// Shared identically by CityBuilder and MobileBattleSlice modular city sieges.
    /// </summary>
    public static class CityRoadMeshBuilder
    {
        private const float Cell = CityBuildingCatalog.CellSize; // 2.0m
        private const float DirtY = 0.016f;
        private const float StoneY = 0.032f;
        private const float CurbTopY = 0.062f;       // Low-profile medieval sandstone curb (no harsh highway gutter)
        private const float CurbWidth = 0.16f;
        private const float StoneOpenExpand = 0.22f; // Widen 1-cell main roads visually to 2.44m
        private const float DirtOpenInset = 0.14f;   // Natural slightly narrower dirt lanes (1.72m)
        private const float StoneUvScale = 1f / 4.2f;
        private const float DirtUvScale = 1f / 3.8f;
        private const float CurbUvScale = 1f / 2.4f;

        private sealed class MeshAccum
        {
            public readonly List<Vector3> Verts = new(1024);
            public readonly List<Vector3> Norms = new(1024);
            public readonly List<Vector2> Uvs = new(1024);
            public readonly List<int> Tris = new(1536);

            public void AddQuadUp(float x0, float x1, float z0, float z1, float y, float uvScale)
            {
                int i = Verts.Count;
                Verts.Add(new Vector3(x0, y, z0));
                Verts.Add(new Vector3(x0, y, z1));
                Verts.Add(new Vector3(x1, y, z1));
                Verts.Add(new Vector3(x1, y, z0));
                Norms.Add(Vector3.up); Norms.Add(Vector3.up); Norms.Add(Vector3.up); Norms.Add(Vector3.up);
                Uvs.Add(new Vector2(x0 * uvScale, z0 * uvScale));
                Uvs.Add(new Vector2(x0 * uvScale, z1 * uvScale));
                Uvs.Add(new Vector2(x1 * uvScale, z1 * uvScale));
                Uvs.Add(new Vector2(x1 * uvScale, z0 * uvScale));
                Tris.Add(i); Tris.Add(i + 1); Tris.Add(i + 2);
                Tris.Add(i); Tris.Add(i + 2); Tris.Add(i + 3);
            }

            public void AddCurbBox(float x0, float x1, float z0, float z1, float y0, float y1, float uvScale)
            {
                // Top face
                AddQuadUp(x0, x1, z0, z1, y1, uvScale);
                // Side faces (N/S/E/W) catching crisp low-angle sunlight!
                AddSideQuad(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back, uvScale);
                AddSideQuad(new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward, uvScale);
                AddSideQuad(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right, uvScale);
                AddSideQuad(new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left, uvScale);
            }

            private void AddSideQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, float uvScale)
            {
                int i = Verts.Count;
                Verts.Add(a); Verts.Add(b); Verts.Add(c); Verts.Add(d);
                Norms.Add(n); Norms.Add(n); Norms.Add(n); Norms.Add(n);
                bool xSpan = Mathf.Abs(n.z) > 0.5f;
                float u0 = (xSpan ? a.x : a.z) * uvScale;
                float u1 = (xSpan ? c.x : c.z) * uvScale;
                Uvs.Add(new Vector2(u0, a.y * uvScale));
                Uvs.Add(new Vector2(u0, b.y * uvScale));
                Uvs.Add(new Vector2(u1, c.y * uvScale));
                Uvs.Add(new Vector2(u1, d.y * uvScale));
                Tris.Add(i); Tris.Add(i + 1); Tris.Add(i + 2);
                Tris.Add(i); Tris.Add(i + 2); Tris.Add(i + 3);
            }

            public Mesh ToMesh(string name)
            {
                if (Verts.Count == 0) return null;
                var m = new Mesh { name = name, indexFormat = Verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(Verts);
                m.SetNormals(Norms);
                m.SetUVs(0, Uvs);
                m.SetTriangles(Tris, 0);
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }

        public static void Build(
            Transform parent,
            CityLayoutState layout,
            CityAutoRoadPlanner planner,
            Func<string, CityBuildingDef> resolveDef,
            CityBuildingCatalog catalog,
            List<GameObject> outObjects,
            List<Mesh> outMeshes,
            CityGroundWear groundWear = null)
        {
            if (parent == null || layout == null || planner == null) return;

            int half = CityLayoutState.TierHalfCells(layout.Summary.cityTier);
            int dim = half * 2;
            var tierMap = new RoadCellTier[dim * dim];
            var blocked = new bool[dim * dim];

            int Idx(int gx, int gz) => (gz + half) * dim + (gx + half);
            bool InB(int gx, int gz) => gx >= -half && gx < half && gz >= -half && gz < half;

            // Mark solid non-gate building footprints so plaza/boulevard expansion never pokes through walls or houses
            foreach (var rec in layout.EnumerateAll())
            {
                var def = resolveDef(rec.buildingDefId);
                if (def == null || def.isGate || def.category == BuildingCategory.Decoration) continue;
                Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
                for (int dz = 0; dz < fp.y; dz++)
                    for (int dx = 0; dx < fp.x; dx++)
                        if (InB(rec.gridX + dx, rec.gridZ + dz))
                            blocked[Idx(rec.gridX + dx, rec.gridZ + dz)] = true;
            }

            // Copy base planner tiers
            for (int z = -half; z < half; z++)
                for (int x = -half; x < half; x++)
                    tierMap[Idx(x, z)] = planner.GetRoadTier(x, z);

            // Determine outermost intact wall ring so grand stone avenues terminate cleanly at the
            // outer gatehouses (plus a short south-gate entry apron) instead of dead-ending on empty grass!
            int wallRingHalf = 20;
            foreach (var rec in layout.EnumerateAll())
            {
                var def = resolveDef(rec.buildingDefId);
                if (def == null || !def.isWall || rec.state == BuildingState.Ruined) continue;
                int rx = rec.gridX < 0 ? -rec.gridX : rec.gridX + 1;
                int rz = rec.gridZ < 0 ? -rec.gridZ : rec.gridZ + 1;
                wallRingHalf = Math.Max(wallRingHalf, Math.Max(rx, rz));
            }
            int aveMin = Math.Max(-half + 1, -wallRingHalf);
            int aveMax = Math.Min(half - 2, wallRingHalf - 1);
            int southApronMin = Math.Max(-half + 1, -wallRingHalf - 6);

            // Upgrade Imperial Gate Boulevards (2-cell = 4.0m wide avenues connecting N/S/W/E gates)
            // plus grand central HQ courtyard plaza around (0, 0)
            for (int z = -half; z < half; z++)
            {
                for (int x = -half; x < half; x++)
                {
                    int i = Idx(x, z);
                    if (blocked[i]) continue;
                    bool isHqPlaza = x >= -7 && x <= 6 && z >= -7 && z <= 6;
                    bool isNsBoulevard = (x == -1 || x == 0) && z >= southApronMin && z <= aveMax;
                    bool isEwBoulevard = (z == -1 || z == 0) && x >= aveMin && x <= aveMax;
                    if (isHqPlaza || isNsBoulevard || isEwBoulevard)
                        tierMap[i] = RoadCellTier.StoneMainRoad;
                }
            }

            // Also ensure every gatehouse archway opening itself renders seamless flagstone through the iron bars
            foreach (var rec in layout.EnumerateAll())
            {
                var def = resolveDef(rec.buildingDefId);
                if (def != null && def.isGate && InB(rec.gridX, rec.gridZ))
                    tierMap[Idx(rec.gridX, rec.gridZ)] = RoadCellTier.StoneMainRoad;
            }

            if (groundWear) groundWear.Refresh(dim, tierMap, blocked);
            RoadCellTier GetT(int gx, int gz) => InB(gx, gz) ? tierMap[Idx(gx, gz)] : RoadCellTier.None;

            var stoneAcc = new MeshAccum();
            var dirtAcc = new MeshAccum();
            var curbAcc = new MeshAccum();

            for (int z = -half; z < half; z++)
            {
                for (int x = -half; x < half; x++)
                {
                    RoadCellTier t = tierMap[Idx(x, z)];
                    if (t == RoadCellTier.None) continue;

                    float baseX0 = x * Cell;
                    float baseX1 = (x + 1) * Cell;
                    float baseZ0 = z * Cell;
                    float baseZ1 = (z + 1) * Cell;

                    bool nAny = GetT(x, z + 1) != RoadCellTier.None;
                    bool sAny = GetT(x, z - 1) != RoadCellTier.None;
                    bool eAny = GetT(x + 1, z) != RoadCellTier.None;
                    bool wAny = GetT(x - 1, z) != RoadCellTier.None;

                    if (t == RoadCellTier.StoneMainRoad)
                    {
                        bool nStone = GetT(x, z + 1) == RoadCellTier.StoneMainRoad;
                        bool sStone = GetT(x, z - 1) == RoadCellTier.StoneMainRoad;
                        bool eStone = GetT(x + 1, z) == RoadCellTier.StoneMainRoad;
                        bool wStone = GetT(x - 1, z) == RoadCellTier.StoneMainRoad;

                        float x0 = wStone ? baseX0 - 0.01f : (wAny ? baseX0 : baseX0 - StoneOpenExpand);
                        float x1 = eStone ? baseX1 + 0.01f : (eAny ? baseX1 : baseX1 + StoneOpenExpand);
                        float z0 = sStone ? baseZ0 - 0.01f : (sAny ? baseZ0 : baseZ0 - StoneOpenExpand);
                        float z1 = nStone ? baseZ1 + 0.01f : (nAny ? baseZ1 : baseZ1 + StoneOpenExpand);

                        // Never expand stone apron sideways into a solid building/wall cell
                        if (!wStone && InB(x - 1, z) && blocked[Idx(x - 1, z)]) x0 = baseX0;
                        if (!eStone && InB(x + 1, z) && blocked[Idx(x + 1, z)]) x1 = baseX1;
                        if (!sStone && InB(x, z - 1) && blocked[Idx(x, z - 1)]) z0 = baseZ0;
                        if (!nStone && InB(x, z + 1) && blocked[Idx(x, z + 1)]) z1 = baseZ1;

                        stoneAcc.AddQuadUp(x0, x1, z0, z1, StoneY, StoneUvScale);

                        // Raised cut-stone curbs along exposed grass edges (skip where bordering dirt paths or walls)
                        if (!nAny && (!InB(x, z + 1) || !blocked[Idx(x, z + 1)]))
                            curbAcc.AddCurbBox(x0, x1, z1 - CurbWidth, z1 + 0.04f, -0.02f, CurbTopY, CurbUvScale);
                        if (!sAny && (!InB(x, z - 1) || !blocked[Idx(x, z - 1)]))
                            curbAcc.AddCurbBox(x0, x1, z0 - 0.04f, z0 + CurbWidth, -0.02f, CurbTopY, CurbUvScale);
                        if (!eAny && (!InB(x + 1, z) || !blocked[Idx(x + 1, z)]))
                            curbAcc.AddCurbBox(x1 - CurbWidth, x1 + 0.04f, z0, z1, -0.02f, CurbTopY, CurbUvScale);
                        if (!wAny && (!InB(x - 1, z) || !blocked[Idx(x - 1, z)]))
                            curbAcc.AddCurbBox(x0 - 0.04f, x0 + CurbWidth, z0, z1, -0.02f, CurbTopY, CurbUvScale);
                    }
                    else
                    {
                        // Seamless dirt spur path (full overlap on connected sides, gently narrower on grass edges!)
                        float x0 = wAny ? baseX0 - 0.04f : baseX0 + DirtOpenInset;
                        float x1 = eAny ? baseX1 + 0.04f : baseX1 - DirtOpenInset;
                        float z0 = sAny ? baseZ0 - 0.04f : baseZ0 + DirtOpenInset;
                        float z1 = nAny ? baseZ1 + 0.04f : baseZ1 - DirtOpenInset;
                        dirtAcc.AddQuadUp(x0, x1, z0, z1, DirtY, DirtUvScale);
                    }
                }
            }

            Material stoneMat = catalog != null ? catalog.roadStoneMaterial : null;
            Material dirtMat = catalog != null ? catalog.roadDirtMaterial : null;
            Material curbMat = catalog != null ? catalog.roadCurbMaterial : null;

            EmitLayer(parent, "CityRoad_Dirt", dirtAcc.ToMesh("CityRoad_DirtMesh"), dirtMat, new Color(0.76f, 0.64f, 0.48f, 1f), outObjects, outMeshes);
            EmitLayer(parent, "CityRoad_Stone", stoneAcc.ToMesh("CityRoad_StoneMesh"), stoneMat, new Color(0.78f, 0.74f, 0.66f, 1f), outObjects, outMeshes);
            EmitLayer(parent, "CityRoad_Curbs", curbAcc.ToMesh("CityRoad_CurbMesh"), curbMat, new Color(0.64f, 0.62f, 0.58f, 1f), outObjects, outMeshes);
        }

        private static void EmitLayer(
            Transform parent, string name, Mesh mesh, Material mat, Color fallbackColor,
            List<GameObject> outObjects, List<Mesh> outMeshes)
        {
            if (mesh == null) return;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null)
            {
                mr.sharedMaterial = mat;
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                var fm = new Material(sh) { enableInstancing = false };
                if (fm.HasProperty("_BaseColor")) fm.SetColor("_BaseColor", fallbackColor);
                if (fm.HasProperty("_Smoothness")) fm.SetFloat("_Smoothness", 0.10f);
                mr.sharedMaterial = fm;
            }
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            outObjects?.Add(go);
            outMeshes?.Add(mesh);
        }
    }
}
