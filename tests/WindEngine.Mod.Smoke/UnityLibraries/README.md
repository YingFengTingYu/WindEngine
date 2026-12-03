# Unity 类库差分测试

在 Windows 安装含 Windows IL2CPP 支持的 Unity Editor 后，从仓库根目录运行：

```powershell
pwsh -NoProfile -File tests/WindEngine.Mod.Smoke/UnityLibraries/verify.ps1
```

多版本并存时用 `-EditorData` 指定目标安装的 `Editor/Data`。已验证的安装为 Unity 7000.0.0a22_dbac4d68c4de，自带 Mono 6.13.0。脚本在本机读取 Unity 程序集。

| 执行环境 | 实际执行的代码 |
| --- | --- |
| Unity 自带 Mono | 使用 Unity Mono 编译器生成业务 DLL，执行播放器的 `UnityEngine.CoreModule.dll` 和 Unity Mono 的 `System.dll`，输出六组输入的参考结果。 |
| Wind VM 与 Unity Mono 类库 | 使用相同的业务 DLL、CoreModule 和 Mono 进程实际加载的 `System.dll`，核对程序集身份与计算结果。 |
| Wind VM 与 Unity Windows IL2CPP 类库 | 用 Unity 提供的编译器和 `il2cpp/unityaot/x64/lib` 引用重新编译业务 DLL。执行相同 CoreModule 及此 profile 中的 `System.Collections.Specialized.dll`，并验证其对零、负数位段容量的异常。 |

三个业务函数分别计算弹道反射、旋转后的包围盒与相交结果，以及技能等级、冷却和剩余次数的位段编码。后者实际执行对应 Unity 类库中的 `BitVector32`。两套 Wind VM 测试各对照 18 个结果。额外验证无游戏原生绑定时，调用 `Bounds.ClosestPoint` 会报告未注册的 Unity 原生入口。

在 `artifacts/unity-libraries` 中，`assemblies.json` 记录各 profile 的程序集身份、磁盘来源和 SHA-256，`unity-mono.log` 记录 Mono 实际加载的路径、MVID 和数值，`vm.log` 记录各组比对结果。这里验证的是 Unity 发行包内的托管 IL；Unity 原生引擎服务和 IL2CPP 生成的 C++ 玩家需要独立的运行环境验证。
