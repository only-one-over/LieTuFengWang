using System;
using System.Collections.Generic;
using RiverMarch.Campaign;
using TriangleNet.Geometry;
using TriangleNet.Meshing;
using UnityEngine;
using UnityEngine.Rendering;
using TDNVertex = TriangleNet.Geometry.Vertex;

namespace RiverMarch.Editor.DelaunayTerrain
{
    /// <summary>
    /// Low-Poly Cartoon Miniature Diorama continent builder:
    /// - Seeded Poisson-disc + MIT Triangle.NET Delaunay triangulation (non-grid organic facets)
    /// - Distinct terraced cliffs & multi-biome zones (Central Kingdom, North Snow, West Desert/Redrock, East Forest/Maple, South Hills)
    /// - Flat-split hard-edged triangles for razor-sharp Low Poly Flat shading
    /// - Thick sculpted diorama base skirt (soil + bedrock layers) around the outer slab edge
    /// </summary>
    public static class DelaunayReliefBuilder
    {
        public static List<Vector2> GeneratePoissonPoints(
            float minX, float minY, float width, float height, float radius, int seed, int maxPoints = 18000)
        {
            var rng = new System.Random(seed);
            float cellSize = radius / Mathf.Sqrt(2f);
            int cols = Mathf.CeilToInt(width / cellSize);
            int rows = Mathf.CeilToInt(height / cellSize);
            var grid = new int[cols, rows];
            var points = new List<Vector2>(4096);
            var active = new List<Vector2>(1024);

            Vector2 start = new(width * 0.5f, height * 0.5f);
            active.Add(start);
            points.Add(start);
            grid[Mathf.Clamp((int)(start.x / cellSize), 0, cols - 1), Mathf.Clamp((int)(start.y / cellSize), 0, rows - 1)] = 1;

            float r2 = radius * radius;
            const int k = 24;

            while (active.Count > 0 && points.Count < maxPoints)
            {
                int idx = rng.Next(active.Count);
                Vector2 center = active[idx];
                bool accepted = false;

                for (int i = 0; i < k; i++)
                {
                    float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float dist = radius * (1f + (float)rng.NextDouble());
                    Vector2 cand = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;
                    if (cand.x < 0f || cand.x >= width || cand.y < 0f || cand.y >= height) continue;

                    int cx = (int)(cand.x / cellSize);
                    int cy = (int)(cand.y / cellSize);
                    int sx = Mathf.Max(0, cx - 2);
                    int ex = Mathf.Min(cols - 1, cx + 2);
                    int sy = Mathf.Max(0, cy - 2);
                    int ey = Mathf.Min(rows - 1, cy + 2);

                    bool ok = true;
                    for (int gx = sx; gx <= ex && ok; gx++)
                    {
                        for (int gy = sy; gy <= ey; gy++)
                        {
                            int pIdx = grid[gx, gy] - 1;
                            if (pIdx >= 0 && (cand - points[pIdx]).sqrMagnitude < r2)
                            {
                                ok = false;
                                break;
                            }
                        }
                    }

                    if (ok)
                    {
                        points.Add(cand);
                        active.Add(cand);
                        grid[cx, cy] = points.Count;
                        accepted = true;
                        break;
                    }
                }

                if (!accepted) active.RemoveAt(idx);
            }

            for (int i = 0; i < points.Count; i++)
                points[i] = new Vector2(points[i].x + minX, points[i].y + minY);
            return points;
        }

        public static Mesh BuildReliefMesh(CampaignState c)
        {
            const float padX = 50f;
            const float padY = 60f;
            float minX = -padX;
            float minY = -padY;
            float totalW = CampaignConstants.MapWidth + padX * 2f;
            float totalH = CampaignConstants.MapHeight + padY * 2f;

            // Slightly bolder facet size (r=28) for iconic, crisp Low-Poly Miniature Diorama silhouettes
            const float poissonRadius = 28f;
            var rawPts = GeneratePoissonPoints(minX, minY, totalW, totalH, poissonRadius, seed: 7345, maxPoints: 7200);

            var allPts = new List<Vector2>(rawPts.Count + 1200);
            var cityProtected = new List<Vector3>(c.cities.Count);
            foreach (var city in c.cities)
            {
                float r = city.kind switch
                {
                    SettlementKind.City => 46f,
                    SettlementKind.Castle => 36f,
                    SettlementKind.Relic => 30f,
                    _ => 28f
                };
                cityProtected.Add(new Vector3(city.x, city.y, r));
            }

            for (int i = 0; i < rawPts.Count; i++)
            {
                Vector2 p = rawPts[i];
                // Skip raw Poisson points inside river channels & settlement collars so injected river chains control crisp unbroken banks!
                float rSdf = CampaignReliefMath.WaterSdf(p.x, p.y);
                if (rSdf < 11f && rSdf > -18f) continue;

                bool insideCollar = false;
                for (int ci = 0; ci < cityProtected.Count; ci++)
                {
                    var cp = cityProtected[ci];
                    float dx = p.x - cp.x;
                    float dy = p.y - cp.y;
                    if (dx * dx + dy * dy < cp.z * cp.z * 0.80f)
                    {
                        insideCollar = true;
                        break;
                    }
                }
                if (!insideCollar) allPts.Add(p);
            }

            // Inject 5 parallel dense vertex chains along BOTH coast-to-coast rivers (zero dry-land dams across curves!)
            void InjectRiverChain(bool south, float halfWidthNorm, float stepMapX)
            {
                float normToMapX = CampaignConstants.MapWidth / 1280f;
                float normToMapY = CampaignConstants.MapHeight / 720f;
                float[] offsets = { -1.35f, -0.68f, 0f, 0.68f, 1.35f };
                for (float mx = minX + 12f; mx <= minX + totalW - 12f; mx += stepMapX)
                {
                    float nx = mx * (1280f / CampaignConstants.MapWidth);
                    float nyCenter = south
                        ? (420f + 36f * Mathf.Sin(nx * 0.009f) + 18f * Mathf.Cos(nx * 0.022f) + 46f * Mathf.Sin(nx * 0.0042f))
                        : (195f + 44f * Mathf.Sin(nx * 0.012f) + 22f * Mathf.Sin(nx * 0.023f));
                    for (int k = 0; k < offsets.Length; k++)
                    {
                        float my = (nyCenter + offsets[k] * halfWidthNorm) * normToMapY;
                        if (my < minY + 8f || my > minY + totalH - 8f) continue;
                        // Keep clear of settlement plinth centers (cities were moved to dry banks)
                        bool inCity = false;
                        for (int ci = 0; ci < cityProtected.Count; ci++)
                        {
                            var cp = cityProtected[ci];
                            float dx = mx - cp.x, dy = my - cp.y;
                            if (dx * dx + dy * dy < cp.z * cp.z * 0.55f) { inCity = true; break; }
                        }
                        if (!inCity) allPts.Add(new Vector2(mx, my));
                    }
                }
            }
            InjectRiverChain(true, 11f, 22f);
            InjectRiverChain(false, 8.5f, 22f);

            // Flat polygonal terraces for every settlement so miniature pawns sit cleanly
            for (int ci = 0; ci < cityProtected.Count; ci++)
            {
                var cp = cityProtected[ci];
                allPts.Add(new Vector2(cp.x, cp.y));
                const int ringCount = 8;
                for (int k = 0; k < ringCount; k++)
                {
                    float a = (k / (float)ringCount) * Mathf.PI * 2f;
                    allPts.Add(new Vector2(cp.x + Mathf.Cos(a) * cp.z, cp.y + Mathf.Sin(a) * cp.z));
                }
            }

            // Outer slab perimeter ring (watertight edge for the thick diorama soil/bedrock cutaway skirt!)
            const float edgeStep = 55f;
            int exCount = Mathf.Max(2, Mathf.CeilToInt(totalW / edgeStep));
            int eyCount = Mathf.Max(2, Mathf.CeilToInt(totalH / edgeStep));
            for (int i = 0; i <= exCount; i++)
            {
                float x = minX + (i / (float)exCount) * totalW;
                allPts.Add(new Vector2(x, minY));
                allPts.Add(new Vector2(x, minY + totalH));
            }
            for (int j = 1; j < eyCount; j++)
            {
                float y = minY + (j / (float)eyCount) * totalH;
                allPts.Add(new Vector2(minX, y));
                allPts.Add(new Vector2(minX + totalW, y));
            }

            var poly = new Polygon(allPts.Count);
            var rng = new System.Random(1987);
            for (int i = 0; i < allPts.Count; i++)
                poly.Add(new TDNVertex(allPts[i].x, allPts[i].y) { original = true });

            var meshData = poly.Triangulate(new ConstraintOptions { ConformingDelaunay = true }) as TriangleNet.Mesh;
            if (meshData == null)
                throw new InvalidOperationException("[DelaunayReliefBuilder] Triangle.NET returned null mesh.");

            // Terraced low-poly elevation sampling (sharp tabletop contour steps away from roads/towns)
            var vertPosCache = new Dictionary<int, Vector3>(meshData.Vertices.Count);
            foreach (var v in meshData.Vertices)
            {
                float mx = (float)v.x;
                float my = (float)v.y;
                float h = CampaignReliefMath.Height(c, mx, my);

                // Clamp perimeter to shallow ocean bed so the cutaway slab rim is clean
                float distEdge = Mathf.Min(
                    Mathf.Min(mx - minX, minX + totalW - mx),
                    Mathf.Min(my - minY, minY + totalH - my));
                if (distEdge < 2f)
                {
                    h = -2.0f;
                }
                else
                {
                    float roadDist = CampaignReliefMath.RoadDistance(c, mx, my);
                    float wSdf = CampaignReliefMath.WaterSdf(mx, my);
                    bool inCityCollar = false;
                    for (int ci = 0; ci < cityProtected.Count; ci++)
                    {
                        var cp = cityProtected[ci];
                        float cdx = mx - cp.x;
                        float cdy = my - cp.y;
                        float protectR = cp.z * 0.72f;
                        if (cdx * cdx + cdy * cdy <= protectR * protectR)
                        {
                            inCityCollar = true;
                            break;
                        }
                    }
                    if (wSdf < 1.2f)
                    {
                        // Carve unbroken coast-to-coast riverbeds cleanly below water plane (y=0.16)!
                        h = -2.8f;
                    }
                    else if (inCityCollar)
                    {
                        // Keep every dry-bank settlement terrace cleanly above water
                        h = Mathf.Max(h, 5.8f);
                    }
                    else if (h > 7.5f && roadDist > 28f)
                    {
                        // Strong stylized terraced cliffs (inspired by Procedural-Low-Poly-Terrain-Generation)
                        const float step = 5.2f;
                        float terraced = Mathf.Round(h / step) * step;
                        float blend = Mathf.Clamp01((h - 7.5f) / 10f);
                        blend = blend * blend * (3f - 2f * blend) * 0.78f;
                        h = Mathf.Lerp(h, terraced, blend);
                    }
                }

                vertPosCache[v.ID] = new Vector3(
                    CampaignReliefMath.ToWorldX(mx),
                    h * CampaignReliefMath.Unit,
                    CampaignReliefMath.ToWorldZ(my));
            }

            // Smoothly shared top-surface vertices, normals & biome colors (eliminates harsh raw-triangle seams!)
            int triCount = meshData.Triangles.Count;
            var verts = new List<Vector3>(meshData.Vertices.Count + 256);
            var norms = new List<Vector3>(meshData.Vertices.Count + 256);
            var colors = new List<Color>(meshData.Vertices.Count + 256);
            var tris = new List<int>(triCount * 3 + 256);

            var vIdToIdx = new Dictionary<int, int>(meshData.Vertices.Count);
            var normalAcc = new List<Vector3>(meshData.Vertices.Count);
            foreach (var v in meshData.Vertices)
            {
                vIdToIdx[v.ID] = verts.Count;
                verts.Add(vertPosCache[v.ID]);
                normalAcc.Add(Vector3.zero);
                colors.Add(Color.white);
            }

            foreach (var t in meshData.Triangles)
            {
                int i0 = vIdToIdx[t.vertices[0].ID];
                int i1 = vIdToIdx[t.vertices[1].ID];
                int i2 = vIdToIdx[t.vertices[2].ID];
                Vector3 p0 = verts[i0], p1 = verts[i1], p2 = verts[i2];
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                if (n.y < 0f)
                {
                    (i1, i2) = (i2, i1);
                    n = -n;
                }
                if (n.sqrMagnitude < 1e-8f) continue;
                tris.Add(i0); tris.Add(i1); tris.Add(i2);
                normalAcc[i0] += n;
                normalAcc[i1] += n;
                normalAcc[i2] += n;
            }

            for (int i = 0; i < normalAcc.Count; i++)
            {
                Vector3 n = normalAcc[i].sqrMagnitude > 1e-8f ? normalAcc[i].normalized : Vector3.up;
                norms.Add(n);
                Vector3 wp = verts[i];
                float cmx = CampaignReliefMath.ToMapX(wp.x);
                float cmy = CampaignReliefMath.ToMapY(wp.z);
                float ch = wp.y / CampaignReliefMath.Unit;
                colors[i] = EvaluateDioramaBiomeColor(c, cmx, cmy, ch, n.y, 0.5f);
            }

            // Hard-edged diorama cutaway slab skirt around the outer rim (clean tabletop edge!)
            void AddTri(Vector3 a, Vector3 b, Vector3 d, Vector3 n, Color col)
            {
                int baseIdx = verts.Count;
                verts.Add(a); norms.Add(n); colors.Add(col); tris.Add(baseIdx);
                verts.Add(b); norms.Add(n); colors.Add(col); tris.Add(baseIdx + 1);
                verts.Add(d); norms.Add(n); colors.Add(col); tris.Add(baseIdx + 2);
            }

            // Add thick sculpted miniature diorama slab skirt (2 geological layers: warm earth + slate bedrock)
            BuildDioramaSlabSkirt(minX, minY, totalW, totalH, AddTri);

            var mesh = new Mesh
            {
                name = "WorldMapRelief_Diorama",
                indexFormat = IndexFormat.UInt32
            };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            Debug.Log($"[DelaunayReliefBuilder] Generated Smooth Textured Diorama: points={allPts.Count}, triangles={tris.Count / 3}, verts={verts.Count}");
            return mesh;
        }

        private static void BuildDioramaSlabSkirt(
            float minX, float minY, float totalW, float totalH,
            Action<Vector3, Vector3, Vector3, Vector3, Color> addTri)
        {
            float wx0 = CampaignReliefMath.ToWorldX(minX);
            float wx1 = CampaignReliefMath.ToWorldX(minX + totalW);
            float wz0 = CampaignReliefMath.ToWorldZ(minY);           // North (+Z)
            float wz1 = CampaignReliefMath.ToWorldZ(minY + totalH);  // South (-Z)

            float yTop = 0.20f;
            float yMid = -3.8f;
            float yBot = -11.5f;

            Color soil = Hex(0x8D6744).linear;
            Color bedrock = Hex(0x4E5260).linear;

            void AddWall(Vector3 a, Vector3 b, Vector3 outward)
            {
                Vector3 aMid = new(a.x, yMid, a.z);
                Vector3 bMid = new(b.x, yMid, b.z);
                Vector3 aBot = new(a.x, yBot, a.z);
                Vector3 bBot = new(b.x, yBot, b.z);
                addTri(a, b, bMid, outward, soil);
                addTri(a, bMid, aMid, outward, soil);
                addTri(aMid, bMid, bBot, outward, bedrock);
                addTri(aMid, bBot, aBot, outward, bedrock);
            }

            // 4 sides of the tabletop diorama block
            AddWall(new Vector3(wx0, yTop, wz1), new Vector3(wx1, yTop, wz1), Vector3.back);    // South face
            AddWall(new Vector3(wx1, yTop, wz1), new Vector3(wx1, yTop, wz0), Vector3.right);   // East face
            AddWall(new Vector3(wx1, yTop, wz0), new Vector3(wx0, yTop, wz0), Vector3.forward); // North face
            AddWall(new Vector3(wx0, yTop, wz0), new Vector3(wx0, yTop, wz1), Vector3.left);    // West face
        }

        public static Color EvaluateDioramaBiomeColor(CampaignState c, float mx, float my, float h, float ny, float jitter)
        {
            float nx = mx / CampaignConstants.MapWidth;
            float nyMap = my / CampaignConstants.MapHeight;
            float slope = 1f - Mathf.Clamp01(ny);

            // Exact HLSL-style smoothstep(e0, e1, x) -> [0, 1] (Unity Mathf.SmoothStep(from, to, t) returns [from, to]!)
            float S(float e0, float e1, float x)
            {
                float t = Mathf.Clamp01((x - e0) / (e1 - e0));
                return t * t * (3f - 2f * t);
            }

            // Soft organically-warped biome transitions (zero harsh rectangular seams between factions!)
            float warp = (Mathf.PerlinNoise(nx * 5.8f + 2.3f, nyMap * 4.8f + 7.1f) - 0.5f) * 0.14f;
            float snowW   = 1f - S(0.18f, 0.34f, nyMap + warp);
            float desertW = (1f - S(0.28f, 0.44f, nx + warp * 0.8f)) * (1f - snowW * 0.85f);
            float eastW   = S(0.54f, 0.72f, nx + warp * 0.7f) * S(0.40f, 0.58f, nyMap - warp * 0.5f);
            float southW  = S(0.64f, 0.84f, nyMap + warp * 0.6f) * (1f - desertW * 0.7f);

            float grain = 0.5f + 0.5f * Mathf.Sin(0.015f * mx + 0.022f * my);
            Color plainCol  = Color.Lerp(Hex(0x4C8743), Hex(0x6E9A46), grain * 0.65f);
            Color southCol  = Hex(0x6D9C4B);
            float grove     = Mathf.Clamp01(CampaignReliefMath.Woodland(mx, my));
            Color eastCol   = Color.Lerp(Hex(0x588A48), Hex(0xA45836), grove * 0.46f);
            Color desertCol = h > 14f ? Hex(0xA4623F) : Hex(0xC4A066);
            Color snowCol   = h > 18f ? Hex(0xC6D4E2) : Hex(0x9DB2C6);

            Color baseCol = plainCol;
            baseCol = Color.Lerp(baseCol, southCol,  southW);
            baseCol = Color.Lerp(baseCol, eastCol,   eastW);
            baseCol = Color.Lerp(baseCol, desertCol, desertW);
            baseCol = Color.Lerp(baseCol, snowCol,   snowW);

            // Smooth slope-driven cliff rock blend (works cleanly with triplanar rock shader!)
            float cliffMask = S(0.10f, 0.26f, slope);
            Color cliffCol = Color.Lerp(Hex(0x666057), Hex(0x7B3E2B), desertW);
            cliffCol = Color.Lerp(cliffCol, Hex(0x5E7087), snowW);
            baseCol = Color.Lerp(baseCol, cliffCol, cliffMask);

            // Crisp warm sandy shoreline rim + warm submerged riverbed
            float shoreMask = 1f - S(2.0f, 4.4f, h);
            baseCol = Color.Lerp(baseCol, h < 1.8f ? Hex(0x9E895C) : Hex(0xC9B47E), shoreMask);

            // Smooth snow-capped high mountain peaks
            float peakMask = S(30f, 40f, h) * S(0.45f, 0.72f, ny);
            baseCol = Color.Lerp(baseCol, Hex(0xCDD9E6), peakMask);

            baseCol *= 0.94f + jitter * 0.10f;
            baseCol.r = Mathf.Clamp01(baseCol.r);
            baseCol.g = Mathf.Clamp01(baseCol.g);
            baseCol.b = Mathf.Clamp01(baseCol.b);
            baseCol = baseCol.linear;
            baseCol.a = 1f;
            return baseCol;
        }

        private static Color Hex(uint rgb)
        {
            return new Color(
                ((rgb >> 16) & 0xFF) / 255f,
                ((rgb >> 8) & 0xFF) / 255f,
                (rgb & 0xFF) / 255f,
                1f);
        }
    }
}
