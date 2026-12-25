# 迁移记录

按固定版本读源码。上游仅供维护时追溯，工具运行不依赖网络、账号、远端模型或上游仓库。

| 上游版本 | 代码与取舍 |
| --- | --- |
| [Claude Code Game Studios · abc0de7](https://github.com/Donchitos/Claude-Code-Game-Studios/tree/abc0de79d6ceb0b5d7aa693945849b3937afbe6a/.claude) · MIT | 研究 agents 下 game-designer、art-director、technical-artist、unity-specialist、performance-analyst 及 skills 下 quick-design、asset-spec、perf-profile。把规则、调参、可验收情境、优先复用和采样证据重写为五个 Codex 角色和项目技能。借鉴 rules/gameplay-code.md 的时间步和职责分离，hooks/validate-assets.sh 的错误分级。不移植提交钩子、强制文档、日志或全员审批。 |
| [blender-agent-studio · 3f4fc0a](https://github.com/ifBars/blender-agent-studio/tree/3f4fc0a26825806beee455b7831ca56b3b70f045) · MIT | 阅读 tools/render-gallery-preview.py、gallery-review.ts 的新批次、取景控制、缺图处理。取 plugins/blender-agent-studio/skills/blender-asset-validation/scripts/render_evidence.py 中 create_contact_sheet。对比保留版本检查，去掉外部裁判依赖。 |
| [blender-modeler · c8f2459](https://github.com/calebrisc/blender-modeler/tree/c8f245982108e2627972768d4311cbe172b58137/scripts) · MIT | 阅读 run_pipeline.py、check_geometry.py 的模型检查与报告。提取 modelkit.py 的 lathe、_object_from_bmesh、_link。旋转输入为角度，与项目 make_cyl 的弧度区分。避免导入无关的制造工艺和布尔切割工具。 |
| [LL3M · b5e79c3](https://github.com/threedle/ll3m/blob/b5e79c3efa862efcc6e4105ce48245230fee3ebf/LICENSE) · Demonstration License | 阅读 main.py 的场景副本、失败回报，blender/headless.py 的单独进程选择和 utils/feedback.py 的反馈入口。许可限非商业学术及评估，未引入代码、服务或协议。多角度本地预览由 MIT 工具和本项目实现。 |
| [blender-skills · 164b01d](https://github.com/EL4CTEO/blender-skills/tree/164b01d081a3a45920402b527c0dddb4b02a3b14/skills) · MIT | 研究 blender-asset-qa/scripts/review_shots.py 的视图和图像模式、blender-animation/scripts/loop_check.py 的根位移处理。提取 blender-asset-qa/scripts/qa_check.py 的 _mesh_world、_islands。封闭道具执行严格检查，外部衣片只记录开放边。 |

三个直接使用的 Python 片段和完整 MIT 许可在 Tools/Studio/vendor。源文件只取所列函数，保留来源和必需的导入。更新时核对原函数与许可，先跑样件。第三方模型使用各自的授权，不能从工具许可推断模型许可。

Codex 角色使用[项目级 TOML](https://developers.openai.com/codex/subagents/)，不锁模型、不改全局配置。宿主不支持自定义角色时直接读取对应文件执行。

维护时在项目根目录运行 `python -B Tools/Studio/check.py`（Python 3.11+），检查角色、路由、库引用、色板和帧耗统计。Blender 运行验证用 [生产技能](../../blender-production/SKILL.md) 里的 build、preview 和 rig。对比只改变 faction 的两次 build，确认换色前后几何一致、FBX 单槽且图像有可见差异。
