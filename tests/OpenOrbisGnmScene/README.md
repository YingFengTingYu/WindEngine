# GNM 多重采样、深度与网格

在 WindEngine 根目录用 PowerShell 7.3 以上执行。需要包含公开工具链和模拟器的 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 独立版。也可通过 `-Emulator` 指定 shadPS4 路径。脚本先编译运行[原生入口](Control/probe.c)，再用 `dotnet publish` 发布[纯 C# 项目](Program.cs)并从默认 PKG 执行。两端共用 GNM 设备层，独立构造并核对绘制结果。省略 `-Test` 可同时运行[计算测试](../OpenOrbisGnmCompute)。

```powershell
./tests/OpenOrbisGnm/test-gpu.ps1 -Port C:/OpenOrbis -Test Scene
```

默认使用源码引用。附加 `-PackageVersion <本地版本>` 后仅托管端改用 `artifacts/packages` 中的驱动包，并校验 NuGet 还原内容的 SHA-512。每轮使用独立的 shadPS4 用户目录。脚本比对两个程序的完整客体输出。原生 ELF 不允许出现解释器或意外的依赖项，托管程序还须通过 [ELF、SELF 与 Jaguar 指令审计](evidence/audit.txt)。

## 实测结果

| 检查 | shadPS4 v.0.21.0 的原生与 C# 结果 |
| --- | --- |
| 直接内存 | 两端都读到非零容量，最大连续空闲块按 16 KiB 对齐且不超过容量。托管端还检查自动图形预算的上限 |
| 41 × 27、23 × 19、257 × 131，单采样与 4× MSAA 斜边 | 单采样无中间灰度像素，4× 分别有 80、46、538 个 |
| 镜像后重新解析并当作普通纹理采样 | 三种尺寸每个像素均与 MSAA 回读一致 |
| 1× 和 4× D32、变换、透明剔除、混合 | 前方红色遮挡后方绿色，单独清深度后混合为 `ff80007f`，后续较远的绿色仍然可见 |
| 动态顶点更新与提前释放 | 之前的绘制保留，移出屏幕后的网格不再遮挡 |
| 反向索引静态网格、图集接缝与雾色 | 普通贴图为红色，叠加预计算雾色后为黄色，均无相邻蓝色纹素泄漏 |

[原生输出](evidence/native.txt)和[托管输出](evidence/managed.txt)相同。[原生退出状态](evidence/native.json)和[托管退出状态](evidence/managed.json)均为客体 0。固定版模拟器在客体退出后触发宿主断点 `0x80000003`，运行器分别记录两个状态。**PS4 真机未验证。**
