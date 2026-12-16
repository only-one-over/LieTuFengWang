# RiverMarch 骑兵配色实验

在项目根目录使用现有的 Python 环境（bpy 4.5.3、NumPy 1.26.4）运行。

```powershell
.\.asset-env\Scripts\python.exe -B .\asset_tool\build.py
```

脚本会清空当前 Blender 进程的场景，请使用上述独立进程。默认读取 input/hanshuo.json，重复运行会覆盖 output/hanshuo 下的同名文件。请将手工修改的模型另存。

## 更换参考图

1. 把 sRGB PNG 放到 input 下。复制 hanshuo.json 为 new.json，把 image 改为相对于配置文件的图片路径。
2. 在 samples 中给材质指定取色框。坐标原点在图片左上角，数组依次为左、上、右、下像素，右和下不包含在内。取色时忽略透明区域，使用每个通道的第 72 百分位值来减弱阴影影响。未指定的材质沿用项目色板。
3. 在项目根目录运行以下命令。

```powershell
.\.asset-env\Scripts\python.exe -B .\asset_tool\build.py .\asset_tool\input\new.json
```

## 输出与限制

output/new 内包含可编辑场景 cavalry.blend、静态模型 cavalry.glb、预览 preview.png 和色板及三角面统计 palette.json。

示例引用 src/art/heroes.png 中间的韩朔立绘。几何来自 src/generated/catalog.json 中 horse 和 guardRide 的 LOD0 待机首帧，材质顺序来自 tools/art/forms.py。马身和部分皮具共用 leather。为适配此姿势，脚本仅在导出副本上缩短缰绳。图片只控制配色，不推断轮廓、背面或关节。导出文件不含骨骼和动画，也不会写入游戏资源目录。

## 三将轮廓实验

直接打开 concepts/index.html，可切换概念图与模型预览的原色和黑色剪影。标注高度为整张图的显示高度。背面相机位于队列另一侧，因此人物左右顺序反转。

从项目根目录运行 `.\.asset-env\Scripts\python.exe -B .\asset_tool\generals.py` 会重新生成 output/generals 下的三个静态 GLB、正背面图和 lineup.blend。概念图由 Image 生成，人物形体由脚本按图中设计手工定义，修改 PNG 不会更新几何。使用独立 Python 进程运行，手动编辑的场景请另存。
