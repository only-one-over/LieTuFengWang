# 三国行纪 · RiverMarch

本仓库的主分支用于 Unity 手机版战场开发。可在 [legacy/web](https://github.com/only-one-over/RiverMarch/tree/legacy/web) 查看浏览器版战役、骑乘与战场原型，迁移快照为 [web-final](https://github.com/only-one-over/RiverMarch/tree/web-final)。

## 打开工程

使用 Unity 6000.7.0f1，通过 Unity Hub 打开仓库根目录。主场景为 `Assets/Scenes/MobileBattleSlice.unity`。当前内容包括桥头战场、军令、武将切换、士兵群体渲染和触屏界面。

**公开版缺少三个带有重定向动作的武将 FBX，无法直接复现完整战场。** 有权使用原始文件的开发者请在首次导入前将以下文件放回对应位置，保留仓库中的 .meta。

- `Assets/Art/Generals/HanShuo/HanShuo.fbx`
- `Assets/Art/Generals/LuQingheng/LuQingheng.fbx`
- `Assets/Art/Generals/ShenHeng/ShenHeng.fbx`

原始动作包和建模中间文件位于本地 Tools/MocapRaw 与 Tools/GeneralsV2_Work。重新制作时参阅 [动作重定向脚本](Tools/retarget_generals_mocap.py)，自行取得相应素材及使用许可。第三方素材按各自许可使用，环境素材来源见 [CC0 清单](Assets/Art/CC0/LICENSE_CC0.json)。

## 开发与验证

目录和技能入口见 [AGENTS.md](AGENTS.md)。在 Windows 上补齐资产后，可从 Unity Test Runner 运行 PlayMode 的 CombatPlayModeTests。根目录的 verify_unity.ps1 会重建并保存场景、重新启动编辑器截图，执行前请保存工作并关闭编辑器。
