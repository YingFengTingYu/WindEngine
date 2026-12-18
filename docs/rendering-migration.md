# 图形 API 迁移

## dev.88 核心库双目标

`WindEngine` 在 `net8.0` 和 `net10.0` 上使用相同的绘图签名。请同时更新核心包、图形后端和扩展包，并重新编译调用这些接口的程序集。

- `DrawTrianglesTex`、`BltTriangles` 以及自定义 `RenderDevice` 的三角形批次改用 `Span<TriangleVertices>`。将 `InlineArray3<TriVertex>` 替换为 `WindEngine.Graphics.Geometry.TriangleVertices`。每个元素依次包含三个 `TriVertex`，原有的 `triangles[i][j]` 访问方式和三角形计数保持不变。使用 `TriVertex[]` 重载的代码无须修改。
- `MemoryImage.EditPixels` 接受 `WindEngine.Graphics.Imaging.PixelEditor`。直接传入 lambda 或方法组的写法不变。显式保存回调时，将 `Action<Span<int>>` 改为 `PixelEditor`。

## dev.73 绘制接口

更新平台包、构建工具、测试包和游戏依赖后，重新生成资源访问代码。核心绘制类型仍在 `WindEngine` 包。各后端分别使用 `WindEngine.Graphics.Direct3D9`、`Direct3D10`、`Direct3D11`、`Direct3D12`、`OpenGL`、`Vulkan`、`WebGPU`、`Metal`、`Deko3d` 对应的完整包名，见[各平台实现](wiki/图形后端.md)。例如，手工创建 WARP 设备时引用 `WindEngine.Graphics.Direct3D11` 包并导入同名命名空间。

| 导入命名空间 | 用途 |
| --- | --- |
| `WindEngine.Graphics.Drawing` | `OnDraw(DrawingContext g, double interpolation)`、`GraphicsScope`、`Color` 和 `DrawMode` |
| `WindEngine.Graphics.Imaging` | `Image`、`MemoryImage`、`DeviceImage`、`ImageView`、`PixelBuffer` 和 `PixelFormat` |
| `WindEngine.Graphics.Rendering` | `GraphicsBackend`、驱动、渲染上下文、设备、效果、网格及计算 |
| `WindEngine.Graphics.Geometry` | `TriVertex`、顶点布局、图形裁剪、相机与三维包围体。通用的 `Point`、`Rect`、`Transform2D` 等仍在 `WindEngine` |

## 所有权和坐标

- `Image` 是抽象基类。`Width` 和 `Height` 是逻辑尺寸。`SetInvScale` 指定每个逻辑单位对应的纹素数，要求缩放有限、为正且逻辑尺寸有效。采样视图使用相对直接父图的物理矩形 `Region`。`TextureX`、`TextureY` 是在整张图集上的绝对偏移。`PixelWidth`、`PixelHeight` 给出本区域实际像素数。用 `SharesStorageWith` 检查是否共用底层存储，用 `IsSameRegion` 比较整张图集中的区域。
- `ImageView` 只借用父图，释放视图不会释放父图。父图释放或 CPU 像素存储重建后，旧视图立即失效。`driver.CreateImageCopy(view)` 返回由调用方释放的独立纹理。资源管理器的逻辑页发生写时复制时，现有子视图跟随新存储。
- `MemoryImage` 持有自顶向下的预乘 ARGB。`Pixels` 只读。`EditPixels` 给回调临时的可写跨度，写入前使原上传失效，中途抛出异常也不会返回旧缓存。`SetPixels` 替换整幅图。`GetTexture` 返回借用的上传缓存，修改像素、`Recreate`、更换设备或释放 CPU 图像时失效。若应用需要自行复用同一个设备纹理，可持有独立的 [PixelBuffer](../src/WindEngine/Graphics/Imaging/PixelBuffer.cs)，用 `Row(y)` 更新后调用 `Upload(driver, texture)`。
- `DeviceImage` 代表驱动创建的设备资源。`IImageTransfers` 按物理纹素和从上到下的行序读写。整数为打包 ABGR，字节数组为 RGBA。`Lock` 按逻辑区域裁剪，返回整页 ARGB 临时数组、物理锁区和字节行距。首层锁回读，最外层 `Unlock` 上传并结束借用。锁定期间不能采样、绑定或另行传输。多重采样目标只接受绘制，可回读解析颜色。
- `RenderContext` 拥有驱动。`CreateImage` 创建采样纹理，`CreateRenderTarget` 创建可绘制的目标。`DrawingContext.Context` 提供渲染服务，`Targets` 描述有序附件。`RenderDevice.BindTargets` 验证目标、提交原批次并更新 `CurrentTargets`。只允许同一设备的完整、等尺寸、存活的渲染目标。多目标不接受重复或多重采样附件。采样或效果参数不得与输出共用底层纹理。`IFrameSubmission.FlushDraws` 用于结束当前绘制批次。

```csharp
using var pixels = new MemoryImage(16, 16);
pixels.EditPixels(data => data.Fill(unchecked((int)0xff102030)));
var texture = pixels.GetTexture(render.GraphicsDriver);
using var target = render.CreateSceneRenderTarget(64, 64);
using (var layer = render.BorrowGraphics(target))
{
    layer.Graphics.Clear(Color.Transparent);
    layer.Graphics.DrawImage(texture, 8, 8);
}
int[] result = new int[target.PixelWidth * target.PixelHeight];
await render.GraphicsDriver.GetImageDataAsync(target, result);
```

## dev.73 回归

[图像与绑定测试](../tests/WindEngine.Tests/ImageTransferTests.cs)覆盖跨设备上传、嵌套视图、锁、异常写入、重建、目标冲突和局部更新。[多目标效果测试](../tests/RenderEffectBlend/Program.cs)在第二个附件上构造反馈冲突，随后用同一个效果继续绘制并回读两个附件。完整 Release 共 319 项，保留 dev.72 的全部场景。下面记录软件光栅化移除时的场景基线。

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
