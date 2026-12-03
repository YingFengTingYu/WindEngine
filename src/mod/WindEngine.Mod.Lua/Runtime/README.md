# 内嵌 Lua 运行时

此目录由 `WindEngine.Mod.Lua.csproj` 直接编译，修改这里的 C# 源码即可维护运行时。导入基线为 LuaCSharp 0.5.8 的 `src/Lua`，提交为 `c735770a21407226cfd1204bbe11a25de27cddf9`。[上游源码](https://github.com/nuskey8/Lua-CSharp/tree/c735770a21407226cfd1204bbe11a25de27cddf9/src/Lua) · [随包许可证](../../../../licenses/components/LuaCSharp)

模组入口接收 Lua 文本。脚本编译器将它转换为 VM 指令，解释器执行指令，游戏通过 `LuaModBackend` 注册 Hook 和宿主函数。嵌入范围包括此执行路径，以及模组可调用的基础函数、`math`、`string`、`table` 和 `bit32`。运行时类型均为程序集内部实现。

同步上游时保留 `LuaValue.TryRead<T>` 中经类型检查的值转换。浏览器的 NativeAOT-LLVM 会共享引用类型的泛型实现，原先将浮点值重解释为泛型引用的写法会产生无效的 LLVM 指令。修改后可运行桌面包验收与浏览器验收。[模组验证命令](../../../../docs/wiki/玩家模组.md#运行示例)
