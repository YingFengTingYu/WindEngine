# 已发布玩家的异常分派验证

在 Windows 上准备 PowerShell 7、.NET 10 SDK、Node.js 和 Chromium 浏览器。使用同版 `CoinGameScenario` 的两份 Windows NativeAOT 发布目录、已发布的 Web smoke 站点和匹配的 `WindEngine.Mod` SDK。脚本可自动查找 Chrome 或 Edge，也可通过 `WIND_BROWSER_BINARY` 指定浏览器。

在仓库根目录运行以下命令，将示例路径和 SDK 版本换成实际值。

```powershell
& ./tests/WindEngine.Mod.Smoke/NativeExceptionDispatch/verify.ps1 `
    -WinX64PlayerDirectory 'D:/published/win-x64' `
    -WinX86PlayerDirectory 'D:/published/win-x86' `
    -WebSiteDirectory 'D:/published/site' `
    -ModSdkVersion '0.0.0-local.gcdba51e96be54227bbbb30e3af175e08' `
    -NuGetSource 'D:/published/packages'
```

NuGet 源已配置时可省略 `-NuGetSource`。如果手里已有 SDK 程序集，可用 `-ModSdkAssembly 'D:/sdk/WindEngine.Mod.dll'` 代替版本和源参数。Windows 目录应各包含 `Hello.Mod.Game.exe` 和原发布的资产及模组。Web 目录应包含 `runtime/wasm/bootsharp.wasm` 和站点资产。

脚本仅编译一份 guest 并直接在 CLR 下运行它生成对照日志。Windows 从隔离副本运行，浏览器使用本地测试服务器读取发布目录。同一 guest 随后通过三个玩家的 `score.award.v1` 检查 11 帧游戏结果和异常诊断。日志及哈希写入 `artifacts/native-exception-dispatch`，可通过 `-OutputDirectory` 指定其他证据目录。

回放先前报告时，另传 `-BaselineReport 'D:/published/targets.json'` 即可核对玩家哈希和帧记录。若使用报告中的 SDK 包版本，可省略 `-ModSdkVersion`。从原工作区布局无参数启动时，脚本会使用 `artifacts/mod-game-native` 中两个 Windows 玩家及其报告，以及 `Web/bin/Release/site` 的 Web 玩家。

用 .NET 11 SDK 和运行时执行同一验证时，传入 `-GuestTargetFramework net11.0`。脚本会用 .NET 11 CLR 生成对照，检查 guest DLL 的目标框架和 `System.Runtime` 引用版本，并用同一份 DLL 回放已发布的三个玩家。
