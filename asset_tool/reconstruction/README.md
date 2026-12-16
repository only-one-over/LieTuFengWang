# 韩朔 · 两条重建路线实测

budget.png 上排为多视图高斯，下排为 TripoSR。两者分别从原始模型减到 15,000 个三角面。final.png 为减面前结果。对照图从左到右为正面、斜侧、侧面、背面。两组统一高度，保留各自的宽度和厚度。未做手工修形或重绘。仅测试静态造型。

## 输入与限制

views.png 由 Image 参考项目概念图生成，四张合成视图并非标定拍摄。盔缨朝向、肩部和背面毛皮位置不完全一致。裁切与中心坐标固定于这张图。路线 B 仅使用第一列像素，背面由模型推测。两组均为顶点色。无独立真实三维模型可供计算误差。

## 流程

- A 使用 128³ 固定高斯网格拟合轮廓得到初值（gaussian.ply）。splats.py 以此初始化 22,000 个三维高斯，优化位置、轴对齐尺度、颜色及透明度，四个正交视角逐像素按深度合成，144² 分辨率、240 步。无相机优化或自适应增密，属于自编简化实现。提取密度等值面使用 216³ 网格。high_threshold.png 记录初次 sigma 1.45、阈值 0.48 的孔洞。最终使用 sigma 2.15、阈值 0.095，保留最大连通分量，得到 surface.ply。旧 splats.json 对应首次提取，不能作为最终面数。
- B 用 TripoSR 预测三平面特征，192³ 密度场、阈值 25，使用 scikit-image Marching Cubes，去掉四个小碎片后保存 single_clean.ply。前景占输入高度约 79%。
- 本地 RTX 5060 8GB 单次记录，A 初始化 18.12 秒、拟合和首次提取 20.71 秒，B 加载推理及提取 18.97 秒。各阶段独立进程，包含部分初始化与 PLY 导出，不含下载、清理与 Blender。有限样本不作性能排名。
- 清理后 A 138,716 面，B 49,908 面。虽然最大连通分量闭合，仍存在粘连和形体错误。A 的披风更接近输入背面，手臂过厚，盔缨左右分叉。B 的前景更清楚，但面部和背面仍需重做。建议将 B 当作雕刻参考，暂不替代 T0。

## 在本机重跑

从 asset_tool/reconstruction 运行。使用项目独立的 local/lib 依赖路径和本机现有 CUDA Python，未改动游戏。脚本会覆盖同名实验输出，preview.py 仅在独立进程使用。

```powershell
$py='D:/anaconda/envs/yolo26/python.exe'
$env:HF_HOME="$PWD/local/hf"
& $py -B test_routes.py gaussian
& $py -B test_routes.py splats
& $py -B test_routes.py single
& $py -B clean.py
../../.asset-env/Scripts/python.exe -B preview.py
../../.asset-env/Scripts/python.exe -B preview.py --budget
```

local/ 未纳入 Git。使用 Python 3.10、torch 2.11.0+cu128、NumPy 2.2.6、SciPy、Pillow、OmegaConf、transformers 4.38.2、huggingface-hub 0.25.2、einops、trimesh 5.2.5、scikit-image 0.24.0。预览用 bpy 4.5.3。
[TripoSR 源码](https://github.com/VAST-AI-Research/TripoSR/tree/107cefdc244c39106fa830359024f6a2f1c78871) 的 tsr 目录放在 local/repo 下，运行一次 adapt.py 去掉未调用的抠图、torchmcubes 导入并从 local/dino.json 读取 [DINO 配置](https://huggingface.co/facebook/dino-vitb16/blob/main/config.json)。[TripoSR 权重和配置](https://huggingface.co/stabilityai/TripoSR) 放在 local/checked.ckpt 和 local/config2.yaml。权重来自 ModelScope 镜像，已核对 SHA-256 为 429e2c6b22a0923967459de24d67f05962b235f79cde6b032aa7ed2ffcd970ee。第三方源码与权重保留在本地。
