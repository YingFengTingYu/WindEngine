## 先选运行方式

如果想先试控件，直接在 Gallery 中打开 [界面入门](ui) 即可。要修改代码，下面两条路径都能从 Windows 开始。

- **调试 Gallery** 用仓库里的项目引用。改了课程正文、预览或引擎后，重新构建 Gallery 就能看到变化。
- **新建 Beacon** 用 NuGet 包。即使仓库示例已经跑通，独立游戏仍需要准备包源。用团队提供的包时可以跳过本地打包。

## 确认构建和运行环境

在 PowerShell 中运行以下命令。SDK 负责还原和编译，运行时负责启动编译好的程序。用 .NET 11 SDK 构建 `net10.0` 练习时，仍要确认有 `Microsoft.NETCore.App 10.0.x`。

```powershell
dotnet --version
dotnet --list-sdks
dotnet --list-runtimes
```

Beacon 用 .NET 10 或兼容的更新 SDK。引擎核心还提供 `net8.0` 和 `netstandard2.1`，资源构建工具用 .NET 10。首次练习只构建 Windows 入口即可。整个引擎解决方案包含 visionOS 等项目，需要 .NET 11 和额外平台工具。

## 从源码打开一课

以下命令从 **WindEngine 仓库根目录** 执行。出现可移动的方块后试试「向右」，再关闭窗口回到终端。

```powershell
dotnet run --project samples/UiGallery/platforms/UiGallery.Windows -- Direct3D11 0 start-2d
```

`--` 后依次传入后端、帧数、课程 ID。`0` 表示持续运行。换成 `Direct3D11 60 editing` 会打开文本输入课，绘制 60 帧后退出。网页中则用 `#editing` 直达同一课。

## 给独立游戏准备包源

在 **WindEngine 仓库根目录** 生成本次需要的包。脚本从仓库的 [Directory.Build.props](../../../../../Directory.Build.props) 读取版本。最后一行列出实际生成的文件名。

```powershell
./build/pack-local.ps1 -Platforms @('Windows')
Get-ChildItem ./artifacts/packages -Filter 'WindEngine*.nupkg'
```

找到 `WindEngine`、`WindEngine.Build` 和 `WindEngine.Platforms.Windows` 的同版包。前者提供应用和绘制 API，构建包把清单转成游戏资源，平台包提供窗口和图形后端。把 [起步项目](../../../starter) 复制到与 WindEngine 并列的新目录 `Beacon`，保留文件层级。

```text
工作目录/
├── WindEngine/artifacts/packages/
└── Beacon/
    ├── NuGet.Config
    ├── Directory.Build.props
    └── Beacon.slnx
```

直接使用 NuGet.org 上的预览版时，请从 `NuGet.Config` 删除 `WindEngine` 本地源，保留 `nuget.org`。使用本地包时，配置中的相对路径从配置文件所在目录算起。目录名不同或使用团队源时，修改 `WindEngine` 对应的 `value`。把 Beacon 的 `WindEngineVersion` 设为包源里实际存在的版本，`WindEngineBuildVersion` 默认跟随它。

## 在 Beacon 根目录验证

```powershell
dotnet nuget list source
dotnet restore Beacon.slnx
dotnet build Beacon.slnx --no-restore
dotnet run --project platforms/Beacon.Windows --no-build
```

| 停在哪里 | 下一步检查 |
| --- | --- |
| 还原提示找不到本地源 | 确认在 Beacon 根目录，执行 `Test-Path ../WindEngine/artifacts/packages` |
| 还原提示缺包或版本不匹配 | 核对平台后缀和版本。更新版本后重新 restore，随后重新 build |
| 构建成功，启动找不到 `beacon.catalog` | 查入口输出的 `wind-assets`，再对照 [资源课](resources) 检查清单和逻辑文件名 |
| 创建图形设备失败 | 查看失败的后端与原生依赖，先确认本机能运行同后端的 Gallery |

## 版本一致却找不到新属性

如果 Gallery 能使用 `DockAboveKeyboard`，Beacon 却提示没有这个属性，先核对包源和 `WindEngineVersion`。本地覆盖了同版本的 `.nupkg` 后，NuGet 仍可能复用已解压的旧包。可以在 Beacon 根目录用一个空目录还原，保留其他项目的缓存。

```powershell
$packages = Join-Path $env:TEMP ("beacon-" + [guid]::NewGuid().ToString("N"))
dotnet restore Beacon.slnx --packages $packages --force
dotnet build Beacon.slnx --no-restore
```

如果这次编译通过，后续每次改引擎时，给打包脚本传一个新的 `-Version`，再同步修改 Beacon 的 `WindEngineVersion`。之后按上面的常规步骤还原和运行即可。

[逐步搭建 2D 游戏](start-2d) · [启动 3D 游戏](start-3d) · [其他平台工具链](platforms)
