# 裂土封王 · LieTuFengWang

<p align="center">
  <img src="Assets/Art/Icons/AppIcon_LieTuFengWang.png" width="128" alt="裂土封王图标" />
</p>

**《裂土封王》** 是一款基于 **Unity 6 (`6000.7.0f1`) + URP 17** 开发的移动端 3D 动作策略与攻城沙盒游戏（内部代码命名空间沿用 `RiverMarch`）。玩家可在四境争锋（圣冠、曜石、绯岚、霜牙）的开放大地图上自由行军、跑商经营、建城募兵，并亲率千人军阵或操纵主将投身实时野外会战与云梯攻城战。

- **最新版本下载**：[Release v1.0（Android ARM64 APK）](https://github.com/only-one-over/LieTuFengWang/releases/tag/v1.0)

---

## 核心玩法与特性（v1.0）

- **开放大地图与骑砍式版图**：32 座城池/村镇、14 座可通行跨河桥梁，支持缩放切换势力领土版图视图；内置领主巡逻、商队跑商与劫匪生态。
- **千人 3D 战场与云梯攻城**：支持大规模野外会战与带冲车、云梯的城池攻坚；主将战败后部队可继续作战。
- **八阵五部与战术俯视指挥**：内置 **8 种古典阵型**（横阵 / 锥形阵 / 方阵 / 散阵 / 圆阵 / 雁行阵 / 鹤翼阵 / 鱼鳞阵）与 **五部编队**（全军 / 前锋 / 中军 / 左翼 / 右翼 / 后卫）；俯视指挥支持双指缩放、移镜/画阵切换、倍速播放及三态自动战斗（手动 / 委派主将 / 全军自动）。
- **城建模板、动态贸易与实景进城**：支持城池建设模板（3 套内置 AI 模板 + 玩家自定义模板与分级产量上限）、按区域供需与特产分化的物资/装备贸易；可打开城门步入 3D 城内，与守门卫兵、市民、小贩及领主对话，并在三级城池酒馆招募家族成员。
- **主将捏脸与兵种工坊**：开局支持文化加成、3D 角色捏脸与属性分配；内置「人物编辑」与「兵种编辑」工坊，支持自定义兵种装备配置。
- **移动端性能与多机型适配**：ARM64 IL2CPP、Vulkan / OpenGL ES 3.1 双图形后端、Native Graphics Jobs、Swappy 帧步调、ORCA 人群避障 + GPU Instancing 群体渲染、ZLinq / MemoryPack 存档优化；全面适配 20:9 超宽手机、刘海安全区与 4:3 平板/折叠屏热切换。

---

## 开发环境与打开工程

- **Unity 版本**：`6000.7.0f1`（见 [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt)）
- **渲染管线**：URP 17（`Assets/Settings/Mobile_RPAsset.asset`）
- **输入系统**：Unity New Input System（触屏虚拟摇杆 + 鼠标/键盘兼容）

使用 Unity Hub 打开仓库根目录即可。入口场景列表位于 `ProjectSettings/EditorBuildSettings.asset`，核心场景包括：

- `Assets/Scenes/TitleScreen.unity`（主界面与开局配置）
- `Assets/Scenes/WorldMap.unity`（四境大地图沙盒）
- `Assets/Scenes/CityBuilder.unity`（3D 城内漫步与城建经营）
- `Assets/Scenes/MobileBattleSlice.unity`（3D 野外会战与攻城战场；公开仓库中按本地构建需要通过编辑器脚本生成便携场景）

---

## 目录结构

| 路径 | 说明 |
| --- | --- |
| `Assets/Scripts/Battle`、`Combat`、`Mobile` | 战场调度、人群避障与渲染、主将与士兵战斗、触屏 HUD 与多机型适配 |
| `Assets/Scripts/Campaign`、`Town`、`Title` | 大地图沙盒、经济贸易、劫掠生态、领主对话、城池管理与主菜单 |
| `Assets/Editor`、`Assets/Tests` | 场景/美术烘焙工具、Android 一键打包器、EditMode / PlayMode 自动化测试 |
| `Assets/Art`、`Shaders`、`Prefabs`、`Scenes` | 游戏美术资源、自定义 URP 着色器、预制体与场景（CC0 环境素材清单见 [LICENSE_CC0.json](Assets/Art/CC0/LICENSE_CC0.json)） |
| `Tools` | 离线 Blender 资产处理与验证归档脚本 |

---

## 测试与打包

- **开发规范与技能入口**：见 [AGENTS.md](AGENTS.md)
- **自动化测试**：可通过 Unity Test Runner 运行 `EditMode` 与 `PlayMode`（如 `CombatPlayModeTests`、`WorldMapNavigationPlayModeTests`、`MobileSchedulingEditModeTests`）
- **Android APK 构建**：Unity 菜单 `RiverMarch -> Build -> Android APK`（或批处理调用 `RiverMarch.Editor.RiverMarchAndroidBuilder.BuildApk`），输出至 `Builds/裂土封王.apk`
- **场景验证**：根目录运行 `./verify_unity.ps1`（执行前请关闭已打开的 Unity 编辑器）
