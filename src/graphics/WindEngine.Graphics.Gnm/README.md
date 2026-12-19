# WindEngine.Graphics.Gnm

OpenOrbis 社区工具链的 WindEngine 图形与计算后端。类库以 `net11.0` 构建。运行需要 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 的社区目标 `net11.0-openorbis` 和公开 OpenOrbis 工具链。shadPS4 已完成下述测试，PS4 真机未验证。

## 使用

在渲染线程调用 `GetDirectMemoryInfo()` 获取共享的直接内存池容量以及当前最大连续空闲块，单位为字节。查不到连续块时该字段为 `null`。自动预算最多使用内存池的四分之一。连续块信息可用时，预算还受已跟踪资源与该连续块总和的 75% 限制。该查询只反映采样时的分配条件，资源上传仍需处理分配失败。

可执行项目引用此 NuGet 包后，`buildTransitive/WindEngine.Graphics.Gnm.targets` 将 `Native/wind_gnm.c`、`SceGnmDriver` 和 `SceVideoOut` 交给 OpenOrbis SDK 处理。使用源码项目引用时，在可执行项目中显式导入同一 targets 文件。入口仍然是 C#。示例在 WindEngine 仓库的 `tests/OpenOrbisGnm`。

```csharp
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Rendering;

using var driver = new GnmGraphicsDriver();
using var context = new RenderContext(driver);
driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
driver.RenderDevice.Clear(new Color(32, 64, 96));
driver.RenderDevice.FillRect(new Rect(200, 100, 400, 300), new Color(255, 64, 0, 128), 0);
driver.EndFrame();
driver.Present();
```

已有 WindEngine 主机负责创建 `RenderContext` 时，只把驱动交给主机，避免重复创建上下文。所有图形操作和释放都在渲染线程执行。每次绘制结束后调用一次 `Present()`。需要抓取当前帧时，在此之前调用 `ReadBackBuffer(Span<int>)`，传入至少 `BackBufferWidth * BackBufferHeight` 个整数以获得完整画面。小端内存中每个像素依次为 R、G、B、A，行从上到下。

## 范围

* VideoOut 默认使用 1280 × 720 双缓冲。启动时可指定 `new GnmGraphicsDriver(1920, 1080)`。其他物理尺寸会抛出异常。运行时的逻辑分辨率由 `RenderContext` 映射。
* GNM 负责三角形、纹理采样、预乘色调和混合。支持点采样、双线性过滤、图集视图、非二次幂 RGBA8 纹理、局部更新和两个同尺寸单采样离屏颜色附件。支持 Normal、Additive、Multiply、Screen、SourceAlphaDestinationAlpha 五种绘制模式。
* 原生层使用公开 GNM 导入函数和 PM4，命令提交以 GPU 完成标签同步，翻页检查 VideoOut 状态。等待均有超时。禁止同时绘制和采样同一附件。
* 精灵矩形在可直接映射到像素坐标时使用 GNM 硬件裁剪，其他情况交给 WindEngine 按几何裁剪。批次切换会重置裁剪区域。
* `context.CreateSceneRenderTarget(width, height, enableMsaa: true)` 请求 4× MSAA。用 `ActualSampleCount` 检查结果。绘制使用平铺的多重采样颜色附件，结束后在 GPU 上解析至单采样 RGBA8。CPU 回读时另走一次 GPU 复制，正常纹理采样直接使用解析结果。
* `IDynamicMeshDevice` 支持静态索引网格、动态顶点更新、矩阵变换、贴图、Alpha 剔除与混合。按需分配 D32 深度附件。每帧开始绘制网格前调用 `ClearDepth()`，混合网格只测试深度。见仓库 `tests/OpenOrbisGnmScene`。
* `ISkinnedMeshDevice` 的顶点着色器执行四权重线性混合蒙皮，每张网格最多 256 个关节。每个顶点的四个索引必须有效，权重非负、有限且总和为 1。创建后绑定姿势固定，每次 `DrawSkinnedMesh` 提供同样数量的关节矩阵。变换顺序为绑定位置、关节矩阵加权、世界视图投影矩阵，使用 `System.Numerics` 行向量约定。
* 对普通静态或动态网格，`IStaticMeshDevice.DrawInstances` 每个硬件绘制最多处理 256 个世界矩阵，超出时自动分批。蒙皮与实例化是独立绘制路径。两者都在调用期间复制矩阵，返回后可立即复用数组。见仓库 `tests/OpenOrbisGnmSkin`。
* 在 shadPS4 v.0.21.0 中验证 GPU 回读时，用 NativeAOT_OpenOrbis 的 `eng/run-shadps4.ps1 -Readback` 启用精确回读和线性图像回读。

## 压缩纹理

在资源清单中设置 `"textureFormat": "bc7"`，或单独为图集设置 `"format": "bc7"`。内置资源加载器把压缩块交给 GNM，上传时仅复制并对齐块行。纹理由 GPU 采样，显存统计包含实际的行填充和 16 KiB 内存对齐。需要读写 CPU 像素的图集请保留 `rgba8888`。

| 资源编码 | 采样结果 | 每个 4 × 4 块 |
|---|---|---|
| `bc1` | RGB 和可选的 1 位透明度 | 8 字节 |
| `bc2`、`bc3`、`bc7` | RGBA | 16 字节 |
| `bc4` | R，返回 (R, 0, 0, 1) | 8 字节 |
| `bc5` | RG，返回 (R, G, 0, 1) | 16 字节 |
| `bc6h-ufloat`（别名 `bc6h`）、`bc6h-sfloat` | 无符号或有符号浮点 RGB，A 为 1 | 16 字节 |

支持各轴 1 到 4096 的二维纹理，包括不足一个块和非 4 倍数的尺寸。输入每块行紧密排列，保留边缘完整块。直接调用 `CreateAssetTexture` 时按从大到小的顺序传入各级 `AssetMip`，每级偏移相对于传入的内存，物理排列可逆序或带间隙。BC 纹理与多级 RGBA8 纹理只读，不能锁定、局部更新或用作渲染目标。可绘制到 RGBA8 附件再回读。

RGBA8 和表中八种 BC 编码均支持完整或部分 mip 链。例如 `driver.GetCapabilities().QueryTextureFormat("bc7", 256, 256, 4)` 返回 `Native`、`bc7` 和 4 级。内置精灵按纹理坐标导数选级，线性模式下对相邻级做三线性过滤。WindFX 还可显式指定 LOD。当前编码没有单独的 BC sRGB 或 BC4/BC5 SNORM 变体。见仓库 `tests/OpenOrbisGnmBc` 的原生与 C# 对照。

## WindFX

驱动通过 WindEngine 的 `RenderEffectProgram` 和材质接口选择 `gnm / gfx700-sprite / ps4-gfx7` 变体。着色器是本机程序，请只编译和加载可信资源。内置 2D 管线与已包含 GNM 变体的资源可以在没有额外编译工具的环境下发布。

若游戏把打包资源放在一个被引用的类库中，可在 OpenOrbis 可执行项目中设置以下属性。`GameContentRoot` 是示例中的类库用来查找资源清单的 MSBuild 属性，替换为项目实际使用的名字。资源目录应独立于 `obj` 和 `bin`。

```xml
<PropertyGroup>
  <WindGnmAssetRoot>$(MSBuildProjectDirectory)/../../assets</WindGnmAssetRoot>
  <WindGnmAssetProperty>GameContentRoot</WindGnmAssetProperty>
</PropertyGroup>
```

`dotnet publish` 会把目录暂存到 `$(IntermediateOutputPath)wind-gnm`，为其中每个 `.windfx` 生成 GNM 变体，并把这个目录传给项目引用。类库继续使用自己的资源清单与 WindEngine.Build 打包。原资源目录和其他平台的变体保持不变。未设置 `WindGnmAssetRoot` 时，此步骤不运行。

首次需要转换时，PowerShell 7.3+ 在 Windows x64 上自动下载 [CPython 3.14.11 嵌入版](https://www.python.org/downloads/release/python-31411/) 和 [llvmlite 0.47.0](https://pypi.org/project/llvmlite/0.47.0/) 的 Windows x64 wheel，使用其中的 LLVM 20.1.8。两个压缩包的 URL 和 SHA-256 固定在 `tools/gnm/compile.ps1`，每次解压前校验，不修改系统 Python。缓存默认位于 `%LOCALAPPDATA%/WindEngine/Gnm`。离线构建可预先把两个归档文件按原文件名放入该目录，或指定 `-p:WindGnmCompilerCache=C:\cache\gnm`。运行时和发布目录均不需要这些主机工具。

单独转换一个文件时，可在驱动目录执行以下命令。加入 `-Check` 只验证输出与重新编译的内容是否一致。

```powershell
./tools/gnm/compile.ps1 -Source ./input.windfx -OutputFile ./obj/output.windfx
```

图形 pass 需要一对 Vulkan SPIR-V 二进制变体。顶点程序须直接输出 `(position.xy, 0, 1)`、UV 和顶点色。像素程序支持 UV、顶点色、最多两个 2D 合并采样器和 16 个顺序排列的 `float4` 常量。set 0 的前一或两个 binding 绑定采样器，下一位置可绑定常量缓冲区。每批绘制使用独立快照，命名纹理优先于默认精灵纹理，解除第二纹理绑定后默认为白色。

同时写入两个 RGBA8 附件时，通过 `context.BorrowGraphics(first, second)` 创建图形上下文，效果输出 `SV_Target0`、`SV_Target1`。两个附件必须是独立、同尺寸的单采样渲染目标。禁止在绘制中采样任一附件及其子视图。见 `tests/OpenOrbisGnmTargets` 和 `tests/RenderEffectBlend/TwoTargets.slang`。

计算 pass 使用 Vulkan SPIR-V 生成 `gnm / gfx700-compute` 二进制，通过 `context.ComputeDevice` 创建管线、绑定资源和调度。支持常量、只读或读写存储缓冲区以及只写 RGBA8 二维图像。绑定使用 set 0 的槽位 0 到 7，按槽号升序最多占 16 个用户标量寄存器（每个缓冲区 4 个，每张图像 8 个）。每组最多 1024 个线程。计算在图形队列提交，返回时已同步，可在同一帧绘制结果。暂不支持组共享内存、原子操作、线程组屏障及需要临时显存的程序。见 `tests/OpenOrbisGnmCompute`。

两类着色器均支持常见向量运算、分支、循环及部分数学函数。浮点除法使用倒数乘法，末位精度可能与其他后端不同。编译器拒绝不支持的指令、绑定或着色器形状。

## 着色器与来源

`Native/Shaders/sprite.vs.s`、`sprite.ps.s`、`mesh.vs.s` 与 `mesh.ps.s` 是为这个驱动编写的 GFX7 汇编。`mesh.vs.s` 分别汇编为普通、蒙皮和实例化顶点程序。像素程序在完整像素四元组中用 `image_sample` 计算实际 LOD，再恢复覆盖掩码。普通项目直接编译带有生成表 `sprite.h` 的原生源文件，无需安装着色器编译器。

维护者可用 Python 3 和包含 AMDGPU 后端的 LLVM 20 验证生成表。在 Ubuntu 24.04 上验证过的包为 `llvm-20_20.1.2-0ubuntu1~24.04.3_amd64.deb`，SHA-256 为 `b7ca50166943d94c786611ebe7a0dd8f5b9a9b1f81025620cf9dfcd8aac84563`。

```sh
python3 Native/Shaders/generate.py --check
```

去掉 `--check` 可重新生成头文件。自定义 LLVM 路径可用 `--mc /path/to/llvm-mc --objcopy /path/to/llvm-objcopy`。脚本汇编 `gfx700` 指令并生成 `OrbShdr` 元数据。

* [OpenOrbis v0.5.4 头文件](https://github.com/OpenOrbis/OpenOrbis-PS4-Toolchain/tree/b458dfd9d2f5c40aa249b127c9b9b4488afdc686/include/orbis) 定义导入接口，由外部工具链提供。
* [OpenGNM](https://github.com/PS4-OpenGNM/opengnm/tree/4b295ca54c82c83acf308d1c646a2dfa9ae57350/include) 与 [opengnm-psbc](https://github.com/kaaburgh/opengnm-psbc/tree/685eace00c196b919e7983aa254385bc41ee26fb) 是寄存器布局和着色器元数据的参考。两份 MIT 许可随 NuGet 包置于 `licenses/`。运行时不链接这两个库。
* [shadps4-open-test](https://github.com/kaaburgh/shadps4-open-test/tree/eb1f2fefb1afc01baa2e2fa15265c81135b1c8e9) 和 [shadPS4 的 PM4 命令定义](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/video_core/amdgpu/pm4_cmds.h#L440-L513) 用于核对回读与完成事件的模拟器行为。
