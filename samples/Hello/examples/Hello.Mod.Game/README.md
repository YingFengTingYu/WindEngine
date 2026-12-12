# WindEngine 玩家 Mod 游戏循环示例

这个无窗口金币小游戏使用 WindEngine 的 `Application.Tick` 驱动输入、固定步更新和绘制。宿主提交空格键状态，`InputDispatcher` 分发按键。游戏在 `CoinGame.OnUpdate` 调用 `Hello.Mod` 中已经织入 `score.award.v1` 的 `ScoreRules.Award`，把返回值计入总分。`CoinGame.OnDraw` 按每分一像素的宽度绘制最近一次得分，验收程序读取 `TestGraphics.Create` 创建的 Direct3D 11 离屏目标。

## 运行

需要 .NET 10 运行时以及支持 `net10.0` 的 SDK。按仓库默认版本打过本地包后，可从仓库根目录直接运行。

```powershell
dotnet run --project samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj -c Release
```

解释器由 NuGet 自动还原。模组 SDK、织入工具和三个后端使用同一个 `$modVersion`。

```powershell
$modVersion = '0.0.0-local.game.1'
$projects = @(
    'src/mod/WindEngine.Mod/WindEngine.Mod.csproj'
    'src/mod/WindEngine.Mod.Lua/WindEngine.Mod.Lua.csproj'
    'src/mod/WindEngine.Mod.JavaScript/WindEngine.Mod.JavaScript.csproj'
    'src/mod/WindEngine.Mod.DotNet/WindEngine.Mod.DotNet.csproj'
    'tools/WindEngine.Mod.Build/WindEngine.Mod.Build.csproj'
)
foreach ($project in $projects) {
    dotnet pack $project -c Release "-p:Version=$modVersion" -o artifacts/packages
    if ($LASTEXITCODE -ne 0) { throw "打包失败 $project" }
}
dotnet run --project samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj -c Release "-p:WindEngineVersion=$modVersion"
```

项目在构建时把 `CSharpAwards.dll` 和它的 `MathNet.Numerics.dll` 依赖复制到 `mods/CSharpAwards`。游戏以字节读取这两个文件并交给 `DotNetModBackend`。Lua、JavaScript 和 C# Mod 在同一游戏进程中注册同一个 `score.award.v1` hook。Lua 和 C# 获准读取 `bonus`，JavaScript 获准读取 `round`。

发布 Windows NativeAOT 游戏时执行以下命令。验证 32 位宿主时把 `$rid` 改为 `win-x86`。脚本和托管 DLL 都在发布目录的 `mods` 下，可单独替换。`$modVersion` 使用上一步实际打包的版本。

```powershell
$rid = 'win-x64'
dotnet publish samples/Hello/examples/Hello.Mod.Game -c Release -r $rid -p:PublishAot=true "-p:WindEngineVersion=$modVersion" -o "artifacts/coin-game/$rid"
& "artifacts/coin-game/$rid/Hello.Mod.Game.exe"
```

浏览器验收将同一个 `CoinGame` 编入 NativeAOT-LLVM 玩家，从 HTTP 读取脚本和 DLL。浏览器逐帧把 WebGL 离屏目标的回读结果写入 Canvas，读回 RGBA 像素并保存到 `artifacts/browser-mod-game/frames.png`。仅更换外部模组时可在以下命令末尾添加 `-SkipPublish` 复用玩家。

```powershell
./tests/WindEngine.Mod.Smoke/Web/verify.ps1 -Version $modVersion
```

## 验收结果

同一个 `Application` 实例逐帧执行下表中的操作。游戏在帧开始时应用通过 `AppLoop.Post` 提交的 Mod 变更，每次按下空格尝试收集一枚金币。

| 游戏状态 | 本次得分 | 累计得分 | 像素条宽度 |
| --- | ---: | ---: | ---: |
| 基础规则 | 11 | 11 | 11 px |
| 加载 Lua | 14 | 25 | 14 px |
| 加载 JavaScript | 28 | 53 | 28 px |
| 加载 C# DLL | 34 | 87 | 34 px |
| 替换 Lua，保留原来的 hook 顺序 | 36 | 123 | 36 px |
| 卸载 JavaScript | 21 | 144 | 21 px |
| 卸载 C# DLL | 15 | 159 | 15 px |
| 卸载 Lua | 11 | 170 | 11 px |
| 拒绝 JavaScript 访问 `bonus` | 11 | 170 | 11 px |
| 卸载被拒绝的脚本后再次收集 | 11 | 181 | 11 px |

游戏在 `OnUpdate` 中捕获模组权限拒绝，保留上一帧的分数并继续绘制。未处理的更新异常会使应用关闭。程序还会验证按住空格时只计分一次，以及拒绝未授权调用时没有调用原始计分规则。全部断言通过后打印 `PASS WindEngine player Mod game loop`。
