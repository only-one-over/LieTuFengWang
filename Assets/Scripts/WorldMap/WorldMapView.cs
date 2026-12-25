using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Battle;
using UnityEngine;

namespace RiverMarch.WorldMap
{
    /// <summary>
    /// 3D oblique URP 17 campaign relief view (ported from E:\game\src\scenes\campaignView.ts).
    /// Handles perspective pan/zoom camera, screen-to-map projection, instanced miniature forests/rocks,
    /// 12 upgraded CC0-textured cities with faction banners, player general piece, AI lords, and bandit camps.
    /// </summary>
    public sealed class WorldMapView : MonoBehaviour
    {
        [SerializeField] private Camera mapCamera;
        [SerializeField] private MeshCollider reliefCollider;
        [SerializeField] private GameObject[] generalPrefabs;
        [SerializeField] private GameObject soldierMarkerPrefab;
        [SerializeField] private GameObject cityFortPrefab;
        [SerializeField] private GameObject cityHousePrefab;
        [SerializeField] private GameObject gatehousePrefab;
        [SerializeField] private GameObject tentPrefab;
        [SerializeField] private Material timberMat;
        [SerializeField] private Material cityStoneMat;
        [SerializeField] private Material flagMatTemplate;

        private const float BaseOrthoHalfHeight = CampaignConstants.MapCenterY * CampaignReliefMath.Unit;
        private const float MinZoom = 0.82f;
        private const float MaxZoom = 4.6f;
        private float _panScale = 1f;

        private CampaignState _state;
        private Vector2 _center = new(CampaignConstants.MapCenterX, CampaignConstants.MapCenterY);
        private float _zoom = 1.15f;

        private Transform _dynamicRoot;
        private Transform _playerPiece;
        private Animator _playerAnim;
        private WarHorseVisual _mapHorse;
        private Transform _marchRider, _marchHips;
        private bool _mapMounted;
        private Vector2 _lastPlayerPosition;
        private float _marchSpeed;
        private string _playerAnimState = "";
        private Transform _playerRing;
        private LineRenderer _routeLine;

        private readonly Dictionary<string, Renderer[]> _cityFlagRenderers = new();
        private readonly Dictionary<string, GameObject> _cityFestivalGlows = new();
        private readonly Dictionary<string, Transform> _lordPieces = new();
        private readonly Dictionary<Transform, Animator> _marchers = new();
        private readonly Dictionary<Transform, Transform> _wavingFlags = new();
        private readonly Dictionary<Transform, ParticleSystem> _marchDust = new();
        private readonly HashSet<Transform> _walking = new();
        private readonly Dictionary<string, Transform> _banditPieces = new();
        private readonly List<Material> _ownedMaterials = new();
        private Material _ringMatGold;
        private Material _routeMat;
        private Material _festivalMat;

        private bool _built;
        private readonly WorldMeadow _meadow = new();
        private GameObject _legacyDecor;

        public Camera MapCamera => mapCamera;
        public float Zoom => _zoom;
        public Vector2 Center => _center;

        public void SetPreviewState(CampaignState state)
        {
            _state = state;
            if (mapCamera == null) mapCamera = Camera.main;
        }

        public void Initialize(CampaignState state)
        {
            _state = state;
            if (mapCamera == null) mapCamera = Camera.main;
            if (mapCamera != null)
            {
                mapCamera.orthographic = false;
                mapCamera.nearClipPlane = 1f;
                mapCamera.farClipPlane = 560f;
            }
            if (reliefCollider == null)
            {
                GameObject relGo = GameObject.Find("WorldMapRelief");
                if (relGo != null) reliefCollider = relGo.GetComponent<MeshCollider>();
            }

            // Keep our curated static CC0 WorldMapDecor (1,154 trees/bamboo/cacti + 349 cliffs with real cast shadows).
            // Only fall back to legacy cross-card _meadow if the scene has no static WorldMapDecor.
            GameObject staticDecor = GameObject.Find("WorldMapDecor");
            bool hasStaticDecor = staticDecor != null && staticDecor.transform.childCount > 0;
            if (!_built && !hasStaticDecor && _meadow.Build(state, reliefCollider))
            {
                _legacyDecor = staticDecor;
                if (_legacyDecor) _legacyDecor.SetActive(false);
            }
            if (hasStaticDecor) staticDecor.SetActive(true);
            CreateRuntimeMaterials();
            BuildDynamicActors();
            _center = new Vector2(state.player.x, state.player.y);
            _zoom = 2.25f; // Lower cinematic Bannerlord-style opening camera view
            ApplyCamera();
            SyncActors(false, 0f);
            _built = true;
        }

        private void LateUpdate()
        {
            if (_built) _meadow.Draw(mapCamera);
            if (_mapMounted && _mapHorse) _mapHorse.AlignRider(_marchRider, _marchHips);
        }

        private void OnDestroy()
        {
            _meadow.Dispose();
            if (_legacyDecor) _legacyDecor.SetActive(true);
            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null) Destroy(_ownedMaterials[i]);
            }
            _ownedMaterials.Clear();
        }

        private Material TrackMat(Material m)
        {
            if (m != null) _ownedMaterials.Add(m);
            return m;
        }

        private void CreateRuntimeMaterials()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _ringMatGold = TrackMat(new Material(unlit) { enableInstancing = false });
            _ringMatGold.SetColor("_BaseColor", new Color(1.0f, 0.84f, 0.34f, 1f));

            _routeMat = TrackMat(new Material(unlit) { enableInstancing = false });
            _routeMat.SetColor("_BaseColor", new Color(1.0f, 0.90f, 0.52f, 0.92f));

            _festivalMat = TrackMat(new Material(unlit) { enableInstancing = false });
            _festivalMat.SetColor("_BaseColor", new Color(1.0f, 0.62f, 0.20f, 0.85f));
        }

        private static void SafeDestroy(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        private void BuildDynamicActors()
        {
            GameObject preview = GameObject.Find("WorldMapPreviewActors");
            if (preview != null) SafeDestroy(preview);

            if (_dynamicRoot != null) SafeDestroy(_dynamicRoot.gameObject);
            _dynamicRoot = new GameObject("WorldMapActors").transform;
            _cityFlagRenderers.Clear();
            _cityFestivalGlows.Clear();
            _lordPieces.Clear();
            _marchers.Clear();
            _wavingFlags.Clear();
            _marchDust.Clear();
            _walking.Clear();
            _banditPieces.Clear();

            // 1. 12 Cities (faction banners & optional festival rings overlayed onto static city geometry)
            GameObject staticCities = GameObject.Find("WorldMapCities");
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData city = _state.cities[i];
                Vector3 wp = CampaignReliefMath.ToWorldPos(_state, city.x, city.y, 0.05f);
                Transform cityNode = staticCities != null ? staticCities.transform.Find("City_" + city.id) : null;
                if (cityNode == null)
                {
                    cityNode = BuildCityCluster(_dynamicRoot, city, i, cityFortPrefab, cityHousePrefab, gatehousePrefab, cityStoneMat);
                }

                // Faction banner cloth atop tall pole (scaled by settlement tier)
                float poleH = city.kind switch
                {
                    SettlementKind.City => 1.65f,
                    SettlementKind.Castle => 1.35f,
                    SettlementKind.Relic => 1.50f,
                    _ => 0.95f
                };
                if (city.kind != SettlementKind.Relic)
                {
                    var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    pole.name = "BannerPole_" + city.id;
                    SafeDestroy(pole.GetComponent<Collider>());
                    pole.transform.SetParent(_dynamicRoot, false);
                    pole.transform.position = wp + Vector3.up * poleH;
                    pole.transform.localScale = new Vector3(0.06f, poleH, 0.06f);
                    if (timberMat != null) pole.GetComponent<Renderer>().sharedMaterial = timberMat;

                    var cloth = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cloth.name = "BannerCloth_" + city.id;
                    SafeDestroy(cloth.GetComponent<Collider>());
                    cloth.transform.SetParent(_dynamicRoot, false);
                    cloth.transform.position = wp + new Vector3(0.42f, poleH * 1.72f, 0f);
                    float flagScale = city.kind == SettlementKind.City ? 1.05f : (city.kind == SettlementKind.Castle ? 0.85f : 0.62f);
                    cloth.transform.localScale = new Vector3(0.76f * flagScale, 0.56f * flagScale, 0.06f);
                    Material fm = TrackMat(MakeFactionMat(city.faction));
                    var cmr = cloth.GetComponent<Renderer>();
                    cmr.sharedMaterial = fm;
                    _cityFlagRenderers[city.id] = new[] { cmr };
                }

                // Refined subtle faction territory ring hugging the settlement plinth (keeps grass & buildings clean)
                float innerR = city.kind switch
                {
                    SettlementKind.City => 2.75f,
                    SettlementKind.Castle => 1.95f,
                    SettlementKind.Relic => 1.85f,
                    _ => 1.50f
                };
                float outerR = innerR + (city.kind == SettlementKind.City ? 0.22f : 0.16f);
                Material terrMat = TrackMat(MakeFactionMat(city.faction));
                GameObject terrRing = CreateRingMesh("Territory_" + city.id, _dynamicRoot, innerR, outerR, terrMat);
                terrRing.transform.position = wp + Vector3.up * 0.08f;

                // Festival / Relic glow halo
                float haloR = city.kind == SettlementKind.Relic ? 1.35f : 1.75f;
                GameObject halo = CreateRingMesh("Festival_" + city.id, _dynamicRoot, haloR, haloR + 0.24f, _festivalMat);
                halo.transform.position = wp + Vector3.up * 0.12f;
                halo.SetActive(city.festival > 0 || city.kind == SettlementKind.Relic);
                _cityFestivalGlows[city.id] = halo;
            }

            // 2. Player hero miniature piece — mounted on a warhorse!
            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            var playerRoot = new GameObject("PlayerArmyPiece");
            playerRoot.transform.SetParent(_dynamicRoot, false);
            var model = new GameObject("MarchModel").transform;
            model.SetParent(playerRoot.transform, false);
            var custom = Resources.Load<GameObject>("ModularHero/CustomHero");
            var fallback = generalPrefabs != null && generalPrefabs.Length > 0
                ? generalPrefabs[Mathf.Clamp(off.GeneralPrefabIndex, 0, generalPrefabs.Length - 1)]
                : soldierMarkerPrefab;
            var source = custom ? custom : fallback;
            _lastPlayerPosition = new Vector2(_state.player.x, _state.player.y);
            if (source)
            {
                var inst = Instantiate(source, model, false);
                inst.transform.localRotation = Quaternion.identity;
                var appearance = inst.GetComponent<ModularHeroAppearance>();
                if (appearance) appearance.Apply(ModularHeroRecipe.Load());
                foreach (var trail in inst.GetComponentsInChildren<TrailRenderer>(true)) trail.emitting = false;
                _playerAnim = inst.GetComponentInChildren<Animator>(true);
                if (_playerAnim) _playerAnim.applyRootMotion = false;
                var horse = Resources.Load<GameObject>("HorsePro/ProWarHorse") ?? Resources.Load<GameObject>("Architecture/WarHorse");
                _mapMounted = horse && appearance && HasPlayerMotion("ride_idle") && HasPlayerMotion("ride_walk");
                // Same model space and seat as the battle hero. Scale horse and rider together.
                model.localScale = Vector3.one * (_mapMounted ? .85f : .92f);
                inst.transform.localPosition = _mapMounted ? new Vector3(0,1.02f,-.05f) : Vector3.zero;
                if (_mapMounted)
                {
                    var mount = Instantiate(horse, model, false);
                    mount.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    MarchHorse.Apply(mount, Stable.Breed(_state), Stable.Armor(_state), _state.player.stirrups, _state.player.bridle);
                    _mapHorse = mount.AddComponent<WarHorseVisual>();
                    _mapHorse.Init();
                    appearance.SetRider(true);
                    _marchRider = inst.transform;
                    _marchHips = WarHorseVisual.FindRiderHips(_playerAnim);
                }
                _playerAnimState = "";
            }
            GameObject pRing = CreateRingMesh("PlayerRing", playerRoot.transform, 0.68f, 0.92f, _ringMatGold);
            pRing.transform.localPosition = Vector3.up * 0.08f;
            _playerRing = pRing.transform;
            _playerPiece = playerRoot.transform;

            // 3. 8 Mounted AI Lord chess pieces (WarHorse + Rider + Waving Faction Banner + Disc Plinth + Dust)
            GameObject horsePrefab = Resources.Load<GameObject>("HorsePro/ProWarHorse") ?? Resources.Load<GameObject>("Architecture/WarHorse");
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData lord = _state.officers[i];
                var lRoot = new GameObject("Lord_" + lord.id);
                lRoot.transform.SetParent(_dynamicRoot, false);
                var body = new GameObject("Body").transform;
                body.SetParent(lRoot.transform, false);
                // Calibrated to ~72% of average village house height for crisp miniature diorama scale
                bool mounted = horsePrefab != null;
                if (mounted)
                {
                    var hm = Instantiate(horsePrefab, body, false);
                    hm.transform.localScale = Vector3.one * 0.78f;
                    var hAnim = hm.GetComponentInChildren<Animator>(true);
                    if (hAnim != null) { hAnim.applyRootMotion = false; }
                }
                if (soldierMarkerPrefab != null)
                {
                    GameObject inst = Instantiate(soldierMarkerPrefab, body, false);
                    inst.transform.localScale = Vector3.one * (mounted ? 0.68f : 0.90f);
                    inst.transform.localPosition = mounted ? new Vector3(0f, 0.78f, -0.04f) : Vector3.zero;
                    RegisterMarcher(lRoot.transform, inst, i);
                }
                Material lm = TrackMat(MakeFactionMat(lord.faction));
                CreateDiscPlinth("ShadowDisc", lRoot.transform, 0.78f, new Color(0.06f, 0.08f, 0.12f, 0.55f));
                GameObject lRing = CreateRingMesh("LordRing", lRoot.transform, 0.66f, 0.84f, lm);
                lRing.transform.localPosition = Vector3.up * 0.07f;
                AttachWavingBanner(lRoot.transform, lm, 1.85f, 0.66f);
                AttachMarchDust(lRoot.transform);
                _lordPieces[lord.id] = lRoot.transform;
            }

            // 4. Bandit warband chess pieces (Mounted Raider + Waving Amber Banner + Shadow Disc + Dust)
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                EnemyParty e = _state.enemies[i];
                var bRoot = new GameObject("Bandit_" + e.id);
                bRoot.transform.SetParent(_dynamicRoot, false);
                var body = new GameObject("Body").transform;
                body.SetParent(bRoot.transform, false);
                bool mounted = horsePrefab != null;
                if (mounted)
                {
                    var hm = Instantiate(horsePrefab, body, false);
                    hm.transform.localScale = Vector3.one * 0.72f;
                }
                if (soldierMarkerPrefab != null)
                {
                    GameObject s = Instantiate(soldierMarkerPrefab, body, false);
                    s.transform.localScale = Vector3.one * (mounted ? 0.64f : 0.86f);
                    s.transform.localPosition = mounted ? new Vector3(0f, 0.72f, -0.04f) : Vector3.zero;
                    RegisterMarcher(bRoot.transform, s, i + 10);
                }
                else if (tentPrefab != null)
                {
                    GameObject t = Instantiate(tentPrefab, body, false);
                    t.transform.localScale = Vector3.one * 0.30f;
                }
                Material bm = TrackMat(MakeFactionMat(FactionId.Bandit));
                CreateDiscPlinth("ShadowDisc", bRoot.transform, 0.74f, new Color(0.10f, 0.06f, 0.04f, 0.55f));
                GameObject bRing = CreateRingMesh("BanditRing", bRoot.transform, 0.62f, 0.80f, bm);
                bRing.transform.localPosition = Vector3.up * 0.07f;
                AttachWavingBanner(bRoot.transform, bm, 1.75f, 0.62f);
                AttachMarchDust(bRoot.transform);
                _banditPieces[e.id] = bRoot.transform;
            }

            // 5. March route line
            var lineGo = new GameObject("MarchRoute");
            lineGo.transform.SetParent(_dynamicRoot, false);
            _routeLine = lineGo.AddComponent<LineRenderer>();
            _routeLine.sharedMaterial = _routeMat;
            _routeLine.startWidth = 0.20f;
            _routeLine.endWidth = 0.14f;
            _routeLine.numCapVertices = 4;
            _routeLine.positionCount = 0;
            _routeLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _routeLine.receiveShadows = false;
        }

        private Material MakeFactionMat(FactionId faction)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = flagMatTemplate != null ? new Material(flagMatTemplate) : new Material(sh);
            m.enableInstancing = false;
            Color c = CampaignCatalog.FactionColor(faction);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.22f);
            if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
            return m;
        }

        public static Transform BuildCityCluster(
            Transform parent, CityData city, int index,
            GameObject fortPrefab, GameObject housePrefab, GameObject gatePrefab, Material stoneMat)
        {
            var root = new GameObject("City_" + city.id).transform;
            root.SetParent(parent, false);
            float wx = CampaignReliefMath.ToWorldX(city.x);
            float wz = CampaignReliefMath.ToWorldZ(city.y);
            float wy = 6f * CampaignReliefMath.Unit;
            root.position = new Vector3(wx, wy, wz);
            float yaw = (((index * 7) % 5) - 2) * 6.5f + 7f;
            root.rotation = Quaternion.Euler(0f, yaw, 0f);

            float sz = city.kind switch
            {
                SettlementKind.City => 1.48f,
                SettlementKind.Castle => 1.15f,
                SettlementKind.Village => 0.88f,
                SettlementKind.Relic => 1.12f,
                _ => 1.08f
            };

            // Soft circular warm limestone hilltop terrace (replaces harsh gray concrete square!)
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = "Plinth";
            if (Application.isPlaying) Destroy(pad.GetComponent<Collider>());
            else DestroyImmediate(pad.GetComponent<Collider>());
            pad.transform.SetParent(root, false);
            pad.transform.localPosition = new Vector3(0f, -0.09f, 0f);
            pad.transform.localScale = new Vector3(3.15f * sz, 0.12f, 2.85f * sz);
            if (stoneMat != null) pad.GetComponent<Renderer>().sharedMaterial = stoneMat;

            void Spawn(GameObject prefab, Vector3 lp, float lyaw, float lscale)
            {
                if (prefab == null) return;
                GameObject g = Instantiate(prefab, root);
                g.transform.localPosition = lp * sz;
                g.transform.localRotation = Quaternion.Euler(0f, lyaw, 0f);
                g.transform.localScale = Vector3.one * (lscale * sz);
            }

            if (city.kind == SettlementKind.City)
            {
                Spawn(fortPrefab, new Vector3(0f, 0.04f, 0.25f), 0f, 0.135f);
                Spawn(gatePrefab, new Vector3(0f, 0.04f, -1.05f), 0f, 0.088f);
                Spawn(housePrefab, new Vector3(-0.92f, 0.04f, -0.18f), 88f, 0.115f);
                Spawn(housePrefab, new Vector3(0.92f, 0.04f, -0.15f), -90f, 0.115f);
                Spawn(housePrefab, new Vector3(-0.68f, 0.04f, 0.78f), 4f, 0.105f);
                Spawn(housePrefab, new Vector3(0.72f, 0.04f, 0.76f), -6f, 0.105f);
            }
            else if (city.kind == SettlementKind.Castle)
            {
                Spawn(fortPrefab, new Vector3(0f, 0.04f, 0.10f), 0f, 0.145f);
                Spawn(gatePrefab, new Vector3(0f, 0.04f, -0.88f), 0f, 0.095f);
            }
            else if (city.kind == SettlementKind.Village)
            {
                Spawn(housePrefab, new Vector3(-0.65f, 0.04f, 0.12f), 24f, 0.145f);
                Spawn(housePrefab, new Vector3(0.68f, 0.04f, -0.22f), -38f, 0.135f);
                Spawn(housePrefab, new Vector3(0.08f, 0.04f, 0.75f), 12f, 0.125f);
            }
            else // Relic obelisk (low-magic landmark)
            {
                var monolith = GameObject.CreatePrimitive(PrimitiveType.Cube);
                monolith.name = "RelicObelisk";
                if (Application.isPlaying) Destroy(monolith.GetComponent<Collider>());
                else DestroyImmediate(monolith.GetComponent<Collider>());
                monolith.transform.SetParent(root, false);
                monolith.transform.localPosition = new Vector3(0f, 1.35f * sz, 0f);
                monolith.transform.localScale = new Vector3(0.42f * sz, 2.7f * sz, 0.42f * sz);
                monolith.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
                if (stoneMat != null) monolith.GetComponent<Renderer>().sharedMaterial = stoneMat;
            }
            return root;
        }

        public static GameObject CreateRingMesh(string name, Transform parent, float innerR, float outerR, Material mat)
        {
            const int segs = 32;
            var verts = new Vector3[segs * 2];
            var norms = new Vector3[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                verts[i * 2] = new Vector3(ca * innerR, 0f, sa * innerR);
                verts[i * 2 + 1] = new Vector3(ca * outerR, 0f, sa * outerR);
                norms[i * 2] = Vector3.up;
                norms[i * 2 + 1] = Vector3.up;
                int n = (i + 1) % segs;
                int t = i * 6;
                tris[t] = i * 2;
                tris[t + 1] = n * 2 + 1;
                tris[t + 2] = i * 2 + 1;
                tris[t + 3] = i * 2;
                tris[t + 4] = n * 2;
                tris[t + 5] = n * 2 + 1;
            }
            var mesh = new Mesh { name = name };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.triangles = tris;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private void RegisterMarcher(Transform marker, GameObject model, int index)
        {
            var animator = model.GetComponentInChildren<Animator>(true);
            if (!animator || !animator.runtimeAnimatorController) return;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            if (!animator.HasState(0, Animator.StringToHash("idle")) || !animator.HasState(0, Animator.StringToHash("walk"))) return;
            animator.Play("idle", 0, Mathf.Repeat(index * .17f, 1));
            _marchers[marker] = animator;
        }

        private void CreateDiscPlinth(string name, Transform parent, float radius, Color col)
        {
            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = name;
            SafeDestroy(disc.GetComponent<Collider>());
            disc.transform.SetParent(parent, false);
            disc.transform.localPosition = new Vector3(0f, 0.025f, 0f);
            disc.transform.localScale = new Vector3(radius * 2f, 0.025f, radius * 2f);
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var m = TrackMat(new Material(unlit) { enableInstancing = false });
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            else m.color = col;
            var r = disc.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private void AttachWavingBanner(Transform parent, Material flagMat, float poleTopY, float size)
        {
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "StandardPole";
            SafeDestroy(pole.GetComponent<Collider>());
            pole.transform.SetParent(parent, false);
            pole.transform.localPosition = new Vector3(0.32f, poleTopY * 0.5f, -0.18f);
            pole.transform.localScale = new Vector3(0.055f, poleTopY * 0.5f, 0.055f);
            if (timberMat != null) pole.GetComponent<Renderer>().sharedMaterial = timberMat;

            var pivot = new GameObject("WavingFlag").transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = new Vector3(0.32f, poleTopY - size * 0.34f, -0.18f);

            var cloth = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SafeDestroy(cloth.GetComponent<Collider>());
            cloth.transform.SetParent(pivot, false);
            cloth.transform.localPosition = new Vector3(size * 0.45f, 0f, 0f);
            cloth.transform.localScale = new Vector3(size * 0.90f, size * 0.56f, 0.045f);
            cloth.GetComponent<Renderer>().sharedMaterial = flagMat;
            _wavingFlags[parent] = pivot;
        }

        private void AttachMarchDust(Transform parent)
        {
            var go = new GameObject("MarchDust");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.12f, -0.25f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1.0f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.36f);
            main.startColor = new Color(0.84f, 0.76f, 0.60f, 0.45f);
            main.maxParticles = 12;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 8f;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 0.05f));
            var pr = go.GetComponent<ParticleSystemRenderer>();
            Shader sh = Shader.Find("Sprites/Default");
            var m = TrackMat(new Material(sh) { enableInstancing = false });
            m.color = new Color(0.84f, 0.76f, 0.60f, 0.42f);
            pr.sharedMaterial = m;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pr.receiveShadows = false;
            _marchDust[parent] = ps;
        }

        private void MoveMarker(Transform marker, Vector3 target, float dt)
        {
            Vector3 travel = target - marker.position;
            travel.y = 0;
            bool moving = dt > 0 && travel.sqrMagnitude > .000001f;
            marker.position = target;
            if (moving)
                marker.rotation = Quaternion.Slerp(marker.rotation, Quaternion.LookRotation(travel), 1f - Mathf.Exp(-10f * dt));

            // Subtle hoofbeat vertical bounce while marching (gives lively miniature chess-piece motion!)
            Transform body = marker.Find("Body");
            if (body != null)
            {
                float bob = moving ? Mathf.Abs(Mathf.Sin(Time.time * 9.5f + (marker.name.GetHashCode() & 0xFF) * 0.31f)) * 0.11f : 0f;
                body.localPosition = new Vector3(0f, bob, 0f);
            }

            if (_marchDust.TryGetValue(marker, out var ps) && ps != null)
            {
                if (moving && !ps.isPlaying) ps.Play();
                else if (!moving && ps.isPlaying) ps.Stop();
            }

            if (!_marchers.TryGetValue(marker, out var anim)) return;
            if (moving ? _walking.Add(marker) : _walking.Remove(marker))
                anim.CrossFadeInFixedTime(moving ? "walk" : "idle", .14f, 0);
        }

        private bool HasPlayerMotion(string state) => _playerAnim && _playerAnim.runtimeAnimatorController &&
            _playerAnim.HasState(0, Animator.StringToHash(state));

        private void UpdateMarchPose()
        {
            if (!_playerAnim || !_playerAnim.runtimeAnimatorController) return;
            float speed = _marchSpeed < .35f ? 0 : _marchSpeed;
            string state = speed > 0 ? "walk" : "idle";
            if (_mapMounted)
            {
                _mapHorse.UpdatePose(speed, 0, 0, false);
                state = WarHorseVisual.RiderGait(speed);
                if (!HasPlayerMotion(state)) state = "ride_walk";
                float stride = speed > 9.5f ? 11.5f : speed > 3.2f ? 6.5f : 3.4f;
                _playerAnim.speed = speed == 0 ? 1 : Mathf.Clamp(speed / stride, .7f, 1.5f);
            }
            if (_playerAnimState == state || !HasPlayerMotion(state)) return;
            if (_playerAnimState.Length == 0) _playerAnim.Play(state, 0, 0);
            else _playerAnim.CrossFadeInFixedTime(state, .14f, 0);
            _playerAnimState = state;
        }

        public void SyncActors(bool playerMoving, float dt)
        {
            if (!_built && _state == null) return;

            // Player position (offset slightly outside a city when standing right on it)
            Vector2 current = new(_state.player.x, _state.player.y);
            Vector2 delta = current - _lastPlayerPosition;
            _lastPlayerPosition = current;
            Vector2 pMap = MarkerMapPos(current.x, current.y, true);
            if (_playerPiece)
            {
                var world = CampaignReliefMath.ToWorldPos(_state, pMap.x, pMap.y, .04f);
                if (reliefCollider && reliefCollider.Raycast(new Ray(world + Vector3.up * 12f, Vector3.down), out var contact, 24f))
                    world.y = Mathf.Max(.26f, contact.point.y + .008f);
                _playerPiece.position = world;
                var direction = new Vector3(delta.x, 0, -delta.y / CampaignReliefMath.Tilt);
                if (playerMoving && dt > 0 && direction.sqrMagnitude > .000001f)
                    _playerPiece.rotation = Quaternion.Slerp(_playerPiece.rotation, Quaternion.LookRotation(direction), 1f - Mathf.Exp(-14f * dt));
                float speed = playerMoving && dt > 0 ? direction.magnitude * CampaignReliefMath.Unit / (dt * .85f) : 0;
                _marchSpeed = playerMoving ? Mathf.Lerp(_marchSpeed, Mathf.Min(speed, 12f), 1 - Mathf.Exp(-12f * dt)) : 0;
                if (playerMoving && CampaignReliefMath.WaterSdf(pMap.x, pMap.y) < 3.5f && Time.frameCount % 18 == 0)
                    WorldMapRippleController.SpawnRipple(new Vector2(world.x, world.z), 0.75f);
            }
            if (_playerRing && dt > 0f) _playerRing.Rotate(0f, 38f * dt, 0f, Space.Self);
            UpdateMarchPose();

            // Cities banner colors & festivals
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData city = _state.cities[i];
                if (_cityFlagRenderers.TryGetValue(city.id, out Renderer[] rs) && rs != null)
                {
                    Color c = CampaignCatalog.FactionColor(city.faction);
                    for (int r = 0; r < rs.Length; r++)
                    {
                        if (rs[r] != null && rs[r].sharedMaterial != null && rs[r].sharedMaterial.HasProperty("_BaseColor"))
                            rs[r].sharedMaterial.SetColor("_BaseColor", c);
                    }
                }
                if (_cityFestivalGlows.TryGetValue(city.id, out GameObject halo) && halo != null)
                {
                    halo.SetActive(city.festival > 0);
                }
            }

            // Animate all waving faction standards smoothly in the breeze!
            foreach (var kv in _wavingFlags)
            {
                if (kv.Value == null) continue;
                float phase = kv.Key.position.x * 0.45f + kv.Key.position.z * 0.32f;
                float yaw = Mathf.Sin(Time.time * 3.6f + phase) * 14f;
                float roll = Mathf.Cos(Time.time * 2.8f + phase * 1.3f) * 4f;
                kv.Value.localRotation = Quaternion.Euler(0f, yaw, roll);
            }

            // Lords (raycast grounded onto dry land/bridges, never submerged!)
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData lord = _state.officers[i];
                if (!_lordPieces.TryGetValue(lord.id, out Transform tr) || tr == null) continue;
                bool active = lord.recovery <= 0;
                tr.gameObject.SetActive(active);
                if (!active) continue;
                Vector2 lm = MarkerMapPos(lord.x, lord.y, true);
                Vector3 lw = CampaignReliefMath.ToWorldPos(_state, lm.x, lm.y, 0.04f);
                if (reliefCollider && reliefCollider.Raycast(new Ray(lw + Vector3.up * 20f, Vector3.down), out var lHit, 40f))
                    lw.y = Mathf.Max(0.28f, lHit.point.y + 0.02f);
                MoveMarker(tr, lw, dt);
            }

            // Bandits (raycast grounded onto dry land/bridges, never submerged!)
            foreach (var kv in _banditPieces)
            {
                EnemyParty e = null;
                foreach (var enemy in _state.enemies)
                    if (enemy.id == kv.Key) { e = enemy; break; }
                if (kv.Value == null) continue;
                kv.Value.gameObject.SetActive(e != null);
                if (e != null)
                {
                    var target = CampaignReliefMath.ToWorldPos(_state, e.x, e.y, .04f);
                    if (reliefCollider && reliefCollider.Raycast(new Ray(target + Vector3.up * 20f, Vector3.down), out var bHit, 40f))
                        target.y = Mathf.Max(0.28f, bHit.point.y + 0.02f);
                    if (_marchers.ContainsKey(kv.Value)) MoveMarker(kv.Value, target, dt);
                    else kv.Value.position = target;
                }
            }
        }

        public void SetRouteCorners(System.Collections.Generic.List<Vector3> worldCorners, int startIndex = 0)
        {
            if (_routeLine == null) return;
            if (worldCorners == null || startIndex >= worldCorners.Count)
            {
                _routeLine.positionCount = 0;
                return;
            }
            int count = worldCorners.Count - startIndex;
            _routeLine.positionCount = count;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = worldCorners[startIndex + i];
                _routeLine.SetPosition(i, new Vector3(p.x, Mathf.Max(0.28f, p.y) + 0.14f, p.z));
            }
        }

        public void SetRoute(Vector2? targetMap)
        {
            if (_routeLine == null || _state == null) return;
            if (!targetMap.HasValue)
            {
                _routeLine.positionCount = 0;
                return;
            }
            Vector2 a = MarkerMapPos(_state.player.x, _state.player.y, true);
            Vector2 b = targetMap.Value;
            float dist = Vector2.Distance(a, b);
            int samples = Mathf.Clamp(Mathf.CeilToInt(dist / 16f) + 1, 2, 48);
            _routeLine.positionCount = samples;
            for (int i = 0; i < samples; i++)
            {
                Vector2 p = Vector2.Lerp(a, b, i / (float)(samples - 1));
                _routeLine.SetPosition(i, CampaignReliefMath.ToWorldPos(_state, p.x, p.y, 1.8f));
            }
        }

        public Vector2 MarkerMapPos(float x, float y, bool offsetIfInCity)
        {
            if (offsetIfInCity && _state != null)
            {
                float nearest = 80f;
                for (int i = 0; i < _state.cities.Count; i++)
                {
                    float distance = CampaignRules.Distance(x, y, _state.cities[i].x, _state.cities[i].y);
                    nearest = Mathf.Min(nearest, distance);
                }
                return new Vector2(x, y) + new Vector2(42f,18f) * (1f - Mathf.SmoothStep(0,1,nearest / 80f));
            }
            return new Vector2(x, y);
        }

        public void PanByScreenDelta(Vector2 deltaPixels)
        {
            if (mapCamera == null || Screen.height <= 0) return;
            float worldPerPixel = (BaseOrthoHalfHeight * 2f / _zoom) / Screen.height;
            float dxMap = -deltaPixels.x * worldPerPixel / CampaignReliefMath.Unit;
            float dyMap = deltaPixels.y * worldPerPixel * _panScale / CampaignReliefMath.Unit;
            _center.x += dxMap;
            _center.y += dyMap;
            ApplyCamera();
        }

        public void PanByMapDelta(Vector2 deltaMap)
        {
            _center += deltaMap;
            ApplyCamera();
        }

        public void SetZoom(float newZoom, Vector2? focusMap = null)
        {
            float clamped = Mathf.Clamp(newZoom, MinZoom, MaxZoom);
            if (focusMap.HasValue && Mathf.Abs(clamped - _zoom) > 0.0001f)
            {
                float ratio = 1f - _zoom / clamped;
                _center = Vector2.Lerp(_center, focusMap.Value, ratio);
            }
            _zoom = clamped;
            ApplyCamera();
        }

        public void FocusOn(Vector2 mapPos, float? zoom = null)
        {
            _center = mapPos;
            if (zoom.HasValue) _zoom = Mathf.Clamp(zoom.Value, MinZoom, MaxZoom);
            ApplyCamera();
        }

        public void ResetView()
        {
            _center = new Vector2(CampaignConstants.MapCenterX, CampaignConstants.MapCenterY);
            _zoom = 0.85f;
            ApplyCamera();
        }

        public void FollowPlayerIfNearEdge()
        {
            if (_state == null || _zoom <= 1.02f || mapCamera == null) return;
            Vector3 sp = mapCamera.WorldToViewportPoint(CampaignReliefMath.ToWorldPos(_state, _state.player.x, _state.player.y, 1f));
            if (sp.x < 0.22f || sp.x > 0.78f || sp.y < 0.24f || sp.y > 0.76f)
            {
                _center = Vector2.Lerp(_center, new Vector2(_state.player.x, _state.player.y), 0.10f);
                ApplyCamera();
            }
        }

        public void ApplyCamera()
        {
            if (mapCamera == null) return;
            float halfW = CampaignConstants.MapCenterX / _zoom;
            float halfH = CampaignConstants.MapCenterY / _zoom;
            _center.x = Mathf.Clamp(_center.x, Mathf.Min(halfW, CampaignConstants.MapCenterX), Mathf.Max(CampaignConstants.MapWidth - halfW, CampaignConstants.MapCenterX));
            _center.y = Mathf.Clamp(_center.y, Mathf.Min(halfH, CampaignConstants.MapCenterY), Mathf.Max(CampaignConstants.MapHeight - halfH, CampaignConstants.MapCenterY));

            float wx = CampaignReliefMath.ToWorldX(_center.x);
            float wz = CampaignReliefMath.ToWorldZ(_center.y);
            float detail = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1f, MaxZoom, _zoom));
            float pitch = Mathf.Lerp(48f, 26f, detail);
            _panScale = CampaignReliefMath.Tilt / Mathf.Sin(pitch * Mathf.Deg2Rad);
            mapCamera.orthographic = false;
            mapCamera.fieldOfView = Mathf.Lerp(32f, 45f, detail);
            float distance = BaseOrthoHalfHeight / (_zoom * Mathf.Tan(mapCamera.fieldOfView * .5f * Mathf.Deg2Rad));
            float altitude = CampaignReliefMath.Floor(_state, _center.x, _center.y) * CampaignReliefMath.Unit;
            Vector3 focus = new(wx, Mathf.Lerp(.48f, altitude, detail), wz);
            Quaternion rotation = Quaternion.Euler(pitch, 0, 0);
            mapCamera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
        }

        public Vector3 ProjectToScreen(float mapX, float mapY, float extraHeight = 0f, bool offsetIfInCity = false)
        {
            if (mapCamera == null) return new Vector3(-999f, -999f, -1f);
            Vector2 p = MarkerMapPos(mapX, mapY, offsetIfInCity);
            return mapCamera.WorldToScreenPoint(CampaignReliefMath.ToWorldPos(_state, p.x, p.y, extraHeight));
        }

        public Vector2 ScreenToMapPoint(Vector2 screenPos)
        {
            if (mapCamera == null) return _center;
            Ray ray = mapCamera.ScreenPointToRay(screenPos);
            if (reliefCollider != null && reliefCollider.Raycast(ray, out RaycastHit hit, 800f))
            {
                return new Vector2(
                    Mathf.Clamp(CampaignReliefMath.ToMapX(hit.point.x), 24f, CampaignConstants.MapWidth - 24f),
                    Mathf.Clamp(CampaignReliefMath.ToMapY(hit.point.z), 48f, CampaignConstants.MapHeight - 48f));
            }
            var plane = new Plane(Vector3.up, new Vector3(0f, 6f * CampaignReliefMath.Unit, 0f));
            if (plane.Raycast(ray, out float enter))
            {
                Vector3 pt = ray.GetPoint(enter);
                return new Vector2(
                    Mathf.Clamp(CampaignReliefMath.ToMapX(pt.x), 24f, CampaignConstants.MapWidth - 24f),
                    Mathf.Clamp(CampaignReliefMath.ToMapY(pt.z), 48f, CampaignConstants.MapHeight - 48f));
            }
            return _center;
        }
    }
}
