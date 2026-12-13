# 三国行纪（Phaser 3 + Three.js + TypeScript）开发架构与借鉴指南

> 使用说明与当前资产流水线见 [README](../README.md)。下文保留部分原型阶段的研究记录。

## 1. 当前项目结构

```text
game/
├── .agents/skills/          # 已安全审查并安装的 4 个项目级 Skills
│   ├── phaser-core/         # Phaser 场景生命周期、规则解耦、多场景通信
│   ├── phaser-arcade-physics/ # Arcade 物理、碰撞组、箭矢对象池
│   ├── game-ai/             # FSM、感知、转向、寻路（士兵与大地图领主 AI）
│   └── game-feel/           # 顿帧、屏幕震动、击退与打击感调优
├── src/
│   ├── main.ts              # Phaser.Game 入口配置
│   ├── battle/
│   │   ├── combat.ts        # 移动、选敌、攻防、伤害与战果
│   │   ├── brain.ts         # 目标评分、反应时序、侧移及归队
│   │   ├── exchange.ts      # 动作时间、方向、采样帧和扫过的角度区间
│   │   ├── duelHud.ts       # 来袭提示、打击反馈与动效强度
│   │   └── atlas.ts         # 批次渲染、顶点动画与近景轨迹
│   ├── rules/
│   │   ├── gameState.ts     # 战役状态、初始城池与敌军兵册
│   │   ├── campaign.ts      # 招募、晋升、日结、补给与战后结算
│   │   ├── trade.ts         # 四种商品、逐件报价、成本和载重
│   │   ├── travel.ts        # 官道、地形、行速、预计到达时间与将领移动
│   │   └── world.ts         # 将领决策、驻防、城池归属与市场日结
│   └── scenes/
│       ├── BootScene.ts     # 开局、选将与读档
│       ├── WorldMapScene.ts # 行军、城池交易、平匪令、遭遇与战报
│       ├── campaignView.ts  # 正交镜头、立体城镇、骑乘队伍和投影
│       ├── relief.ts        # 地形网格、水面、官道、桥梁与植被
│       ├── TownScene.ts     # 城镇交互、经营面板与离城
│       ├── townView.ts      # 三维街市、行人、招牌投影
│       ├── BattleScene.ts   # 即时战场（WASD、左键挥砍、1/2/3 军令、士兵混战）
│       └── HudScene.ts      # 平行 HUD 叠加层（日期、军饷、粮草、兵力、军令）
├── references/              # (已加入 .gitignore) 存放克隆的 GitHub 参考仓库
└── docs/architecture.md     # 本架构文档
```

### 近战实现与参考

[TaleWorlds 的方向防御说明](https://www.taleworlds.com/en/News/174)和[战团后续作品的 1.5.7 补丁](https://www.taleworlds.com/en/News/611)涉及防守方向、盾牌与覆盖范围。本项目将错向代价放在体力与少量伤害上。精准格挡、反击窗口与数值是本项目的设计，仍需实机调校。

[动画通知状态](https://dev.epicgames.com/documentation/en-us/unreal-engine/animation-notifies-in-unreal-engine)提供了用一段时间触发交互的思路。这里由 Motion 驱动逻辑和顶点采样。每段从第 0 个样本开始计数，0–2 准备、2–5 出手、5–7 收招。主将动作和 AI 共用时间规则。近景轨迹直接采样模型标记顶点，不给每个士兵增加实时骨架。

[Unity 6 对扫掠检测的说明](https://docs.unity3d.com/cn/6000.0/Manual/sweep-based-ccd.html)指出线性扫掠存在旋转盲区。这里横向动作覆盖两个时间点之间扫过的角区间，纵向动作检查中段时间与正面夹角。候选目标来自已有空间索引，结算时检查当前位置和城墙遮挡。仍是平面范围近似，未按骨骼、网格或完整位移轨迹做连续碰撞。近战先登记当帧接触，再统一结算。远程固定落点，在落地时按空间索引重新查询落点附近的敌方单位，使用城墙遮挡与单位半径过滤。

仅涉及玩家的事件进入反馈队列。短暂停顿影响战场模拟，HUD 使用独立显示时间，避免多次受击叠加长停顿。H 可关闭顿帧等动效。

## 2. 已拉取并拆解的 GitHub 开源仓库

> ⚠️ **开源协议提醒**：`Webband` 采用 **AGPL-3.0-or-later** 协议，我们**只学习其架构思想与设计模式，不直接复制其源码**。

### ① `references/Webband`（浏览器端《骑砍：战团》完整参考）
拆解 `CLAUDE.md` 与源码结构后，最值得引入本项目的 5 个工程实践：
1. **单一 `state` + `Save.migrate` 存档链**：所有战役状态集中在一个可序列化对象中（3 手动槽 + 5 自动滚动槽 + JSON 导入导出），新增字段用 `ensureX()` 兼容旧存档。
2. **单一伤害结算口（`afterArmor` 模式）**：所有护甲、伤害类型（斩/刺/钝）和难度系数只走一个纯函数，杜绝伤害公式散落各处。
3. **复杂界面走 HTML/DOM 叠加层**：进城、酒馆招兵、市场跑商、部队编组、外交等重文字界面用 HTML Overlay，Canvas/Phaser 专注渲染大地图与即时战场（与 `phaser-core` Skill 建议一致）。
4. **渲染与模拟严格解耦**：`update()` 修改状态，`render()` 只读状态不掷骰子；离屏烘焙静态地图元素，减少每帧开销。
5. **无头（Headless）数值模拟测试**：像 `Webband/tools/` 中的 `balance.js`、`economy.js`、`sim.js` 一样，利用我们纯 TS 的 `src/rules/` 直接在 Node 中跑 200 天自动模拟，验证粮草、军饷与兵种平衡。

### ② `references/tribes`（Phaser 3 2D 军团自治参考）
拆解 `src/sprites/units/Unit.js` 与 `src/components/pathfinder.js` 后，值得借鉴：
1. **Phaser 3 单位基类封装**：`Unit extends Phaser.GameObjects.Sprite` 统一管理目标点、路径队列、移动速度与状态更新。
2. **A* 网格寻路与事件驱动刷新**：使用 `easystarjs` 开启对角线且禁用穿墙角（`disableCornerCutting`），地形变化时通过场景事件 `pathfindingGridUpdated` 按需重算路径，而非每帧寻路。

## 3. 核心架构原则

1. **规则层（`src/rules/`）与渲染层（`src/scenes/`）解耦**：
   大地图势力、城池、兵种数值、经济与存档逻辑全部放在纯 TypeScript 模块中，Phaser 场景只负责绘制与转发玩家输入。
2. **双场景 + 平行 HUD**：
   - `WorldMapScene` 与 `BattleScene` 通过 `this.registry` 共享 `CampaignState`；
   - `HudScene` 平行常驻在最顶层，监听 `hud-dirty` 事件按需刷新。
3. **骑砍式战场 AI 分层（参考 `game-ai` Skill）**：
   `军令（冲锋/跟随/坚守） -> 目标感知 -> 转向/站位 -> 攻击判定`。

## 4. 当前可接续的开发范围

### 平匪令

开局统领十六人，平定三支敌队后可继续游历或重新起兵。Q 查看任务，B 向最近敌队行军。点击城池可募兵、购粮、休整或接一份悬赏。地图每行军 2.5 秒推进一日，休整另计一天。日结扣粮饷，士气影响友军伤害。

战场按双方兵册生成单位。WASD 移动，右键拖动或 Q/E 转向，滚轮缩放，左 Shift 疾驰，左键朝主将正面挥击，P 暂停，1/2/3 切换冲锋、跟随和坚守。主将每战恢复满血。Esc 撤军和主将败退都会退回最近城池，双方阵亡者不再出战。败退另扣两成军资。胜利移除敌队，匹配的悬赏自动兑现。

### 数据流与扩展

- BootScene 在 registry 中建立 campaign。WorldMapScene 把实际敌队对象传给 BattleScene。战场只修改局部兵员，结束时统一调用 settle 写回兵册、奖励和战报。
- 借鉴 Webband 的版本化存档思路，src/save.ts 使用本地单槽 sanguo.campaign.v1。开局、停步、进城操作、日结与战后保存，委托按敌队 ID 恢复。战中刷新会回到战前。浏览器限制本地文件存储时，HUD 会提示。新开局覆盖已有进度。
- 匪队为固定遭遇点，world.ts 负责军队日结、攻城与交易。路网与河流只作示意。
- src/battle/combat.ts 处理地面坐标、阵型、近战与飞行中的箭矢。AI 每 130 毫秒更新目标。场地活动范围 104 × 104 米，周边城楼、林带为远景。
- src/battle/view.ts 负责第三人称镜头、雷达与战场 HUD。valley.ts 创建山谷，models.ts 用实例化绘制人马和场景部件。BattleScene 借用 Phaser 的帧循环，退出后移除专用画布及输入监听。3D 战场需要 WebGL 2。
- 参考 references/slg 区分驻扎与行军粮耗的设计，每四名轻骑行军每日额外消耗一份粮草，不满四人按四人计。参考仓库均未接入运行依赖。

执行 `npm run offline` 生成 dist/三国行纪.html，可直接双击打开。常规构建会重建 dist 目录，重新交付单文件时请使用 offline 命令。
