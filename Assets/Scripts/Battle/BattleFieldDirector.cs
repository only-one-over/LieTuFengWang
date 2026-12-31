using System;
using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.City;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Dynamically configures MobileBattleSlice for any of the 7 PC battlefield presets:
    /// Plain (长风原), Bridge (渡河木桥), Grove (松林古道), Ridge (苍山隘口),
    /// Village (田庄村落), Siege (城关 / 虎牢关), Court (校场).
    /// When running the default standalone Bridge skirmish, leaves the hand-crafted baked scene untouched.
    /// </summary>
    public sealed class BattleFieldDirector : MonoBehaviour
    {
        [SerializeField] private GameObject gatehousePrefab;
        [SerializeField] private GameObject portcullisPrefab;
        [SerializeField] private GameObject rampartPrefab;
        [SerializeField] private GameObject cityFortPrefab;
        [SerializeField] private GameObject cityHousePrefab;
        [SerializeField] private GameObject cityBeaconPrefab;
        [SerializeField] private GameObject pineAPrefab;
        [SerializeField] private GameObject pineBPrefab;
        [SerializeField] private GameObject boulderAPrefab;
        [SerializeField] private GameObject boulderBPrefab;
        [SerializeField] private GameObject tentRoundPrefab;
        [SerializeField] private GameObject brazierPrefab;
        [SerializeField] private GameObject weaponRackPrefab;
        [SerializeField] private GameObject grainSackPrefab;
        [SerializeField] private GameObject cratePrefab;
        [SerializeField] private Material terrainMaterial;
        [SerializeField] private Material cityStoneMaterial;

        private GameObject _dynamicRoot;
        private Mesh _dynamicTerrainMesh;
        private Texture2D _dynamicSplat;
        private Material _dynamicTerrainMat;
        private SiegeController _siege;
        private CitySiegeRuntime _citySiege;
        private CityBuildingCatalog _cityCatalog;
        private readonly Dictionary<int, GameObject> _cityBuildingGos = new();
        private readonly Dictionary<int, CityGatePortcullis> _gatePortcullises = new();
        private readonly Dictionary<int, int> _gatePartners = new();
        private readonly List<Material> _cityOwnedMats = new();
        private readonly List<Mesh> _cityOwnedMeshes = new();
        private sealed class WallChunkBatch
        {
            public readonly List<int> WallUids = new();
            public readonly List<GameObject> CombinedGos = new();
            public readonly List<Mesh> CombinedMeshes = new();
        }
        private readonly Dictionary<int, WallChunkBatch> _wallChunkBatches = new();
        private readonly Dictionary<int, int> _wallUidToChunk = new();
        private Transform _wallBatchRoot;
        private const float WallBatchChunkSize = 40.0f;
        public event Action<Vector3, float> OnWallCollapsed;
        public event Action OnNavObstaclesChanged;
        private Action<int> _cityRuinHandler;

        public SiegeController ActiveSiege => _siege;
        public CitySiegeRuntime ActiveCitySiege => _citySiege;

        public void AttachCitySiege(CitySiegeRuntime runtime)
        {
            _siege?.AttachCitySiege(runtime);
        }

        private void OnDestroy()
        {
            if (_citySiege != null && _cityRuinHandler != null)
                _citySiege.OnBuildingRuined -= _cityRuinHandler;
            _siege?.Dispose();
            for (int i = 0; i < _cityOwnedMats.Count; i++)
                if (_cityOwnedMats[i] != null) Destroy(_cityOwnedMats[i]);
            _cityOwnedMats.Clear();
            for (int i = 0; i < _cityOwnedMeshes.Count; i++)
                if (_cityOwnedMeshes[i] != null) Destroy(_cityOwnedMeshes[i]);
            _cityOwnedMeshes.Clear();
            ClearAllWallChunkBatches();
            if (_dynamicTerrainMesh != null) Destroy(_dynamicTerrainMesh);
            if (_dynamicSplat != null) Destroy(_dynamicSplat);
            if (_dynamicTerrainMat != null) Destroy(_dynamicTerrainMat);
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        /// <summary>
        /// Completely replaces the legacy gatehouse fortress with the REAL modular city built in CityBuilder:
        /// exact walls (4-bit shapes), gates, defense towers, HQ keep, barracks, stables, houses, workshops,
        /// farms, auto-generated stone/dirt roads, objective/tower ground rings, and live ruin swaps!
        /// </summary>
        public void ConfigureModularCityField(CitySiegeRuntime citySiege, CityBuildingCatalog catalog)
        {
            if (_citySiege != null && _cityRuinHandler != null)
                _citySiege.OnBuildingRuined -= _cityRuinHandler;
            _citySiege = citySiege;
            _cityCatalog = catalog;
            _siege = null;
            _cityBuildingGos.Clear();
            _gatePortcullises.Clear();
            _gatePartners.Clear();

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);

            GameObject defaultEnv = GameObject.Find("Environment");
            if (defaultEnv != null)
            {
                for (int i = 0; i < defaultEnv.transform.childCount; i++)
                    defaultEnv.transform.GetChild(i).gameObject.SetActive(false);
            }

            if (_dynamicRoot != null) Destroy(_dynamicRoot);
            _dynamicRoot = new GameObject("ModularCitySiegeEnv");

            BuildModularCityGround(_dynamicRoot.transform);
            BuildModularCityFortress(_dynamicRoot.transform, citySiege, catalog);
            OnNavObstaclesChanged?.Invoke();

            _cityRuinHandler = HandleCityBuildingRuined;
            citySiege.OnBuildingRuined += _cityRuinHandler;

            Camera cam = Camera.main;
            if (cam != null && cam.farClipPlane < 1200f) cam.farClipPlane = 1200f;
            CityLightingPreset.ApplyToActiveScene(targetCam: cam);
        }

        private void BuildModularCityGround(Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
            go.name = "ModularCityGround";
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            go.transform.localScale = new Vector3(48f, 1f, 48f); // 480m x 480m for Tier-3 double-walled capitals!
            var mr = go.GetComponent<MeshRenderer>();
            if (_cityCatalog != null && _cityCatalog.groundGrassMaterial != null)
            {
                mr.sharedMaterial = _cityCatalog.groundGrassMaterial;
                if (mr.sharedMaterial.HasProperty("_WearMap")) go.AddComponent<CityGroundWear>();
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                var gm = new Material(sh) { enableInstancing = false };
                if (gm.HasProperty("_BaseColor")) gm.SetColor("_BaseColor", new Color(0.32f, 0.42f, 0.24f, 1f));
                if (gm.HasProperty("_Smoothness")) gm.SetFloat("_Smoothness", 0.08f);
                _cityOwnedMats.Add(gm);
                mr.sharedMaterial = gm;
            }
            mr.receiveShadows = true;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private void BuildModularCityFortress(Transform parent, CitySiegeRuntime citySiege, CityBuildingCatalog catalog)
        {
            var layout = citySiege.Layout;
            Func<string, CityBuildingDef> resolve = citySiege.ResolveDef;

            var bRoot = new GameObject("CityBuildings").transform;
            bRoot.SetParent(parent, false);
            var rRoot = new GameObject("CityAutoRoads").transform;
            rRoot.SetParent(parent, false);
            var ringRoot = new GameObject("CitySiegeRings").transform;
            ringRoot.SetParent(parent, false);
            var landscapeRoot = new GameObject("CitySurroundingLandscape").transform;
            landscapeRoot.SetParent(parent, false);
            catalog?.PopulateSurroundingLandscape(landscapeRoot, citySiege != null ? Mathf.Abs(citySiege.GetSouthWallWorldZ()) : 40f);

            var consumedGateUids = new HashSet<int>();
            foreach (var rec in layout.EnumerateAll())
            {
                if (consumedGateUids.Contains(rec.uid)) continue;
                var def = resolve(rec.buildingDefId);
                if (def == null) continue;

                // Pair adjacent gate_main cells into a single grand Twin-Tower Gatehouse
                // with INDEPENDENT left/right tower WallBoxes and a 4.0m clear center archway!
                if (def.isGate && rec.state == BuildingState.Intact && catalog != null && catalog.gatehousePrefab != null)
                {
                    int mask = layout.GetWallBitmask(rec.gridX, rec.gridZ, resolve);
                    var (_, gRot) = CityLayoutState.ResolveWallShape(mask);
                    // Determine wall direction: rotSteps 0 = N-S wall (pair along Z), rotSteps 1 = E-W wall (pair along X)
                    int dx = (gRot % 2 == 1) ? 1 : 0;
                    int dz = (gRot % 2 == 0) ? 1 : 0;
                    var partner = layout.FindAtCell(rec.gridX + dx, rec.gridZ + dz, resolve);
                    if (partner == null) { partner = layout.FindAtCell(rec.gridX - dx, rec.gridZ - dz, resolve); }
                    if (partner != null && !consumedGateUids.Contains(partner.uid) && resolve(partner.buildingDefId)?.isGate == true && partner.state == BuildingState.Intact)
                    {
                        consumedGateUids.Add(rec.uid);
                        consumedGateUids.Add(partner.uid);

                        Vector3 cA = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                        Vector3 cB = CityLayoutState.CellToWorldCenter(partner.gridX, partner.gridZ);
                        Vector3 mid = (cA + cB) * 0.5f;
                        // Orient local +X strictly inward toward city center (doors swing inward, Hot Oil faces attackers!)
                        float yawDeg = (gRot % 2 == 1) ? (mid.z <= 0f ? 270f : 90f) : (mid.x <= 0f ? 0f : 180f);
                        float yawRad = yawDeg * Mathf.Deg2Rad;

                        var gGo = Instantiate(catalog.gatehousePrefab, bRoot);
                        gGo.name = $"CityGatehouse_{rec.uid}_{partner.uid}";
                        gGo.transform.position = mid;
                        gGo.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
                        // Disable editor-selection BoxColliders so Hero CharacterController uses WallBoxes/WallDecks cleanly!
                        foreach (var col in gGo.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                        _cityBuildingGos[rec.uid] = gGo;

                        // Wire embedded Iron Portcullis: CLOSE all gates at siege start so attackers must breach!
                        // (Defenders still pass freely via BlocksOnlyAttacker = true!)
                        var portCtrl = gGo.GetComponent<CityGatePortcullis>();
                        if (portCtrl != null)
                        {
                            _gatePortcullises[rec.uid] = portCtrl;
                            portCtrl.SetOpen(false, instant: true);
                        }

                        // Clear center archway (4.0m wide x 4.8m high) registered as AI navigation waypoint!
                        BattleTerrainHeight.GateCenters.Add(mid);

                        // INDEPENDENT Left & Right flanking tower 2D OBB colliders ONLY (center 5.40m arch wide open!)
                        Vector3 alongWall = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
                        float towerOffset = 4.50f;
                        BattleTerrainHeight.WallBoxes.Add(WallBox.Create(rec.uid, mid.x - alongWall.x * towerOffset, mid.z - alongWall.z * towerOffset, 2.30f, 1.80f, yawRad));
                        BattleTerrainHeight.WallBoxes.Add(WallBox.Create(partner.uid, mid.x + alongWall.x * towerOffset, mid.z + alongWall.z * towerOffset, 2.30f, 1.80f, yawRad));
                        // Continuous overhead gatehouse bridge WallDeck flush at 6.00m (connects thickened 4.0m walls seamlessly!)
                        BattleTerrainHeight.WallDecks.Add(WallDeck.Create(rec.uid, mid.x, mid.z, 2.35f, 6.30f, yawRad, 6.00f));
                        _gatePartners[rec.uid] = partner.uid;
                        _gatePartners[partner.uid] = rec.uid;
                        // If gate starts closed, add center blocker that stops attackers only
                        if (portCtrl != null && portCtrl.BlocksEnemy)
                            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(-rec.uid, mid.x, mid.z, 0.55f, 2.70f, yawRad, blocksOnlyAttacker: true));
                        OptimizeStaticBuildingRenderers(gGo, allowAnyShadow: true, skipPortcullis: true);
                        continue;
                    }
                    // Standalone 1-cell gate: register center waypoint + overhead deck, NO blocking wall box
                    Vector3 gCenter = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                    BattleTerrainHeight.GateCenters.Add(gCenter);
                    BattleTerrainHeight.WallDecks.Add(WallDeck.Create(rec.uid, gCenter.x, gCenter.z, 1.95f, 1.12f, 0f, rec.level <= 1 ? 4.50f : 6.00f));
                }

                GameObject prefab = null;
                int rotSteps = rec.rotSteps;
                if (def.isWall && !def.isGate && rec.state == BuildingState.Intact)
                {
                    int mask = layout.GetWallBitmask(rec.gridX, rec.gridZ, resolve);
                    var (shape, wRot) = CityLayoutState.ResolveWallShape(mask);
                    rotSteps = wRot;
                    if (!def.isDefenseTower && catalog != null)
                    {
                        if (shape == WallShape.Corner && catalog.wallCornerPrefab != null) prefab = catalog.wallCornerPrefab;
                        else if ((shape == WallShape.Tee || shape == WallShape.Cross) && catalog.wallTeeCapPrefab != null) prefab = catalog.wallTeeCapPrefab;
                    }
                }
                else if (def.isGate && rec.state == BuildingState.Intact)
                {
                    int mask = layout.GetWallBitmask(rec.gridX, rec.gridZ, resolve);
                    var (_, gRot) = CityLayoutState.ResolveWallShape(mask);
                    rotSteps = gRot;
                }
                if (prefab == null) prefab = def.ResolvePrefab(rec.level, rec.state);

                Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
                Vector3 center = new(
                    (rec.gridX + fp.x * 0.5f) * CityBuildingCatalog.CellSize,
                    0f,
                    (rec.gridZ + fp.y * 0.5f) * CityBuildingCatalog.CellSize);

                GameObject go;
                if (prefab != null)
                {
                    go = Instantiate(prefab, bRoot);
                }
                else
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.transform.SetParent(bRoot, false);
                    go.transform.localScale = new Vector3(fp.x * 1.8f, 3f, fp.y * 1.8f);
                    center.y = 1.5f;
                }
                go.name = $"CityB_{rec.uid}_{def.id}";
                go.transform.position = center;
                go.transform.rotation = Quaternion.Euler(0f, rotSteps * 90f, 0f);
                // Disable prefab editor-selection BoxColliders (especially the solid vertical box on wall_stairs & wall_stone!)
                // so CharacterController.Move follows analytical WallRamps/WallDecks/WallBoxes without hitting invisible walls!
                foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                _cityBuildingGos[rec.uid] = go;

                // Combine readable static sub-meshes per non-wall building & prune small decorative shadow casters
                bool isWallChunkCandidate = def.isWall && !def.isGate && !def.isDefenseTower && rec.state == BuildingState.Intact;
                if (!isWallChunkCandidate)
                {
                    bool allowShadow = def.id != "farm_field" && def.id != "deco_bush" && def.id != "barricade_spike" && def.category != BuildingCategory.Decoration;
                    OptimizeStaticBuildingRenderers(go, allowAnyShadow: allowShadow, skipPortcullis: def.isGate);
                }

                // Register thickened solid 2D OBB WallBox + wide walkable WallDeck for intact walls, arrow towers & wall catapults
                if (def.isWall && !def.isGate && rec.state != BuildingState.Ruined)
                {
                    float halfDepth = rec.level <= 1 ? 1.70f : 2.00f;
                    float yawRad = rotSteps * 90f * Mathf.Deg2Rad;
                    float deckY = rec.level <= 1 ? 4.50f : 6.00f;
                    BattleTerrainHeight.WallBoxes.Add(WallBox.Create(rec.uid, center.x, center.z, halfDepth, 1.04f, yawRad));
                    BattleTerrainHeight.WallDecks.Add(WallDeck.Create(rec.uid, center.x, center.z, halfDepth + 0.08f, 1.12f, yawRad, deckY));
                }
                // Register walkable inclined stair ramp (NO WallBox, NO Obstacle! Cavalry excluded in TryStepWallNavigation)
                else if (def.isStairs && rec.state != BuildingState.Ruined)
                {
                    float yawRad = rotSteps * 90f * Mathf.Deg2Rad;
                    float topY = rec.level <= 1 ? 4.50f : 6.00f;
                    BattleTerrainHeight.WallRamps.Add(WallRamp.Create(rec.uid, center.x, center.z, 1.10f, 3.10f, yawRad, 0f, topY));
                }
                // Solid interior buildings register EXACT 2D AABB BuildingBoxes from Renderer.bounds + 0.3m safety margin!
                // (Excludes VFX/rings/lines; destroyed buildings automatically release their AABB via RemoveWallOwner.)
                else if (!def.isWall && !def.isGate && !def.isStairs && def.id != "farm_field" && def.id != "deco_bush")
                {
                    if (def.category == BuildingCategory.Decoration || def.id == "barricade_spike")
                    {
                        float rad = def.id == "barricade_spike" ? 0.95f : 0.65f;
                        BattleTerrainHeight.Obstacles.Add(new FieldObstacle
                        {
                            Kind = def.id == "barricade_spike" ? "barricade" : "deco",
                            X = center.x,
                            Z = center.z,
                            Radius = rad,
                            Size = 1f
                        });
                    }
                    else
                    {
                        if (BattleTerrainHeight.TryComputeBuildingBoundsXZ(go, 0.30f, out Vector3 bc, out Vector2 bh))
                        {
                            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(rec.uid, bc.x, bc.z, bh.x, bh.y, 0f));
                            if (def.isHQ)
                                Debug.Log($"[CityAABB] HQ ({def.id}) center=({bc.x:F2}, {bc.z:F2}), half=({bh.x:F2}, {bh.y:F2}), total=({bh.x * 2f:F2}m x {bh.y * 2f:F2}m)");
                        }
                        else
                        {
                            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(rec.uid, center.x, center.z, fp.x * CityBuildingCatalog.CellSize * 0.48f, fp.y * CityBuildingCatalog.CellSize * 0.48f, 0f));
                        }
                    }
                }

                // Clear ground indicators for HQ target, active spawners, and defense tower rings
                if (def.isHQ)
                    BuildGroundRing(ringRoot, "HQ_TargetRing", center, Mathf.Max(fp.x, fp.y) * 1.35f, new Color(1.0f, 0.80f, 0.22f, 0.92f));
                else if (def.isSpawnPoint && rec.state != BuildingState.Ruined)
                    BuildGroundRing(ringRoot, "SpawnerRing_" + rec.uid, center, Mathf.Max(fp.x, fp.y) * 1.25f, new Color(0.24f, 0.88f, 0.96f, 0.72f));
                else if (def.isDefenseTower && rec.state != BuildingState.Ruined)
                    BuildGroundRing(ringRoot, "TowerRangeRing_" + rec.uid, center, def.attackRange, new Color(0.32f, 0.95f, 0.45f, 0.38f), thickness: 0.28f);
            }

            if (catalog != null)
            {
                var planner = new CityAutoRoadPlanner();
                planner.RebuildRoads(layout, resolve);
                CityRoadMeshBuilder.Build(rRoot, layout, planner, resolve, catalog, null, _cityOwnedMeshes,
                    parent.GetComponentInChildren<CityGroundWear>());
            }

            // Reversible 40m chunk batching for ALL intact wall_stone segments (4,614 MR -> ~25 combined draw calls!)
            BuildAllWallChunkBatches(parent, layout, resolve);
            BattleTerrainHeight.MarkWallGridDirty();
        }

        private static int WallChunkKey(Vector3 pos)
        {
            int cx = Mathf.FloorToInt(pos.x / WallBatchChunkSize);
            int cz = Mathf.FloorToInt(pos.z / WallBatchChunkSize);
            return (cx << 16) | (cz & 0xffff);
        }

        private void ClearAllWallChunkBatches()
        {
            foreach (var kv in _wallChunkBatches)
            {
                var b = kv.Value;
                for (int i = 0; i < b.CombinedMeshes.Count; i++)
                    if (b.CombinedMeshes[i] != null) Destroy(b.CombinedMeshes[i]);
                for (int i = 0; i < b.CombinedGos.Count; i++)
                    if (b.CombinedGos[i] != null) Destroy(b.CombinedGos[i]);
            }
            _wallChunkBatches.Clear();
            _wallUidToChunk.Clear();
            if (_wallBatchRoot != null) { Destroy(_wallBatchRoot.gameObject); _wallBatchRoot = null; }
        }

        private void BuildAllWallChunkBatches(Transform parent, CityLayoutState layout, Func<string, CityBuildingDef> resolve)
        {
            ClearAllWallChunkBatches();
            _wallBatchRoot = new GameObject("CityWallChunkBatches").transform;
            _wallBatchRoot.SetParent(parent, false);

            foreach (var rec in layout.EnumerateAll())
            {
                if (rec.state != BuildingState.Intact) continue;
                var def = resolve(rec.buildingDefId);
                if (def == null || !def.isWall || def.isGate || def.isDefenseTower) continue;
                if (!_cityBuildingGos.TryGetValue(rec.uid, out var go) || go == null) continue;
                int ck = WallChunkKey(go.transform.position);
                if (!_wallChunkBatches.TryGetValue(ck, out var batch))
                {
                    batch = new WallChunkBatch();
                    _wallChunkBatches[ck] = batch;
                }
                batch.WallUids.Add(rec.uid);
                _wallUidToChunk[rec.uid] = ck;
            }

            foreach (var kv in _wallChunkBatches)
                RebuildWallChunkBatch(kv.Key, kv.Value);
        }

        private void RebuildWallChunkBatch(int chunkKey, WallChunkBatch batch)
        {
            for (int i = 0; i < batch.CombinedMeshes.Count; i++)
                if (batch.CombinedMeshes[i] != null) Destroy(batch.CombinedMeshes[i]);
            for (int i = 0; i < batch.CombinedGos.Count; i++)
                if (batch.CombinedGos[i] != null) Destroy(batch.CombinedGos[i]);
            batch.CombinedMeshes.Clear();
            batch.CombinedGos.Clear();

            var byMat = new Dictionary<Material, List<CombineInstance>>();
            for (int u = 0; u < batch.WallUids.Count; u++)
            {
                int uid = batch.WallUids[u];
                if (!_cityBuildingGos.TryGetValue(uid, out var go) || go == null || !go.activeInHierarchy) continue;
                var mrs = go.GetComponentsInChildren<MeshRenderer>(false);
                for (int r = 0; r < mrs.Length; r++)
                {
                    var mr = mrs[r];
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                    var mats = mr.sharedMaterials;
                    if (mats == null || mats.Length == 0 || mats[0] == null) continue;
                    int subCount = Mathf.Min(mats.Length, mf.sharedMesh.subMeshCount);
                    for (int s = 0; s < subCount; s++)
                    {
                        Material m = mats[s];
                        if (m == null) continue;
                        if (!byMat.TryGetValue(m, out var list))
                        {
                            list = new List<CombineInstance>(128);
                            byMat[m] = list;
                        }
                        list.Add(new CombineInstance
                        {
                            mesh = mf.sharedMesh,
                            subMeshIndex = s,
                            transform = mr.transform.localToWorldMatrix
                        });
                    }
                    mr.enabled = false;
                }
            }

            if (_wallBatchRoot == null) return;
            foreach (var kv in byMat)
            {
                var list = kv.Value;
                if (list.Count == 0) continue;
                // Keep 32-bit index format so a single 40m wall chunk combines cleanly into ONE draw call!
                var mesh = new Mesh { name = $"WallChunk_{chunkKey}_{kv.Key.name}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.CombineMeshes(list.ToArray(), true, true, false);
                mesh.RecalculateBounds();
                batch.CombinedMeshes.Add(mesh);

                var cGo = new GameObject($"WallChunk_{chunkKey}_{kv.Key.name}");
                cGo.transform.SetParent(_wallBatchRoot, false);
                var mfOut = cGo.AddComponent<MeshFilter>();
                mfOut.sharedMesh = mesh;
                var mrOut = cGo.AddComponent<MeshRenderer>();
                mrOut.sharedMaterial = kv.Key;
                mrOut.receiveShadows = true;
                mrOut.shadowCastingMode = ShadowCastingMode.On;
                batch.CombinedGos.Add(cGo);
            }
        }

        private static bool IsUnderNamedTransform(Transform t, Transform stopRoot, string nameToken)
        {
            while (t != null && t != stopRoot)
            {
                if (t.name.IndexOf(nameToken, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                t = t.parent;
            }
            return false;
        }

        /// <summary>
        /// Prunes small/flat shadow casters and merges readable static child MeshRenderers per building
        /// (preserving animated IronPortcullis leaves and per-building ruin teardown).
        /// </summary>
        private void OptimizeStaticBuildingRenderers(GameObject go, bool allowAnyShadow, bool skipPortcullis)
        {
            if (go == null) return;
            var mrs = go.GetComponentsInChildren<MeshRenderer>(false);
            if (mrs == null || mrs.Length == 0) return;

            var groups = new Dictionary<(Material mat, ShadowCastingMode shadow), List<(MeshRenderer mr, MeshFilter mf, int sub)>>();
            for (int i = 0; i < mrs.Length; i++)
            {
                var mr = mrs[i];
                if (mr == null || !mr.enabled) continue;
                if (skipPortcullis && IsUnderNamedTransform(mr.transform, go.transform, "Portcullis")) continue;
                if (mr.GetComponentInParent<Animator>() != null) continue;

                // Trim shadow-casting from ground props & tiny decorative sub-meshes (crates/brackets/trims)
                if (!allowAnyShadow)
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                }
                else if (mr.shadowCastingMode != ShadowCastingMode.Off)
                {
                    Vector3 sz = mr.bounds.size;
                    if (sz.x < 1.45f && sz.y < 1.45f && sz.z < 1.45f)
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                }

                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var mats = mr.sharedMaterials;
                if (mats == null || mats.Length != 1 || mf.sharedMesh.subMeshCount != 1) continue;
                Material mat = mats[0];
                if (mat == null) continue;
                var key = (mat, mr.shadowCastingMode);
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<(MeshRenderer, MeshFilter, int)>(8);
                    groups[key] = list;
                }
                list.Add((mr, mf, 0));
            }

            Matrix4x4 rootW2L = go.transform.worldToLocalMatrix;
            foreach (var kv in groups)
            {
                var list = kv.Value;
                if (list.Count < 2) continue;
                var combines = new CombineInstance[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    combines[i] = new CombineInstance
                    {
                        mesh = list[i].mf.sharedMesh,
                        subMeshIndex = list[i].sub,
                        transform = rootW2L * list[i].mr.transform.localToWorldMatrix
                    };
                }
                var combined = new Mesh
                {
                    name = $"{go.name}_Batch_{kv.Key.mat.name}",
                    indexFormat = UnityEngine.Rendering.IndexFormat.UInt32
                };
                combined.CombineMeshes(combines, true, true, false);
                combined.RecalculateBounds();
                _cityOwnedMeshes.Add(combined);

                var cGo = new GameObject($"Batch_{kv.Key.mat.name}");
                cGo.transform.SetParent(go.transform, false);
                cGo.AddComponent<MeshFilter>().sharedMesh = combined;
                var cMr = cGo.AddComponent<MeshRenderer>();
                cMr.sharedMaterial = kv.Key.mat;
                cMr.shadowCastingMode = kv.Key.shadow;
                cMr.receiveShadows = true;

                for (int i = 0; i < list.Count; i++)
                    list[i].mr.enabled = false;
            }
        }

        /// <summary>
        /// Toggles a gate's embedded Iron Portcullis AND its attacker-only center archway blocker.
        /// Defenders can pass regardless; attackers are blocked when closed and un-broken.
        /// </summary>
        public void SetAllGatesOpen(bool open, bool instant = false)
        {
            var keys = new List<int>(_gatePortcullises.Keys);
            for (int i = 0; i < keys.Count; i++) SetGateOpen(keys[i], open, instant);
        }

        public void SetGateOpen(int gateUid, bool open, bool instant = false)
        {
            if (!_gatePortcullises.TryGetValue(gateUid, out var port) || port == null) return;
            port.SetOpen(open, instant);
            int blockerOwner = -gateUid;
            for (int i = BattleTerrainHeight.WallBoxes.Count - 1; i >= 0; i--)
                if (BattleTerrainHeight.WallBoxes[i].OwnerUid == blockerOwner)
                    BattleTerrainHeight.WallBoxes.RemoveAt(i);
            if (port.BlocksEnemy && _cityBuildingGos.TryGetValue(gateUid, out var gGo) && gGo != null)
            {
                float yawRad = gGo.transform.eulerAngles.y * Mathf.Deg2Rad;
                BattleTerrainHeight.WallBoxes.Add(WallBox.Create(blockerOwner, gGo.transform.position.x, gGo.transform.position.z, 0.55f, 2.70f, yawRad, blocksOnlyAttacker: true));
            }
            OnNavObstaclesChanged?.Invoke();
        }

        private void HandleCityBuildingRuined(int uid)
        {
            // Remove any 2D OBB wall/tower/portcullis/deck/ramp owned by this destroyed building so armies push through
            // and wall defenders safely drop to ground y = 0!
            BattleTerrainHeight.RemoveWallOwner(uid);
            bool hasPartner = _gatePartners.TryGetValue(uid, out int partnerUid);
            if (hasPartner)
            {
                BattleTerrainHeight.RemoveWallOwner(partnerUid);
                _gatePartners.Remove(uid);
                _gatePartners.Remove(partnerUid);
                var pRec = _citySiege?.Layout?.FindByUid(partnerUid);
                if (pRec != null && pRec.state != BuildingState.Ruined)
                {
                    pRec.state = BuildingState.Ruined;
                    pRec.hp = 0f;
                }
            }
            if (_gatePortcullises.TryGetValue(uid, out var port) && port != null)
                port.SetBroken();
            if (hasPartner && _gatePortcullises.TryGetValue(partnerUid, out var pPort) && pPort != null)
                pPort.SetBroken();

            if (_citySiege == null) return;
            GameObject oldGo = null;
            if (!_cityBuildingGos.TryGetValue(uid, out oldGo) || oldGo == null)
            {
                if (hasPartner) _cityBuildingGos.TryGetValue(partnerUid, out oldGo);
            }
            if (oldGo == null) return;

            var rec = _citySiege.Layout.FindByUid(uid);
            var def = rec != null ? _citySiege.ResolveDef(rec.buildingDefId) : null;

            // Broken gate: NEVER spawn a vertical rubble pillar blocking the road!
            // Twin-tower gatehouse stays standing with the wooden door completely destroyed (wide-open 5.40m archway);
            // solo gates vanish completely so rams, cavalry & infantry flood straight through!
            if (def != null && def.isGate)
            {
                Vector3 gPos = oldGo.transform.position;
                bool isDuplicateCheck = false;
                for (int i = 0; i < BattleTerrainHeight.GateCenters.Count; i++)
                    if ((BattleTerrainHeight.GateCenters[i] - gPos).sqrMagnitude < 1.0f) { isDuplicateCheck = true; break; }
                if (!isDuplicateCheck) BattleTerrainHeight.GateCenters.Add(gPos);

                if (oldGo.name.StartsWith("CityGatehouse_"))
                {
                    // Destroy door leaf inside archway permanently, keep wide-open stone arch completely clear!
                    var leaf = oldGo.transform.Find("IronPortcullis");
                    if (leaf != null) { leaf.gameObject.SetActive(false); Destroy(leaf.gameObject); }
                }
                else
                {
                    oldGo.SetActive(false);
                    Destroy(oldGo);
                    _cityBuildingGos.Remove(uid);
                }
                OnNavObstaclesChanged?.Invoke();
                return;
            }

            Vector3 pos = oldGo.transform.position;
            Quaternion rot = oldGo.transform.rotation;
            Transform parent = oldGo.transform.parent;

            // Clear any circular obstacle owned at this ruined building's world pos (e.g. barricade/house/HQ)
            if (def != null && !def.isWall && !def.isGate)
            {
                for (int i = BattleTerrainHeight.Obstacles.Count - 1; i >= 0; i--)
                {
                    var ob = BattleTerrainHeight.Obstacles[i];
                    if ((ob.X - pos.x) * (ob.X - pos.x) + (ob.Z - pos.z) * (ob.Z - pos.z) < 1.2f * 1.2f)
                        BattleTerrainHeight.Obstacles.RemoveAt(i);
                }
            }

            // Register newly breached wall gap as an AI navigation waypoint, kill everything standing atop it,
            // and destroy the wall with ZERO rubble left behind!
            if (def != null && (def.isWall || def.id == "barricade_spike"))
            {
                if (def.isWall && !def.isGate)
                {
                    BattleTerrainHeight.GateCenters.Add(pos);
                    OnWallCollapsed?.Invoke(pos, 2.5f);
                }
                oldGo.SetActive(false);
                Destroy(oldGo);
                _cityBuildingGos.Remove(uid);
                if (_wallUidToChunk.TryGetValue(uid, out int ck))
                {
                    _wallUidToChunk.Remove(uid);
                    if (_wallChunkBatches.TryGetValue(ck, out var wb))
                    {
                        wb.WallUids.Remove(uid);
                        RebuildWallChunkBatch(ck, wb);
                    }
                }
                BattleTerrainHeight.MarkWallGridDirty();
                OnNavObstaclesChanged?.Invoke();
                return;
            }

            GameObject ruinPrefab = def?.ruinedPrefab;
            if (ruinPrefab == null)
            {
                oldGo.SetActive(false);
                OnNavObstaclesChanged?.Invoke();
                return;
            }

            Destroy(oldGo);
            var ruinGo = Instantiate(ruinPrefab, pos, rot, parent);
            ruinGo.name = $"CityRuin_{uid}_{def.id}";
            foreach (var col in ruinGo.GetComponentsInChildren<Collider>(true)) col.enabled = false;
            _cityBuildingGos[uid] = ruinGo;
            OnNavObstaclesChanged?.Invoke();
        }

        private void BuildGroundRing(Transform parent, string name, Vector3 pos, float radius, Color color, float thickness = 0.42f)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(sh) { enableInstancing = false };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Surface", 1f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.renderQueue = 3000;
            _cityOwnedMats.Add(mat);

            int segs = radius > 12f ? 96 : 40;
            float inner = Mathf.Max(0.2f, radius - thickness);
            var verts = new Vector3[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                verts[i * 2] = new Vector3(ca * inner, 0.14f, sa * inner);
                verts[i * 2 + 1] = new Vector3(ca * radius, 0.14f, sa * radius);
                int n = (i + 1) % segs;
                int t = i * 6;
                tris[t] = i * 2; tris[t + 1] = n * 2 + 1; tris[t + 2] = i * 2 + 1;
                tris[t + 3] = i * 2; tris[t + 4] = n * 2; tris[t + 5] = n * 2 + 1;
            }
            var mesh = new Mesh { name = name };
            _cityOwnedMeshes.Add(mesh);
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        public void ConfigureField(BattleFieldKind field, bool expanded, int wallBonus = 0)
        {
            if (field == BattleFieldKind.Bridge && !expanded)
            {
                BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
                return;
            }

            BattleTerrainHeight.SetActiveField(field, expanded);

            // Hide default baked bridge-valley props & water (keep lighting, sky, reflection probe, volume!)
            GameObject defaultEnv = GameObject.Find("Environment");
            if (defaultEnv != null)
            {
                for (int i = 0; i < defaultEnv.transform.childCount; i++)
                {
                    Transform ch = defaultEnv.transform.GetChild(i);
                    if (field == BattleFieldKind.Bridge && expanded && (ch.name == "CreekWater" || ch.name == "TimberBridge"))
                        continue;
                    if (ch.name == "WildSteppeGrass" && field != BattleFieldKind.Court)
                        continue;
                    ch.gameObject.SetActive(false);
                }
            }

            if (_dynamicRoot != null) Destroy(_dynamicRoot);
            _dynamicRoot = new GameObject("DynamicFieldEnv");

            BuildDynamicTerrain(field, _dynamicRoot.transform);

            if (field == BattleFieldKind.Bridge && expanded && defaultEnv != null)
            {
                // Keep bridge & expand water across the 1280x1280 muster valley
                Transform water = defaultEnv.transform.Find("CreekWater");
                if (water != null) water.localScale = new Vector3(2.15f, 1f, 1.0f);
            }

            // Re-scatter swaying steppe grass onto the new terrain heightfield
            if (defaultEnv != null && field != BattleFieldKind.Court)
            {
                Transform grassT = defaultEnv.transform.Find("WildSteppeGrass");
                if (grassT != null)
                {
                    var gr = grassT.GetComponent<BattleGrassRenderer>();
                    if (gr != null) gr.RebuildBatches();
                }
            }

            if (field == BattleFieldKind.Siege)
            {
                BuildSiegeFortress(_dynamicRoot.transform, wallBonus);
            }
            else if (field == BattleFieldKind.Court)
            {
                BuildCourtArena(_dynamicRoot.transform);
            }
            else
            {
                BuildOpenFieldProps(field, _dynamicRoot.transform);
            }

            Camera cam = Camera.main;
            if (cam != null && cam.farClipPlane < 1200f) cam.farClipPlane = 1200f;
        }

        private static float BlendDistance(float start, float end, float distance) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, distance));

        private void BuildDynamicTerrain(BattleFieldKind field, Transform parent)
        {
            float size = BattleTerrainHeight.ActiveWorldSize;
            float half = size * 0.5f;
            int res = field == BattleFieldKind.Court ? 64 : 192;
            var verts = new Vector3[(res + 1) * (res + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[res * res * 6];

            for (int j = 0; j <= res; j++)
            {
                float v = j / (float)res;
                float z = -half + v * size;
                for (int i = 0; i <= res; i++)
                {
                    float u = i / (float)res;
                    float x = -half + u * size;
                    int idx = j * (res + 1) + i;
                    verts[idx] = new Vector3(x, BattleTerrainHeight.SampleGroundHeight(x, z), z);
                    uvs[idx] = new Vector2(u, v);
                }
            }
            int ti = 0;
            for (int j = 0; j < res; j++)
            {
                for (int i = 0; i < res; i++)
                {
                    int k = j * (res + 1) + i;
                    int l = k + res + 1;
                    tris[ti++] = k; tris[ti++] = l; tris[ti++] = k + 1;
                    tris[ti++] = k + 1; tris[ti++] = l; tris[ti++] = l + 1;
                }
            }

            _dynamicTerrainMesh = new Mesh { name = "DynamicTerrain_" + field, indexFormat = IndexFormat.UInt32 };
            _dynamicTerrainMesh.vertices = verts;
            _dynamicTerrainMesh.uv = uvs;
            _dynamicTerrainMesh.triangles = tris;
            _dynamicTerrainMesh.RecalculateNormals();
            _dynamicTerrainMesh.RecalculateTangents();
            _dynamicTerrainMesh.RecalculateBounds();

            // Splatmap (R=Dirt, G=Grass, B=Rock, A=Pebble)
            const int sRes = 256;
            _dynamicSplat = new Texture2D(sRes, sRes, TextureFormat.RGBA32, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[sRes * sRes];
            for (int j = 0; j < sRes; j++)
            {
                float z = -half + (j / (float)(sRes - 1)) * size;
                for (int i = 0; i < sRes; i++)
                {
                    float x = -half + (i / (float)(sRes - 1)) * size;
                    Vector3 n = BattleTerrainHeight.SampleNormal(x, z);
                    float slope = Mathf.Clamp01(1f - n.y);
                    float rock = BlendDistance(0.08f, 0.30f, slope);
                    float dirt = 0f;
                    float pebble = 0f;
                    if (field == BattleFieldKind.Plain)
                    {
                        float path = Mathf.Abs(x - 36f - 9f * Mathf.Sin(z * .036f));
                        dirt = (1f - BlendDistance(1.6f, 6f, path)) * .54f;
                    }
                    else if (field == BattleFieldKind.Court) dirt = 1f;
                    else if (field == BattleFieldKind.Siege)
                    {
                        float road = 1f - BlendDistance(5f, 12f, Mathf.Abs(x));
                        float yard = 1f - BlendDistance(18f, 36f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z - 8f)));
                        dirt = Mathf.Clamp01(Mathf.Max(road, yard * 0.85f));
                    }
                    else if (field == BattleFieldKind.Bridge)
                    {
                        dirt = 1f - BlendDistance(2.5f, 8.5f, BattleTerrainHeight.SampleRoadDistance(x, z));
                        pebble = 1f - BlendDistance(0.5f, 4.5f, BattleTerrainHeight.SampleCreekSignedDist(x, z));
                    }
                    else if (field == BattleFieldKind.Village || field == BattleFieldKind.Grove)
                    {
                        dirt = 1f - BlendDistance(3.5f, 9.5f, Mathf.Abs(x));
                    }
                    else if (field == BattleFieldKind.Ridge)
                    {
                        dirt = (1f - BlendDistance(4f, 12f, Mathf.Abs(x))) * 0.72f;
                        rock = Mathf.Clamp01(rock + BlendDistance(16f, 42f, Mathf.Abs(x)) * 0.55f);
                    }
                    float grass = Mathf.Clamp01(1f - Mathf.Max(dirt, Mathf.Max(rock, pebble)));
                    px[j * sRes + i] = new Color(dirt, grass, rock, pebble);
                }
            }
            _dynamicSplat.SetPixels(px);
            _dynamicSplat.Apply(false, true);

            var go = new GameObject("DynamicTerrain");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = _dynamicTerrainMesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (terrainMaterial != null)
            {
                _dynamicTerrainMat = new Material(terrainMaterial);
                _dynamicTerrainMat.SetTexture("_SplatMap", _dynamicSplat);
                _dynamicTerrainMat.SetFloat("_WorldSize", size);
                _dynamicTerrainMat.SetFloat("_WaterLevel", field == BattleFieldKind.Bridge ? BattleTerrainHeight.WaterLevel : -20f);
                if (field == BattleFieldKind.Plain) _dynamicTerrainMat.SetColor("_GrassTint", new Color(.77f, .85f, .82f, 1f));
                else if (field == BattleFieldKind.Grove) _dynamicTerrainMat.SetColor("_GrassTint", new Color(0.68f, 0.78f, 0.58f, 1f));
                else if (field == BattleFieldKind.Ridge) _dynamicTerrainMat.SetColor("_GrassTint", new Color(0.76f, 0.72f, 0.60f, 1f));
                else if (field == BattleFieldKind.Court) _dynamicTerrainMat.SetColor("_DirtTint", new Color(0.86f, 0.78f, 0.64f, 1f));
                mr.sharedMaterial = _dynamicTerrainMat;
            }
            mr.receiveShadows = true;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            go.AddComponent<MeshCollider>().sharedMesh = _dynamicTerrainMesh;
        }

        private void BuildSiegeFortress(Transform parent, int wallBonus)
        {
            GameObject gate = gatehousePrefab != null ? gatehousePrefab : Resources.Load<GameObject>("Architecture/SiegeGatehouse");
            GameObject port = portcullisPrefab != null ? portcullisPrefab : Resources.Load<GameObject>("Architecture/SiegePortcullis");
            GameObject ramp = rampartPrefab != null ? rampartPrefab : Resources.Load<GameObject>("Architecture/SiegeRampart");
            GameObject fort = cityFortPrefab != null ? cityFortPrefab : Resources.Load<GameObject>("Architecture/CityFort");
            GameObject house = cityHousePrefab != null ? cityHousePrefab : Resources.Load<GameObject>("Architecture/CityHouse");
            GameObject beacon = cityBeaconPrefab != null ? cityBeaconPrefab : Resources.Load<GameObject>("Architecture/CityBeacon");

            if (gate != null) SpawnAt(gate, parent, 0f, 0f, 0f, 1f);
            Transform portT = null;
            if (port != null)
            {
                GameObject p = SpawnAt(port, parent, 0f, 0f, 0f, 1f);
                p.name = "SiegePortcullis_Active";
                portT = p.transform;
            }
            if (ramp != null)
            {
                for (float x = 13.8f; x <= 162f; x += 6.0f)
                {
                    SpawnAt(ramp, parent, x, 0f, 0f, 1f);
                    SpawnAt(ramp, parent, -x, 0f, 0f, 1f);
                }
            }
            if (fort != null)
            {
                SpawnAt(fort, parent, 0f, 38f, 180f, 1.35f);
                BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = "fort", X = 0f, Z = 38f, Radius = 5.4f, Size = 1.35f });
            }
            if (house != null)
            {
                foreach (Vector3 h in new[] { new Vector3(-18f, 22f, 90f), new Vector3(18f, 22f, -90f), new Vector3(-22f, 36f, 8f), new Vector3(22f, 36f, -8f) })
                {
                    SpawnAt(house, parent, h.x, h.y, h.z, 1.15f);
                    BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = "house", X = h.x, Z = h.y, Radius = 4.2f, Size = 1.15f });
                }
            }
            if (beacon != null)
            {
                SpawnAt(beacon, parent, -10.5f, -3.6f, 0f, 1.1f);
                SpawnAt(beacon, parent, 10.5f, -3.6f, 0f, 1.1f);
                SpawnAt(beacon, parent, -18f, -13f, 0f, 1.0f);
                SpawnAt(beacon, parent, 18f, -13f, 0f, 1.0f);
                SpawnAt(beacon, parent, 0f, 24f, 0f, 1.25f);
            }
            if (brazierPrefab != null)
            {
                foreach (Vector2 bp in new[] { new Vector2(-7.5f, -4.2f), new Vector2(7.5f, -4.2f), new Vector2(-18f, -18f), new Vector2(18f, -18f), new Vector2(-5f, 24f), new Vector2(5f, 24f) })
                    SpawnAt(brazierPrefab, parent, bp.x, bp.y, 0f, 1.15f);
            }
            if (tentRoundPrefab != null)
            {
                SpawnSolidPavilion(tentRoundPrefab, parent, -18f, -8.5f, 180f, 0.72f);
                SpawnSolidPavilion(tentRoundPrefab, parent, 18f, -8.5f, 180f, 0.72f);
            }

            _siege = new SiegeController(parent, portT, wallBonus);
        }

        private void BuildCourtArena(Transform parent)
        {
            GameObject ramp = rampartPrefab != null ? rampartPrefab : Resources.Load<GameObject>("Architecture/SiegeRampart");
            if (ramp != null)
            {
                for (float p = -60f; p <= 60f; p += 6f)
                {
                    SpawnAt(ramp, parent, p, 60f, 0f, 0.95f);
                    SpawnAt(ramp, parent, p, -60f, 180f, 0.95f);
                    SpawnAt(ramp, parent, -60f, p, 90f, 0.95f);
                    SpawnAt(ramp, parent, 60f, p, -90f, 0.95f);
                }
            }
            if (tentRoundPrefab != null)
            {
                SpawnSolidPavilion(tentRoundPrefab, parent, 0f, 44f, 180f, 1.15f);
                SpawnSolidPavilion(tentRoundPrefab, parent, -32f, 36f, 155f, 0.90f);
                SpawnSolidPavilion(tentRoundPrefab, parent, 32f, 36f, -155f, 0.90f);
            }
            if (weaponRackPrefab != null)
            {
                SpawnAt(weaponRackPrefab, parent, -18f, 0f, 90f, 1.2f);
                SpawnAt(weaponRackPrefab, parent, 18f, 0f, -90f, 1.2f);
                SpawnAt(weaponRackPrefab, parent, -18f, 24f, 90f, 1.2f);
                SpawnAt(weaponRackPrefab, parent, 18f, 24f, -90f, 1.2f);
            }
            if (brazierPrefab != null)
            {
                foreach (Vector2 bp in new[] { new Vector2(-14f, -14f), new Vector2(14f, -14f), new Vector2(-14f, 14f), new Vector2(14f, 14f), new Vector2(-36f, -36f), new Vector2(36f, -36f), new Vector2(-36f, 36f), new Vector2(36f, 36f) })
                    SpawnAt(brazierPrefab, parent, bp.x, bp.y, 0f, 1.2f);
            }
        }

        private void BuildOpenFieldProps(BattleFieldKind field, Transform parent)
        {
            GameObject house = cityHousePrefab != null ? cityHousePrefab : Resources.Load<GameObject>("Architecture/CityHouse");
            var rng = new System.Random((int)field * 1009 + 42);
            List<FieldObstacle> obs = BattleTerrainHeight.Obstacles;
            for (int i = 0; i < obs.Count; i++)
            {
                FieldObstacle b = obs[i];
                GameObject prefab = null;
                float scale = b.Size;
                if (b.Kind == "house") { prefab = house; scale = b.Size * 1.05f; }
                else if (b.Kind == "rock") { prefab = (i % 2 == 0 || boulderBPrefab == null) ? boulderAPrefab : boulderBPrefab; scale = b.Size * 0.9f; }
                else if (b.Kind == "pine") { prefab = (i % 2 == 0 || pineBPrefab == null) ? pineAPrefab : pineBPrefab; scale = b.Size * 1.15f; }
                if (prefab == null) continue;
                float yaw = b.Kind == "house" ? (b.X < 0f ? 90f : -90f) + (float)(rng.NextDouble() * 14.0 - 7.0) : (float)(rng.NextDouble() * 360.0);
                SpawnAt(prefab, parent, b.X, b.Z, yaw, scale, b.Kind == "rock" ? -0.35f : 0f);
                if (b.Kind == "house" && grainSackPrefab != null && i % 2 == 0)
                    SpawnAt(grainSackPrefab, parent, b.X + (b.X < 0f ? 3.8f : -3.8f), b.Z + 1.4f, yaw, 1.1f);
                if (b.Kind == "house" && cratePrefab != null && i % 3 == 0)
                    SpawnAt(cratePrefab, parent, b.X + (b.X < 0f ? 3.9f : -3.9f), b.Z - 1.5f, yaw, 1.05f);
            }

            // Keep the outer tree count, but group the silhouettes around the flanks and rear camps.
            if (pineAPrefab && field != BattleFieldKind.Grove)
            {
                int count = field == BattleFieldKind.Plain ? 64 : 84;
                int groupSize = 4;
                for (int i = 0; i < count; i++)
                {
                    int group = i / groupSize;
                    float side = (group & 1) == 0 ? -1f : 1f;
                    float end = (group & 2) == 0 ? -1f : 1f;
                    float x, z;
                    if (group < 8)
                    {
                        x = side * (group < 4 ? 37f : 75f);
                        z = end * (group < 4 ? 156f : 111f);
                    }
                    else
                    {
                        float angle = (group - 8) * 2.4f;
                        x = 266f * Mathf.Cos(angle);
                        z = 302f * Mathf.Sin(angle);
                    }
                    float spread = i % groupSize;
                    x += side * (spread * 6.7f + (float)rng.NextDouble() * 3f);
                    z += (float)(rng.NextDouble() - .5) * 19f;
                    float size = (group < 8 ? 1.20f : 1.68f) + (float)rng.NextDouble() * .84f;
                    var pine = (i % 2 == 0 || !pineBPrefab) ? pineAPrefab : pineBPrefab;
                    SpawnAt(pine, parent, x, z, (float)rng.NextDouble() * 360f, size, -.21f);
                }
            }
            if (tentRoundPrefab != null && (field == BattleFieldKind.Plain || field == BattleFieldKind.Village))
            {
                SpawnSolidPavilion(tentRoundPrefab, parent, 0f, -155f, 180f, 1.25f);
                SpawnSolidPavilion(tentRoundPrefab, parent, 0f, 155f, 0f, 1.25f);
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int wing = -1; wing <= 1; wing += 2)
                    {
                        float x = wing * 24f;
                        float z = side * 143f;
                        SpawnSolidPavilion(tentRoundPrefab, parent, x, z, side > 0 ? 14f * wing : 180f - 14f * wing, .94f);
                        if (weaponRackPrefab) SpawnAt(weaponRackPrefab, parent, x + 4f, z - side * 6f, 23f, 1f);
                        if (cratePrefab) SpawnAt(cratePrefab, parent, x - 4f, z - side * 5f, 34f, 1.2f);
                    }
                }
                if (brazierPrefab != null)
                {
                    SpawnAt(brazierPrefab, parent, -10f, -142f, 0f, 1.2f);
                    SpawnAt(brazierPrefab, parent, 10f, -142f, 0f, 1.2f);
                    SpawnAt(brazierPrefab, parent, -10f, 142f, 0f, 1.2f);
                    SpawnAt(brazierPrefab, parent, 10f, 142f, 0f, 1.2f);
                }
            }
            _ = cityStoneMaterial;
        }

        private static GameObject SpawnSolidPavilion(GameObject prefab, Transform parent, float x, float z, float yaw, float scale)
        {
            GameObject go = SpawnAt(prefab, parent, x, z, yaw, scale);
            if (go != null && go.GetComponent<Collider>() == null)
            {
                var cc = go.AddComponent<CapsuleCollider>();
                cc.radius = 2.9f;
                cc.height = 4.4f;
                cc.center = new Vector3(0f, 2.0f, 0f);
            }
            BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = "tent", X = x, Z = z, Radius = 2.9f * scale, Size = scale });
            return go;
        }

        private static GameObject SpawnAt(GameObject prefab, Transform parent, float x, float z, float yaw, float scale, float yOffset = 0f)
        {
            float y = BattleTerrainHeight.SampleGroundHeight(x, z) + yOffset;
            GameObject g = Instantiate(prefab, new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f), parent);
            g.transform.localScale = Vector3.one * scale;
            return g;
        }
    }
}
