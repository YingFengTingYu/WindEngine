namespace Lua.Runtime
{
    internal sealed class CSharpClosure(
        string name,
        LuaValue[] upValues,
        Func<LuaFunctionExecutionContext, CancellationToken, ValueTask<int>> func
    ) : LuaFunction(name, func)
    {
        public readonly LuaValue[] UpValues = upValues;
    }
}
