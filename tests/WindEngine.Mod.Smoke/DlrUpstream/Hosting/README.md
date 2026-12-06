# DLR Hosting 对照

探针使用 NuGet 原版 IronPython 3.4.2 和 DLR 1.3.5 的 `net8.0` DLL。IronPython 使用同步解释配置，启用 `Debug`、禁用 `site`，并将 `CompilationThreshold` 设为 `int.MaxValue`。命名的脚本源码由模组内的 `ScriptEngine` 编译和执行。

| 用例 | 检查 |
| --- | --- |
| `BooleanMonitorField` | 用原版 `MonitorUtils` 通过含托管引用的结构体中的 `ref bool` 获取和释放锁。 |
| `Hosting` | 在同一个 runtime 中验证引擎查找、作用域、命名源码与重复执行、对象及成员操作、继承与方法覆盖、委托转换和事件订阅。 |
| `DelegateConversion` | 将 Python 函数转换为 `Func<int, int, int>` 并从来宾 C# 调用。 |
| `Events` | 从 Python 订阅来宾 C# 的 `Action<int>` 事件，验证同步分发和取消订阅。 |

这些是按 DLR v1.3.5 的适用断言编写的对照。`Hosting` 覆盖 `GetEngine_PassAllRegisteredLanguages` 和 `GetEngineByFileExtension_AllRegisteredExtensions` 的 IronPython 分支，以及编译源码重复执行、作用域区分大小写和删除成员、`ObjectOperations` 实例化和转换。字典、继承和事件扩展了这组断言。上游完整 NUnit 套件的公共初始化依赖 IronRuby、远程 AppDomain 和旧版配置文件，本探针采用本进程内的 IronPython runtime。[ScriptRuntimeTest](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/HostingTest/ScriptRuntimeTest.cs) · [ScriptScopeTest](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/HostingTest/ScriptScopeTest.cs) · [ScriptSourceTest](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/HostingTest/ScriptSourceTest.cs) · [CompiledCodeTest](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/HostingTest/CompiledCodeTest.cs) · [ObjectOperationsTest](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/HostingTest/ObjectOperationsTest.cs)

在仓库根目录使用 PowerShell 7.4 和 Windows x64 .NET 10。从 .NET 8 运行时目录选取 `System.Linq.Expressions.dll` 的实现文件。默认用 `language-runtime`，调用深度沿用 SDK 的 256 层。

```powershell
$expressions = 'dependencies/net8/System.Linq.Expressions.dll'
./tests/WindEngine.Mod.Smoke/DlrUpstream/Hosting/verify.ps1 -Libraries $expressions
```

默认通过游戏类库传入表达式 DLL。传入 `-PackageExpressionLibrary` 后，同一份 DLL 随模组加载。两种方式可用不同的 `-OutputDirectory` 保留对照报告。

传入 `-Runner` 可复用托管 WindRunner，传入 `-ProbePlayer` 可额外复用包含 Conformance Probe 的 Windows x64 NativeAOT 玩家。使用 `-ModPackageVersion` 可指定脚本构建 WindRunner 时使用的 SDK 版本。默认执行 `BooleanMonitorField` 和 `Hosting`。可用 `-Cases` 分别诊断 `RuntimeScope`、`Objects`、`Classes`、`DelegateConversion` 或 `Events`。报告保存在输出目录的 `comparison/comparison.json`，记录程序输出的匹配结果及参与对照的 DLL 哈希。
