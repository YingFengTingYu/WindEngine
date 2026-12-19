# GNM 计算着色器

从 WindEngine 根目录运行。环境与[场景测试](../OpenOrbisGnmScene)相同。首次编译 WindFX 还需 Windows x64 的固定版 Python 和 llvmlite 归档，由[驱动编译脚本](../../src/graphics/WindEngine.Graphics.Gnm/tools/gnm/compile.ps1)按需下载、校验及解压。

```powershell
./tests/OpenOrbisGnm/test-gpu.ps1 -Port C:/OpenOrbis -Test Compute
```

可附加 `-Emulator` 指定 shadPS4，或附加 `-PackageVersion <本地版本>` 只用 NuGet 驱动和随包分发的转换脚本发布托管项目。省略 `-Test` 会一起运行场景对照。

1. [原生对照](Control/probe.c)使用[手写缓冲区程序](Control/double.cs.s)和[图像程序](Control/paint.cs.s)，独立于 WindFX 转换器。先后调度两次 3 × 64 个线程，只处理 129 个元素，再以第二个程序写图并立即绘制。检查全部结果以及 63 个保护元素。用包含 AMDGPU 的 LLVM 20 和 `python3 -B tests/OpenOrbisGnm/assemble-controls.py --check` 可核对内置着色器。
2. [C# 入口](Program.cs)通过公开的 `ComputeDevice` 复用[跨后端测试](../RenderEffectBlend/ComputeReadback.cs)和已有的 `Compute.windfx`，检验常量、乱序绑定、两次读写交换、同一图像在同帧两次写入并分别采样、读回和资源释放。
3. 另用[等高线示例](../../samples/ComputeShader/shaders/Contours.slang)的 WindFX，分别在时间 0 和 1.25 向 97 × 59 图像写入。与 C# 独立标量参考逐像素比较，每通道容差 3。尺寸未对齐线程组，可覆盖边界检查和部分线程组。

shadPS4 v.0.21.0 [原生输出](evidence/native.txt)的首末项是 4 与 516，保护元素保持 130，左右半图分别为红色与绿色。[C# 结果](evidence/managed.txt)的两帧各检查了 5723 个像素，最大通道误差为 1。[原生](evidence/native.json)和[托管 PKG](evidence/managed.json)均记录客体退出码 0，另存[发布审计](evidence/audit.txt)。**PS4 真机未验证。**
