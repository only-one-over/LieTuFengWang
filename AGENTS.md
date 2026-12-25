# 三国行纪 · Unity 手机版

本仓库负责手机版战场。旧版 E:/game 仅供参考，除非用户明确指定修改。尊重用户的只读边界。改代码前说明问题、原因、改动范围和副作用。先查看已有改动，未跟踪文件也按用户资产保护。

## 技能

- 轻量协作。单一任务直接执行。跨系统玩法、设计验收或性能对比读 [studio-workflow](.agents/skills/studio-workflow/SKILL.md)。需要 Blender 建模、资产复用或渲染对照时读 [blender-production](.agents/skills/blender-production/SKILL.md)。角色按需选用，默认不派生会话、不创建例行文档。
- 新增风格化三国资产遵循 [美术规范](.agents/skills/blender-production/references/style.md)。既有写实资产和场景保持现状。离线样件输出到 Artifacts/Studio，不自动发布到 Assets。

- 跨模块或不确定时查 [.agents/skills/router/SKILL.md](.agents/skills/router/SKILL.md)。明确任务直接读对应专项，按需加载。
- 修改游戏内容前读 [rivermarch-unity](.agents/skills/rivermarch-unity/SKILL.md)。通用技能中的引擎版本、包和路径以 ProjectSettings/ProjectVersion.txt、Packages/packages-lock.json 和本仓库实际代码为准。技能存在不代表 MCP 已连接。
- 项目技能统一放在 .agents/skills/<小写短横线名称>/SKILL.md，目录名与 name 一致。description 写清触发条件。案例放 references，辅助脚本放 scripts。新技能同步更新 router 表，检查名称、引用和重复职责。跨项目通用能力放用户技能目录，避免在项目复制插件缓存。

## 文件归属

| 路径 | 内容 |
| --- | --- |
| Assets/Scripts/Battle、Combat、Mobile | 战场调度与人群、角色战斗、移动端输入与画质 |
| Assets/Editor、Assets/Tests/PlayMode | 编辑器生成步骤与运行测试 |
| Assets/Art、Shaders、Prefabs、Scenes | 导入素材、着色器、预制体、场景。主场景为 MobileBattleSlice |
| Tools、Tools/MocapRaw、RawCC0 | 离线制作脚本、原始动作、原始贴图。现有脚本路径保持稳定 |
| Tools/Verification | 归档和验证辅助脚本 |
| Artifacts/Verification、Artifacts/Captures、Builds | 验证批次、录屏与抓帧、可执行构建。按需生成，不提交 |
| Backup | 本地备份。不要当作运行资源或源码入口 |

资源移动保留 .meta 和 GUID，先查代码、生成器、Resources 和 StreamingAssets 的路径引用。不要手改 Library、Logs、IDE 生成文件或把工具安装到 Assets。

## 验证与归档

- 根目录运行 ./verify_unity.ps1 会重建并保存项目内容，再启动独立 Unity 进程冷启动验证。只读检查和文档变更不运行它。编辑器旧产物在启动前归档，成功退出后归档本轮结果。失败先查看根目录日志。
- PlayMode 独立运行。编辑器退出后执行 ./Tools/Verification/Archive-Results.ps1 -Scope PlayMode。使用 -WhatIf 可先预览。默认 All 包含 Editor 和 PlayMode。脚本只处理根目录 verify_*.png、unity_setup.log、unity_coldboot.log、unity_playmode.log、playmode_results.xml。
- 批次在 Artifacts/Verification/<归档时间>-<范围> 下，按 Screenshots、Logs、Tests 分类。时间表示归档时刻。对照当次日志、截图和 XML 报告结论，明确缺失项和未做的真机验证。
