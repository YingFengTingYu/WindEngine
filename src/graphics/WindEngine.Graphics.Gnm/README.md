# WindEngine.Graphics.Gnm

OpenOrbis 社区工具链的 WindEngine 2D 图形后端。类库以 `net11.0` 构建。运行需要 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 的社区目标 `net11.0-openorbis` 和公开 OpenOrbis 工具链。shadPS4 已完成图形测试，PS4 真机未验证。

## 使用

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

* VideoOut 固定为 1280 × 720 双缓冲，逻辑分辨率由 `RenderContext` 映射。
* GNM 负责三角形、纹理采样、预乘色调和混合。支持点采样、双线性过滤、图集视图、任意尺寸 RGBA8 纹理、局部更新和单个离屏颜色附件。支持 Normal、Additive、Multiply、Screen、SourceAlphaDestinationAlpha 五种绘制模式。
* 原生层使用公开 GNM 导入函数和 PM4，命令提交以 GPU 完成标签同步，翻页检查 VideoOut 状态。等待均有超时。禁止同时绘制和采样同一附件。
* 使用 WindEngine 的几何裁剪。支持下述精灵 WindFX 子集。硬件裁剪模式、MSAA、深度与计算着色器暂未实现。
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

支持各轴 1 到 4096 的二维纹理，包括不足一个块和非 4 倍数的尺寸。输入每块行紧密排列，保留边缘完整块。直接调用 `CreateAssetTexture` 时只传一个 `AssetMip`，偏移量相对于传入的内存。BC 纹理只读，不能锁定、局部更新或用作渲染目标。可绘制到 RGBA8 附件再回读。

内置精灵和 WindFX 采样第 0 级。对多级资源，上传规划器只取基级，`driver.GetCapabilities().QueryTextureFormat("bc7", 256, 256, 4)` 返回 `Limited`、`bc7` 和 1 级。单级返回 `Native`。当前编码没有单独的 BC sRGB 或 BC4/BC5 SNORM 变体。见仓库 `tests/OpenOrbisGnmBc` 的原生与 C# 对照。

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

当前仅支持精灵效果的子集。每个图形 pass 需要一对 Vulkan SPIR-V 二进制变体。顶点程序须直接输出 `(position.xy, 0, 1)`、UV 和顶点色。像素程序可用 UV、顶点色、一个 2D 合并采样器（set 0、binding 0）和至多 16 个顺序排列的 `float4` 常量（set 0、binding 1），写入一个 RGBA8 附件。支持单级纹理、常见向量运算、分支和循环。浮点除法使用倒数乘法，末位精度可能与其他后端不同。编译器拒绝不支持的指令、绑定或着色器形状。每批绘制使用独立常量快照，命名纹理优先于默认精灵纹理。

## 着色器与来源

`Native/Shaders/sprite.vs.s` 与 `sprite.ps.s` 是为这个驱动编写的 GFX7 汇编，顶点阶段读取 32 字节的顶点，像素阶段插值纹理坐标和颜色，使用 `image_sample_lz` 采样，再将相乘的结果输出到 RGBA8 附件。普通项目直接编译带有生成表 `sprite.h` 的原生源文件，无需安装着色器编译器。

维护者可用 Python 3 和包含 AMDGPU 后端的 LLVM 20 验证生成表。在 Ubuntu 24.04 上验证过的包为 `llvm-20_20.1.2-0ubuntu1~24.04.3_amd64.deb`，SHA-256 为 `b7ca50166943d94c786611ebe7a0dd8f5b9a9b1f81025620cf9dfcd8aac84563`。

```sh
python3 Native/Shaders/generate.py --check
```

去掉 `--check` 可重新生成头文件。自定义 LLVM 路径可用 `--mc /path/to/llvm-mc --objcopy /path/to/llvm-objcopy`。脚本汇编 `gfx700` 指令并生成 `OrbShdr` 元数据。

* [OpenOrbis v0.5.4 头文件](https://github.com/OpenOrbis/OpenOrbis-PS4-Toolchain/tree/b458dfd9d2f5c40aa249b127c9b9b4488afdc686/include/orbis) 定义导入接口，由外部工具链提供。
* [OpenGNM](https://github.com/PS4-OpenGNM/opengnm/tree/4b295ca54c82c83acf308d1c646a2dfa9ae57350/include) 与 [opengnm-psbc](https://github.com/kaaburgh/opengnm-psbc/tree/685eace00c196b919e7983aa254385bc41ee26fb) 是寄存器布局和着色器元数据的参考。两份 MIT 许可随 NuGet 包置于 `licenses/`。运行时不链接这两个库。
* [shadps4-open-test](https://github.com/kaaburgh/shadps4-open-test/tree/eb1f2fefb1afc01baa2e2fa15265c81135b1c8e9) 和 [shadPS4 的 PM4 命令定义](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/video_core/amdgpu/pm4_cmds.h#L440-L513) 用于核对回读与完成事件的模拟器行为。
