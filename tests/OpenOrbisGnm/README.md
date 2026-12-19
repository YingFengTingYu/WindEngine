# OpenOrbis GNM 图形对照

本页的基础用例覆盖 720p、常用绘制与翻页。另见 [1080p、纹理 mip 链与裁剪](../OpenOrbisGnmBc)、[多重采样与深度网格](../OpenOrbisGnmScene)、[蒙皮和实例化](../OpenOrbisGnmSkin)、[计算着色器](../OpenOrbisGnmCompute)、[多渲染目标](../OpenOrbisGnmTargets)和 [WindFX 精灵](../OpenOrbisGnmEffects)。`./tests/OpenOrbisGnm/test-gpu.ps1 -Port C:/OpenOrbis` 一次运行场景、蒙皮与实例化、计算、多渲染目标四组原生和纯 C# PKG 测试。

本轮[基础回归结果](evidence/regression/comparison.json)中，原生 61 个点、C# 72 个点均逐字节一致，两张完整帧的散列相同。[原生](evidence/regression/control.json)和[托管](evidence/regression/managed.json)均记录客体退出码 0，[关闭回读的负例](evidence/regression/readback-off.json)按预期记录 2。另有[托管发布审计](evidence/regression/audit.txt)。

在安装了 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 社区 SDK 和配套 shadPS4 的 Windows x64 机器上，用 PowerShell 7.3 以上版本，从 WindEngine 仓库根目录执行。将激活脚本路径替换成本机的安装位置。

```powershell
. C:/OpenOrbis/activate.ps1
& ./tests/OpenOrbisGnm/test.ps1 -NegativeControl
```

`test.ps1` 首先编译 `Control/probe.c`，它是独立原生对照的入口。探针和 C# 应用使用同一份 [GNM 设备代码](../../src/graphics/WindEngine.Graphics.Gnm/Native/wind_gnm.c)。原生对照完成后，由 `dotnet publish -p:OpenOrbisFormat=Eboot` 生成 C# 的 `eboot.bin`。单独发布托管图形测试可执行以下命令。

```powershell
dotnet publish ./tests/OpenOrbisGnm/OpenOrbisGnm.csproj -c Release -p:OpenOrbisFormat=Eboot
```

两个程序分别检查三次显示翻页，读取并保存第三帧的完整 1280 × 720 RGBA8 缓冲区。原生对照检查 61 个采样点，托管程序额外覆盖图集视图复制、RGB565 导入、预乘透明度、局部裁剪与擦除、相机平移、旋转精灵和带边距的纹理子区域。每个通道允许一个单位的舍入误差。另外会对两张完整回读的 SHA-256 做相等检查。渲染过程不会从原生对照读取图像数据。

`-NegativeControl` 会再运行同一份原生 `eboot.bin`，保留 shadPS4 的默认回读选项。该次运行预期检测到像素错误并以 2 退出。正向对照和托管程序都启用 `-Readback` 并要求退出码 0。固定版模拟器在记录客体退出码后触发 `process.cpp:326` 断点。运行器分别检查客体状态、宿主 `0x80000003`、超时和其他严重错误。

默认输出为 `artifacts/gnm/<时间戳>/`，也可以用 `-Output` 指定新目录。完整日志、独立用户目录和原始回读留在本机。`logs/` 只保存可携带的结果，`frame.png` 由客体回读编码，不含模拟器叠加层或显示器颜色变换。着色器源码与复现命令见[驱动说明](../../src/graphics/WindEngine.Graphics.Gnm/README.md)。PS4 真机未验证。
