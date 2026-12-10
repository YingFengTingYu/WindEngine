## 从根目录建项目

这一课用 C# 写一个能左右移动信标的小场景。目录按 MoleWorld 的方式组织。根目录放解决方案、包源和构建配置，玩法和显示代码放在 `src`，宿主放在 `platforms`，素材放在 `assets`。

在 WindEngine 仓库旁边建一个 `Beacon` 目录，将 [起步项目](../../../starter) 的文件按原目录复制进去。也可以照下面的结构，一步一步保存各小节里的文件。

```text
Beacon/
├── Beacon.slnx
├── Directory.Build.props
├── NuGet.Config
├── assets/
│   ├── main.pack.json
│   └── controls.txt
├── src/
│   ├── Beacon.Simulation/
│   │   ├── Beacon.Simulation.csproj
│   │   └── PlayerMotion.cs
│   └── Beacon.Client/
│       ├── Beacon.Client.csproj
│       └── FirstGame.cs
└── platforms/
    └── Beacon.Windows/
        ├── Beacon.Windows.csproj
        └── Program.cs
```

先按[开发环境](development)安装 SDK、准备 WindEngine NuGet 包。根目录的 `NuGet.Config` 用相对路径找到同级 WindEngine 仓库里的包。`Directory.Build.props` 指定共用的框架和包版本。用包源里实际存在的版本，`Beacon.slnx` 会把共享项目和入口放在各自的目录组。

<!-- code: NuGet.Config, Directory.Build.props, Beacon.slnx -->

## 在模拟层计算移动

`Beacon.Simulation` 是纯 .NET 类库。`PlayerMotion.Move` 用方向和经过的秒数更新位置，然后限制在场地边缘以内。把速度从 `.55` 改成 `.25`，跑起来后角色就会移动得慢一些。

<!-- code: src/Beacon.Simulation/Beacon.Simulation.csproj, src/Beacon.Simulation/PlayerMotion.cs -->

## 在客户端接上输入、绘制与资源

`Beacon.Client` 引用模拟层和 WindEngine。`FirstGame` 订阅输入，在固定更新中推进位置，再把上一步和当前的位置插值后绘制。用 `WindResource` 构建根目录的 `assets/main.pack.json`，运行时从 `beacon.catalog` 读取 `controls.txt`，把操作提示画到窗口里。

<!-- code: src/Beacon.Client/Beacon.Client.csproj, assets/main.pack.json, assets/controls.txt, src/Beacon.Client/FirstGame.cs -->

## 用 Windows 宿主运行

`Beacon.Windows` 引用共享客户端。下面的入口创建窗口，再用宿主提供的 `AppHostServices` 创建 `FirstGame`。如果你复制了整个起步项目，现成的入口还支持下一课用的 `--3d` 参数，可以直接保留。

<!-- code: platforms/Beacon.Windows/Beacon.Windows.csproj, platforms/Beacon.Windows/Program.cs -->

在 `Beacon` 根目录执行以下命令。

```powershell
dotnet restore Beacon.slnx
dotnet run --project platforms/Beacon.Windows --no-restore
```

看到深蓝场景和绿色方块后，按住左右键。下面也是同一套移动规则，可以先点按钮试一下。包还原失败时，检查 `NuGet.Config` 和 `Directory.Build.props`。

<!-- preview -->

[下一课，你的第一个 3D 游戏](start-3d) · [给场景加贴图](drawing-2d)
