---
name: router
description: 裂土封王手机版跨模块开发或任务归属不清时选择项目技能。已有明确专项任务时直接使用对应技能。
---

# 裂土封王技能导航

先读项目根目录 AGENTS.md。只读请求保持只读。改 Unity 游戏内容先读 rivermarch-unity，再按当前问题选择最相关的专项技能。
从项目根目录打开 .agents/skills/<name>/SKILL.md。以下每一行按问题顺序对应技能，可按需组合。

| 问题 | 技能 |
| --- | --- |
| 跨系统策划、验收、专业角色选择、性能对比 | studio-workflow |
| Blender 三维资产建模、参数变体、骨架复用、三视图和导出检查 | blender-production |
| 士兵行为、复杂决策、地形寻路 | game-ai、ai-behavior-trees-utility-ai、unity-navmesh |
| 脚本、配置资产、物理碰撞 | unity-csharp-scripting、unity-scriptableobjects、unity-physics |
| 操作缓冲、Unity 输入接入、HUD | input-systems、unity-input-system、game-ui-ux |
| 人物动作、镜头、打击反馈、声音 | unity-animation、camera-systems、game-feel、audio-design |
| 视觉方向、资产制作、着色器、地图 | game-visuals、create-game-assets、shader-programming、level-design |
| 帧耗时、安装包大小、打包 | performance-optimization、unity-build-size、unity-build-pipeline |
| 角色成长、对话、存档 | rpg、dialogue-systems、save-systems |
| 明确涉及二维瓦片地图 | unity-tilemap-2d |

桥头拥堵先查看 BattleSoldier 的目标和阵位，再查 SoldierCrowdManager 邻域分离。确认项目使用导航网格后才引入导航专项。
百人掉帧先看性能采样，区分寻敌、动画和渲染开销。编辑器帧率不能代表手机表现。
参考网页版时按需查看 E:/game/.agents/skills/army-command-ai/SKILL.md，核对两端坐标、命令和状态，不直接复制 TypeScript 路径。
跨引擎问题才查 references/general-router.md，引用的通用技能须先确认可用。
