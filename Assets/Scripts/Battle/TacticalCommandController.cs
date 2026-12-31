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
        private static readonly float[] OverviewSpeedTiers = { 0.30f, 1.00f, 2.00f, 3.00f };

        private BattleVerticalSlice _battle;
        private Camera _cam;
        private HeroCombatController _hero;

        private CommandGroup _selectedGroup = CommandGroup.All;
        private SquadDivision _selectedDivision = SquadDivision.All;
        private bool _useDivisionSelection = true;
        private readonly FormationShape[] _groupShapes = new FormationShape[4];
        private readonly FormationShape[] _divisionShapes = new FormationShape[CampaignCatalog.DivisionCount];
        private readonly int[] _divisionCountsScratch = new int[CampaignCatalog.DivisionCount];
        private bool _overviewActive;
        private bool _overviewDrawMode; // false = 1-finger pan + tap-to-move; true = 1-finger draw formation line
        private bool _panning;
        private bool _panMoved;
        private Vector2 _panStartPos;
        private Vector2 _panLastPos;
        private OverviewCombatMode _combatMode = OverviewCombatMode.Manual;
        private int _speedTierIndex;
        private bool _heroFallenLocked;
        private float _allyAiTickTimer;
        private bool _pinching;
        private float _lastPinchDist;
        private Vector2 _lastPinchMid;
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
        private readonly List<BattleSoldier> _divScratch = new(128);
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
        public SquadDivision SelectedDivision => _selectedDivision;
        public bool IsUsingDivisionSelection => _useDivisionSelection;
        public FormationShape SelectedShape => _useDivisionSelection
            ? DivShapes[(int)_selectedDivision]
            : Shapes[(int)_selectedGroup];
        public bool IsOverviewActive => _overviewActive;
        public bool OverviewDrawMode => _overviewDrawMode;
        public float OverviewHeight => _overviewHeight;
        public Vector3 OverviewFocus => _overviewFocus;
        public OverviewCombatMode CombatMode => _combatMode;
        public float OverviewSpeedScale => OverviewSpeedTiers[_speedTierIndex];
        public bool IsHeroFallenLocked => _heroFallenLocked;

        public void Init(BattleVerticalSlice battle, Camera cam, HeroCombatController hero)
        {
            _battle = battle;
            _cam = cam;
            _hero = hero;
            for (int i = 0; i < 4; i++) _groupShapes[i] = FormationShape.Line;
            for (int i = 0; i < CampaignCatalog.DivisionCount; i++) _divisionShapes[i] = FormationShape.Line;
            _divisionShapes[(int)SquadDivision.Rearguard] = FormationShape.Echelon;
            _divisionShapes[(int)SquadDivision.LeftWing] = FormationShape.Wedge;
            _divisionShapes[(int)SquadDivision.RightWing] = FormationShape.Wedge;
            BuildPreviewResources();
        }

        /// <summary>
        /// Automatically organizes all live soldiers on both sides into the 5 classical divisions
        /// (前锋 Vanguard, 中军 Center, 左翼 LeftWing, 右翼 RightWing, 后卫 Rearguard) by branch & rank.
        /// </summary>
        public void AutoAssignDivisions()
        {
            if (_battle == null) return;
            AssignSideDivisions(isAlly: true);
            AssignSideDivisions(isAlly: false);
            SyncHudLabel();
        }

        private void AssignSideDivisions(bool isAlly)
        {
            List<BattleSoldier> all = _battle.AllSoldiers;
            var inf = new List<BattleSoldier>(64);
            var cav = new List<BattleSoldier>(32);
            var arc = new List<BattleSoldier>(32);

            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s == null || !s.IsAlive || s.IsAlly != isAlly || s.IsBoss) continue;
                switch (s.TroopBranch)
                {
                    case Branch.Cavalry: cav.Add(s); break;
                    case Branch.Archer: arc.Add(s); break;
                    default: inf.Add(s); break;
                }
            }

            // Infantry: front 45% -> Vanguard (前锋), remaining 55% -> Center (中军)
            // If no cavalry exist and infantry >= 16, peel 20% flanks to Left/Right wings so player still has flank squads!
            int infCount = inf.Count;
            if (cav.Count == 0 && infCount >= 16)
            {
                int wingEach = Mathf.Max(2, infCount / 6);
                int vanCount = Mathf.Max(2, (infCount - wingEach * 2) / 2);
                for (int i = 0; i < infCount; i++)
                {
                    if (i < wingEach) inf[i].AssignedDivision = SquadDivision.LeftWing;
                    else if (i < wingEach * 2) inf[i].AssignedDivision = SquadDivision.RightWing;
                    else if (i < wingEach * 2 + vanCount) inf[i].AssignedDivision = SquadDivision.Vanguard;
                    else inf[i].AssignedDivision = SquadDivision.Center;
                }
            }
            else
            {
                int vanCount = infCount >= 6 ? Mathf.Max(2, Mathf.RoundToInt(infCount * 0.45f)) : 0;
                for (int i = 0; i < infCount; i++)
                    inf[i].AssignedDivision = i < vanCount ? SquadDivision.Vanguard : SquadDivision.Center;
            }

            // Cavalry: split evenly into LeftWing (左翼) and RightWing (右翼) for classic pincer flanking!
            for (int i = 0; i < cav.Count; i++)
                cav[i].AssignedDivision = (i % 2 == 0) ? SquadDivision.LeftWing : SquadDivision.RightWing;

            // Archers: Rearguard (后卫)
            for (int i = 0; i < arc.Count; i++)
                arc[i].AssignedDivision = SquadDivision.Rearguard;
        }

        public void ReassignBranchToDivision(Branch branch, SquadDivision targetDiv)
        {
            if (_battle == null || targetDiv == SquadDivision.All) return;
            List<BattleSoldier> all = _battle.AllSoldiers;
            int moved = 0;
            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s == null || !s.IsAlive || s.IsAlly == _enemySide || s.IsBoss) continue;
                if (s.TroopBranch == branch)
                {
                    s.AssignedDivision = targetDiv;
                    moved++;
                }
            }
            SyncHudLabel();
            if (moved > 0)
            {
                string bName = branch == Branch.Infantry ? "步兵" : (branch == Branch.Cavalry ? "骑兵" : "弓兵");
                _battle.Hud?.ShowBanner($"已将{bName}（{moved}人）编入【{CampaignCatalog.DivisionName(targetDiv)}】", 1.5f);
            }
        }

        public void SelectDivision(SquadDivision div)
        {
            _selectedDivision = div;
            _useDivisionSelection = true;
            if (div == SquadDivision.All) _selectedGroup = CommandGroup.All;
            SyncHudLabel();
        }

        public void CycleDivision()
        {
            // Cycle through All and populated divisions cleanly
            GetDivisionCounts(_divisionCountsScratch);
            int start = _useDivisionSelection ? (int)_selectedDivision : 0;
            for (int step = 1; step <= CampaignCatalog.DivisionCount; step++)
            {
                int cand = (start + step) % CampaignCatalog.DivisionCount;
                if (cand == 0 || _divisionCountsScratch[cand] > 0)
                {
                    SelectDivision((SquadDivision)cand);
                    return;
                }
            }
            SelectDivision(SquadDivision.All);
        }

        public int[] GetDivisionCounts(int[] dst = null)
        {
            int[] counts = dst ?? _divisionCountsScratch;
            System.Array.Clear(counts, 0, counts.Length);
            if (_battle == null) return counts;
            List<BattleSoldier> all = _battle.AllSoldiers;
            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s == null || !s.IsAlive || s.IsAlly == _enemySide || (Deploying && s.IsBoss)) continue;
                counts[0]++;
                int d = (int)s.AssignedDivision;
                if (d >= 1 && d < counts.Length) counts[d]++;
            }
            return counts;
        }

        public string ActiveSelectionLabel() => _useDivisionSelection
            ? CampaignCatalog.DivisionName(_selectedDivision)
            : CampaignCatalog.CommandGroupName(_selectedGroup);

        public void ZoomOverview(float factor)
        {
            bool isSiege = _battle != null && (_battle.ActiveCitySiege != null || _battle.ActiveSiege != null);
            float maxHeight = Deploying ? (isSiege ? 340f : 260f) : (isSiege ? 260f : 220f);
            _overviewHeight = Mathf.Clamp(_overviewHeight * factor, 22f, maxHeight);
            ApplyOverviewCamera();
        }

        public void PanOverviewByWorldDelta(float dx, float dz)
        {
            _overviewFocus.x += dx;
            _overviewFocus.z += dz;
            ApplyOverviewCamera();
        }

        public void FocusOverviewOnSelectionOrHero()
        {
            CollectSelectedUnits();
            if (_scratchUnits.Count > 0 && (_useDivisionSelection ? _selectedDivision != SquadDivision.All : _selectedGroup != CommandGroup.All))
                _overviewFocus = AveragePosition(_scratchUnits);
            else if (_hero != null && _hero.IsAlive)
                _overviewFocus = _hero.transform.position;
            else if (_scratchUnits.Count > 0)
                _overviewFocus = AveragePosition(_scratchUnits);
            ApplyOverviewCamera();
        }

        public void ToggleOverviewDrawMode()
        {
            SetOverviewDrawMode(!_overviewDrawMode, showBanner: true);
        }

        public void SetOverviewDrawMode(bool drawMode, bool showBanner = false)
        {
            _overviewDrawMode = drawMode;
            _dragging = false;
            _panning = false;
            HidePreview();
            SyncOverviewHud();
            if (showBanner && _battle?.Hud != null)
            {
                _battle.Hud.ShowBanner(drawMode
                    ? "画阵模式：单指拖地绘制阵线宽度与朝向"
                    : "移镜模式：单指拖屏移动视野 · 点地快速调兵", 1.5f);
            }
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
                _dragging = false;
                _pinching = false;
                HidePreview();
            }
            _combatMode = OverviewCombatMode.Manual;
            _speedTierIndex = 0;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            if (_hero != null)
            {
                _hero.SetAiControl(false);
                _hero.ExternalCameraOverride = false;
            }
            _battle?.Audio?.SetOverviewDuck(false);
            SyncOverviewHud();
        }

        public void ResetFallenState()
        {
            _heroFallenLocked = false;
            _combatMode = OverviewCombatMode.Manual;
            _speedTierIndex = 0;
            _allyAiTickTimer = 0f;
            _hero?.SetAiControl(false);
            SyncOverviewHud();
        }

        public void SetOverviewCombatMode(OverviewCombatMode mode, bool showBanner = true)
        {
            if (_heroFallenLocked && mode == OverviewCombatMode.HeroDelegate)
                mode = OverviewCombatMode.FullAuto;

            _combatMode = mode;
            bool heroAi = _overviewActive && !Deploying && _hero != null && _hero.IsAlive && _combatMode != OverviewCombatMode.Manual;
            _hero?.SetAiControl(heroAi);

            if (_overviewActive && !Deploying && _combatMode != OverviewCombatMode.Manual && _speedTierIndex == 0)
            {
                _speedTierIndex = 1; // Switch from 0.3x slow-mo to 1x normal speed when delegating to AI
                ApplyOverviewTimeScale();
            }

            if (_combatMode == OverviewCombatMode.FullAuto)
            {
                _allyAiTickTimer = 0f;
                if (_overviewActive && !Deploying) TickAllyTacticalAi(0f);
            }

            SyncOverviewHud();

            if (showBanner && _battle?.Hud != null)
            {
                string msg = _combatMode switch
                {
                    OverviewCombatMode.Manual => _heroFallenLocked
                        ? "手动战斗：由你手操余部继续作战"
                        : "手动战斗：主将原地不动，士兵遵循主角操作",
                    OverviewCombatMode.HeroDelegate => "委派战斗：主将由 AI 自主作战，士兵仍由你指挥",
                    _ => _heroFallenLocked
                        ? "自动战斗：剩余部队由 AI 接管继续死战"
                        : "自动战斗：主将与士兵均由 AI 接管作战"
                };
                _battle.Hud.ShowBanner(msg, 1.8f);
            }
        }

        public void CycleOverviewCombatMode()
        {
            if (!_overviewActive || Deploying) return;
            OverviewCombatMode next;
            if (_heroFallenLocked)
            {
                next = _combatMode == OverviewCombatMode.FullAuto
                    ? OverviewCombatMode.Manual
                    : OverviewCombatMode.FullAuto;
            }
            else
            {
                next = (OverviewCombatMode)(((int)_combatMode + 1) % 3);
            }
            SetOverviewCombatMode(next, showBanner: true);
        }

        public void SetOverviewSpeedIndex(int index, bool showBanner = false)
        {
            _speedTierIndex = Mathf.Clamp(index, 0, OverviewSpeedTiers.Length - 1);
            if (_overviewActive && !Deploying) ApplyOverviewTimeScale();
            SyncOverviewHud();
            if (showBanner)
                _battle?.Hud?.ShowBanner($"战场倍速：{OverviewSpeedTiers[_speedTierIndex]:0.#}x", 1.1f);
        }

        public void CycleOverviewSpeed()
        {
            if (!_overviewActive || Deploying) return;
            int next = (_speedTierIndex + 1) % OverviewSpeedTiers.Length;
            SetOverviewSpeedIndex(next, showBanner: true);
        }

        public void EnterHeroFallenOverview()
        {
            if (_battle == null || _battle.IsVictoryShown || _battle.IsDefeatShown) return;
            _heroFallenLocked = true;

            // Convert any soldiers following the fallen hero into active assault so nobody retreats to spawn.
            List<BattleSoldier> all = _battle.AllSoldiers;
            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s != null && s.IsAlive && s.IsAlly && s.CurrentOrder == ArmyOrder.Follow)
                    s.SetOrder(ArmyOrder.Charge);
            }

            if (!_overviewActive)
            {
                EnterOverview();
            }
            _hero?.SetAiControl(false);
            _speedTierIndex = 1; // 1.0x normal speed for watching battle continue
            _combatMode = OverviewCombatMode.FullAuto;
            _allyAiTickTimer = 0f;
            ApplyOverviewTimeScale();
            TickAllyTacticalAi(0f);
            _battle.Hud?.SetOverviewActive(true);
            SyncOverviewHud();
        }

        private void ApplyOverviewTimeScale()
        {
            float scale = OverviewSpeedTiers[_speedTierIndex];
            Time.timeScale = scale;
            Time.fixedDeltaTime = 0.02f * Mathf.Min(scale, 1f);
        }

        private void SyncOverviewHud()
        {
            _battle?.Hud?.SetOverviewControlState(_combatMode, OverviewSpeedTiers[_speedTierIndex], _heroFallenLocked, _overviewDrawMode);
        }

        public void SelectGroup(CommandGroup group)
        {
            _selectedGroup = group;
            _useDivisionSelection = (group == CommandGroup.All);
            if (group == CommandGroup.All) _selectedDivision = SquadDivision.All;
        }

        public void CycleGroup()
        {
            _selectedGroup = (CommandGroup)(((int)_selectedGroup + 1) % 4);
            _useDivisionSelection = (_selectedGroup == CommandGroup.All);
            if (_selectedGroup == CommandGroup.All) _selectedDivision = SquadDivision.All;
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
                    _scratchUnits[i].SetActiveFormation(shape);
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
                    _scratchUnits[i].SetActiveFormation(shape);
                    _scratchUnits[i].SetOrder(ArmyOrder.Charge);
                }
            }
            _battle?.Audio?.PlayOrder(order);
        }

        public void SetFormation(FormationShape shape)
        {
            if (_useDivisionSelection)
            {
                DivShapes[(int)_selectedDivision] = shape;
                if (_selectedDivision == SquadDivision.All)
                {
                    for (int i = 0; i < CampaignCatalog.DivisionCount; i++) DivShapes[i] = shape;
                    for (int i = 0; i < 4; i++) Shapes[i] = shape;
                }
            }
            else
            {
                Shapes[(int)_selectedGroup] = shape;
                if (_selectedGroup == CommandGroup.All)
                {
                    for (int i = 0; i < 4; i++) Shapes[i] = shape;
                    for (int i = 0; i < CampaignCatalog.DivisionCount; i++) DivShapes[i] = shape;
                }
            }

            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) { SyncHudLabel(); return; }

            // Keep following if all selected units are currently following; otherwise reform & hold around their center.
            bool allFollow = true;
            for (int i = 0; i < _scratchUnits.Count; i++)
            {
                _scratchUnits[i].SetActiveFormation(shape);
                if (_scratchUnits[i].CurrentOrder != ArmyOrder.Follow) { allFollow = false; }
            }

            // When commanding 全军 (All) in Hold/Charge, fan the 5 divisions out into their classical macro-formation!
            bool isAll = _useDivisionSelection ? _selectedDivision == SquadDivision.All : _selectedGroup == CommandGroup.All;
            if (!allFollow && isAll && CountPopulatedDivisions() >= 2)
            {
                Vector3 center = AveragePosition(_scratchUnits);
                Quaternion facing = _battle != null ? _battle.FormationFacing : Quaternion.identity;
                CommitMacroFiveDivisionFormation(shape, center, facing);
                _battle?.Audio?.PlayOrder(ArmyOrder.Hold);
            }
            else
            {
                IssueOrderToSelected(allFollow ? ArmyOrder.Follow : ArmyOrder.Hold);
            }
            SyncHudLabel();
            var bonus = CampaignCatalog.GetFormationBonus(shape);
            _battle?.Hud?.ShowBanner($"{ActiveSelectionLabel()} · 【{CampaignCatalog.FormationName(shape)}】{bonus.ShortTag}", 1.8f);
        }

        private int CountPopulatedDivisions()
        {
            GetDivisionCounts(_divisionCountsScratch);
            int pop = 0;
            for (int i = 1; i < CampaignCatalog.DivisionCount; i++)
                if (_divisionCountsScratch[i] > 0) pop++;
            return pop;
        }

        private void CommitMacroFiveDivisionFormation(FormationShape grandShape, Vector3 center, Quaternion facing)
        {
            float spread = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(12, _scratchUnits.Count)) * 2.2f, 12f, 30f);
            for (int d = 1; d < CampaignCatalog.DivisionCount; d++)
            {
                SquadDivision div = (SquadDivision)d;
                _divScratch.Clear();
                for (int i = 0; i < _scratchUnits.Count; i++)
                    if (_scratchUnits[i].AssignedDivision == div) _divScratch.Add(_scratchUnits[i]);
                if (_divScratch.Count == 0) continue;

                Vector2 rel = FormationMath.GetDivisionMacroOffset(div, grandShape, spread);
                Vector3 divCenter = center + facing * new Vector3(rel.x, 0f, rel.y);
                BattleTerrainHeight.ConstrainObstacles(ref divCenter, 1.0f);
                FormationShape subShape = grandShape == FormationShape.CraneWing && (div == SquadDivision.LeftWing || div == SquadDivision.RightWing)
                    ? FormationShape.Wedge
                    : (div == SquadDivision.Rearguard && grandShape != FormationShape.Circle ? FormationShape.Echelon : grandShape);
                CommitHoldFormation(_divScratch, subShape, divCenter, facing, 0f);
            }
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
            _battle?.Hud?.ShowBanner($"{ActiveSelectionLabel()} · 集结主将身后", 1.5f);
        }

        public void ToggleOverview()
        {
            if (_battle == null || _battle.IsVictoryShown || _battle.IsDefeatShown) return;
            if (_heroFallenLocked)
            {
                if (!_overviewActive) EnterHeroFallenOverview();
                else _battle.Hud?.ShowBanner("主将重伤观战中 · 可拖动排阵、调倍速或点击撤军", 1.6f);
                return;
            }
            if (_overviewActive)
            {
                ExitOverview();
            }
            else
            {
                EnterOverview();
            }
            _battle.Hud?.SetOverviewActive(_overviewActive);
            SyncOverviewHud();
        }

        private void EnterOverview()
        {
            if (_cam == null || _hero == null) return;
            _overviewActive = true;
            _overviewDrawMode = Deploying; // In-battle defaults to 1-finger Pan + tap-to-move; pre-battle defaults to draw!
            _combatMode = OverviewCombatMode.Manual;
            _speedTierIndex = 0; // Default 0.30x tactical slow-motion
            _pinching = false;
            _panning = false;
            _dragging = false;
            _savedCamPos = _cam.transform.position;
            _savedCamRot = _cam.transform.rotation;
            _savedCamFov = _cam.fieldOfView;
            _overviewFocus = _hero.transform.position;
            _overviewHeight = BattleTerrainHeight.ActiveField == BattleFieldKind.Court ? 52f : 96f;
            _hero.ExternalCameraOverride = true;
            _hero.SetAiControl(false);
            // Clear any lingering close-up hero damage text or red vignette before showing tactical view!
            _battle?.Feedback?.ClearUiOverlays();
            _battle?.Hud?.ClearHurtFlash();
            _battle?.Audio?.SetOverviewDuck(true);
            ApplyOverviewTimeScale();
            ApplyOverviewCamera();
            SyncOverviewHud();
            SyncHudLabel();
        }

        public void ExitOverview()
        {
            if (!_overviewActive) return;
            _overviewActive = false;
            _dragging = false;
            _pinching = false;
            _combatMode = OverviewCombatMode.Manual;
            _speedTierIndex = 0;
            HidePreview();
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            if (_hero != null)
            {
                _hero.SetAiControl(false);
                _hero.ExternalCameraOverride = false;
            }
            _battle?.Audio?.SetOverviewDuck(false);
            if (_cam != null)
            {
                _cam.transform.SetPositionAndRotation(_savedCamPos, _savedCamRot);
                _cam.fieldOfView = _savedCamFov;
            }
            SyncOverviewHud();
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

            if (!Deploying)
            {
                if (_hero != null && !_hero.IsAlive && _hero.AiControlled)
                    _hero.SetAiControl(false);

                if (_combatMode == OverviewCombatMode.FullAuto)
                {
                    _allyAiTickTimer -= Time.deltaTime;
                    if (_allyAiTickTimer <= 0f)
                    {
                        _allyAiTickTimer = 0.75f;
                        TickAllyTacticalAi(0.75f);
                    }
                }
            }
        }

        private void TickAllyTacticalAi(float _)
        {
            if (_battle == null) return;
            List<BattleSoldier> all = _battle.AllSoldiers;
            bool isSiege = _battle.ActiveSiege != null || _battle.ActiveCitySiege != null;
            bool gateStillClosed = (_battle.ActiveSiege != null && !_battle.ActiveSiege.IsOpen)
                || (_battle.ActiveCitySiege != null && !_battle.OuterGateOpen);

            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s == null || !s.IsAlive || !s.IsAlly) continue;

                if (s.TroopBranch == Branch.Archer)
                {
                    BattleSoldier foe = _battle.FindNearestSoldier(s.transform.position, false, 44f);
                    if (foe != null)
                    {
                        float d2 = (foe.transform.position - s.transform.position).sqrMagnitude;
                        bool inVolleyBand = d2 >= 10f * 10f && d2 <= 34f * 34f
                            && (_battle.ActiveSiege == null || _battle.ActiveSiege.IsSegmentClear(s.transform.position, foe.transform.position, 0.4f));
                        if (inVolleyBand)
                        {
                            if (s.CurrentOrder != ArmyOrder.Hold)
                            {
                                Vector3 wp = s.transform.position;
                                s.SetCustomFormation(Vector3.zero, wp, true, Quaternion.LookRotation((foe.transform.position - wp).normalized, Vector3.up));
                                s.SetOrder(ArmyOrder.Hold);
                            }
                            continue;
                        }
                    }
                    if (s.CurrentOrder != ArmyOrder.Charge) s.SetOrder(ArmyOrder.Charge);
                }
                else if (s.TroopBranch == Branch.Cavalry && isSiege && gateStillClosed)
                {
                    // Keep cavalry engaging outside threats or advancing toward siege camps instead of blindly hugging closed walls
                    BattleSoldier nearFoe = _battle.FindNearestSoldier(s.transform.position, false, 26f);
                    if (nearFoe != null || _battle.ActiveSiege != null)
                    {
                        if (s.CurrentOrder != ArmyOrder.Charge) s.SetOrder(ArmyOrder.Charge);
                    }
                    else if (s.CurrentOrder == ArmyOrder.Follow)
                    {
                        s.SetOrder(ArmyOrder.Charge);
                    }
                }
                else
                {
                    if (s.CurrentOrder != ArmyOrder.Charge) s.SetOrder(ArmyOrder.Charge);
                }
            }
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
            if (_overviewActive && kb.bKey.wasPressedThisFrame) CycleOverviewCombatMode();
            if (_overviewActive && kb.tKey.wasPressedThisFrame) CycleOverviewSpeed();
            if (_overviewActive && !_heroFallenLocked && kb.escapeKey.wasPressedThisFrame)
            {
                ExitOverview();
                _battle.Hud?.SetOverviewActive(false);
            }
        }

        private void SyncHudLabel()
        {
            if (_battle?.Hud == null) return;
            int cnt = CountSelected();
            _battle.Hud.SetTacticalState(_selectedGroup, SelectedShape, cnt, ActiveSelectionLabel());
            _battle.Hud.SetDivisionCounts(GetDivisionCounts(_divisionCountsScratch), _useDivisionSelection ? _selectedDivision : SquadDivision.All);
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

            // Two-finger pinch zoom & two-finger pan in Overview (mobile spectator & tactical navigation)
            var ts = Touchscreen.current;
            if (ts != null && ts.touches.Count >= 2 && ts.touches[0].press.isPressed && ts.touches[1].press.isPressed)
            {
                if (_dragging) { _dragging = false; HidePreview(); }
                Vector2 p0 = ts.touches[0].position.ReadValue();
                Vector2 p1 = ts.touches[1].position.ReadValue();
                float dist = Vector2.Distance(p0, p1);
                Vector2 mid = (p0 + p1) * 0.5f;
                if (!_pinching)
                {
                    _pinching = true;
                    _lastPinchDist = Mathf.Max(1f, dist);
                    _lastPinchMid = mid;
                }
                else
                {
                    bool isSiege = _battle != null && (_battle.ActiveCitySiege != null || _battle.ActiveSiege != null);
                    float maxHeight = Deploying ? (isSiege ? 340f : 260f) : (isSiege ? 240f : 180f);
                    if (dist > 1f && _lastPinchDist > 1f)
                    {
                        float ratio = _lastPinchDist / dist;
                        _overviewHeight = Mathf.Clamp(_overviewHeight * ratio, 26f, maxHeight);
                    }
                    Vector2 delta = mid - _lastPinchMid;
                    float panScale = _overviewHeight * 0.0022f;
                    _overviewFocus.x -= delta.x * panScale;
                    _overviewFocus.z -= delta.y * panScale;
                    _lastPinchDist = Mathf.Max(1f, dist);
                    _lastPinchMid = mid;
                }
                ApplyOverviewCamera();
                return;
            }
            _pinching = false;

            // Touch controls in Overview:
            // - 2-finger pinch: always zoom + pan
            // - 1-finger in Pan mode (default in-battle): drag pans camera smoothly, short tap deploys selected division!
            // - 1-finger in Draw mode: drag draws golden formation width & facing arrow!
            if (ts != null && ts.touches[0].press.isPressed)
            {
                var t0 = ts.touches[0];
                Vector2 sp = t0.position.ReadValue();
                if (t0.press.wasPressedThisFrame)
                {
                    if (!IsPointerOverUi(t0.touchId.ReadValue()))
                    {
                        if (Deploying && !string.IsNullOrEmpty(_siegeEngineTool))
                        {
                            if (TryRayGround(sp, out Vector3 gp))
                            {
                                _battle.PlaceOrMoveSiegeEngine(_siegeEngineTool, gp, out string msg);
                                LabHint(msg);
                            }
                        }
                        else if (_overviewDrawMode)
                        {
                            if (TryRayGround(sp, out Vector3 gp))
                            {
                                _dragging = true;
                                _dragStart = _dragEnd = gp;
                                UpdatePreview();
                            }
                        }
                        else
                        {
                            _panning = true;
                            _panMoved = false;
                            _panStartPos = _panLastPos = sp;
                        }
                    }
                }
                else if (_dragging && TryRayGround(sp, out Vector3 gp2))
                {
                    _dragEnd = gp2;
                    UpdatePreview();
                }
                else if (_panning)
                {
                    Vector2 delta = sp - _panLastPos;
                    if (!_panMoved && Vector2.Distance(sp, _panStartPos) > 14f) _panMoved = true;
                    if (_panMoved)
                    {
                        float panScale = _overviewHeight * 0.0023f;
                        _overviewFocus.x -= delta.x * panScale;
                        _overviewFocus.z -= delta.y * panScale;
                    }
                    _panLastPos = sp;
                }
                ApplyOverviewCamera();
                return;
            }
            if (ts != null && ts.touches[0].press.wasReleasedThisFrame)
            {
                if (_dragging)
                {
                    CommitDragIfValid();
                }
                else if (_panning)
                {
                    bool wasTap = !_panMoved;
                    Vector2 tapSp = _panLastPos;
                    _panning = false;
                    if (wasTap && TryRayGround(tapSp, out Vector3 tapGp))
                        QuickMoveSelectedTo(tapGp);
                }
                ApplyOverviewCamera();
                return;
            }

            // Mouse zoom, right/middle drag pan, and left drag (pan or draw per mode)
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    ZoomOverview(Mathf.Exp(-scroll * 0.0012f));
                }
                if (mouse.rightButton.isPressed || mouse.middleButton.isPressed)
                {
                    Vector2 md = mouse.delta.ReadValue();
                    if (md.sqrMagnitude > 0.01f)
                    {
                        float panScale = _overviewHeight * 0.0023f;
                        _overviewFocus.x -= md.x * panScale;
                        _overviewFocus.z -= md.y * panScale;
                    }
                    if (_dragging) { _dragging = false; HidePreview(); }
                    ApplyOverviewCamera();
                    return;
                }
                if (mouse.rightButton.wasPressedThisFrame && !string.IsNullOrEmpty(_siegeEngineTool))
                {
                    _siegeEngineTool = null;
                    LabHint("已切回士兵布阵（拖动地面排阵）");
                }
                Vector2 mp = mouse.position.ReadValue();
                if (mouse.leftButton.wasPressedThisFrame && !IsPointerOverUi(-1))
                {
                    if (Deploying && !string.IsNullOrEmpty(_siegeEngineTool))
                    {
                        if (TryRayGround(mp, out Vector3 gp))
                        {
                            _battle.PlaceOrMoveSiegeEngine(_siegeEngineTool, gp, out string msg);
                            LabHint(msg);
                        }
                    }
                    else if (_overviewDrawMode)
                    {
                        if (TryRayGround(mp, out Vector3 gp))
                        {
                            _dragging = true;
                            _dragStart = _dragEnd = gp;
                            UpdatePreview();
                        }
                    }
                    else
                    {
                        _panning = true;
                        _panMoved = false;
                        _panStartPos = _panLastPos = mp;
                    }
                }
                else if (mouse.leftButton.isPressed)
                {
                    if (_dragging && TryRayGround(mp, out Vector3 gp2))
                    {
                        _dragEnd = gp2;
                        UpdatePreview();
                    }
                    else if (_panning)
                    {
                        Vector2 delta = mp - _panLastPos;
                        if (!_panMoved && Vector2.Distance(mp, _panStartPos) > 12f) _panMoved = true;
                        if (_panMoved)
                        {
                            float panScale = _overviewHeight * 0.0023f;
                            _overviewFocus.x -= delta.x * panScale;
                            _overviewFocus.z -= delta.y * panScale;
                        }
                        _panLastPos = mp;
                    }
                }
                else if (mouse.leftButton.wasReleasedThisFrame)
                {
                    if (_dragging)
                    {
                        CommitDragIfValid();
                    }
                    else if (_panning)
                    {
                        bool wasTap = !_panMoved;
                        Vector2 tapSp = _panLastPos;
                        _panning = false;
                        if (wasTap && TryRayGround(tapSp, out Vector3 tapGp))
                            QuickMoveSelectedTo(tapGp);
                    }
                }
            }

            ApplyOverviewCamera();
        }

        private void QuickMoveSelectedTo(Vector3 targetPoint)
        {
            if (!IsDeployValid(targetPoint))
            {
                if (Deploying) LabHint("阵位无效 · 请避开河道、城门和对方半场");
                else _battle.Hud?.ShowBanner("此处不可列阵", 1.3f);
                return;
            }
            CollectSelectedUnits();
            if (_scratchUnits.Count == 0) return;
            Vector3 avg = AveragePosition(_scratchUnits);
            Vector3 dir = targetPoint - avg;
            dir.y = 0f;
            Quaternion facing = dir.sqrMagnitude > 4f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : DragFacing;
            bool isAll = _useDivisionSelection ? _selectedDivision == SquadDivision.All : _selectedGroup == CommandGroup.All;
            if (isAll && CountPopulatedDivisions() >= 2)
                CommitMacroFiveDivisionFormation(SelectedShape, targetPoint, facing);
            else
                CommitHoldFormation(_scratchUnits, SelectedShape, targetPoint, facing, 0f);
            _battle.Audio?.PlayCommandSignal();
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
                if (Mathf.Abs(pos.x) > limit || Mathf.Abs(pos.z) > limit) return false;

                // Modular City Siege: generous wide exterior deployment for attackers (south + west/east flanks up to +-220m,
                // depth 160m past south wall!) and full interior + north courtyard deployment for defenders.
                if (_battle != null && _battle.ActiveCitySiege != null)
                {
                    float southZ = _battle.ActiveCitySiege.GetSouthWallWorldZ();
                    float wallHalf = Mathf.Max(36f, Mathf.Abs(southZ));
                    if (_enemySide)
                    {
                        bool insideWalls = Mathf.Abs(pos.x) < wallHalf - 2.0f && Mathf.Abs(pos.z) < wallHalf - 2.0f;
                        bool northYard = pos.z > wallHalf + 2.5f && Mathf.Abs(pos.x) <= 220f && pos.z <= wallHalf + 120f;
                        return insideWalls || northYard;
                    }
                    else
                    {
                        if (Mathf.Abs(pos.x) > 220f) return false;
                        bool southExterior = pos.z < southZ - 2.5f && pos.z >= southZ - 160f;
                        bool flankExterior = Mathf.Abs(pos.x) > wallHalf + 4.0f && pos.z >= southZ - 160f && pos.z <= wallHalf;
                        return southExterior || flankExterior;
                    }
                }

                // Classic single-wall Siege (e.g. Hulao Pass): full exterior for attackers, full behind-wall for defenders.
                if (_battle != null && _battle.ActiveSiege != null)
                {
                    return _enemySide ? pos.z > 2f : _battle.ActiveSiege.CanDeployAt(pos);
                }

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
                units[i].SetActiveFormation(shape);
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
                bool match;
                if (_useDivisionSelection)
                {
                    match = _selectedDivision == SquadDivision.All || s.AssignedDivision == _selectedDivision;
                }
                else
                {
                    match = _selectedGroup switch
                    {
                        CommandGroup.Infantry => s.TroopBranch == Branch.Infantry,
                        CommandGroup.Cavalry => s.TroopBranch == Branch.Cavalry,
                        CommandGroup.Archer => s.TroopBranch == Branch.Archer,
                        _ => true
                    };
                }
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
