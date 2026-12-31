using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Battle;
using RiverMarch.Mobile;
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
        public const float MinZoom = 0.56f;
        public const float MaxZoom = 4.6f;
        public const float StrategicZoomStart = 1.55f;
        public const float StrategicZoomFull = 0.74f;
        private static readonly int StrategicBlendShaderId = Shader.PropertyToID("_StrategicBlend");
        private static readonly int TerritoryMapShaderId = Shader.PropertyToID("_TerritoryMap");
        private static readonly Vector4 TerritoryBounds = new(-104f, -86f, 208f, 172f);

        private float _panScale = 1f;

        private CampaignState _state;
        private Vector2 _center = new(CampaignConstants.MapCenterX, CampaignConstants.MapCenterY);
        private float _zoom = 1.15f;
        private float _strategicBlend;
        private Texture2D _territoryTex;
        private Color32[] _territoryPixels;
        private int _lastTerritoryHash = int.MinValue;
        private readonly List<RealmTerritoryInfo> _realmInfos = new(6);

        public struct RealmTerritoryInfo
        {
            public int Bucket;
            public FactionId Faction;
            public bool IsPlayerIndependent;
            public string DisplayName;
            public Color FillColor;
            public Color LabelColor;
            public float MapX;
            public float MapY;
            public int SettlementCount;
            public int MajorCount;
        }

        private Transform _dynamicRoot;
        private Transform _playerPiece;
        private ModularHeroAppearance _playerAppearance;
        private Animator _playerAnim;
        private WarHorseVisual _mapHorse;
        private Transform _marchRider, _marchHips;
        private bool _mapMounted;
        private Vector2 _lastPlayerPosition;
        private float _marchSpeed;
        private string _playerAnimState = "";
        private Transform _playerRing;
        private LineRenderer _routeLine;

        private readonly SettlementScenery _scenery = new();
        private readonly Dictionary<string, (FactionId faction, Material material)> _cityColors = new();
        private readonly Dictionary<Transform, (WarHorseVisual horse, Transform rider, Transform hips)> _mountedMarchers = new();
        private readonly Dictionary<string, GameObject> _cityFestivalGlows = new();
        private readonly Dictionary<string, Transform> _lordPieces = new();
        private readonly Dictionary<Transform, Animator> _marchers = new();
        private readonly Dictionary<Transform, Transform> _wavingFlags = new();
        private readonly Dictionary<Transform, ParticleSystem> _marchDust = new();
        private readonly HashSet<Transform> _walking = new();
        private readonly Dictionary<string, Transform> _banditPieces = new();
        private readonly Dictionary<string, Transform> _traderPieces = new();
        private readonly Dictionary<string, Transform> _lairPieces = new();
        private readonly List<Material> _ownedMaterials = new();
        private Material _ringMatGold;
        private Material _ringMatCaravan;
        private Material _ringMatVillager;
        private Material _ringMatLair;
        private Material _routeMat;
        private Material _festivalMat;

        private bool _built;
        private readonly WorldMeadow _meadow = new();
        private GameObject _legacyDecor;

        public Camera MapCamera => mapCamera;
        public float Zoom => _zoom;
        public float StrategicBlend => _strategicBlend;
        public bool IsStrategicView => _strategicBlend >= 0.48f;
        public IReadOnlyList<RealmTerritoryInfo> RealmInfos => _realmInfos;
        public Vector2 Center => _center;
        public ModularHeroAppearance PlayerAppearance => _playerAppearance;

        public void RefreshPlayerEquipment()
        {
            if (_playerAppearance == null || _state == null) return;
            var recipe = ModularHeroRecipe.Load();
            LabGearVisualMap.ApplyCombatKitToRecipe(recipe, _state.worn);
            _playerAppearance.Apply(recipe);
        }

        public void SetPreviewState(CampaignState state)
        {
            _state = state;
            if (mapCamera == null) mapCamera = Camera.main;
            EnsureTerritoryTexture(force: true);
        }

        public void Initialize(CampaignState state)
        {
            _state = state;
            if (mapCamera == null) mapCamera = Camera.main;
            if (mapCamera != null)
            {
                mapCamera.orthographic = false;
                mapCamera.nearClipPlane = 1f;
                mapCamera.farClipPlane = 640f;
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
            if (!_built)
            {
                _scenery.Initialize();
                if (hasStaticDecor) ThinRoadsideCanopy(staticDecor.transform);
                CreateRuntimeMaterials();
            }
            BuildDynamicActors();
            EnsureTerritoryTexture(force: true);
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
            foreach (var pair in _mountedMarchers)
            {
                var piece = pair.Value;
                if (piece.horse && piece.horse.gameObject.activeInHierarchy)
                    piece.horse.AlignRider(piece.rider, piece.hips);
            }
        }

        private void OnDestroy()
        {
            Shader.SetGlobalFloat(StrategicBlendShaderId, 0f);
            if (_territoryTex != null) Destroy(_territoryTex);
            _territoryTex = null;
            _meadow.Dispose();
            _scenery.Dispose();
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

        private void ThinRoadsideCanopy(Transform decor)
        {
            foreach (Transform child in decor)
            {
                string name = child.name;
                if (!name.Contains("Tree") && !name.Contains("Birch") && !name.Contains("Bamboo") &&
                    !name.Contains("Cactus") && !name.Contains("Bush")) continue;
                Vector3 p = child.position;
                float road = CampaignReliefMath.RoadDistance(_state, CampaignReliefMath.ToMapX(p.x), CampaignReliefMath.ToMapY(p.z));
                float size = Mathf.Lerp(.62f, .98f, Mathf.PerlinNoise(p.x * .31f + 37, p.z * .31f + 11));
                size *= Mathf.Lerp(.49f, 1f, Mathf.InverseLerp(10f, 34f, road));
                child.localScale = Vector3.Scale(child.localScale, new Vector3(size * 1.11f, size, size * 1.11f));
            }
        }

        private void CreateRuntimeMaterials()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _ringMatGold = TrackMat(new Material(unlit) { enableInstancing = false });
            _ringMatGold.SetColor("_BaseColor", new Color(1.0f, 0.84f, 0.34f, 1f));

            _ringMatCaravan = TrackMat(new Material(unlit) { enableInstancing = false });
            _ringMatCaravan.SetColor("_BaseColor", new Color(0.95f, 0.68f, 0.24f, 1f));

            _ringMatVillager = TrackMat(new Material(unlit) { enableInstancing = false });
            _ringMatVillager.SetColor("_BaseColor", new Color(0.45f, 0.82f, 0.52f, 1f));

            _ringMatLair = TrackMat(new Material(unlit) { enableInstancing = false });
            _ringMatLair.SetColor("_BaseColor", new Color(0.84f, 0.20f, 0.16f, 1f));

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
            _cityColors.Clear();
            _mountedMarchers.Clear();
            _cityFestivalGlows.Clear();
            _lordPieces.Clear();
            _marchers.Clear();
            _wavingFlags.Clear();
            _marchDust.Clear();
            _walking.Clear();
            _banditPieces.Clear();
            _traderPieces.Clear();
            _lairPieces.Clear();

            // 1. 12 Cities (faction banners & optional festival rings overlayed onto static city geometry)
            GameObject staticCities = GameObject.Find("WorldMapCities");
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData city = _state.cities[i];

                Transform cityNode = staticCities != null ? staticCities.transform.Find("City_" + city.id) : null;
                if (cityNode == null)
                {
                    cityNode = BuildCityCluster(_dynamicRoot, city, i, cityFortPrefab, cityHousePrefab, gatehousePrefab, cityStoneMat);
                }

                float radius = city.kind switch
                {
                    SettlementKind.City => 2.64f,
                    SettlementKind.Castle => 1.89f,
                    SettlementKind.Relic => 1.79f,
                    _ => 1.45f
                };
                Vector3 wp = cityNode.position;
                _scenery.Dress(cityNode, city.kind, radius);
                Material color = TrackMat(MakeFactionMat(city.faction));
                _cityColors[city.id] = (city.faction, color);
                if (city.kind != SettlementKind.Relic)
                {
                    var standard = new GameObject("Standard_" + city.id).transform;
                    standard.SetParent(_dynamicRoot, false);
                    standard.position = wp + cityNode.rotation * new Vector3(-.50f * radius, 0, -.68f * radius);
                    AttachWavingBanner(standard, color, radius * 1.23f, radius * .47f);
                }

                float innerR = radius * 1.055f;
                GameObject terrRing = CreateRingMesh("Territory_" + city.id, _dynamicRoot, innerR, innerR + .094f, color);
                terrRing.transform.position = wp + Vector3.up * .085f;

                // Festival / Relic glow halo
                float haloR = innerR + .15f;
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
            var custom = ResourceCache.Load<GameObject>("ModularHero/CustomHero");
            var fallback = generalPrefabs != null && generalPrefabs.Length > 0
                ? generalPrefabs[Mathf.Clamp(off.GeneralPrefabIndex, 0, generalPrefabs.Length - 1)]
                : soldierMarkerPrefab;
            var source = custom ? custom : fallback;
            _playerAppearance = null;
            _lastPlayerPosition = new Vector2(_state.player.x, _state.player.y);
            if (source)
            {
                var inst = Instantiate(source, model, false);
                inst.transform.localRotation = Quaternion.identity;
                var appearance = inst.GetComponent<ModularHeroAppearance>();
                _playerAppearance = appearance;
                if (appearance)
                {
                    var recipe = ModularHeroRecipe.Load();
                    LabGearVisualMap.ApplyCombatKitToRecipe(recipe, _state.worn);
                    appearance.Apply(recipe);
                }
                foreach (var trail in inst.GetComponentsInChildren<TrailRenderer>(true)) trail.emitting = false;
                _playerAnim = inst.GetComponentInChildren<Animator>(true);
                if (_playerAnim) _playerAnim.applyRootMotion = false;
                var horse = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? ResourceCache.Load<GameObject>("Architecture/WarHorse");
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
                    _mapHorse.ApplyMountAppearance(EquipmentCatalog.FindMount(LabGearVisualMap.MountIdForBreed(Stable.Breed(_state))),
                        LabGearVisualMap.HorseArmorTierForLab(Stable.Armor(_state)));
                    appearance.SetRider(true);
                    _marchRider = inst.transform;
                    _marchHips = WarHorseVisual.FindRiderHips(_playerAnim);
                }
                _playerAnimState = "";
            }
            GameObject pRing = CreateRingMesh("PlayerRing", playerRoot.transform, 0.76f, 0.91f, _ringMatGold);
            pRing.transform.localPosition = Vector3.up * 0.08f;
            _playerRing = pRing.transform;
            _playerPiece = playerRoot.transform;

            // Share the battlefield skeleton and animated seat with the player's march model.
            var retainer = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Rider");
            var raider = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Raider");
            GameObject horsePrefab = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? ResourceCache.Load<GameObject>("Architecture/WarHorse");
            for (int i = 0; i < _state.officers.Count; i++)
            {
                SpawnLordPiece(_state.officers[i], i, custom, retainer, horsePrefab);
            }

            // Smaller bands share the same gait at a slightly smaller map scale.
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                SpawnBanditPiece(_state.enemies[i], i, raider, horsePrefab);
            }

            // 4b. Living Trade Parties (NPC Caravans, Villager Convoys, Player Clan Caravans)
            if (_state.traders != null)
            {
                for (int i = 0; i < _state.traders.Count; i++)
                    SpawnTraderPiece(_state.traders[i], i, retainer, horsePrefab);
            }

            // 4c. Regional Bandit Lairs / Hideouts
            if (_state.lairs != null)
            {
                for (int i = 0; i < _state.lairs.Count; i++)
                    SpawnLairPiece(_state.lairs[i], i);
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

        private void SpawnLordPiece(LordData lord, int index, GameObject customPrefab = null, GameObject retainerPrefab = null, GameObject horsePrefab = null)
        {
            if (lord == null || _dynamicRoot == null || _lordPieces.ContainsKey(lord.id)) return;
            if (retainerPrefab == null) retainerPrefab = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Rider");
            if (horsePrefab == null) horsePrefab = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? ResourceCache.Load<GameObject>("Architecture/WarHorse");

            var lRoot = new GameObject("Lord_" + lord.id);
            lRoot.transform.SetParent(_dynamicRoot, false);
            float lordScale = lord.rank == LordRank.King ? .80f : (lord.rank == LordRank.Vizier ? .76f : .73f);

            // Use the lightweight pre-baked Rider uniform for the 36 miniature map lords instead of
            // cloning & destroying 36x 840-GameObject CustomHero prefabs on every WorldMap entry.
            CreateParty(lRoot.transform, retainerPrefab, horsePrefab, index, lordScale, lord.faction);
            Material lm = lord.isPlayerClanParty ? _ringMatGold : TrackMat(MakeFactionMat(lord.faction));
            GameObject lRing = CreateRingMesh("LordRing", lRoot.transform, .73f, .84f, lm);
            lRing.transform.localPosition = Vector3.up * 0.07f;
            AttachWavingBanner(lRoot.transform, lm, lord.rank == LordRank.King ? 2.15f : 1.85f, lord.rank == LordRank.King ? 0.78f : 0.66f);
            AttachMarchDust(lRoot.transform);
            _lordPieces[lord.id] = lRoot.transform;
        }

        private void SpawnTraderPiece(TraderPartyData trader, int index, GameObject retainerPrefab = null, GameObject horsePrefab = null)
        {
            if (trader == null || _dynamicRoot == null || _traderPieces.ContainsKey(trader.id)) return;
            if (retainerPrefab == null) retainerPrefab = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Rider");
            if (horsePrefab == null) horsePrefab = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? ResourceCache.Load<GameObject>("Architecture/WarHorse");

            var tRoot = new GameObject("Trader_" + trader.id);
            tRoot.transform.SetParent(_dynamicRoot, false);
            bool isVillager = trader.kind == TraderKind.VillagerConvoy;
            float scale = trader.kind == TraderKind.PlayerClanCaravan ? 0.68f : (isVillager ? 0.50f : 0.60f);
            CreateParty(tRoot.transform, retainerPrefab, isVillager ? null : horsePrefab, index + 40, scale, trader.faction);
            Material tm = trader.kind == TraderKind.PlayerClanCaravan
                ? _ringMatGold
                : (isVillager ? _ringMatVillager : _ringMatCaravan);
            GameObject tRing = CreateRingMesh("TraderRing", tRoot.transform, isVillager ? 0.50f : 0.60f, isVillager ? 0.59f : 0.70f, tm);
            tRing.transform.localPosition = Vector3.up * 0.06f;
            AttachWavingBanner(tRoot.transform, tm, isVillager ? 1.35f : 1.65f, isVillager ? 0.44f : 0.56f);
            AttachMarchDust(tRoot.transform);
            _traderPieces[trader.id] = tRoot.transform;
        }

        private void SpawnBanditPiece(EnemyParty e, int index, GameObject raiderPrefab = null, GameObject horsePrefab = null)
        {
            if (e == null || _dynamicRoot == null || _banditPieces.ContainsKey(e.id)) return;
            if (raiderPrefab == null) raiderPrefab = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Raider");
            if (horsePrefab == null) horsePrefab = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? ResourceCache.Load<GameObject>("Architecture/WarHorse");

            var bRoot = new GameObject("Bandit_" + e.id);
            bRoot.transform.SetParent(_dynamicRoot, false);
            bool mounted = e.banditKind == BanditArchetype.SteppeRaiders || e.banditKind == BanditArchetype.Deserters;
            float scale = e.banditKind == BanditArchetype.Deserters ? 0.72f : (e.banditKind == BanditArchetype.MountainBandits ? 0.70f : 0.64f);
            CreateParty(bRoot.transform, raiderPrefab, mounted ? horsePrefab : null, index + 10, scale, FactionId.Bandit);
            Material bm = e.banditKind == BanditArchetype.Deserters ? _ringMatLair : TrackMat(MakeFactionMat(FactionId.Bandit));
            GameObject bRing = CreateRingMesh("BanditRing", bRoot.transform, .66f, .77f, bm);
            bRing.transform.localPosition = Vector3.up * 0.07f;
            AttachWavingBanner(bRoot.transform, bm, 1.72f, 0.60f);
            AttachMarchDust(bRoot.transform);
            _banditPieces[e.id] = bRoot.transform;
        }

        private void SpawnLairPiece(BanditLairData lair, int index)
        {
            if (lair == null || _dynamicRoot == null || _lairPieces.ContainsKey(lair.id)) return;
            var root = new GameObject("Lair_" + lair.id).transform;
            root.SetParent(_dynamicRoot, false);
            Vector3 wp = CampaignReliefMath.ToWorldPos(_state, lair.x, lair.y, 0.04f);
            if (reliefCollider && reliefCollider.Raycast(new Ray(wp + Vector3.up * 20f, Vector3.down), out var hit, 40f))
                wp.y = Mathf.Max(0.28f, hit.point.y + 0.02f);
            root.position = wp;

            if (tentPrefab != null)
            {
                Vector3[] offsets = { new(-0.55f, 0f, 0.30f), new(0.55f, 0f, 0.25f), new(0f, 0f, -0.45f) };
                float[] yaws = { 28f, -34f, 175f };
                for (int t = 0; t < offsets.Length; t++)
                {
                    var inst = Instantiate(tentPrefab, root, false);
                    inst.transform.localPosition = offsets[t];
                    inst.transform.localRotation = Quaternion.Euler(0f, yaws[t] + index * 25f, 0f);
                    inst.transform.localScale = Vector3.one * 0.34f;
                }
            }
            GameObject ring = CreateRingMesh("LairRing", root, 1.05f, 1.24f, _ringMatLair);
            ring.transform.localPosition = Vector3.up * 0.08f;
            AttachWavingBanner(root, _ringMatLair, 2.05f, 0.72f);
            _lairPieces[lair.id] = root;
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

        private void CreateParty(Transform marker, GameObject uniform, GameObject horse, int index, float scale, FactionId faction)
        {
            var body = new GameObject("Body").transform;
            body.SetParent(marker, false);
            body.localScale = Vector3.one * scale;
            GameObject source = uniform ? uniform : soldierMarkerPrefab;
            if (!source)
            {
                if (tentPrefab) Instantiate(tentPrefab, body, false).transform.localScale = Vector3.one * .42f;
                return;
            }
            var model = Instantiate(source, body, false);
            model.SetActive(true);
            var anim = model.GetComponentInChildren<Animator>(true);
            if (!anim || !anim.runtimeAnimatorController) return;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            var hips = WarHorseVisual.FindRiderHips(anim);
            bool riding = horse && hips && anim.HasState(0, Animator.StringToHash("ride_idle"))
                && anim.HasState(0, Animator.StringToHash("ride_walk"));
            if (riding)
            {
                var mount = Instantiate(horse, body, false);
                mount.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                var visual = mount.AddComponent<WarHorseVisual>();
                visual.Init(crowdMount: true);
                visual.ApplyMountAppearance(EquipmentCatalog.FindMount(LabGearVisualMap.MountIdForBreed(index % 3)),
                    faction == FactionId.Bandit ? 1 : 3, CampaignCatalog.FactionColor(faction));
                visual.UpdatePose(0, 0, 0, false);
                model.transform.localPosition = new Vector3(0, 1.02f, -.05f);
                _mountedMarchers.Add(marker, (visual, model.transform, hips));
            }
            else if (!anim.HasState(0, Animator.StringToHash("idle")) || !anim.HasState(0, Animator.StringToHash("walk"))) return;
            anim.Play(riding ? "ride_idle" : "idle", 0, Mathf.Repeat(index * .17f, 1));
            _marchers[marker] = anim;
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

            var cloth = new GameObject("Cloth");
            cloth.transform.SetParent(pivot, false);
            cloth.transform.localScale = Vector3.one * size;
            cloth.AddComponent<MeshFilter>().sharedMesh = _scenery.Pennant();
            cloth.AddComponent<MeshRenderer>().sharedMaterial = flagMat;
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

            if (_marchDust.TryGetValue(marker, out var ps) && ps != null)
            {
                if (moving && !ps.isPlaying) ps.Play();
                else if (!moving && ps.isPlaying) ps.Stop();
            }

            if (!_marchers.TryGetValue(marker, out var anim)) return;
            if (!(moving ? _walking.Add(marker) : _walking.Remove(marker))) return;
            bool mounted = _mountedMarchers.TryGetValue(marker, out var mount);
            if (mounted) mount.horse.UpdatePose(moving ? 3f : 0f, 0, 0, false);
            string gait = mounted ? (moving ? "ride_walk" : "ride_idle") : (moving ? "walk" : "idle");
            anim.CrossFadeInFixedTime(gait, .14f, 0);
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

            // Cities banner colors & festivals + dynamic territory texture refresh if ownership changed
            EnsureTerritoryTexture(force: false);
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData city = _state.cities[i];
                if (_cityColors.TryGetValue(city.id, out var old) && old.faction != city.faction)
                {
                    old.material.color = CampaignCatalog.FactionColor(city.faction);
                    _cityColors[city.id] = (city.faction, old.material);
                }
                if (_cityFestivalGlows.TryGetValue(city.id, out GameObject halo) && halo != null)
                {
                    halo.SetActive(city.festival > 0 || city.kind == SettlementKind.Relic);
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

            // Lords & Player Clan Parties (auto-spawn/remove dynamic Clan Parties + raycast grounded!)
            var liveLordIds = new HashSet<string>();
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData lord = _state.officers[i];
                liveLordIds.Add(lord.id);
                if (!_lordPieces.TryGetValue(lord.id, out Transform tr) || tr == null)
                {
                    SpawnLordPiece(lord, i);
                    if (!_lordPieces.TryGetValue(lord.id, out tr) || tr == null) continue;
                }
                bool active = lord.recovery <= 0 && !lord.capturedByPlayer;
                tr.gameObject.SetActive(active);
                if (!active) continue;
                Vector2 lm = MarkerMapPos(lord.x, lord.y, true);
                Vector3 lw = CampaignReliefMath.ToWorldPos(_state, lm.x, lm.y, 0.04f);
                if (reliefCollider && reliefCollider.Raycast(new Ray(lw + Vector3.up * 20f, Vector3.down), out var lHit, 40f))
                    lw.y = Mathf.Max(0.28f, lHit.point.y + 0.02f);
                MoveMarker(tr, lw, dt);
            }
            if (_lordPieces.Count > liveLordIds.Count)
            {
                var stale = new List<string>();
                foreach (var kv in _lordPieces)
                    if (!liveLordIds.Contains(kv.Key)) stale.Add(kv.Key);
                for (int i = 0; i < stale.Count; i++)
                {
                    if (_lordPieces.TryGetValue(stale[i], out var tr) && tr != null)
                    {
                        _marchers.Remove(tr);
                        _mountedMarchers.Remove(tr);
                        Destroy(tr.gameObject);
                    }
                    _lordPieces.Remove(stale[i]);
                }
            }

            // Bandits (dynamically spawned/cleaned up + raycast grounded onto dry land!)
            var liveBanditIds = new HashSet<string>();
            if (_state.enemies != null)
            {
                for (int i = 0; i < _state.enemies.Count; i++)
                {
                    EnemyParty e = _state.enemies[i];
                    if (e == null) continue;
                    liveBanditIds.Add(e.id);
                    if (!_banditPieces.TryGetValue(e.id, out Transform tr) || tr == null)
                    {
                        SpawnBanditPiece(e, i);
                        if (!_banditPieces.TryGetValue(e.id, out tr) || tr == null) continue;
                    }
                    tr.gameObject.SetActive(true);
                    var target = CampaignReliefMath.ToWorldPos(_state, e.x, e.y, .04f);
                    if (reliefCollider && reliefCollider.Raycast(new Ray(target + Vector3.up * 20f, Vector3.down), out var bHit, 40f))
                        target.y = Mathf.Max(0.28f, bHit.point.y + 0.02f);
                    if (_marchers.ContainsKey(tr)) MoveMarker(tr, target, dt);
                    else tr.position = target;
                }
            }
            if (_banditPieces.Count > liveBanditIds.Count)
            {
                var staleB = new List<string>();
                foreach (var kv in _banditPieces)
                    if (!liveBanditIds.Contains(kv.Key)) staleB.Add(kv.Key);
                for (int i = 0; i < staleB.Count; i++)
                {
                    if (_banditPieces.TryGetValue(staleB[i], out var tr) && tr != null)
                    {
                        _marchers.Remove(tr);
                        _mountedMarchers.Remove(tr);
                        _wavingFlags.Remove(tr);
                        _marchDust.Remove(tr);
                        Destroy(tr.gameObject);
                    }
                    _banditPieces.Remove(staleB[i]);
                }
            }

            // Bandit Lairs (dynamically spawned/cleared)
            var liveLairIds = new HashSet<string>();
            if (_state.lairs != null)
            {
                for (int i = 0; i < _state.lairs.Count; i++)
                {
                    BanditLairData lair = _state.lairs[i];
                    if (lair == null) continue;
                    liveLairIds.Add(lair.id);
                    if (!_lairPieces.ContainsKey(lair.id) || _lairPieces[lair.id] == null)
                        SpawnLairPiece(lair, i);
                }
            }
            if (_lairPieces.Count > liveLairIds.Count)
            {
                var staleL = new List<string>();
                foreach (var kv in _lairPieces)
                    if (!liveLairIds.Contains(kv.Key)) staleL.Add(kv.Key);
                for (int i = 0; i < staleL.Count; i++)
                {
                    if (_lairPieces.TryGetValue(staleL[i], out var tr) && tr != null)
                    {
                        _wavingFlags.Remove(tr);
                        Destroy(tr.gameObject);
                    }
                    _lairPieces.Remove(staleL[i]);
                }
            }

            // Traders (NPC Caravans, Villager Convoys & Player Clan Caravans)
            var liveTraderIds = new HashSet<string>();
            if (_state.traders != null)
            {
                for (int i = 0; i < _state.traders.Count; i++)
                {
                    TraderPartyData trd = _state.traders[i];
                    if (trd == null) continue;
                    liveTraderIds.Add(trd.id);
                    if (!_traderPieces.TryGetValue(trd.id, out Transform tr) || tr == null)
                    {
                        SpawnTraderPiece(trd, i);
                        if (!_traderPieces.TryGetValue(trd.id, out tr) || tr == null) continue;
                    }
                    bool active = trd.recoveryDays <= 0;
                    tr.gameObject.SetActive(active);
                    if (!active) continue;
                    Vector2 tm = MarkerMapPos(trd.x, trd.y, true);
                    Vector3 tw = CampaignReliefMath.ToWorldPos(_state, tm.x, tm.y, 0.04f);
                    if (reliefCollider && reliefCollider.Raycast(new Ray(tw + Vector3.up * 20f, Vector3.down), out var tHit, 40f))
                        tw.y = Mathf.Max(0.28f, tHit.point.y + 0.02f);
                    MoveMarker(tr, tw, dt);
                }
            }
            if (_traderPieces.Count > liveTraderIds.Count)
            {
                var stale = new List<string>();
                foreach (var kv in _traderPieces)
                    if (!liveTraderIds.Contains(kv.Key)) stale.Add(kv.Key);
                for (int i = 0; i < stale.Count; i++)
                {
                    if (_traderPieces.TryGetValue(stale[i], out var tr) && tr != null)
                    {
                        _marchers.Remove(tr);
                        _mountedMarchers.Remove(tr);
                        _wavingFlags.Remove(tr);
                        _marchDust.Remove(tr);
                        Destroy(tr.gameObject);
                    }
                    _traderPieces.Remove(stale[i]);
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
            _zoom = 0.64f;
            ApplyCamera();
        }

        public void SetStrategicView(bool strategic)
        {
            if (strategic)
            {
                _center = new Vector2(CampaignConstants.MapCenterX, CampaignConstants.MapCenterY);
                _zoom = 0.64f;
            }
            else
            {
                if (_state != null) _center = new Vector2(_state.player.x, _state.player.y);
                _zoom = 2.15f;
            }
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
            float halfW = CampaignConstants.MapCenterX / Mathf.Max(0.82f, _zoom);
            float halfH = CampaignConstants.MapCenterY / Mathf.Max(0.82f, _zoom);
            _center.x = Mathf.Clamp(_center.x, Mathf.Min(halfW, CampaignConstants.MapCenterX), Mathf.Max(CampaignConstants.MapWidth - halfW, CampaignConstants.MapCenterX));
            _center.y = Mathf.Clamp(_center.y, Mathf.Min(halfH, CampaignConstants.MapCenterY), Mathf.Max(CampaignConstants.MapHeight - halfH, CampaignConstants.MapCenterY));

            float wx = CampaignReliefMath.ToWorldX(_center.x);
            float wz = CampaignReliefMath.ToWorldZ(_center.y);

            // Mount & Blade / Bannerlord dual-curve zoom:
            // - Close-up detail (1.40 .. 4.60): low cinematic 46° -> 26° pitch
            // - Zoomed-out strategic realm map (1.55 -> 0.56): smoothly elevates to 64° & blends Voronoi territory atlas!
            float detail = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.35f, MaxZoom, _zoom));
            _strategicBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StrategicZoomStart, StrategicZoomFull, _zoom));
            Shader.SetGlobalFloat(StrategicBlendShaderId, _strategicBlend);

            float pitch = Mathf.Lerp(46f, 26f, detail);
            pitch = Mathf.Lerp(pitch, 64f, _strategicBlend);
            _panScale = CampaignReliefMath.Tilt / Mathf.Sin(pitch * Mathf.Deg2Rad);
            mapCamera.orthographic = false;
            mapCamera.fieldOfView = Mathf.Lerp(Mathf.Lerp(33f, 45f, detail), 36f, _strategicBlend);
            mapCamera.farClipPlane = Mathf.Max(640f, 420f + _strategicBlend * 280f);
            float distance = BaseOrthoHalfHeight / (_zoom * Mathf.Tan(mapCamera.fieldOfView * .5f * Mathf.Deg2Rad));

            // Push horizon fog far back in zoomed-out strategic realm view so every faction territory stays vivid & crisp!
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Color.Lerp(new Color(.68f, .76f, .78f), new Color(.74f, .75f, .70f), _strategicBlend);
            RenderSettings.fogStartDistance = Mathf.Lerp(distance * .93f, distance * 2.10f, _strategicBlend);
            RenderSettings.fogEndDistance = Mathf.Lerp(distance * 1.69f + 71f, distance * 4.20f + 180f, _strategicBlend);
            float altitude = CampaignReliefMath.Floor(_state, _center.x, _center.y) * CampaignReliefMath.Unit;
            Vector3 focus = new(wx, Mathf.Lerp(.48f, altitude, detail), wz);
            Quaternion rotation = Quaternion.Euler(pitch, 0, 0);
            mapCamera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
        }

        private int ComputeTerritoryHash()
        {
            if (_state?.cities == null) return 0;
            unchecked
            {
                int h = 17;
                h = h * 31 + (_state.hasPledge ? (int)_state.pledge + 10 : 1);
                for (int i = 0; i < _state.cities.Count; i++)
                {
                    var c = _state.cities[i];
                    if (c == null || c.kind == SettlementKind.Relic) continue;
                    h = h * 31 + (int)c.faction;
                    h = h * 31 + (c.playerOwned ? 1 : 0);
                }
                return h;
            }
        }

        private static Color TerritoryFillColor(int bucket) => bucket switch
        {
            0 => new Color(0.24f, 0.52f, 0.88f, 1f), // 圣冠王国 (Royal Sapphire)
            1 => new Color(0.18f, 0.72f, 0.44f, 1f), // 曜石古帝国 (Emerald Jade)
            2 => new Color(0.86f, 0.28f, 0.24f, 1f), // 绯岚幕府 (Crimson Vermilion)
            3 => new Color(0.86f, 0.58f, 0.20f, 1f), // 霜牙氏族 (Nordic Amber)
            _ => new Color(0.92f, 0.76f, 0.26f, 1f), // 玩家自立势力 (Imperial Gold)
        };

        private static Color TerritoryLabelColor(int bucket) => bucket switch
        {
            0 => new Color(0.76f, 0.89f, 1.00f, 1f),
            1 => new Color(0.72f, 0.96f, 0.78f, 1f),
            2 => new Color(1.00f, 0.78f, 0.70f, 1f),
            3 => new Color(1.00f, 0.86f, 0.58f, 1f),
            _ => new Color(1.00f, 0.92f, 0.54f, 1f),
        };

        private string TerritoryRealmName(int bucket, int settlementCount) => bucket switch
        {
            0 => "圣 冠 王 国",
            1 => "曜 石 帝 国",
            2 => "绯 岚 幕 府",
            3 => "霜 牙 氏 族",
            _ => string.IsNullOrWhiteSpace(_state?.player?.name)
                ? (settlementCount >= 3 ? "自 立 王 朝" : "独 立 领 地")
                : (settlementCount >= 3 ? $"{_state.player.name} · 霸 业" : $"{_state.player.name}部")
        };

        private int ResolveCityBucket(CityData c)
        {
            if (c == null) return 0;
            if (CampaignRules.IsPlayerOwnedCity(_state, c) && !_state.hasPledge)
                return 4; // Independent player realm!
            return (int)c.faction;
        }

        /// <summary>
        /// Generates a 256x256 bilinear RGBA32 Voronoi territorial atlas texture in ~1ms:
        /// - RGB = faction cartographic fill hue
        /// - A   = smooth continuous border proximity (0 = interior, 0.15..0.55 = saturated inner band, >0.55 = crisp ink frontier!)
        /// Automatically rebuilds whenever any city changes hands or the player declares independence.
        /// </summary>
        public void EnsureTerritoryTexture(bool force)
        {
            if (_state?.cities == null || _state.cities.Count == 0) return;
            int hash = ComputeTerritoryHash();
            if (!force && hash == _lastTerritoryHash && _territoryTex != null) return;
            _lastTerritoryHash = hash;

            const int res = 256;
            if (_territoryTex == null)
            {
                _territoryTex = new Texture2D(res, res, TextureFormat.RGBA32, mipChain: false, linear: false)
                {
                    name = "WorldMapTerritoryAtlas",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                _territoryPixels = new Color32[res * res];
            }

            // Collect all territory-projecting settlements & compute weighted realm label centroids
            int count = _state.cities.Count;
            var sx = new float[count];
            var sz = new float[count];
            var sw = new float[count]; // distance multiplier (lower = larger territory influence)
            var sb = new int[count];
            int n = 0;

            var sumX = new float[5];
            var sumY = new float[5];
            var sumW = new float[5];
            var totalCnt = new int[5];
            var majorCnt = new int[5];

            for (int i = 0; i < count; i++)
            {
                var c = _state.cities[i];
                if (c == null || c.kind == SettlementKind.Relic) continue;
                int b = ResolveCityBucket(c);
                sx[n] = CampaignReliefMath.ToWorldX(c.x);
                sz[n] = CampaignReliefMath.ToWorldZ(c.y);
                sw[n] = c.kind switch
                {
                    SettlementKind.City => 0.92f,
                    SettlementKind.Castle => 1.06f,
                    _ => 1.24f
                };
                sb[n] = b;
                n++;

                float labelW = c.kind == SettlementKind.City ? 3.2f : (c.kind == SettlementKind.Castle ? 1.8f : 0.9f);
                sumX[b] += c.x * labelW;
                sumY[b] += c.y * labelW;
                sumW[b] += labelW;
                totalCnt[b]++;
                if (c.kind == SettlementKind.City || c.kind == SettlementKind.Castle) majorCnt[b]++;
            }

            _realmInfos.Clear();
            for (int b = 0; b < 5; b++)
            {
                if (totalCnt[b] == 0 || sumW[b] <= 0.001f) continue;
                _realmInfos.Add(new RealmTerritoryInfo
                {
                    Bucket = b,
                    Faction = b < 4 ? (FactionId)b : FactionId.Wei,
                    IsPlayerIndependent = b == 4,
                    DisplayName = TerritoryRealmName(b, totalCnt[b]),
                    FillColor = TerritoryFillColor(b),
                    LabelColor = TerritoryLabelColor(b),
                    MapX = sumX[b] / sumW[b],
                    MapY = sumY[b] / sumW[b],
                    SettlementCount = totalCnt[b],
                    MajorCount = majorCnt[b]
                });
            }

            var fillCols = new Color[5];
            for (int b = 0; b < 5; b++) fillCols[b] = TerritoryFillColor(b);

            float minX = TerritoryBounds.x;
            float minZ = TerritoryBounds.y;
            float spanX = TerritoryBounds.z;
            float spanZ = TerritoryBounds.w;
            float invRes = 1f / (res - 1);

            for (int py = 0; py < res; py++)
            {
                float vz = minZ + (py * invRes) * spanZ;
                int row = py * res;
                for (int px = 0; px < res; px++)
                {
                    float vx = minX + (px * invRes) * spanX;
                    // Gentle organic domain warp so faction borders meander naturally across hills & valleys
                    float wNoiseX = (Mathf.PerlinNoise(vx * 0.048f + 13.7f, vz * 0.048f + 5.3f) - 0.5f) * 5.2f;
                    float wNoiseZ = (Mathf.PerlinNoise(vx * 0.048f + 41.2f, vz * 0.048f + 29.1f) - 0.5f) * 5.2f;
                    float qx = vx + wNoiseX;
                    float qz = vz + wNoiseZ;

                    float bestD = float.MaxValue;
                    int bestBucket = 0;
                    for (int i = 0; i < n; i++)
                    {
                        float dx = qx - sx[i];
                        float dz = qz - sz[i];
                        float d = Mathf.Sqrt(dx * dx + dz * dz) * sw[i];
                        if (d < bestD)
                        {
                            bestD = d;
                            bestBucket = sb[i];
                        }
                    }

                    // Second closest settlement belonging to a DIFFERENT faction -> continuous border distance!
                    float rivalD = float.MaxValue;
                    for (int i = 0; i < n; i++)
                    {
                        if (sb[i] == bestBucket) continue;
                        float dx = qx - sx[i];
                        float dz = qz - sz[i];
                        float d = Mathf.Sqrt(dx * dx + dz * dz) * sw[i];
                        if (d < rivalD) rivalD = d;
                    }

                    float gap = Mathf.Max(0f, rivalD - bestD);
                    // Encode continuous border proximity into A:
                    //   gap <= 1.25m -> 0.55..1.00 (bold dark ink national frontier line)
                    //   gap 1.25..5.6m -> 0.05..0.55 (saturated inner border tint band)
                    //   gap > 5.6m -> 0.00 (clean translucent interior)
                    float borderAlpha;
                    if (rivalD > 1e8f)
                        borderAlpha = 0f;
                    else if (gap < 1.35f)
                        borderAlpha = Mathf.Lerp(1.0f, 0.55f, gap / 1.35f);
                    else if (gap < 6.0f)
                        borderAlpha = Mathf.Lerp(0.55f, 0f, (gap - 1.35f) / 4.65f);
                    else
                        borderAlpha = 0f;

                    Color fc = fillCols[bestBucket];
                    _territoryPixels[row + px] = new Color32(
                        (byte)Mathf.RoundToInt(fc.r * 255f),
                        (byte)Mathf.RoundToInt(fc.g * 255f),
                        (byte)Mathf.RoundToInt(fc.b * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(borderAlpha) * 255f));
                }
            }

            _territoryTex.SetPixels32(_territoryPixels);
            _territoryTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            Shader.SetGlobalTexture(TerritoryMapShaderId, _territoryTex);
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
