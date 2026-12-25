---
name: blender-production
description: RiverMarch 离线 Blender 资产生产。用于查看模型库、制作原创参数化道具、复用士兵骨架、配色对照、检查 FBX 和交付 Unity 候选件。
---

# Blender 资产生产

从仓库根目录操作。先读 [美术规范](references/style.md) 和 [库](../../../Tools/Studio/library.json) 相关项。已有合适资产先 preview。检查原作者、许可文件、用途、改编与再分发条件。来源不全仅本地评估。不要运行第三方下载包内的脚本。

本机使用项目已有的独立 Python 环境，或替换为带 bpy 4.5、NumPy 的解释器。不要在有未保存工作的 Blender 窗口运行批处理。以下命令按需要选一条。

```powershell
$py = 'E:\game\.asset-env\Scripts\python.exe'
$tool = 'Tools/Studio/studio.py'
& $py $tool list
& $py $tool preview soldier
& $py $tool preview ranger
& $py $tool rig infantry
& $py $tool build war_drum --faction wu --segments 16
```

- 每次在 Artifacts/Studio 生成唯一批次。preview 读取已登记 FBX。soldier 选单个 LOD 和指定装备，ranger 需要本机 Quaternius 原包。未配 albedo 的资产只看白模。rig 输出独立 rig.blend 与骨骼父子表。general 只登记现有生成入口，不自动导入旧版工具链。
- 新静态道具在 Tools/Studio/models.py 实现配方，在 RECIPES 和 library.json 登记同名键、来源与预算。复用现有 make_box、make_cyl、make_rod 和旋转成形 turned。返回地面原点单网格，只用库内色板。不要在旧生成器里调用写入 Assets 的 main 或 export_fbx。角色蒙皮与贴图资产不能走纯色道具打包。
- build 保存可编辑 model.blend，另导出 model.fbx 和 palette.png。回读检查几何、槽位和贴图。失败先读 report.json。completed 仅表示脚本完成。三视图来自回读结果。
- 看 sheet.png 的正面、斜面和背面，标出最影响游戏辨识的一处。每轮只改一个因素。需要对比时用 `& $py Tools/Studio/compare.py sheets <旧批次目录> <新批次目录>`，上旧下新，检查两份 report 的输入和渲染版本。按包围盒自适应取景，实际比例另查尺寸。效果无改善保留旧版。只需在回复里记录取舍，视觉判断不伪装成机器评分。
- 获得项目接入任务后按 rivermarch-unity 发布。FBX 和色板成对使用，URP 共享材质的 Base Map 指向色板，Point 采样，关闭 mipmap 和有损压缩，禁用依赖 UV 梯度的法线贴图。另验光照、距离与性能。
