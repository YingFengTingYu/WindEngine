# WindEngine 的 NuGet 发布检查

在 Windows 仓库根目录用 PowerShell 7.2 或更新版本运行。桌面检查使用 .NET 11 SDK 和 .NET 8、10 运行时。还原第三方依赖需要访问配置的包源。以下命令只在本地打包或验证。

## 两种检查范围

**推送和拉取请求**会触发[桌面工作流](../.github/workflows/package-contracts.yml)（限所列文件路径）。它打包 Windows、SDL2、SDL3 和通用模块，启用 SDK 的跨框架兼容检查。要在本地重现，请使用空的输出目录，以免混入其他版本的包。

```powershell
$feed = "artifacts/check-desktop"
& {
    $old = $env:EnablePackageValidation
    try {
        $env:EnablePackageValidation = 'true'
        ./build/pack-local.ps1 -Platforms Windows -Hosts SDL2,SDL3 -OutputDirectory $feed
    } finally { $env:EnablePackageValidation = $old }
}
./build/verify-release.ps1 -Desktop -Feed $feed
```

**准备发布**时，把同一提交、同一版本的全部候选包放到 `artifacts/packages`，或通过 `-Feed` 指定目录。执行以下命令。这个步骤也会检查桌面环境不能直接生成的平台包。

```powershell
./build/verify-release.ps1
```

完整检查要求每个基线包都在场。桌面检查至少要求 [desktop.txt](../tests/PackageContracts/desktop.txt) 中的 35 个包。两种模式都会拒绝无基线的新包、不同版本混放、内部依赖缺失、仓库提交不一致及许可或说明文件异常。Spine 播放包单独核对运行时许可。

每次运行在 `artifacts/release-checks` 下新建独立项目和 NuGet 缓存，避免同版本旧包掩盖问题。可以用 `-Work` 指定临时目录。排查结束后可删除该次运行输出的目录。

## 评审 API 变更

[首份基线](../tests/PackageContracts/api)来自 `19677a52` 的 `0.1.0-dev.101`，共 59 个包、91 个程序集目标。检查器从包内 `lib` 和 `ref` 读取元数据，按程序集记录目标框架。共同签名只出现一次，特定框架的差异带路径前缀。纯工具包只登记包名和无库标记。工具命令行、原生 ABI 和运行行为仍要单独测试。

修改 API 后，先把完整候选包的快照写入新的空目录，再按包评审。预期的差异也会让 `git diff --no-index` 返回 1。

```powershell
dotnet run --project tools/PackageContracts -c Release -- snapshot artifacts/packages artifacts/proposed-api
git diff --no-index -- tests/PackageContracts/api artifacts/proposed-api
```

逐项检查接口和抽象类新增的实现要求、构造器、参数名和默认值、枚举常量、泛型约束、可空性及各框架差异。确认迁移办法后，仅更新批准的基线文件，与代码、升级说明一起提交。不要用桌面子集覆盖完整基线。新增桌面包时同步维护清单。

[跨包关系表](../tests/PackageContracts/api/friends.tsv)取授予内部访问权和实际程序集引用的交集，每行依次为授权包、友元包。它表明有使用内部接口的可能。检查按还原目标分别比较这两者的版本，不会给全部 NuGet 依赖加精确版本限制。也可单独检查已还原的游戏项目。

```powershell
./build/verify-resolved-packages.ps1 -Assets ../Game/obj/project.assets.json
```

## 验收内容

- 用独立项目编译 `.NET Standard 2.1` 调用方，保持同一份调用方程序集，分别在 .NET 8 和 10 运行。检查绘制、驱动、加载器和存储接口。另一个仅引用 NuGet 的应用验证图标、生命周期、资源构建、Spine、Cocos、音频和 Tracker。
- 两个运行时都读取[冻结样本](../tests/PackageContracts/fixtures/dev.101)。样本由 dev.101 写出，含设置、键值存档、资源目录和哈希命名的 bundle。`archive` 中的 `Badge` 和存档槽 `one` 均须读出 `00 01 7F 80 FF`。同时检查 Unicode、空值与不存在的槽。升级时保留旧样本，新增格式另建版本目录。游戏自己的 JSON 和 MessagePack 结构由各游戏验证。
- 直接提取[开发指南](开发指南.md)中标有 `lantern` 的代码块，依次编译窗口、语言资源和按钮示例。检查两个资源目录是否生成。CI 不打开交互窗口。
- 构造只有 .NET 10 签名变化的测试包，并模拟核心和 OpenGL 版本不同的还原结果。检查器必须报告预期的具体差异，并接受未变的接口和互不依赖的版本。

## 安装体积

`./build/measure-package-size.ps1` 读取每个压缩包的文件大小和 ZIP 条目的压缩大小。下表为 dev.101 的结果，单位为 MiB。用户下载量取决于实际安装的包和缓存。

| 包 | 整包 | 引擎资源 | 各平台原生库 |
| --- | ---: | ---: | ---: |
| WindEngine | 26.96 | 24.29 | 0.00 |
| WindEngine.Build | 211.83 | 24.29 | 166.83 |
| WindEngine.Pack | 212.29 | 24.29 | 166.83 |

优先评估消除两个工具中各自重复的 `wind-assets`。保留核心包的默认字体，在临时工具目录移除副本后，独立消费程序、语言资源构建和样本打包均成功，生成的目录与冻结样本逐字节一致。正式精简前还要检查自定义插件和离线工作流。按宿主平台拆分原生工具的潜在收益更大，需先覆盖跨平台构建和离线还原。dev.101 的实际包内容保持不变。
