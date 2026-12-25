using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Tactical command & real-time overview deployment controller:
    /// - Branch group selection (All / Infantry / Cavalry / Archer) without overwriting unselected units' orders
    /// - 4 formation shapes (Line / Wedge / Box / Loose)
    /// - Rally behind hero
    /// - Elevated overview camera (30% slow motion) with drag-to-draw formation line & shared slot preview
    ///   (golden discs for valid terrain, crimson for water / locked inner siege).
    /// </summary>
    public sealed partial class TacticalCommandController : MonoBehaviour
    {
        private const float OverviewTimeScale = 0.30f;

        private BattleVerticalSlice _battle;
        private Camera _cam;
        private HeroCombatController _hero;

        private CommandGroup _selectedGroup = CommandGroup.All;
        private readonly FormationShape[] _groupShapes = new FormationShape[4];
        private bool _overviewActive;
        private float _overviewHeight = 62f;
        private Vector3 _overviewFocus;
        private Vector3 _savedCamPos;
        private Quaternion _savedCamRot;
        private float _savedCamFov;

        private bool _dragging;
        private Vector3 _dragStart;
        private Vector3 _dragEnd;
        private bool _dragValid = true;

        private readonly List<BattleSoldier> _scratchUnits = new(256);
        private readonly List<Vector2> _scratchLocal2 = new(256);
        private readonly List<Vector3> _scratchWorld = new(256);
        private readonly List<Vector3> _scratchLocal3 = new(256);
        private readonly List<Transform> _previewDots = new(160);
        private Mesh _dotMesh;
        private Material _dotValidMat;
        private Material _dotInvalidMat;
        private Transform _previewArrow;
        private Transform _previewRoot;

        public CommandGroup SelectedGroup => _selectedGroup;
        public FormationShape SelectedShape => Shapes[(int)_selectedGroup];
        public bool IsOverviewActive => _overviewActive;

        public void Init(BattleVerticalSlice battle, Camera cam, HeroCombatController hero)
        {
            _battle = battle;
            _cam = cam;
            _hero = hero;
            for (int i = 0; i < 4; i++) _groupShapes[i] = FormationShape.Line;
            BuildPreviewResources();
        }

        private void OnDestroy()
        {
            _deploymentUI?.Dispose();
            RestoreTimeScale();
            if (_dotMesh != null) Destroy(_dotMesh);
            if (_dotValidMat != null) Destroy(_dotValidMat);
            if (_dotInvalidMat != null) Destroy(_dotInvalidMat);
            if (_previewRoot != null) Destroy(_previewRoot.gameObject);
            _previewDots.Clear();
            _previewArrow = null;
            _previewRoot = null;
        }

        public void RestoreTimeScale()
        {
            if (_overviewActive)
            {
                _overviewActive = false;
                Time.timeScale = 1f;
                Time.fixedDeltaTime = 0.02f;
                if (_hero != null) _hero.ExternalCameraOverride = false;
                HidePreview();
            }
        }

        public void SelectGroup(CommandGroup group)
        {
            _selectedGroup = group;
        }

        public void CycleGroup()
        {
            _selectedGroup = (CommandGroup)(((int)_selectedGroup + 1) % 4);
        }

        public void IssueOrderToSelected(ArmyOrder order)
        {
            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) return;

            FormationShape shape = SelectedShape;
            if (order == ArmyOrder.Follow && _hero != null)
            {
                Vector3 rearCenter = -Vector3.forward * 3.4f;
                FormationMath.ComputeWorldSlots(_scratchUnits.Count, shape, _hero.transform.position + _battle.FormationFacing * rearCenter, _battle.FormationFacing, 0f, _scratchLocal2, _scratchWorld, _scratchLocal3);
                for (int i = 0; i < _scratchUnits.Count; i++)
                {
                    _scratchUnits[i].SetFormationSlot(i);
                    _scratchUnits[i].SetCustomFormation(rearCenter + _scratchLocal3[i], _scratchWorld[i], false, _battle.FormationFacing);
                    _scratchUnits[i].SetOrder(ArmyOrder.Follow);
                }
            }
            else if (order == ArmyOrder.Hold)
            {
                Vector3 center = AveragePosition(_scratchUnits);
                Quaternion facing = _battle != null ? _battle.FormationFacing : Quaternion.identity;
                CommitHoldFormation(_scratchUnits, shape, center, facing, 0f);
            }
            else
            {
                for (int i = 0; i < _scratchUnits.Count; i++)
                {
                    _scratchUnits[i].SetOrder(ArmyOrder.Charge);
                }
            }
            _battle?.Audio?.PlayOrder(order);
        }

        public void SetFormation(FormationShape shape)
        {
            _groupShapes[(int)_selectedGroup] = shape;
            if (_selectedGroup == CommandGroup.All)
            {
                for (int i = 0; i < 4; i++) _groupShapes[i] = shape;
            }
            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) return;

            // Keep following if all selected units are currently following; otherwise reform & hold around their center.
            bool allFollow = true;
            for (int i = 0; i < _scratchUnits.Count; i++)
            {
                if (_scratchUnits[i].CurrentOrder != ArmyOrder.Follow) { allFollow = false; break; }
            }
            IssueOrderToSelected(allFollow ? ArmyOrder.Follow : ArmyOrder.Hold);
            _battle?.Hud?.ShowBanner($"{CampaignCatalog.CommandGroupName(_selectedGroup)} · 变阵【{CampaignCatalog.FormationName(shape)}】", 1.5f);
        }

        public void RallyBehindHero()
        {
            if (_hero == null) return;
            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) return;
            Quaternion facing = _hero.transform.rotation;
            Vector3 center = _hero.transform.position - facing * Vector3.forward * 4.2f;
            CommitHoldFormation(_scratchUnits, SelectedShape, center, facing, 0f);
            _battle?.Audio?.PlayCommandSignal();
            _battle?.Hud?.ShowBanner($"{CampaignCatalog.CommandGroupName(_selectedGroup)} · 集结主将身后", 1.5f);
        }

        public void ToggleOverview()
        {
            if (_battle == null || _battle.IsVictoryShown || _battle.IsDefeatShown) return;
            if (_overviewActive)
            {
                ExitOverview();
            }
            else
            {
                EnterOverview();
            }
            _battle.Hud?.SetOverviewActive(_overviewActive);
        }

        private void EnterOverview()
        {
            if (_cam == null || _hero == null) return;
            _overviewActive = true;
            _savedCamPos = _cam.transform.position;
            _savedCamRot = _cam.transform.rotation;
            _savedCamFov = _cam.fieldOfView;
            _overviewFocus = _hero.transform.position;
            _overviewHeight = BattleTerrainHeight.ActiveField == BattleFieldKind.Court ? 52f : 112f;
            _hero.ExternalCameraOverride = true;
            _battle?.Audio?.SetOverviewDuck(true);
            Time.timeScale = OverviewTimeScale;
            Time.fixedDeltaTime = 0.02f * OverviewTimeScale;
            ApplyOverviewCamera();
        }

        public void ExitOverview()
        {
            if (!_overviewActive) return;
            _overviewActive = false;
            _dragging = false;
            HidePreview();
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            if (_hero != null) _hero.ExternalCameraOverride = false;
            _battle?.Audio?.SetOverviewDuck(false);
            if (_cam != null)
            {
                _cam.transform.SetPositionAndRotation(_savedCamPos, _savedCamRot);
                _cam.fieldOfView = _savedCamFov;
            }
        }

        public int CountSelected()
        {
            CollectSelectedUnits();
            return _scratchUnits.Count;
        }

        private void Update()
        {
            if (_battle == null || _battle.IsVictoryShown || _battle.IsDefeatShown)
            {
                if (_overviewActive) ExitOverview();
                return;
            }

            if (!Deploying) HandleShortcuts();
            if (!_overviewActive) return;
            UpdateOverviewControls();
        }

        private void HandleShortcuts()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.vKey.wasPressedThisFrame) { ToggleOverview(); _battle.Hud?.SetOverviewActive(_overviewActive); }
            if (kb.digit0Key.wasPressedThisFrame) { SelectGroup(CommandGroup.All); SyncHudLabel(); }
            if (kb.digit4Key.wasPressedThisFrame) { SelectGroup(CommandGroup.Infantry); SyncHudLabel(); }
            if (kb.digit5Key.wasPressedThisFrame) { SelectGroup(CommandGroup.Cavalry); SyncHudLabel(); }
            if (kb.digit6Key.wasPressedThisFrame) { SelectGroup(CommandGroup.Archer); SyncHudLabel(); }
            if (kb.rKey.wasPressedThisFrame && _battle.ActiveSiege != null && !_battle.ActiveSiege.IsBreached)
            {
                _battle.ActiveSiege.ToggleFocus();
                _battle.Hud?.ShowBanner($"主攻目标切换为【{_battle.ActiveSiege.ActiveObjective.Name}】", 1.4f);
            }
            if (_overviewActive && kb.escapeKey.wasPressedThisFrame)
            {
                ExitOverview();
                _battle.Hud?.SetOverviewActive(false);
            }
        }

        private void SyncHudLabel()
        {
            _battle.Hud?.SetTacticalState(_selectedGroup, SelectedShape, CountSelected());
        }

        private void UpdateOverviewControls()
        {
            float udt = Time.unscaledDeltaTime;
            var kb = Keyboard.current;
            if (kb != null)
            {
                Vector3 pan = Vector3.zero;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) pan.z += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) pan.z -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) pan.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) pan.x -= 1f;
                if (pan.sqrMagnitude > 0.01f)
                {
                    _overviewFocus += pan.normalized * (_overviewHeight * 0.95f * udt);
                }
            }

            // Touch drag-to-deploy
            var ts = Touchscreen.current;
            if (ts != null && ts.touches[0].press.isPressed)
            {
                var t0 = ts.touches[0];
                Vector2 sp = t0.position.ReadValue();
                if (t0.press.wasPressedThisFrame)
                {
                    if (!IsPointerOverUi(t0.touchId.ReadValue()) && TryRayGround(sp, out Vector3 gp))
                    {
                        _dragging = true;
                        _dragStart = _dragEnd = gp;
                        UpdatePreview();
                    }
                }
                else if (_dragging && TryRayGround(sp, out Vector3 gp2))
                {
                    _dragEnd = gp2;
                    UpdatePreview();
                }
                ApplyOverviewCamera();
                return;
            }
            if (ts != null && _dragging && ts.touches[0].press.wasReleasedThisFrame)
            {
                CommitDragIfValid();
                ApplyOverviewCamera();
                return;
            }

            // Mouse zoom & drag-to-deploy
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    float maxHeight = Deploying ? 240f : 150f;
                    _overviewHeight = Mathf.Clamp(_overviewHeight * Mathf.Exp(-scroll * 0.0012f), 26f, maxHeight);
                }
                if (mouse.rightButton.wasPressedThisFrame && _dragging)
                {
                    _dragging = false;
                    HidePreview();
                }
                Vector2 mp = mouse.position.ReadValue();
                if (mouse.leftButton.wasPressedThisFrame && !IsPointerOverUi(-1) && TryRayGround(mp, out Vector3 gp))
                {
                    _dragging = true;
                    _dragStart = _dragEnd = gp;
                    UpdatePreview();
                }
                else if (mouse.leftButton.isPressed && _dragging && TryRayGround(mp, out Vector3 gp2))
                {
                    _dragEnd = gp2;
                    UpdatePreview();
                }
                else if (mouse.leftButton.wasReleasedThisFrame && _dragging)
                {
                    CommitDragIfValid();
                }
            }

            ApplyOverviewCamera();
        }

        private void ApplyOverviewCamera()
        {
            if (_cam == null) return;
            float half = BattleTerrainHeight.ActiveHalfExtent - 10f;
            _overviewFocus.x = Mathf.Clamp(_overviewFocus.x, -half, half);
            _overviewFocus.z = Mathf.Clamp(_overviewFocus.z, -half, half);
            float gy = BattleTerrainHeight.SampleGroundHeight(_overviewFocus.x, _overviewFocus.z);
            _cam.transform.position = new Vector3(_overviewFocus.x, gy + _overviewHeight, _overviewFocus.z - _overviewHeight * 0.56f);
            _cam.transform.LookAt(new Vector3(_overviewFocus.x, gy, _overviewFocus.z));
            _cam.fieldOfView = 48f;
        }

        private bool TryRayGround(Vector2 screenPos, out Vector3 point)
        {
            point = Vector3.zero;
            if (_cam == null) return false;
            Ray ray = _cam.ScreenPointToRay(screenPos);
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (!plane.Raycast(ray, out float enter)) return false;
            point = ray.GetPoint(enter);
            point.y = BattleTerrainHeight.SampleHeight(point.x, point.z);
            return true;
        }

        private bool IsDeployValid(Vector3 pos)
        {
            if (BattleTerrainHeight.IsWaterBlocked(pos.x, pos.z)) return false;
            if (Deploying)
            {
                float limit = BattleTerrainHeight.ActiveHalfExtent - 3f;
                if (Mathf.Abs(pos.x)>limit || Mathf.Abs(pos.z)>limit) return false;
                if (_enemySide ? pos.z < 4 : pos.z > -4) return false;
                if (_enemySide) return true;
            }
            if (_battle.ActiveSiege != null && !_battle.ActiveSiege.CanDeployAt(pos)) return false;
            return true;
        }

        private void UpdatePreview()
        {
            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) { HidePreview(); return; }
            FormationPlacement place = FormationMath.FromDrag(_dragStart, _dragEnd, DragFacing);
            _dragValid = IsDeployValid(place.Center);
            FormationMath.ComputeWorldSlots(_scratchUnits.Count, SelectedShape, place.Center, place.Facing, place.Width, _scratchLocal2, _scratchWorld);
            if (Deploying && _dragValid) _dragValid=FitLabSlots();

            Material mat = _dragValid ? _dotValidMat : _dotInvalidMat;
            int step = Mathf.Max(1, Mathf.CeilToInt(_scratchWorld.Count / 140f));
            int used = 0;
            for (int i = 0; i < _scratchWorld.Count; i += step)
            {
                Transform dot = GetPreviewDot(used++);
                dot.gameObject.SetActive(true);
                dot.position = _scratchWorld[i] + Vector3.up * 0.25f;
                dot.GetComponent<Renderer>().sharedMaterial = mat;
            }
            for (int i = used; i < _previewDots.Count; i++)
            {
                if (_previewDots[i] != null) _previewDots[i].gameObject.SetActive(false);
            }

            if (_previewArrow != null)
            {
                _previewArrow.gameObject.SetActive(true);
                float cy = BattleTerrainHeight.SampleHeight(place.Center.x, place.Center.z) + 0.35f;
                _previewArrow.position = new Vector3(place.Center.x, cy, place.Center.z) + place.Facing * Vector3.forward * 2.4f;
                _previewArrow.rotation = place.Facing;
                _previewArrow.GetComponent<Renderer>().sharedMaterial = mat;
            }
        }

        private void CommitDragIfValid()
        {
            _dragging = false;
            HidePreview();
            if (!_dragValid)
            {
                if (Deploying) LabHint("阵位无效 · 请避开河道、城门和对方半场");
                else _battle.Hud?.ShowBanner("此处不可布阵（水域或未开城门内城）", 1.6f);
                return;
            }
            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) return;
            FormationPlacement place = FormationMath.FromDrag(_dragStart, _dragEnd, DragFacing);
            CommitHoldFormation(_scratchUnits, SelectedShape, place.Center, place.Facing, place.Width);
            _battle.Audio?.PlayCommandSignal();
        }

        private void CommitHoldFormation(List<BattleSoldier> units, FormationShape shape, Vector3 center, Quaternion facing, float width)
        {
            FormationMath.ComputeWorldSlots(units.Count, shape, center, facing, width, _scratchLocal2, _scratchWorld, _scratchLocal3);
            if (Deploying && !FitLabSlots()) { LabHint("阵位越界 · 调整宽度或位置"); return; }
            for (int i = 0; i < units.Count; i++)
            {
                Vector3 wp = _scratchWorld[i];
                BattleTerrainHeight.ConstrainObstacles(ref wp, 0.55f);
                if (!Deploying || !_enemySide) _battle.ActiveSiege?.ConstrainPosition(ref wp, 0.55f);
                wp.y = BattleTerrainHeight.SampleHeight(wp.x, wp.z);
                units[i].SetFormationSlot(i);
                units[i].SetCustomFormation(_scratchLocal3[i], wp, true, facing);
                units[i].SetOrder(ArmyOrder.Hold);
                if (Deploying) units[i].transform.SetPositionAndRotation(wp,facing);
            }
        }

        private void CollectSelectedUnits()
        {
            _scratchUnits.Clear();
            if (_battle == null) return;
            List<BattleSoldier> all = _battle.AllSoldiers;
            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s == null || !s.IsAlive || s.IsAlly == _enemySide || (Deploying && s.IsBoss)) continue;
                bool match = _selectedGroup switch
                {
                    CommandGroup.Infantry => s.TroopBranch == Branch.Infantry,
                    CommandGroup.Cavalry => s.TroopBranch == Branch.Cavalry,
                    CommandGroup.Archer => s.TroopBranch == Branch.Archer,
                    _ => true
                };
                if (match) _scratchUnits.Add(s);
            }
        }

        private static Vector3 AveragePosition(List<BattleSoldier> units)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < units.Count; i++) sum += units[i].transform.position;
            return sum / Mathf.Max(1, units.Count);
        }

        private static bool IsPointerOverUi(int pointerId)
        {
            if (EventSystem.current == null) return false;
            return pointerId >= 0
                ? EventSystem.current.IsPointerOverGameObject(pointerId)
                : EventSystem.current.IsPointerOverGameObject();
        }

        private void BuildPreviewResources()
        {
            _previewRoot = new GameObject("FormationPreview").transform;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _dotValidMat = new Material(sh) { enableInstancing = false };
            _dotValidMat.SetColor("_BaseColor", new Color(1.0f, 0.84f, 0.28f, 0.96f));
            _dotInvalidMat = new Material(sh) { enableInstancing = false };
            _dotInvalidMat.SetColor("_BaseColor", new Color(0.95f, 0.24f, 0.18f, 0.96f));

            const int segs = 12;
            var verts = new Vector3[segs + 1];
            var tris = new int[segs * 3];
            verts[0] = Vector3.zero;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                verts[i + 1] = new Vector3(Mathf.Cos(a) * 0.55f, 0f, Mathf.Sin(a) * 0.55f);
                tris[i * 3] = 0;
                tris[i * 3 + 1] = ((i + 1) % segs) + 1;
                tris[i * 3 + 2] = i + 1;
            }
            _dotMesh = new Mesh { name = "PreviewDot" };
            _dotMesh.vertices = verts;
            _dotMesh.triangles = tris;
            _dotMesh.RecalculateNormals();

            var arrow = new GameObject("FacingArrow");
            arrow.transform.SetParent(_previewRoot, false);
            var am = new Mesh { name = "ArrowMesh" };
            am.vertices = new[] { new Vector3(0f, 0f, 2.2f), new Vector3(-1.3f, 0f, -0.6f), new Vector3(1.3f, 0f, -0.6f) };
            am.triangles = new[] { 0, 2, 1 };
            am.RecalculateNormals();
            arrow.AddComponent<MeshFilter>().sharedMesh = am;
            var mr = arrow.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _dotValidMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arrow.SetActive(false);
            _previewArrow = arrow.transform;
        }

        private Transform GetPreviewDot(int index)
        {
            while (_previewDots.Count <= index)
            {
                var g = new GameObject("Dot");
                g.transform.SetParent(_previewRoot, false);
                g.AddComponent<MeshFilter>().sharedMesh = _dotMesh;
                var mr = g.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _dotValidMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                g.SetActive(false);
                _previewDots.Add(g.transform);
            }
            return _previewDots[index];
        }

        private void HidePreview()
        {
            for (int i = 0; i < _previewDots.Count; i++)
            {
                if (_previewDots[i] != null) _previewDots[i].gameObject.SetActive(false);
            }
            if (_previewArrow != null) _previewArrow.gameObject.SetActive(false);
        }
    }
}
