# LeanCLR 已验证 API 对照

## 上游清单

LeanCLR `coreclr-minimal@9e925700c5c62ba029f28f4382b6c914ee2884d3` 的 schema 2 清单在 `validated` 下列出 3 个程序集名、7 个类型名和 8 个成员签名。扫描器按引用种类匹配，成员级验证以完整签名为单位，未知引用归入 `pending`，显式排除规则优先。这里的程序集名和类型名只适用于程序集或类型引用。Windows x64 旧对照使用的 `9a8ce810b75da72cc0c0e55c2c21480f9287c64c` 有相同字节的清单、扫描器和 API 契约程序。[固定上游清单](https://github.com/focus-creative-games/leanclr/blob/9e925700c5c62ba029f28f4382b6c914ee2884d3/src/tools/net10apiscan/minimal-net10-whitelist.json) · [扫描器实现](https://github.com/focus-creative-games/leanclr/blob/9e925700c5c62ba029f28f4382b6c914ee2884d3/src/tools/net10apiscan/Program.cs#L236) · [WindEngine 映射](upstream-catalog.json)

| 精确成员签名 | WindEngine DLL 用例 | 验证行为 |
| --- | --- | --- |
| `System.Void System.Object::.ctor()` | `ObjectConstructor` | 创建独立对象及引用身份 |
| `System.Type System.Object::GetType()` | `ObjectGetType` | 包内类、装箱整数、字符串及空接收者 |
| `System.Void System.GC::Collect()` | `GarbageCollect` | 显式回收时保留仍在使用的弱引用目标 |
| `System.Void System.GC::KeepAlive(System.Object)` | `GarbageKeepAlive` | 接收包内对象和 `null` |
| `System.Void System.GC::WaitForPendingFinalizers()` | `GarbageWaitForPendingFinalizers` | 等待并观察模组终结器 |
| `System.Int32 System.String::get_Length()` | `StringLength` | 空字符串、内嵌 NUL 和 UTF-16 长度 |
| `System.Char System.String::get_Chars(System.Int32)` | `StringCharacter` | UTF-16 代码单元及越界 |
| `System.Type System.Type::GetTypeFromHandle(System.RuntimeTypeHandle)` | `TypeGetTypeFromHandle` | 包内和框架类型及默认句柄 |

`GarbageCollect` 和 `GarbageWaitForPendingFinalizers` 需要游戏授予显式回收权限。`GarbageKeepAlive` 使用默认配置。[实现](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclGarbageCollection.cs)

## 上游运行时契约

上游另有六组 `ManagedNet10.ApiContracts`。其中四组验证成功执行，两组检查 LeanCLR minimal 的拒绝行为。四组正向用例也可在此前的 WindEngine 原版 DLL 对照中找到。对应的公开调用形态如下，均以该组的入参和泛型实例为界。[上游覆盖文档](https://github.com/focus-creative-games/leanclr/blob/9e925700c5c62ba029f28f4382b6c914ee2884d3/docs/coreclr-net10-api-coverage.md) · [原版用例](https://github.com/focus-creative-games/leanclr/blob/9e925700c5c62ba029f28f4382b6c914ee2884d3/src/tests/managed-net10/ManagedNet10.ApiContracts/Program.cs) · [WindEngine 原版用例对照](../CoreClrContracts/README.md)

| 上游用例 | 调用形态 |
| --- | --- |
| `TestArrayLayout` | 矩形 `int[,]` 读写，`Array.GetLength(int)`、`Clone()`、`GetLowerBound(int)`、`CreateInstance(Type, int[], int[])`、`SetValue(object, int, int)`、`GetValue(int, int)`，以及重叠的 `GC.Collect()` |
| `TestArrayInterfaces` | `int[]` 通过 `IList<int>` 读写索引器，通过 `ICollection<int>` 查询 `Count`、调用 `Contains(int)` 及拒绝 `Add(int)` |
| `TestSpanAndCollections` | `Span<int>.Fill(int)`、`this[int]`、`ToArray()`，`List<int>(IEnumerable<int>)` 及 `this[int]`，`Dictionary<string,int>()` 及 `this[string]` 读写，`string.Join<int>(string, IEnumerable<int>)`，`Type.GetGenericArguments()` 查询 `List<int>` |
| `TestStructReturn` | IL 返回 `(long, long)` 数值元组并读取其两个字段 |
| `TestWorkerThreadRejected` | LeanCLR 确认 `Thread.Start()` 拒绝执行线程回调，属于策略测试 |
| `TestVarargsRejected` | LeanCLR 确认拒绝托管 `vararg` 调用及不合法的 `ArgIterator(RuntimeArgumentHandle)`。WindEngine 对合法托管 `vararg` 的支持和伪造句柄的隔离由原版用例对照记录 |

## WindEngine 扩展对照

| DLL 用例 | 桌面 CLR 对照范围 |
| --- | --- |
| `GarbageCollectOverloads` | `GC.Collect(int)`、`(int, GCCollectionMode)`、`(int, GCCollectionMode, bool)`、`(int, GCCollectionMode, bool, bool)`，以及 `generation` 和 `mode` 参数错误。使用显式回收权限 |
| `ArrayCreateInstances`、`ArrayCreateValidation` | `Array.CreateInstance(Type, int)`、`(Type, int, int)`、`(Type, int, int, int)`、`(Type, int[])`、`(Type, long[])`、`(Type, int[], int[])`。验证类型、长度、维度、下界和参数错误 |
| `ArrayValueOverloads`、`ArrayValueValidation`、`ArrayClone` | `Array.GetValue` 和 `SetValue` 的 1、2、3 个 `int` 或 `long` 索引及 `int[]`、`long[]` 形式，另测 `Clone()` 及 `GetLength(int)`、`GetLowerBound(int)` 和 `GetUpperBound(int)` |
| `SpanFillAndCopy`、`SpanGuestValueCopies`、`SpanEmptyAndCovariant` | `Span<T>.Fill(T)`、`Span<T>.ToArray()`、`ReadOnlySpan<T>.ToArray()` 和索引器。覆盖 stackalloc、切片、模组值类型和其中的引用、空数组身份和数组协变 |
| `ArrayGenericInterfaceValues`、`ArrayGenericInterfaceCovariant` | 通过 `IList<T>` 和 `ICollection<T>` 调用索引器、`IndexOf(T)`、`Contains(T)`、`Add(T)`、`Count` 和 `IsReadOnly`。覆盖装箱、副本、固定大小、越界及协变写入的类型检查 |
| `ListFromSpan`、`DictionaryIndexer`、`DictionaryGuestValueCopies` | `List<int>(IEnumerable<int>)`、索引器和非泛型 `ICollection.Count`，`Dictionary<string,int>()` 及类和接口索引器。验证更新、缺失键、空键，以及 `ContainsValue(TValue)` 对空值、字符串和模组值类型的相等比较 |
| `Join*` | 13 个 `string.Join` 重载。`char` 和 `string` 分隔符分别与 `string[]`、`object[]`、`ReadOnlySpan<string>`、`ReadOnlySpan<object>`、带起点和长度的 `string[]`、`IEnumerable<T>` 搭配，另有 `Join(string, IEnumerable<string>)` |
| `Concat*` | 15 个 `string.Concat` 重载。固定参数形式有 2 至 4 个 `string`、1 至 3 个 `object`、2 至 4 个 `ReadOnlySpan<char>`。单输入形式有 `string[]`、`object[]`、`ReadOnlySpan<string>`、`ReadOnlySpan<object>`、`IEnumerable<string>` 和 `IEnumerable<T>` |

旧解释器可以调用 13 个 `Join` 重载中的 4 个，其余 9 个在同一份 DLL 的回放中调用失败。扩展用例同时观察空输入、空项、空分隔符、单个有效字符串的引用身份、参数越界和枚举器释放。对象输入调用模组的 `ToString()`。泛型序列中的 `ISpanFormattable` 值类型在单项时调用 `ToString()`，有多项时测试 `TryFormat()` 和结果缓冲区增长。[字符串用例](StringJoinCases.cs) · [解释器实现](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclStringJoin.cs)

空 `Span<T>` 和 `ReadOnlySpan<T>` 的 `ToArray()` 使用会话内同一份 `Array.Empty<T>()`。非空转换分配独立数组，并按 `T` 的拷贝规则保留值和引用。[跨度与集合用例](SpanCollectionCases.cs) · [解释器实现](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclSpans.cs)

## 语言运行时依赖

`LanguageReadOnlyDictionary` 验证 IronPython 使用的 DLR 选项包装，包括 `ReadOnlyDictionary<TKey,TValue>(IDictionary<TKey,TValue>)`、泛型索引器、`Count`、`ContainsKey(TKey)`、`TryGetValue(TKey, out TValue)`、泛型枚举、空或缺失键，以及通过字典接口写入时的 `NotSupportedException`。包装对象跟随底层字典更新，也可枚举构建一份独立的 `Dictionary<TKey,TValue>`。该项的结果与上游精确成员清单分开统计。[语言依赖用例](LanguageDependencyCases.cs) · [解释器实现](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclReadOnlyDictionaries.cs)

`TypeGuid*` 验证 DLR 扫描 COM 接口时使用的 `Type.GUID`。用例涵盖包内及框架的显式 `GuidAttribute`、类和接口的合成 GUID、嵌套和泛型类型，以及数组、指针、按引用类型和泛型参数的空 GUID。对于 `System.Int32` 和 `List<int>`，合成结果受定义程序集的版本影响。WindEngine 使用 SDK 固定的 .NET 10 框架元数据。针对 .NET 11 的回放分别按两端反射到的 CoreLib 主版本核对这两个值。[GUID 用例](TypeGuidCases.cs) · [CoreCLR 生成规则](https://github.com/dotnet/runtime/blob/v10.0.15/src/coreclr/vm/methodtable.cpp#L5723) · [CoreCLR 使用的元数据](https://github.com/dotnet/runtime/blob/v10.0.15/src/coreclr/vm/interoputil.cpp#L513)

`LanguageEnumerableConcat` 覆盖 `Enumerable.Concat<Type>` 的两段与链式枚举、迭代器类型、惰性执行、提前释放和空数组优化。用例验证空参数异常的参数名，以及空数组所在一侧不改变另一侧序列的引用身份。[语言依赖用例](LanguageDependencyCases.cs) · [解释器实现](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclLinq.cs)

## 复现

从仓库根目录在 Windows x64 和 PowerShell 7 下执行。第一条命令检查两份固定上游清单的 SHA-256 和各条目集合。第二条默认编译一次 `net10.0` DLL，以同一文件在桌面 CLR 及 WindEngine 模组包中执行，比较返回码、标准输出和异常观察。`-GuestTargetFramework net11.0` 针对桌面 .NET 11 复测。`-Case` 可选取用例，`-ModPackageVersion` 可改用已打包的 SDK，`-Guest` 可复用已编译来宾 DLL。默认结果写入 `artifacts/leanclr-validated/comparison.json` 和同目录的 `cases` 日志。JSON 同时保存编译 DLL 的成员引用签名、镜像哈希和桌面运行时版本。[清单校验](check-upstream.ps1) · [DLL 对照](verify.ps1)

```powershell
./tests/WindEngine.Mod.Smoke/LeanClrValidated/check-upstream.ps1
./tests/WindEngine.Mod.Smoke/LeanClrValidated/verify.ps1
```

## 旧版本缺少的字符串重载

使用 `0.1.0-dev.65` 在 Windows x64 单独调用各重载，下表列出因缺失绑定而失败的签名。参数中的 `string` 和 `object` 省略可空标注。

| 方法 | 参数形态 | 数量 |
| --- | --- | --- |
| `string.Join` | 分隔符为 `char` 或 `string`，后接 `string[]` 或 `object[]` | 4 |
| `string.Join` | 分隔符为 `char` 或 `string`，后接 `string[], int, int` | 2 |
| `string.Join` | `(string, ReadOnlySpan<string>)`、`(char, ReadOnlySpan<object>)`、`(string, ReadOnlySpan<object>)` | 3 |
| `string.Concat` | `Concat<T>(IEnumerable<T>)`、`Concat(IEnumerable<string>)` | 2 |
| `string.Concat` | 一个 `ReadOnlySpan<string>` 或 `ReadOnlySpan<object>` | 2 |
| `string.Concat` | 2、3 或 4 个 `ReadOnlySpan<char>` 参数 | 3 |

旧版能进入的重载也有行为差异，例如 `Concat(object)` 应调用模组类型重写的虚方法。扩展用例把成功调用和结果一致分开检查。其余方法的实测引用见生成报告 `comparison.json` 的 `memberReferences`。

## 用原版 DLL 复测

`verify-original.ps1` 读取指定提交下的 `src/tests/managed-net10`，按[原始文件哈希](../CoreClrContracts/sources.sha256)校验源码，并在输出目录独立构建。桌面 CLR 和 Wind 在独立进程中逐项运行同一份 DLL，以原版断言、退出码和标准输出及错误输出为准。指定 `-NativePlayer` 时还会使用已有的 [G# 测试宿主](../GSharp/README.md) 运行同一 DLL，需要在发布宿主时启用 `IncludeConformanceProbe`。报告 `original.json` 记录各项结果、输入哈希及排除理由。

```powershell
./tests/WindEngine.Mod.Smoke/LeanClrValidated/verify-original.ps1 `
    -SourceRoot ../leanclr/src/tests/managed-net10 `
    -OutputDirectory artifacts/mod-original
```

从[原有 98 个入口](../CoreClrOracle/entry-scope.md)中选择 Smoke 的 73 项、GcContracts 的 15 项与 ApiContracts 的 4 项。其余 6 项分别检查可变参数、工作线程或本机库的拒绝行为、特定进程名，以及两项 LeanCLR 对布局特性的反射行为。GC 用例及数组布局用例授予显式回收权限。只有 `TestHardwareFallbackAndUtf8Count` 的桌面进程设置 `DOTNET_EnableHWIntrinsic=0`，让该项的标量路径断言在支持 SSE2 的 CPU 上也有意义。
