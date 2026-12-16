# 护甲反馈与骑乘

## 体验入口

J 进入校场，M 选择千人演武。在战斗中按 U 隐藏第三人称界面，保留命中特效。H 减弱震动、动态视野和强动效，N 静音，P 暂停。

骑乘时 W 前进，Shift 配合 W 疾驰，S 制动后倒退，A/D 控制马头。鼠标或 Q/E 调整骑手朝向，上身转角约为左右各 75 度。按住左 Alt 移动鼠标可独立观察，松开后镜头回正。左键或空格按住时移动鼠标选向。速度不超过 4 米/秒时 F 可上下马，落马后需等待 4 秒。

## 模块与参数

- [装备](../src/rules/items.ts) 的 protections 存储材质抗性、质量、架势容量和恢复速度。沿用已有装备，青布行衣、锦纹战袍、玄鳞重甲分别映射布、皮、重甲。普通步卒与陷阵锐士使用札甲参数。校场教头保留错向防守可被突破的规则。
- [防御](../src/battle/defense.ts) 生成 ImpactResult。主动格挡、材质吸收、体力和架势分别结算。[战斗](../src/battle/combat.ts) 应用结果，[反馈](../src/battle/duelHud.ts) 读取相同的材质、接触点和冲击强度。浅蓝架势条在受击后、架势低或锁定时显示。脱离冲击 1.1 秒后可在空闲时恢复，防守时较慢。
- [马匹运动](../src/battle/cavalry.ts) 的 horseTuning 控制加速、制动、转向和侧向加速度上限。坐标由骑手和坐骑共享。马头、上身和自由观察的方向分别维护。[步态](../src/battle/gaits.ts) 按位移推进相位，按速度迟滞切换，提供坡度、鞍座和近处触地事件。[触地效果](../src/battle/dust.ts) 复用 96 个粒子。河岸浅水使用桥边窄带近似，深水继续阻挡通行。
- [骑兵队伍](../src/battle/horseFormation.ts) 每方维护一个集结和进退计划，普通野战每约 0.25 秒更新。桥战和城关优先沿用通行航点。[冲撞](../src/battle/charge.ts) 计算双方代价。白毦卫与陷阵锐士在原地坚守时承担反骑职责，不引入新兵种或专门的架枪模型。冲撞与骑手攻击共用短时接触记录。
- [空间网格](../src/battle/spatial.ts) 每步在移动后保存一次坐标，用 4 米网格和可复用数组查询邻居。视角切换只影响绘制精度。主将附近保留武器三点轨迹检测，远处使用简化判定。地形与肢体修正为近似，未使用实时骨架或布娃娃物理。

## 资产

[动作源](../tools/art/motion.py) 与 [烘焙脚本](../tools/art/bake.py) 输出 [马匹片段及挂点](../UnityBridge/Assets/RiverMarch/gaits.json)、[人物片段](../UnityBridge/Assets/RiverMarch/clips.json) 和浏览器模型库。马匹有 10 个片段、111 个样本。charge 对应疾驰。片段包含起始帧、采样数、时长、循环、接触窗口、触地相位和混合时间。saddleSocket 保存逐帧位置与旋转，weaponSockets 按模型和 LOD 保存。网页渲染按区域遮罩附加身体反应，远景关闭细部修正。

使用 `./tools/art/rebuild.ps1` 重建，过程会覆盖同名资产。内置模型和动作沿用项目 Blender 源文件，音效由 [signals.py](../tools/art/signals.py) 合成。参考 [OpenSteer](https://github.com/meshula/OpenSteer) 的群体转向、[ozz 局部动画](https://guillaumeblanc.github.io/ozz-animation/samples/partial_blend/) 的区域混合、[Veloren 四足角色](https://docs.veloren.net/src/veloren_voxygen_anim/quadruped_medium/jump.rs.html) 与 [horse](https://github.com/PeteRichardson/horse) 的程序化动作思路。未并入外部项目代码或第三方马匹动作资产。

## 本机验证

Windows Chrome 无头模式，RTX 5060，960 × 540。长风原演武两侧共部署 1000 人，全军冲锋，直接调用 600 次 1/30 秒模拟步，去掉前 30 次。单次配对采样结果如下，两版伤亡与战斗进程有差异。

| 项目 | Mindgame | 本版 |
| --- | ---: | ---: |
| 模拟步中位数 | 1.5 ms | 1.2 ms |
| 模拟步 P95 | 2.9 ms | 3.1 ms |
| 俯瞰绘制调用 | 93 | 93 |
| 角色批次 VAT 数组 | 6,075,968 字节 | 6,394,208 字节 |

模拟耗时不含绘制。统计不代表全程帧率、总显存或其他设备表现。另在浏览器内设置固定接触条件，检查护甲、格挡、四种步态、制动、倒退、骑手独立转向、冲撞及低稳定性落马。尚未覆盖所有桥头拥堵、城关、长时间群战、不同音频设备与 Unity 导入场景。
