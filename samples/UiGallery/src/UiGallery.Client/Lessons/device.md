## 先查询接口，再提交绘制

这个实验读取正在运行 Gallery 的设备。比较静态网格、动态网格、GPU 蒙皮和计算存储纹理。选择后端时，驱动名只能帮助定位环境，每一项能力都要单独核实。

<!-- preview -->

```csharp
using WindEngine.Graphics.Rendering;

var driver = Render.GraphicsDriver;
bool mesh = driver is IStaticMeshDevice;
bool skin = driver is ISkinnedMeshDevice or IDynamicMeshDevice;
bool storage = Render.ComputeDevice?.SupportsStorageImages == true;
```

## 检查多重采样回退

切到「请求 4× MSAA」，看三角形长边的阶梯。两种目标的尺寸都是 128 × 48。若两个读数都是 1×，本次请求回退到了普通目标。用 `ActualSampleCount` 决定界面显示的实际档位。

用 `Render.Capabilities` 预查目标尺寸和使用方式。只在进入场景或尺寸变化时创建目标，离开场景释放。每帧只借画布。

## 选择能运行的路径

静态网格可用时先试[绘制立方体](drawing-3d)。角色动画需要[蒙皮或动态网格](models)。计算接口缺失时，可以预先生成纹理，或像[等高线预览](compute)那样提示缺失的能力。支持存储纹理后，还需要有适用于当前后端的着色器变体。

[普通与多重采样并排比较](render-target) · [图形后端对照](../../../../../docs/wiki/图形后端.md)
