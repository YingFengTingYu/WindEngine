# DLR 1.3.5 上游回归

SDK `0.1.0-mod.compat.20261206.5` 的 Windows x64 托管解释器和 NativeAOT 玩家都通过了 DLR 1.3.5 `Dlr.sln` 三个测试项目中的 95 个原版测试实例。原版测试源码直接参与编译，桌面 CLR 提供对照结果。所有原生用例复用同一个 .NET 10.0.15 玩家。

| 通过数 | 原版测试 | 入口 | 表达式树依赖 |
| --- | --- | --- | --- |
| 76 | `Microsoft.Dynamic.Test` 的 `TestReflectionServices`、`TestTuple`、`MathUtilsTest` 共 72 个实例，`Microsoft.Scripting.Test` 的 `ArrayUtilsTest` 有 4 个实例。 | [Utilities](Utilities/verify.ps1) | 这四组用例无需提供表达式树实现。 |
| 16 | `Tests/Metadata/UnitTests.cs` 的 6 个方法展开为 16 个实例。 | [Metadata](Metadata/verify.ps1) | 只随模组载入原版 `Microsoft.Scripting.Metadata.dll`。 |
| 3 | `Microsoft.Dynamic.Test` 的 `InterpreterTest.PopTest`、`LightExceptionTests.RunTests` 和 `LightExceptionTests.IronPython2_Gh563`。 | [Interpreter](Interpreter/verify.ps1) | 桌面由 .NET 8 提供表达式树。Wind 使用调用者传给 `-ExpressionLibrary` 的 .NET 8 `System.Linq.Expressions.dll`，从游戏类库载入。 |

`RunTests` 在两端各执行 710 个内部场景，汇总时计为一个原版测试实例。Utilities 的 `TestReflectionServices` 在桌面 CLR 上对照 DLR 的磁盘映射与反射枚举结果。Wind 的隔离来宾域报告 `AppDomain.IsFullyTrusted == false`，因此 DLR 在游戏里选用原版的反射枚举分支。

## 旧版 HostingTest

[Hosting](Hosting/README.md) 在同进程的 IronPython 3.4.2 上重放旧版 `HostingTest` 中适用的断言，并覆盖字典、继承、委托和事件。上游完整 HostingTest 的初始化依赖 IronRuby、远程 AppDomain 和旧版配置文件。Hosting 的结果独立记录，本页的 95 个实例来自上表的原版测试。

Hosting 在桌面 .NET 10 上使用该运行时的表达式树。Wind 需要调用者提供 .NET 8 `System.Linq.Expressions.dll` 的实现文件。`-Libraries` 默认通过游戏类库载入，`-PackageExpressionLibrary` 则把同一文件放入模组包。

## 在 Windows x64 复跑

从仓库根目录使用 PowerShell 7.4。下面的示例共用已经构建的 WindRunner。`$dlr` 指向 DLR `v1.3.5` 源码，`$expressions` 从 `$dotnet8` 对应的 .NET 8 运行时目录取得。

```powershell
$suite = './tests/WindEngine.Mod.Smoke/DlrUpstream'
$dlr = './artifacts/ironpython-probe/upstream/dlr'
$runner = './artifacts/dlr-next/stack/sdk/bin/WindRunner/release/WindRunner.dll'
$dotnet8 = 'C:/net8/dotnet.exe'
$expressions = 'C:/net8/shared/Microsoft.NETCore.App/8.0.34/System.Linq.Expressions.dll'

& "$suite/Utilities/verify.ps1" -DlrSource $dlr -Runner $runner
& "$suite/Metadata/verify.ps1" -DlrSource $dlr -Runner $runner
& "$suite/Interpreter/verify.ps1" -ClrHost $dotnet8 -ExpressionLibrary $expressions -Runner $runner
& "$suite/Hosting/verify.ps1" -Libraries $expressions -Runner $runner
```

Utilities、Metadata、Interpreter 和 Hosting 都接受 `-ProbePlayer`，可在托管对照之外复用同版 SDK 构建的 Windows x64 NativeAOT Conformance Probe 玩家。各入口把报告写入 `artifacts/dlr-next` 下各自的子目录，允许用 `-OutputDirectory` 指定报告位置。Utilities 还保留官方 NUnit 的 `.trx` 结果。解释器的运行预算和报告字段见 [Interpreter](Interpreter/README.md)。
