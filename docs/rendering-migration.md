# dev.72 图形接口和回归测试迁移

## 图像的所有权

- `Image` 提供尺寸、缩放、动画帧和源图像信息。用 `driver.CreateImage(parent, x, y, width, height)` 或 `ImageView` 借用图集区域，坐标相对于直接父图像，以物理纹素为单位。视图不持有底层纹理的所有权。需要独立副本时调用 `driver.CreateImageCopy(view)`。
- `MemoryImage` 持有 [PixelBuffer](../src/WindEngine/Graphics/PixelBuffer.cs)。应用可借用 `Bits` 或调用 `Buffer.Row(y)` 写入预乘 ARGB。写完调用 `MarkBitsChanged()`，下次用 `GetTexture(driver)` 上传。缓存纹理由 CPU 图像负责释放。独立持有的像素缓冲也可以通过 `Upload` 更新已有设备纹理。
- `DeviceImage` 是独立的设备资源。用 `CreateImage` 创建采样纹理，用 `CreateRenderTarget` 创建可绘制的目标。向后者绘图时调用 `render.BorrowGraphics(target)`，结束作用域再进行采样或回读。驱动的 RGBA 字节接口在小端机器上对应打包的 ABGR 整数。设备锁在首层锁定时回读 ARGB，最外层解锁时上传并释放临时数组。多重采样目标通过驱动回读解析结果。
- `Graphics` 和 `RenderDevice` 负责绘图。凸多边形使用三角扇，其他多边形按顶点和边交点切分，按奇偶规则配对后提交三角形。几何计算与目标像素高度无关，边界采样遵循图形 API 的三角形规则。引擎保留解码、转码、字体及 SVG 字形栅格化和应用生成像素的接口。

## 原有场景

[逐项对照表](rendering-migration.csv) 的序号和调用数来自 dev.71 的隔离实验。实验保留清屏、上传和回读，分别启用和禁用四边形、三角形和线段的旧绘制入口。旧场景全量运行时通过 314 项，禁用入口后失败 108 项。另有 6 项调用过入口但仍通过，200 项没有调用这些入口。

新路径按场景执行时实际创建的测试驱动归类，最终结果以移除跟踪输出后的 Release 全量运行为准。D3D11 栏表示场景使用该设备，包含资源访问测试，不代表每个场景都依赖最终画面。

| 使用的路径 | 原场景数 | 结果 |
| --- | ---: | --- |
| D3D11 离屏设备 | 128 | 全部通过 |
| 同时使用 D3D11 和 Headless | 1 | 通过 |
| 仅 Headless 资源和上下文 | 82 | 全部通过 |
| Commands 命令断言 | 1 | 通过 |
| 独立检查，未创建上述驱动 | 102 | 全部通过 |

原先依赖绘制的 108 项全部使用 D3D11。对其余 6 个调用过绘制的场景，序号 39、163、168、197、286 在 OpenType、布局重排、编辑器缩放、分配和应用生命周期检查之外补充像素断言。序号 206 在无障碍快照和密码保护检查中补充绘制命令断言。

另增 3 个图形场景，覆盖[命令顺序、状态、顶点与矩阵](../tests/WindEngine.Tests/GraphicsDrawingTests.cs)，[CPU 缓存失效、嵌套图集、设备锁、跨行局部更新和释放](../tests/WindEngine.Tests/ImageTransferTests.cs)，以及正反顶点序、凹箭头、自交形状、透明度和圆形三角扇。Release 共通过 317 项。进度环保留弧段旋转和中心背景像素检查。

## 像素基准与复测

Windows 全量回归使用 Direct3D 11 WARP 和无交换链的离屏附件。整帧基准为 `0x4BED44CF`。设置 `WIND_TEST_HARDWARE=1` 后，二维场景同时生成 WARP 参考图，每个通道的差值上限为 1，仍对参考图检查完整哈希。本次在 32×32 的场景中只有 8 个通道相差 1。原有纯色混合探针仍精确比较，文本等价绘制要求非空并按各用例校验。TIFF 长条字形扩大到 12 ppem，覆盖了双倍分辨率字形不能放入 1024 宽图集页的情况。每个 Emoji 在独立的 40×40 区域内验证，批量回读以减少同步。

```powershell
dotnet run --project tests/WindEngine.Tests -c Release
$env:WIND_TEST_HARDWARE = '1'
dotnet run --project tests/WindEngine.Tests -c Release --no-build -- --graphics-2d
Remove-Item Env:WIND_TEST_HARDWARE
dotnet run --project tests/RenderEffectBlend -c Release -- Direct3D11 --warp --fonts
dotnet run --project tests/RenderEffectBlend -c Release --no-build -- Direct3D11 --warp
node --test tests/Browser/*.test.mjs
```

Windows 实测 Direct3D 9、11、12、OpenGL、OpenGL ES 和 Vulkan 的混合、字体和多重采样探针，共 18 项通过。另通过 WARP 的混合和字体探针、35 个 Node 测试、Windows x64 NativeAOT 和 Chrome WebAssembly 字体回归。浏览器 [图形回读页面](../tests/Browser/static-mesh.html) 验证 WebGL 1、WebGL 2、WebGPU 的几何、蒙皮、多目标和采样，以及 WebGPU 计算回读。WebGL 1 在本机使用单样本回退，WebGL 2 和 WebGPU 两种尺寸均为 4× 多重采样。浏览器图形 API 可能由驱动提供的软件实现执行。NativeAOT 和浏览器发布步骤见 [managed-fonts](../.github/workflows/managed-fonts.yml)。

WebGL 在未缩放的单样本离屏目标上，使用按像素中心取整的矩形裁剪来绘制普通纹理四边形，保留原始三角形的 UV 插值。连字分色前后逐像素比较透明度，差值上限为 1。复合字形和独立展开的轮廓使用两个布局相同的图集，在相同纹理坐标下要求整幅回读完全相同。

测试工厂当前支持 Windows 和浏览器的离屏绘制。其他平台可使用独立检查、Headless 和命令记录。Metal 的 macOS、iOS、tvOS 和 Mac Catalyst 目标、Android 测试项目及 Switch 开发包已在 Windows 构建。此次没有在 Apple Metal、Switch、移动设备、UWP 或 Linux 桌面上运行图形回读。
