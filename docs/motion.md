# RiverMarch 动作生产与战斗判定

## 玩家操作

按 J 进入校场。轻点左键直接出手，按住并划动选方向，准备完成后继续按住蓄力，松开出手。主将轻装步行、重甲步行、骑乘分别使用环首刀、重刃、骑刀的时间和冲击参数。弓兵沿用远程弹道。H 关闭局部停顿和强动效，N 静音。

## 烘焙数据

[动作源](../tools/art/motion.py) 定义 18 个片段。人物有 172 个样本，战马的前 46 个样本与人物片段对齐，另有独立片段，详见[护甲与骑乘说明](horseback.md)。片段表同时写入 [Unity 导出目录](../UnityBridge/Assets/RiverMarch/clips.json) 和网页模型库。start 从零开始，Blender 时间轴从一开始。count 是采样数，duration 是标称秒数，contact 为归一化出手区间，空数组表示无接触窗口。循环片段省略重复尾样本，单次片段保留尾样本。

程序化层驱动根节点重心、躯干扭转、反侧手臂和收势。片段在 Blender 中按采样顺序排列，FBX 的统一帧率只用于存放采样，播放时按片段时间重新定时。攻击各阶段由 [动作配置](../src/battle/weapons.ts) 覆盖，位移循环按实际距离推进。人物和坐骑的移动周期共用相位。近景用腿部遮罩叠加步态，非移动状态保留完整发力姿势。无实时 IK 或逐人骨架。

## 导入授权的 FBX

把动作文件和映射 JSON 放在同一个本地目录。例如以下映射从单个带动画的骨架读取步态。文件名、源骨名、许可和范围须换成实际值。键为目标骨名，值为源骨名。

```json
{
  "walk": {
    "file": "walk.fbx",
    "license": "填写来源、作者和许可",
    "range": [1, 31],
    "bones": {
      "torso": "Spine",
      "thigh1": "RightUpLeg",
      "thigh-1": "LeftUpLeg",
      "shin1": "RightLeg",
      "shin-1": "LeftLeg"
    },
    "weight": 0.82,
    "axes": {"torso": [0, 0, 0]},
    "models": ["captain", "infantry", "guardFoot"]
  }
}
```

在项目根目录运行 `./tools/art/rebuild.ps1 -Motions ./references/motions/map.json`。不传 Motions 时重建内置动作。脚本会覆盖同名 Blender、FBX、模型库和离线包，保留手工改动前请另存。

- 使用 FBX 导入后的活动动作。多骨架时用 rig 指定对象名。range 使用导入后的帧号，循环片段的结束帧应与起始帧同姿。
- 通过源骨静止方向、对象旋转和可选 axes 校正，将局部旋转增量映射到目标骨架。axes 为 XYZ 欧拉角，单位为弧度。weight 为导入旋转的球面插值权重。未映射关节沿用程序化姿势。根位移、骨长和脚底约束不会自动迁移。
- 省略 models 会影响所有人形。骑乘动作宜单独指定 general、guardRide 和 rider。外部骨架若含扭转辅助骨、不同静止姿势或多动作，需先选择动作并校准。当前用项目导出的 captain.fbx 回读了 3 根骨骼，共 36 个样本。
- license 记录来源，不能自动判定授权。发布前核对源动作、导出模型和烘焙数据的再分发条件，保留署名。默认包未引入外部动作文件。

## 战斗与性能

[扫掠检测](../src/battle/sweep.ts) 读取三截面的中心，按根、中、尖顺序存放每帧 9 个坐标。主将与距主将 14 米内的近战单位按出手区间、相对位移和旋转分步检测两段轨迹与竖直目标的重叠。它是离散近似，陡坡和高速转向仍可能出现误差。远处按角度和距离判定。攻击每次只结算一个目标。

Combat 在位移与边界处理后建立一次动态空间网格，供下一步感知、本帧接触、弹道落点和人群分离使用。先登记接触，再统一扣血。击退在后续步长内衰减。局部停顿只减掉参与交手角色的更新时间，最长 85 毫秒。9 米内的非主将事件限量播放，远处不创建反馈。角色倒地后退出战斗及索引，短暂保留显示。

### 旧版动作升级对照记录（护甲与骑乘升级前）

Windows，Chrome 无头模式，ANGLE D3D11，RTX 5060，960 × 540。用历史 Muster 离线包和本次离线包进入长风原演武，全军冲锋，连续推进 600 个 1/30 秒模拟步，剔除前 30 步。下表为单次浏览器内测量，包含作战逻辑，不含渲染。两版伤亡有差异。

| 指标 | Muster | 本次 |
| --- | ---: | ---: |
| 模拟步中位数 | 1.1 ms | 1.0 ms |
| 模拟步 P95 | 1.5 ms | 1.2 ms |
| 俯瞰绘制调用 | 93 | 93 |
| 已创建的角色 VAT 数组字节 | 6,300,160 | 6,075,968 |

数组字节只统计角色批次的纹理数据，未计算驱动分配、场景纹理及其他缓冲。结果不能推断其他硬件、持续帧率或极端拥挤场景。离线文件由约 23 MB 增至 33 MB。

## 设计参考

- [Veloren 的动作状态](https://docs.veloren.net/src/veloren_common/states/dive_melee.rs.html) 给出准备、出手与恢复的分段思路。
- [MeleeTrace](https://github.com/rlewicki/MeleeTrace) 的跨帧位置追踪启发了轨迹采样。本项目使用烘焙数据和相对运动。
- [ozz-animation 的局部混合](https://guillaumeblanc.github.io/ozz-animation/samples/partial_blend/) 展示了上下身遮罩。这里离线标记腿部顶点。
- [Three.js GPU 群体示例](https://threejs.org/examples/webgl_gpgpu_birds_gltf.html) 用于对照群体动画纹理方案。

这些资料用于设计研究。项目保留自己的 TypeScript 逻辑和 Blender 动作，没有复制上述项目的实现或素材。
