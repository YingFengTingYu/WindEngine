# 金币游戏的外部反射回放

同一份 `CSharpAwards.dll` 可交给 Windows x64、Windows x86 和浏览器金币游戏。客体通过 `Assembly.DefinedTypes`、`Assembly.GetTypes()` 和 `Module.GetTypes()` 查找同一批类型描述符，再用 `TypeInfo` 发现并反射执行公开和私有规则。它还创建闭泛型向量和非零下界矩阵，使用 CoreCLR 10.0.15 的原始 `MemberRef` 令牌 `0x0A001096` 查询、取句柄并调用 `int[,]` 的访问方法。

正向回放要求 11 个原始金币游戏帧一致。负向 Lua 只替换一次相同分值，令客体通过 `Module.ResolveMethod` 取得 `Environment.ProcessorCount` 的 getter 并尝试调用。Windows 验证停止前的 5 帧和精确拒绝消息。浏览器通过数字回放入口核对已成功取得 getter，再通过异常和停止帧验证调用被拦截。

## 已发布的 Windows 玩家和浏览器站点

在仓库根目录运行。源码构建的玩家可直接使用默认客体。使用 NuGet 包构建的玩家需要在准备时指定该发行版的 `-ModSdkVersion`。`manifest.json` 记录客体和 Lua 的摘要、`System.Runtime` 引用版本和 SDK 程序集版本。

```powershell
$replay = './tests/WindEngine.Mod.Smoke/AssemblyTypes/PlayerReplay'
& "$replay/prepare.ps1" -VerifyManaged
& "$replay/replay.ps1" -BundleDirectory 'artifacts/assembly-player-replay/net10.0/bundle' `
    -WinX64PlayerDirectory 'D:/published/win-x64'
```

按需加 `-WinX86PlayerDirectory 'D:/published/win-x86'` 或 `-WebSiteDirectory 'D:/published/web-site'`。Windows 脚本在隔离副本中更换 C# 客体和负向 Lua。浏览器脚本用 HTTP 提供原始站点和回放文件，并在本地启动 Chromium，支持用 `WIND_BROWSER_BINARY` 指定可执行文件。浏览器也可单独运行 `node "$replay/run-browser.mjs" <站点目录> <bundle目录> <结果目录>`，或者将 bundle 放到已有站点的 `replay/` 下，用该站点的 HTTP 服务打开 `/replay/browser.html`。

## 源码托管验证与固定包对照

`-VerifyManaged` 将客体与 .NET 10.0.15 CoreCLR 对照，并用源码 WindRunner 检查三条正向路径和默认拒绝。`-BaselinePackageVersion` 用匹配旧 SDK 的同源码客体另测固定包，并各自记录摘要。`-GuestTargetFramework net11.0` 可另外构建同源码的 .NET 11 客体。原始框架令牌的 CoreCLR 参照仍使用 .NET 10.0.15。

```powershell
$baseline = '0.0.0-local.gcdba51e96be54227bbbb30e3af175e08'
& "$replay/prepare.ps1" -VerifyManaged -BaselinePackageVersion $baseline
dotnet build ./samples/Hello/examples/Hello.Mod.Game -c Release -p:UseSourceModBackend=true `
    "-p:WindEngineVersion=$baseline" -o artifacts/assembly-player-replay/source-game/player
& "$replay/replay.ps1" -BundleDirectory 'artifacts/assembly-player-replay/net10.0/bundle' `
    -ManagedPlayerDirectory 'artifacts/assembly-player-replay/source-game/player'
```
