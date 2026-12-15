## 从根目录建项目

目标是让绿色信标按住方向键时移动、松手时停下，碰到边缘时留在画面内。先看预览，再把同一套规则放进独立的 Windows 窗口。

<!-- preview -->

根目录放解决方案、包源和构建配置，玩法和显示代码放在 `src`，宿主放在 `platforms`，素材放在 `assets`。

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

先按 [开发环境](development) 安装 SDK、准备 WindEngine NuGet 包。根目录的 `NuGet.Config` 用相对路径找到同级 WindEngine 仓库里的包。`Directory.Build.props` 指定共用的框架和包版本。用包源里实际存在的版本，`Beacon.slnx` 会把共享项目和入口放在各自的目录组。

<!-- code: NuGet.Config, Directory.Build.props, Beacon.slnx -->

## 在模拟层计算移动

`Beacon.Simulation` 是纯 .NET 类库。`PlayerMotion.Move` 用方向和经过的秒数更新位置，然后限制在场地边缘以内。把速度从 `.55` 改成 `.25`，跑起来后角色就会移动得慢一些。

`position` 表示方块中心所在的宽度比例。0.5 是正中间，1 是最右边。左右同时按下时两项相减得到 0。以每秒 60 步为例，向右一步约增加 `0.55 / 60`，按住半秒从 0.5 到 0.775。`Math.Clamp` 把中心限制在 0.07 到 0.93，给方块两侧留出空间。

<!-- code: src/Beacon.Simulation/Beacon.Simulation.csproj, src/Beacon.Simulation/PlayerMotion.cs -->

## 在客户端接上输入、绘制与资源

`Beacon.Client` 引用模拟层和 WindEngine。`FirstGame` 订阅输入，在固定更新中推进位置，再把上一步和当前的位置插值后绘制。用 `WindResource` 构建根目录的 `assets/main.pack.json`，运行时从 `beacon.catalog` 读取 `controls.txt`，把操作提示画到窗口里。

<!-- code: src/Beacon.Client/Beacon.Client.csproj, assets/main.pack.json, assets/controls.txt -->

对照三个名字。`beacon.catalog` 是构建目标输出的文件名，`beacon` 是清单的 `package`，`Controls` 是清单中这段文字的 ID。运行时先挂载目录，再按包名和 ID 取资源。`Encoding.UTF8.GetString` 把字节复制成独立的字符串，方法返回时可以释放这份租约。字体会跨帧使用，留到退出时释放。

<!-- code: src/Beacon.Client/FirstGame.cs -->

读 `FirstGame` 时沿着三个方法看一遍。

1. `ReadInput` 收到按键变化就重新计算方向。松开右键时如果左键仍按着，方向立刻回到 −1。收到输入重置或 UI 接管的键盘事件时清零。
2. `OnUpdate` 先保存 `previous`，再调用模拟层。把这两行调换会让前后位置相同，插值就失去了作用。
3. `OnDraw` 用 `previous + (position - previous) * interpolation` 取显示位置，再把比例换算成逻辑坐标。方块的左边还要减半个边长，才能让中心落在这个位置。

## 用 Windows 宿主运行

`Beacon.Windows` 引用共享客户端。下面的入口创建窗口，再用宿主提供的 `AppHostServices` 创建 `FirstGame`。如果你复制了整个起步项目，现成的入口还支持下一课用的 `--3d` 参数，可以直接保留。

<!-- code: platforms/Beacon.Windows/Beacon.Windows.csproj, platforms/Beacon.Windows/Program.cs -->

在 `Beacon` 根目录执行以下命令。

```powershell
dotnet restore Beacon.slnx
dotnet run --project platforms/Beacon.Windows --no-restore
```

## 检查自己的版本

- 窗口左上角应出现 `controls.txt` 里的操作提示。把文字改成「信标测试」，重新运行，确认资源也随构建更新。
- 按住右键直到停在右侧，再按左键应立即返回。移动中切到其他窗口，松键后切回，方块应停住。若仍在移动，检查 `Reset` 和 `OnActiveChanged`。
- 把窗口拉宽，方块仍以画面宽度的比例移动。预览里的两个按钮每次模拟 0.14 秒移动，独立入口使用方向键。

[下一课，你的第一个 3D 游戏](start-3d) · [给场景加贴图](drawing-2d)
