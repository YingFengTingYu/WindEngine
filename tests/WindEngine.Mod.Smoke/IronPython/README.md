# IronPython DLL 模组探针

该探针使用 NuGet 提供的原版 IronPython 3.4.2 和 Dynamic Language Runtime 1.3.5 的 `net8.0` DLL。Windows x64 上由桌面 .NET 10.0.15 和 Wind DLL 模组解释器运行同一个探针 DLL。WindRunner 把依赖按原始字节放入模组包，由 DLL 解释器调用。对照报告记录探针、依赖和解释器的 SHA-256。[IronPython 3.4.2](https://www.nuget.org/packages/IronPython/3.4.2) · [DLR 1.3.5 源码](https://github.com/IronLanguages/dlr/tree/v1.3.5)

`Score` 用 `Python.CreateEngine` 创建引擎，关闭 `site` 自动导入，显式选择脚本解释模式，并把自适应编译阈值设为 `int.MaxValue`。脚本通过循环、整数运算和 `max` 从狩猎次数及连击数算出 75 分。计分脚本使用 Python 内置功能。未随模组包加入 WPF、SQLite、`System.CodeDom` 或 IronPython 标准库。

## 运行

从仓库根目录运行 PowerShell 7.4 或更高版本。常规检查对照 `Prerequisites` 和 `IntegerOperations`。省略 `-ModPackageVersion` 可以编译并检查当前工作区源码。

```powershell
./tests/WindEngine.Mod.Smoke/IronPython/verify.ps1 -ModPackageVersion 0.1.0-mod.compat.20261205.2
```

进一步检查引擎初始化、执行计分脚本和 Python 分词时，选择 `extended-system` 授权。若有差异，脚本会报告 `comparison.json`，同一目录的 `*.wind.stderr.log` 保存解释器报错。

```powershell
./tests/WindEngine.Mod.Smoke/IronPython/verify.ps1 -ModPackageVersion 0.1.0-mod.compat.20261205.2 `
    -WindProfile extended-system -Cases Prerequisites,IntegerOperations,Engine,Score,Tokenize
```

## Windows x64 托管结果

| 用例 | 桌面 .NET 10.0.15 | Wind SDK `0.1.0-mod.compat.20261205.2` |
| --- | --- | --- |
| `Prerequisites` | 通过 | 通过 |
| `IntegerOperations` | 75、7 | 75、7 |
| `Engine` | 初始化成功 | `TopNamespaceTracker.PublishComTypes` IL_003C 缺少 `System.Type.GUID` |
| `Score` | 75 | 与 `Engine` 相同，初始化阶段停止 |
| `Tokenize` | `score`、`=`、`60`、`+`、`15` | `unicodedata.UCD.EnsureLoaded` IL_004D 的 `GZipStream(Stream, CompressionMode)` 被可达性验证拒绝 |

`IntegerOperations` 调用原版 IronPython 的 `Int32Ops.Add(60, 15)` 和 `Int32Ops.Mod(-1, 8)`。完整脚本运行还涉及 DLR 的反射、委托与表达式树功能。DLR 1.3.5 在一些委托签名下会调用 `DynamicMethod`，达到阈值后也可能启动后台编译任务。调高阈值仅用于这个短脚本，不能保证原版 IronPython 的所有执行路径只使用解释器。[DLR LightLambda 源码](https://github.com/IronLanguages/dlr/blob/v1.3.5/Src/Microsoft.Dynamic/Interpreter/LightLambda.cs)

## Windows x64 NativeAOT 结果

复用同版 SDK 发布的 G# 测试玩家。`Prerequisites` 和 `IntegerOperations` 的标准输出与桌面 CLR 完全一致，进程均成功退出。适配器通过 `WindRunner --emit-adapter <guest.dll> IronPythonProbe <用例名> <adapter.dll>` 生成，再由玩家以 `--probe <guest.dll> <adapter.dll> extended-system <依赖 DLL…>` 运行。完整引擎、脚本计分和分词的结果来自上面的托管检查。[共用玩家和探针参数](../GSharp/README.md)
