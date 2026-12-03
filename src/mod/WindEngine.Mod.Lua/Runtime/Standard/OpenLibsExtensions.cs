using Lua.Runtime;

namespace Lua.Standard
{
    internal static class OpenLibsExtensions
    {
        public static void OpenBasicLibrary(this LuaState state)
        {
            var globalState = state.GlobalState;
            foreach (var func in BasicLibrary.Instance.Functions)
            {
                globalState.Environment[func.Name] = func;
            }
        }

        public static void OpenBitwiseLibrary(this LuaState state)
        {
            var globalState = state.GlobalState;

            LuaTable bit32 = new(0, BitwiseLibrary.Instance.Functions.Length);
            foreach (var func in BitwiseLibrary.Instance.Functions)
            {
                bit32[func.Name] = func.Func;
            }

            globalState.Environment["bit32"] = bit32;
        }

        public static void OpenMathLibrary(this LuaState state)
        {
            var globalState = state.GlobalState;
            globalState.Environment[MathematicsLibrary.RandomInstanceKey] = new(
                new MathematicsLibrary.RandomUserData(new())
            );

            LuaTable math = new(0, MathematicsLibrary.Instance.Functions.Length);
            foreach (var func in MathematicsLibrary.Instance.Functions)
            {
                math[func.Name] = func.Func;
            }

            math["pi"] = Math.PI;
            math["huge"] = double.PositiveInfinity;

            globalState.Environment["math"] = math;
        }

        public static void OpenStringLibrary(this LuaState state)
        {
            var globalState = state.GlobalState;
            LuaTable @string = new(0, StringLibrary.Instance.Functions.Length);
            foreach (var func in StringLibrary.Instance.Functions)
            {
                @string[func.Name] = func.Func;
            }

            globalState.Environment["string"] = @string;

            // set __index
            LuaValue key = new("");
            if (!globalState.TryGetMetatable(key, out var metatable))
            {
                metatable = new();
                globalState.SetMetatable(key, metatable);
            }

            metatable[Metamethods.Index] = new LuaFunction(
                "index",
                (context, cancellationToken) =>
                {
                    context.GetArgument<string>(0);
                    var key = context.GetArgument(1);
                    return new(context.Return(@string[key]));
                }
            );
        }

        public static void OpenTableLibrary(this LuaState state)
        {
            var globalState = state.GlobalState;
            LuaTable table = new(0, TableLibrary.Instance.Functions.Length);
            foreach (var func in TableLibrary.Instance.Functions)
            {
                table[func.Name] = func.Func;
            }

            globalState.Environment["table"] = table;
        }
    }
}
