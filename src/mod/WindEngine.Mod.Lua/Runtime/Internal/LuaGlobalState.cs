using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lua.Internal;
using Lua.Runtime;

namespace Lua
{
    sealed class LuaGlobalState
    {
        // states
        readonly LuaState mainState;
        FastStackCore<LuaState> stateStack;
        readonly LuaTable environment;
        readonly UpValue envUpValue;

        FastStackCore<LuaDebug.LuaDebugBuffer> debugBufferPool;

        // Coroutines share this policy so Lua code cannot reset the limit by creating a new thread.
        internal int MaxCallDepth = 100_000;

        internal UpValue EnvUpValue => envUpValue;
        internal ref FastStackCore<LuaState> ThreadStack => ref stateStack;
        internal ref FastStackCore<LuaDebug.LuaDebugBuffer> DebugBufferPool => ref debugBufferPool;

        public LuaTable Environment => environment;
        public LuaState MainThread => mainState;

        // metatables
        LuaTable? nilMetatable;
        LuaTable? numberMetatable;
        LuaTable? stringMetatable;
        LuaTable? booleanMetatable;
        LuaTable? functionMetatable;
        LuaTable? stateMetatable;

        public static LuaGlobalState Create() => new();

        LuaGlobalState()
        {
            mainState = new(this);
            environment = new();
            envUpValue = UpValue.Closed(environment);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryGetMetatable(LuaValue value, [NotNullWhen(true)] out LuaTable? result)
        {
            result = value.Type switch
            {
                LuaValueType.Nil => nilMetatable,
                LuaValueType.Boolean => booleanMetatable,
                LuaValueType.String => stringMetatable,
                LuaValueType.Number => numberMetatable,
                LuaValueType.Function => functionMetatable,
                LuaValueType.Thread => stateMetatable,
                LuaValueType.UserData => value.ReadReference<ILuaUserData>().Metatable,
                LuaValueType.Table => value.ReadReference<LuaTable>().Metatable,
                _ => null,
            };

            return result != null;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetMetatable(LuaValue value, LuaTable metatable)
        {
            switch (value.Type)
            {
                case LuaValueType.Nil:
                    nilMetatable = metatable;
                    break;
                case LuaValueType.Boolean:
                    booleanMetatable = metatable;
                    break;
                case LuaValueType.String:
                    stringMetatable = metatable;
                    break;
                case LuaValueType.Number:
                    numberMetatable = metatable;
                    break;
                case LuaValueType.Function:
                    functionMetatable = metatable;
                    break;
                case LuaValueType.Thread:
                    stateMetatable = metatable;
                    break;
                case LuaValueType.UserData:
                    value.ReadReference<ILuaUserData>().Metatable = metatable;
                    break;
                case LuaValueType.Table:
                    value.ReadReference<LuaTable>().Metatable = metatable;
                    break;
            }
        }
    }
}
