# IronPython 与 DLR 绑定对照

此探针使用 IronPython 3.4.2 与 DLR 1.3.5 的原版 DLL。计分和分词入口仍由 [IronPython 探针](../IronPython/README.md)运行。

| 用例 | 观察内容 |
| --- | --- |
| `CallSiteDelegates` | `CallSite.Create` 两种形态、`Binder`、`Target`、`Update`、来宾预编译委托、重新绑定、站点及 binder 缓存 |
| `DynamicBinderMetadata` | `ConvertBinder`、`GetMemberBinder`、`SetMemberBinder` 的类型、名称和标志 |
| `ScopeStorageAccess` | DLR 默认存储、区分大小写的变量、缺失值 |
| `ExceptionData` | 模组异常和框架异常的数据字典隔离、同一异常跨抛出保留数据 |
| `HostedScopeVariables` | 原版 `ScriptScope` 的读写、`GetVariable<T>` 转换及转换失败 |
| `NestedScopeVariables` | 以另一个原版 Scope 作为存储，触发通用元对象规则并核对更新和缺失值 |
| `ObjectArrayDelegate` | 调用原版 Expressions 的内部适配入口，观察值类型复制、`ref`/`out` 正常和异常写回及严格返回值转换 |
| `RuleDependencies` | 对象身份哈希及接受比较器的 `Array.BinarySearch<T>` 重载 |
| `DlrArithmetic` | 原版 `DefaultBinder` 生成的整数加、乘、取余规则，及同一调用点从 `int` 切换到 `long` 后复用原规则 |

默认运行 `CallSiteDelegates`、`DynamicBinderMetadata`、`ScopeStorageAccess`、`ExceptionData` 和 `RuleDependencies`。`-CheckDesktopWithoutDynamicCode` 另以 `RuntimeFeature.IsDynamicCodeSupported=False` 在桌面 CLR 中回放同一来宾 DLL。`-Libraries` 将运行时程序集交给 Wind 的游戏库加载器，`-GuestTargetFramework net8.0` 可编译需要匹配 .NET 8 框架程序集引用的来宾。统计和各进程输出保存在 `artifacts/ipy6-callsite/binding`，也可通过 `-OutputDirectory` 指定其他目录。

```powershell
./tests/WindEngine.Mod.Smoke/IronPythonBinding/verify.ps1 -CheckDesktopWithoutDynamicCode
```

附带原版 Windows x64 .NET 8.0.34 `System.Linq.Expressions.dll` 时，可执行原版 DLR 的两个宿主作用域用例。原库按自己的规则绑定和解释表达式树。需要把委托参数提供给 `object[]` 处理器时，Wind 会按该库的 SHA-256 和私有工厂签名识别入口，在解释器中完成装箱、调用和写回。该适配也核对了 Windows x64 .NET 10.0.15 的原版库，可用 `-ThunkOnly` 单独回放。[适配实现](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclDelegateThunks.cs)

```powershell
./tests/WindEngine.Mod.Smoke/IronPythonBinding/verify.ps1 `
    -GuestTargetFramework net8.0 -Libraries $expressions8 `
    -Cases HostedScopeVariables,NestedScopeVariables,ObjectArrayDelegate,DlrArithmetic -CheckDesktopWithoutDynamicCode
./tests/WindEngine.Mod.Smoke/IronPythonBinding/verify.ps1 `
    -ThunkOnly -Libraries $expressions10 -CheckDesktopWithoutDynamicCode
```
