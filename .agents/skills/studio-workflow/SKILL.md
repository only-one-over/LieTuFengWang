---
name: studio-workflow
description: RiverMarch 的跨系统玩法策划、需求拆分、角色分工、交付验收和同条件性能对比。单点修复或纯美术制作直接走对应专项。
---

# 最小工作流

1. 只读核对现有改动和真实入口。用一句话写出玩家目标、限制与可观察结果。需求明确就直接做。无须创建策划案或工作日志。
2. 策划按「输入 → 状态变化 → 反馈 → 结算」梳理一条成功路径和一条失败边界。指出可调参数、权衡、数据所有者。沿用项目已有配置方式。原型、新机制先做一个可玩切片。
3. 仅在需要专业判断时读下表一行和对应角色。当前会话可直接执行角色职责。用户明确委派且宿主支持时才启动专员，给出问题、可写路径和验收条件。修改同一文件的任务串行。交接只带结论、证据路径、未决风险。
4. 改动前说明原因、范围、副作用。按改动层级验证一次。仅在新证据表明失败时追加检查。结尾区分已验证、未验证，不承诺未测的帧率或画质。

| 问题 | 角色文件 | 交付 |
| --- | --- | --- |
| 兵种克制、战役收益 | [game_designer](../../../.codex/agents/game_designer.toml) | 规则、数值口径、边界例 |
| 造型、阵营辨识 | [art_director](../../../.codex/agents/art_director.toml) | 具体图中位置、首要修正 |
| 骨架、材质、资产成本 | [technical_artist](../../../.codex/agents/technical_artist.toml) | 样件、实测成本、交接限制 |
| 战斗、存档、移动端 | [unity_engineer](../../../.codex/agents/unity_engineer.toml) | 最小实现和验证 |
| 掉帧、内存、回归 | [performance_analyst](../../../.codex/agents/performance_analyst.toml) | 采样证据和优先实验 |

## 选最短验收路径

- 战役例。先在 CampaignRules 定义增援消耗，沿 CampaignRuntime、BattleVerticalSlice 追踪进入与结算。用名册 10 人、出战 6 人、阵亡 2 人检验结算剩 8 人，重复回调不能再扣。此为验收示例，不改变游戏规则。
- 只读、规则和工具改动不重建 Unity。离线样件走 [blender-production](../blender-production/SKILL.md)。改 Unity 内容走 [rivermarch-unity](../rivermarch-unity/SKILL.md)，已有自动生成入口时改源头，保留 .meta 和 GUID。
- 仅做帧耗对比时，先固定设备、版本、温度、兵数、机位、分辨率、画质、预热和采样区间。取相同口径逐帧毫秒 CSV，执行 `python Tools/Studio/compare.py frames before.csv after.csv --column frame_ms --fps 30`。P95 用最近秩，差值为后减前。该工具只汇总已有样本。归因时再读 performance-optimization，用 Profiler/真机抓帧核对瓶颈。不要将批量渲染次数等同于实际 Draw Call。

需要审计上游来源时再读 [迁移记录](references/upstream.md)。
