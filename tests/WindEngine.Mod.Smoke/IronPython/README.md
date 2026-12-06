# IronPython DLL 模组探针

Windows x64 上，桌面 .NET 10.0.15、托管 Wind 玩家和 NativeAOT Wind 玩家使用同一个模组 DLL。模组包包含 NuGet 原版 IronPython 3.4.2 和 Dynamic Language Runtime 1.3.5 的 `net8.0` DLL。对照报告记录模组、依赖、游戏提供的类库和 NativeAOT 可执行文件的 SHA-256。[IronPython](https://www.nuget.org/packages/IronPython/3.4.2) · [DLR](https://github.com/IronLanguages/dlr/tree/v1.3.5)

## 计分与分词

SDK `0.1.0-mod.compat.20261206.1` 的原配置保留 `importlib`。`Score` 从宿主作用域读取 `kills = 3` 和 `combo = 4`，由 Python 源码中的循环累加 60 分，再通过 `max` 计算 15 分连击奖励。探针从执行后的作用域读回 `score`。三种运行方式都输出 `75`，NativeAOT 玩家的 `RuntimeFeature.IsDynamicCodeSupported` 为 `false`。[探针入口](Program.cs) · [计分源码和分词用例](ScoreSyntax.cs)

`Tokenize` 使用原版分词器读取短表达式。`TokenizeScore` 对整段计分源码生成 59 条词法记录，包含位置、两层缩进与回退。`ParseScore` 使用原版 `Parser.CreateParser` 和 `ParseFile` 检查函数、循环、返回表达式和赋值。`ScoreWithoutImportLib` 使用 IronPython 官方 `NoImportLib` 选项执行同一脚本。

原先阻塞启动的 `Type.GUID` 用于 DLR 枚举程序集中的 COM 类型元数据。分词涉及的 `GZipStream` 用于读取 IronPython 的嵌入式 Unicode 数据。另有独立的 GUID 和 GZip 往返、文本读取对照。[GUID 用例](../LeanClrValidated/TypeGuidCases.cs) · [GZip 用例](../Compression/Program.cs)

## 玩家配置

示例模组随包提供微软 Windows x64 运行时包 8.0.34 的原版 `System.Linq.Expressions.dll`。游戏也可通过 `DotNetModBackend.WithLibraries` 共享同一份文件。两种方式都由 Wind 解释其中的 IL。启用 `WithSystemInformation()` 和 `WithPackageFileSystem()` 后，客体可以查询平台信息，访问包内文件及独立的内存临时目录。`language-runtime` 探针给一次外层调用 1 亿条指令和 3 分钟，并采用 SDK 默认调用深度。[测试玩家配置](../Conformance/ConformanceProbe.cs)

计分用例启用 IronPython 的解释模式，设置 `NoSite = true` 和 `CompilationThreshold = int.MaxValue`。脚本只使用 Python 内置功能，模组包无需 Python 标准库。需要动态发射或后台编译的其他路径仍有单独的运行条件。[DLR LightLambda](https://github.com/IronLanguages/dlr/blob/v1.3.5/Src/Microsoft.Dynamic/Interpreter/LightLambda.cs)

## 商店脚本的调用深度

`Shop` 从 DLL 资源读取普通 Python 文件，导入 `math.ceil`，以字典保存背包，并在同一作用域中连续处理两批订单。两轮的金币余额为 23、2，火把库存为 3、4，累计拒单为 1、2。[Python 源码](shop.py) · [模组入口](Shop.cs)

Windows x64 托管测量记录每次进入 Wind 解释器方法后的同时在栈调用数。各阶段从同一会话分别取峰值。

| 阶段 | 峰值 |
| --- | ---: |
| 创建引擎和作用域 | 139 |
| 读取并编译脚本 | 63 |
| 执行模块顶层代码 | 113 |
| 第一轮交易 | 161 |
| 第二轮交易 | 33 |

SDK `0.1.0-mod.compat.20261206.3` 将默认上限设为 192，比最高观测值多 31 层。同一个 Windows x64 NativeAOT 玩家显式设为 160 层时触发调用深度限制，设为 161 层时完整处理两轮。游戏可以显式指定调用深度，宿主栈保护独立生效。复跑时选 `-Cases Shop -WindProfile language-runtime`，核对边界时可传 `-WindProfile language-runtime:161`。不同脚本、绑定和类型会改变峰值。

`Backpack` 用 Python 自定义类实现同一组交易，并检查两轮的金币、库存和累计拒单。探针启用 IronPython 3.4.2 的 `Debug` 选项，给 `ScriptSource` 指定文件名，让 `ClassDefinition.Reduce` 同步编译。随后原版 `NewTypeMaker` 通过 `Reflection.Emit` 定义类型和方法，Wind 在同一模组解释器内执行生成的 IL。Windows x64 托管测得模块顶层创建实例时达到 221 层，第一轮交易 121 层，第二轮 34 层。同版 SDK 的 Windows x64 NativeAOT 玩家以 256 层上限完成了两轮交易，余额、库存和累计拒单均与桌面 CLR 一致。[Python 类源码](backpack.py) · [模组入口](Backpack.cs)

## 泛型虚方法的重写

`GenericOverride` 让 Python 子类继承带 `where T : class` 约束的 CLR 虚方法 `RoundTrip<T>`。用例确认 IronPython 在生成的类型上声明了带同一约束的重写，再通过基类引用调用它。生成的重写转发到基类实现，预期输出为 `generic override=score`。[用例源码](GenericOverride.cs)

从仓库根目录用 PowerShell 7.4 或更高版本运行。脚本从仓库源码构建用例并对照 Windows x64 桌面 CLR 和托管 Wind。表达式库取自已还原的 .NET 8.0.34 运行时包。

```powershell
$expressions = "$env:USERPROFILE/.nuget/packages/microsoft.netcore.app.runtime.win-x64/8.0.34/runtimes/win-x64/lib/net8.0/System.Linq.Expressions.dll"
./tests/WindEngine.Mod.Smoke/IronPython/verify.ps1 -OutputDirectory artifacts/ironpython-generic-override `
    -WindProfile language-runtime -PackageExpressionLibrary $expressions -Cases GenericOverride
```

SDK `0.1.0-mod.compat.20261206.5` 的 Windows x64 托管玩家和 NativeAOT 玩家都以 SDK 默认的 256 层和模组包内的表达式库通过了 `Score`、`Shop`、`Backpack`、`GenericOverride`。四项均与桌面 CLR 逐行对照。

## 复跑

从仓库根目录使用 PowerShell 7.4 或更高版本。以下命令从已还原的微软运行时包读取表达式库并放进模组包。SDK 的通用调用深度为 256。示例给语言运行时配置一亿条指令及三分钟执行时间，游戏可独立调整这两项预算。使用游戏提供的共享表达式库时可传 `-Libraries $expressions`。省略 `-ModPackageVersion` 可以验证当前工作区的解释器源码。

```powershell
$version = '0.1.0-mod.compat.20261206.5'
$expressions = "$env:USERPROFILE/.nuget/packages/microsoft.netcore.app.runtime.win-x64/8.0.34/runtimes/win-x64/lib/net8.0/System.Linq.Expressions.dll"
$cases = 'Backpack','Shop','Score','Tokenize','TokenizeScore','ParseScore','Engine','ScoreWithoutImportLib','Prerequisites','IntegerOperations'
./tests/WindEngine.Mod.Smoke/IronPython/verify.ps1 -ModPackageVersion $version `
    -WindProfile language-runtime -PackageExpressionLibrary $expressions -Cases $cases
```

使用同版 SDK 发布一次玩家，再给同一条对照命令传入 `-ProbePlayer`。每个用例会将原版 DLL 和静态游戏钩子适配器交给该玩家，并比较桌面 CLR、托管 Wind 和 NativeAOT Wind 的退出码和标准输出。

```powershell
dotnet publish tests/WindEngine.Mod.Smoke/GSharp/GSharpGameplay.csproj -c Release -r win-x64 `
    -p:PublishAot=true -p:RuntimeFrameworkVersion=10.0.15 -p:IncludeConformanceProbe=true `
    "-p:ModPackageVersion=$version" -o artifacts/ironpython-native-player
./tests/WindEngine.Mod.Smoke/IronPython/verify.ps1 -ModPackageVersion $version `
    -WindProfile language-runtime -PackageExpressionLibrary $expressions -Cases $cases `
    -ProbePlayer artifacts/ironpython-native-player/GSharpGameplay.exe
```


## Python 类型与成员

`PythonIntegerType`、`PythonBigIntegerType`、`PythonStringType` 和 `PythonTupleType` 直接调用 `DynamicHelpers.GetPythonTypeFromType`，再检查 Python 类型名，以及按 CLR 类型和实例取得同一 Python 类型的缓存行为。CLR 的 `Int32` 与 IronPython 内置 `int` 使用的 `BigInteger` 分别测试。`PythonTypeReflectionFlags` 检查原版 DLR 使用的密封标志、访问级别和可见性。`PythonMethodBaseDefinition` 检查 DLR 为反射成员去重时使用的基方法查找。`PythonTypeMemberLookup` 和 `PythonBuiltinMembers` 使用公开 API 创建带 `NoImportLib` 的语言上下文，分别检查四种类型的解析顺序和名字查找，以及三个 Python 内置类型的成员枚举。这些用例使用原版 IronPython DLL。[类型构建源码](https://github.com/IronLanguages/ironpython3/blob/v3.4.2/Src/IronPython/Runtime/Types/DynamicHelpers.cs) · [成员探针](PythonTypes.cs)

Windows x64 托管模式下，类型构建、反射标志、基方法查找、名字查找与三种 Python 内置类型的成员枚举共八例均匹配桌面 .NET 10.0.15。扩展用例 `PythonTypeMembers` 在检查 `tuple`、`str` 和 `int` 的成员枚举后，进一步枚举 CLR `Int32` 的所有 Python 成员。后一步扫描扩展运算符时达到了测试配置的 1 亿条指令配额。

```powershell
$expressions = "$env:USERPROFILE/.nuget/packages/microsoft.netcore.app.runtime.win-x64/8.0.34/runtimes/win-x64/lib/net8.0/System.Linq.Expressions.dll"
./tests/WindEngine.Mod.Smoke/IronPython/verify.ps1 -OutputDirectory artifacts/ipy6-types `
    -WindProfile language-runtime -Libraries $expressions `
    -Cases PythonIntegerType,PythonBigIntegerType,PythonStringType,PythonTupleType,PythonTypeReflectionFlags,PythonMethodBaseDefinition,PythonTypeMemberLookup,PythonBuiltinMembers
```
