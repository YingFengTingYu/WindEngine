# GNM 蒙皮与硬件实例化

使用 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 的 `net11.0-openorbis`，用同一 GNM 后端分别构建[原生探针](Control/probe.c)和[纯 C# 程序](Program.cs)。两端独立构造网格、矩阵和预期画面。以下用例已在 shadPS4 v.0.21.0 运行，**PS4 真机未验证**。

## 复现

在 WindEngine 根目录用 PowerShell 7.3 以上运行。把 `-Port` 改为独立版 SDK 所在目录，原生探针使用其中的 Clang、链接器与 ELF 工具。可附加 `-Emulator <路径>` 指定 shadPS4。脚本分别给每次运行分配用户目录，并从 `dotnet publish` 的默认 PKG 启动 C# 应用。

```powershell
./tests/OpenOrbisGnm/test-gpu.ps1 -Port C:/OpenOrbis -Test Skin,Scene -SkinNegativeControl
```

默认使用源码引用。要验证本地包，在 `artifacts/packages` 准备相同版本的 WindEngine 与 WindEngine.Graphics.Gnm，追加 `-PackageVersion <版本>`。脚本会核对还原的 GNM 包与本地源的 SHA-512。[本轮记录](evidence/summary.json)使用独立工作负载 `11.0.1-preview.4` 与本地 `0.1.0-dev.99.sdk.4` 测试包，版本号仅识别此次构建。摘要的 `packageSha256` 对应 GNM NuGet 包，托管运行日志中的同名字段对应应用 PKG。

## 验证内容

* 每个程序都在单采样和 4× MSAA 两种场景中绘制，合计逐像素校验 155,648 个 RGBA8 像素。[原生结果](evidence/native.txt)与[托管结果](evidence/managed.txt)一致。
* 蒙皮使用四个权重和 256 项关节矩阵，选用索引 3、29、142 和 255。C# 还在各顶点调整索引排列。每隔一次绘制先旋转 90°，再缩放并平移。原始 4 × 4 方块经线性混合后覆盖 14 × 12 个像素。连续复用同一数组绘制 32 次，跨越两次常量区容量上限，每帧共得到 5376 个着色像素。随后从更远处绘制普通白色网格，检查最早提交的深度仍生效。
* 实例化一次提交 257 个世界矩阵，驱动拆为 256 和 1 两个硬件批次。首批和最后一个实例共覆盖 24672 个绿色像素。C# 的 4× 分支会在绘制后立即更新动态顶点，再恢复原网格。之后绘制两个蓝色实例，紧接着绘制单个半透明红色方块，回读 `ff000080`，确认实例计数已经重置。
* 脚本从[生成表](../../src/graphics/WindEngine.Graphics.Gnm/Native/Shaders/sprite.h)提取两个专用顶点程序的标识，逐一核对[原生 GPU 日志](evidence/native-gpu.txt)和[托管 GPU 日志](evidence/managed-gpu.txt)。用含 AMDGPU 的 LLVM 20 和 `python3 src/graphics/WindEngine.Graphics.Gnm/Native/Shaders/generate.py --check` 可复核汇编结果。
* `Scene` 另跑[原有动态更新、图集、透明剔除、深度及 MSAA 测试](../OpenOrbisGnmScene)。[回归输出](evidence/scene.txt)同时对应[原生](evidence/scene-native.json)与[托管](evidence/scene-managed.json)运行。

[原生](evidence/native.json)与[托管](evidence/managed.json)正例均记录客体退出码 0，另有[原生依赖检查](evidence/native-elf.txt)和[托管 ELF、SELF 及 Jaguar 指令审计](evidence/audit.txt)。`-SkinNegativeControl` 使用相同镜像关闭 GPU 回读，[原生输出](evidence/native-disabled.txt)和[托管输出](evidence/managed-disabled.txt)均检测到首幅画面的 8192 个像素错误。[原生](evidence/native-disabled.json)与[托管](evidence/managed-disabled.json)均以 1 退出。固定版模拟器在客体退出时触发宿主断点 `0x80000003`，两种退出状态分别记录。
