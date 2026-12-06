# DLR 1.3.5 解释器对照

此探针以 NuGet 原版 `DynamicLanguageRuntime` 1.3.5 为依赖，下载固定提交的 `InterpreterTest.cs` 和 `LightExceptionTests.cs` 到 `artifacts`，核验 SHA-256 后编译。来宾入口调用原版测试方法。适配器提供 NUnit 测试属性、`Assert.Zero(int)` 及 `PopTest` 的 Mono 排除条件。`LightExceptionTests` 自带的结果比较和异常检查直接执行。 [上游解释器测试](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/Microsoft.Dynamic.Test/InterpreterTest.cs) · [上游轻量异常测试](https://github.com/IronLanguages/dlr/blob/v1.3.5/Tests/Microsoft.Dynamic.Test/LightExceptionTests.cs)

`RunTests` 和 `IronPython2_Gh563` 默认使用测试专用的 `dlr-suite`。它在一次回调内允许 1 亿条指令和 10 分钟，并沿用 SDK 默认的 256 层调用上限。`PopTest` 使用 `gc-extended`，允许显式 GC、500 万条指令和 15 秒。

使用 Windows x64 的 .NET 8 `dotnet.exe` 和同一运行时的 `System.Linq.Expressions.dll`。已有托管 WindRunner 可通过 `-Runner` 复用。额外传入 `-ProbePlayer` 可用同一来宾 DLL 对照已发布且包含这两个测试配置的 Windows x64 NativeAOT 玩家。

```powershell
./tests/WindEngine.Mod.Smoke/DlrUpstream/Interpreter/verify.ps1 `
    -ClrHost C:/net8/dotnet.exe `
    -ExpressionLibrary C:/net8/shared/Microsoft.NETCore.App/8.0.34/System.Linq.Expressions.dll
```

`comparison.json` 汇总所选方法的通过、失败和桌面跳过数，并记录来宾、依赖、表达式库、Wind 后端及提供的玩家的哈希。原版 `RunTests` 报告的 710 是测试内部比较普通异常与轻量异常路径的场景数。可用 `-Cases` 只运行指定方法，用 `-SourceDirectory` 读取已下载且哈希匹配的两份源文件。

Windows x64 托管 WindRunner 与桌面 .NET 8.0.34 对照通过 3 项，无失败或跳过。两端的 `RunTests` 均报告 710 个场景，这次托管 WindRunner 执行该项用时约 147 秒。
