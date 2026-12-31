using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.UI;

namespace RiverMarch.Battle
{
    public sealed partial class TacticalCommandController
    {
        public bool Deploying { get; private set; }
        private LabPlan _lab;
        public bool IsLabBattle => _lab != null;
        private LabUI _deploymentUI;
        private bool _enemySide;
        private string _siegeEngineTool; // null = troop drag; "rammer" | "siege_tower" | "ladder"
        private Text _hint,_selection,_startOrder;
        private readonly List<(BattleSoldier unit,Vector3 pos,Quaternion facing)> _initial = new();
        private readonly FormationShape[] _opponentShapes = new FormationShape[4];
        private readonly FormationShape[] _opponentDivisionShapes = new FormationShape[CampaignCatalog.DivisionCount];
        private Quaternion DragFacing => _enemySide ? Quaternion.Euler(0,180,0) : _battle.FormationFacing;
        private FormationShape[] Shapes => _enemySide ? _opponentShapes : _groupShapes;
        private FormationShape[] DivShapes => _enemySide ? _opponentDivisionShapes : _divisionShapes;

        public void BeginDeployment(LabPlan plan)
        {
            _lab=plan;
            Deploying=true;
            var bounds = new Bounds(_hero.transform.position, Vector3.zero);
            foreach (var u in _battle.AllSoldiers)
            {
                bounds.Encapsulate(u.transform.position);
                u.enabled=false;
                if (!u.IsBoss) _initial.Add((u,u.transform.position,u.transform.rotation));
            }
            _hero.enabled=false;
            _battle.Hud.HudCanvas.gameObject.SetActive(false);
            _battle.Hud.enabled=false;
            EnterOverview();
            Time.timeScale=0;
            bool siege = plan.map == BattleFieldKind.Siege;
            _overviewFocus = siege ? Vector3.zero : bounds.center;
            float fitWidth = (bounds.size.x + 10f) * 1.30f / Mathf.Max(1f, _cam.aspect);
            float fitDepth = (bounds.size.z + 5f) * 1.44f;
            _overviewHeight = siege ? 114f : Mathf.Clamp(Mathf.Max(fitWidth, fitDepth), 48f, 240f);
            ApplyOverviewCamera();
            var ui=_deploymentUI=new LabUI(100);
            var row=ui.Bar("Formation",6,50,true);
            ui.Button(row,"我军",UiSkin.Jade,()=>Side(false));
            ui.Button(row,"敌军",UiSkin.Crimson,()=>Side(true));
            for (int i=0;i<CampaignCatalog.DivisionCount;i++)
            {
                var div=(SquadDivision)i;
                ui.Button(row,CampaignCatalog.DivisionName(div),UiSkin.Slate,()=>{
                    CancelDrag();
                    SelectDivision(div);
                    FocusSelection();
                });
            }
            ui.Button(row,"移镜/画阵",UiSkin.GoldBtn,()=>{ SetOverviewDrawMode(!_overviewDrawMode); LabHint(_overviewDrawMode?"当前：画阵（拖地拉出阵线）":"当前：移镜（拖屏移动视野，点地调阵）"); });
            ui.Button(row,"撤销部署",UiSkin.Slate,RestorePositions);
            ui.Button(row,"返回配兵",UiSkin.Cobalt,LabPlan.Enter);
            ui.Button(row,"开战",UiSkin.GoldBtn,StartFighting);
            var tools=ui.Bar("Formation tools",6,49,false);
            for(int i=0;i<CampaignCatalog.FormationCount;i++)
            {
                var shape=(FormationShape)i;
                ui.Button(tools,CampaignCatalog.FormationName(shape),UiSkin.Slate,()=>ChangeShape(shape));
            }
            _startOrder=LabUI.Caption(ui.Button(tools,"开局军令",UiSkin.GoldBtn,ToggleOpening,132));
            ui.Button(tools,"拉近",UiSkin.Cobalt,()=>Zoom(.78f));
            ui.Button(tools,"拉远",UiSkin.Cobalt,()=>Zoom(1.28f));
            ui.Button(tools,"定位",UiSkin.Jade,FocusSelection);
            var info=ui.Bar("Selection",60,36,true);
            _selection=ui.Label(info,"",UiSkin.BrassBright,16,292);
            _hint=ui.Label(info,"",UiSkin.Parchment,15);
            if (plan.citySiegeSim && _battle.ActiveCitySiege != null)
            {
                var sBar = ui.Bar("SiegeEngines", 60, 42, false);
                ui.Button(sBar, "布阵", UiSkin.Jade, () => { _siegeEngineTool = null; LabHint("已切回士兵布阵（拖动地面排阵，城外广阔区域皆可部署）"); }, 82);
                ui.Button(sBar, "攻城车", UiSkin.GoldBtn, () => { _siegeEngineTool = "rammer"; LabHint("点击南外城墙外地面部署【攻城车】"); }, 86);
                ui.Button(sBar, "云梯", UiSkin.GoldBtn, () => { _siegeEngineTool = "siege_tower"; LabHint("点击南外城墙外地面部署【云梯（攻城塔）】"); }, 82);
                ui.Button(sBar, "撤除选中", UiSkin.Crimson, () =>
                {
                    if (string.IsNullOrEmpty(_siegeEngineTool)) { LabHint("请先选中攻城车 / 云梯"); return; }
                    _battle.RemoveSiegeEngine(_siegeEngineTool, out string msg);
                    LabHint(msg);
                }, 102);
            }
            RefreshDeployment();
        }

        void CancelDrag()
        {
            _dragging=false;
            _dragValid=false;
            HidePreview();
        }

        void Side(bool enemy)
        {
            CancelDrag();
            _enemySide=enemy;
            FocusSelection();
        }

        void Zoom(float factor)
        {
            float maxH = (_battle != null && (_battle.ActiveCitySiege != null || _battle.ActiveSiege != null)) ? 340f : 260f;
            _overviewHeight=Mathf.Clamp(_overviewHeight*factor,26,maxH);
            ApplyOverviewCamera();
        }

        void FocusSelection()
        {
            CollectSelectedUnits();
            if (_scratchUnits.Count>0) _overviewFocus=AveragePosition(_scratchUnits);
            ApplyOverviewCamera();
            RefreshDeployment();
        }

        void ChangeShape(FormationShape shape)
        {
            CancelDrag();
            if (_useDivisionSelection)
            {
                DivShapes[(int)_selectedDivision] = shape;
                if (_selectedDivision == SquadDivision.All)
                    for (int i = 0; i < CampaignCatalog.DivisionCount; i++) DivShapes[i] = shape;
            }
            else
            {
                Shapes[(int)_selectedGroup] = shape;
                if (_selectedGroup == CommandGroup.All)
                    for (int i = 0; i < 4; i++) Shapes[i] = shape;
            }
            CollectSelectedUnits();
            RefreshDeployment();
            if (_scratchUnits.Count > 0)
            {
                bool isAll = _useDivisionSelection ? _selectedDivision == SquadDivision.All : _selectedGroup == CommandGroup.All;
                if (isAll && CountPopulatedDivisions() >= 2)
                    CommitMacroFiveDivisionFormation(shape, AveragePosition(_scratchUnits), DragFacing);
                else
                    CommitHoldFormation(_scratchUnits, shape, AveragePosition(_scratchUnits), DragFacing, 0);
            }
        }

        bool FitLabSlots()
        {
            for(int i=0;i<_scratchWorld.Count;i++)
            {
                var p=_scratchWorld[i];
                BattleTerrainHeight.ConstrainObstacles(ref p,.55f);
                if(!IsDeployValid(p)) return false;
                p.y=BattleTerrainHeight.SampleHeight(p.x,p.z);
                _scratchWorld[i]=p;
            }
            return true;
        }

        void RestorePositions()
        {
            CancelDrag();
            foreach(var (unit,pos,facing) in _initial)
            {
                unit.transform.SetPositionAndRotation(pos,facing);
                unit.SetCustomFormation(Vector3.zero,pos,true,facing);
            }
            System.Array.Clear(_groupShapes,0,4);
            System.Array.Clear(_opponentShapes,0,4);
            _battle.ResetSiegeEnginePositions();
            FocusSelection();
            LabHint("双方与攻城器械已恢复初始位置，开局军令保留");
        }

        void LabHint(string text) { if (_hint) _hint.text=text; }

        int OrderIndex(Branch branch,bool opponent) => (opponent?3:0)+(int)branch;

        void ToggleOpening()
        {
            int first=_enemySide ? 3 : 0;
            int index=_selectedGroup==CommandGroup.All ? first : first+(int)_selectedGroup-1;
            int value=1-_lab.opening[index];
            if (_selectedGroup==CommandGroup.All)
                for(int i=0;i<3;i++) _lab.opening[first+i]=value;
            else _lab.opening[index]=value;
            RefreshDeployment();
        }

        void RefreshDeployment()
        {
            int n=CountSelected();
            var bonus = CampaignCatalog.GetFormationBonus(SelectedShape);
            _selection.text=$"{(_enemySide?"敌军":"我军")} · {ActiveSelectionLabel()} {n} 人 · {CampaignCatalog.FormationName(SelectedShape)}";
            int first=_enemySide ? 3 : 0;
            int index=_selectedGroup==CommandGroup.All ? first : first+(int)_selectedGroup-1;
            bool mixed=_selectedGroup==CommandGroup.All &&
                (_lab.opening[first]!=_lab.opening[first+1] || _lab.opening[first]!=_lab.opening[first+2]);
            _startOrder.text="开局 · "+(mixed?"分组军令":_lab.opening[index]==1?"冲锋":"坚守");
            LabHint(n==0 ? "此部暂无士兵" : $"{bonus.ShortTag} · 拖动地面布阵（可切「移镜/画阵」移动视野）");
        }

        public void StartFighting()
        {
            if (!Deploying) return;
            CancelDrag();
            _lab.Save();
            foreach(var unit in _battle.AllSoldiers)
            {
                int index=OrderIndex(unit.TroopBranch,!unit.IsAlly);
                unit.SetOrder(unit.IsBoss || _lab.opening[index]==1 ? ArmyOrder.Charge : ArmyOrder.Hold);
                unit.enabled=true;
            }
            Deploying=false;
            _siegeEngineTool=null;
            _enemySide=false;
            SelectGroup(CommandGroup.All);
            ExitOverview();
            _hero.enabled=true;
            _battle.Hud.enabled=true;
            _battle.Hud.HudCanvas.gameObject.SetActive(true);
            _battle.Audio.PlayHorn();
            _battle.Audio.PlayWarDrum();
            _battle.Audio.SetCombatActive(true);
            _deploymentUI.Dispose();
            _deploymentUI=new LabUI(98);
            var retry=_deploymentUI.skin.Btn(_deploymentUI.root,"重新部署",UiSkin.Lacquer,()=>_lab.Launch(),14);
            UiSkin.AnchorRect((RectTransform)retry.transform,new Vector2(1,.65f),Vector2.right+Vector2.up*.5f,
                new Vector2(-12,0),new Vector2(104,38));
            var change=_deploymentUI.skin.Btn(_deploymentUI.root,"修改配兵",UiSkin.Lacquer,LabPlan.Enter,14);
            UiSkin.AnchorRect((RectTransform)change.transform,new Vector2(1,.65f),Vector2.right+Vector2.up*.5f,
                new Vector2(-12,-44),new Vector2(104,38));
        }
    }
}
