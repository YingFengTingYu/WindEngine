# GNM 双纹理与多渲染目标

环境见[场景测试](../OpenOrbisGnmScene)。在 WindEngine 根目录执行以下命令。可附加 `-PackageVersion <本地版本>` 只从 NuGet 驱动包消费原生实现和 WindFX 转换器。

```powershell
./tests/OpenOrbisGnm/test-gpu.ps1 -Port C:/OpenOrbis -Test Targets
```

[原生探针](Control/probe.c)以独立的 [GFX7 汇编](Control/dual.ps.s)读取两个纹理描述符，在同一次绘制中输出至 MRT0 和 MRT1。每次绘制后交换输入纹理，检验同一命令缓冲区内的资源快照。使用 LLVM 20 时运行 `python3 -B tests/OpenOrbisGnm/assemble-controls.py --check` 可核对原生程序表。

[C# 项目](Program.cs)直接使用[跨平台 TwoTargets](../RenderEffectBlend/TwoTargets.slang)的既有 WindFX。通过 `BorrowGraphics(first, second)` 绑定两个 4 × 2 RGBA8 附件，检查整图清除、局部擦除、借用图形上下文和拒绝对第二附件的子视图做反馈采样。随后在同一 pass 内切换命名纹理，逐像素检查输出。最后解除第二纹理绑定，验证白色默认纹理取代上一帧的数据。

[原生输出](evidence/native.txt)与[托管输出](evidence/managed.txt)的第一附件均为左黑右绿，第二附件为左绿右黑。见 [ELF、SELF 和指令审计](evidence/audit.txt)、[原生退出状态](evidence/native.json)与[托管退出状态](evidence/managed.json)。**PS4 真机未验证。**
