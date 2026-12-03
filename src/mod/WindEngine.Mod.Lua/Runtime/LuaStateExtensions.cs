using System.Runtime.CompilerServices;
using Lua.Internal;
using Lua.Internal.CompilerServices;
using Lua.Runtime;

// ReSharper disable MethodHasAsyncOverloadWithCancellation

namespace Lua
{
    internal static class LuaStateExtensions
    {
        public static ValueTask<LuaValue[]> DoStringAsync(
            this LuaState state,
            string source,
            string? chunkName = null,
            CancellationToken cancellationToken = default
        )
        {
            var closure = state.Load(source, chunkName ?? source);
            return ExecuteAsync(state, closure, cancellationToken);
        }

        [AsyncMethodBuilder(typeof(LightAsyncValueTaskMethodBuilder<>))]
        static async ValueTask<LuaValue[]> ExecuteAsync(
            this LuaState state,
            LuaClosure closure,
            CancellationToken cancellationToken = default
        )
        {
            var count = await state.RunAsync(closure, 0, cancellationToken);
            using var results = state.ReadStack(count);
            return results.AsSpan().ToArray();
        }

        public static LuaStackReader ReadStack(this LuaState state, int argumentCount)
        {
            var stack = state.Stack;
            return new(stack, stack.Count - argumentCount);
        }

        public static ValueTask<bool> LessThanAsync(
            this LuaState state,
            LuaValue x,
            LuaValue y,
            CancellationToken cancellationToken = default
        )
        {
            if (x.TryReadNumber(out var numX) && y.TryReadNumber(out var numY))
            {
                return new(numX < numY);
            }

            if (x.TryReadString(out var strX) && y.TryReadString(out var strY))
            {
                var c = StringComparer.Ordinal.Compare(strX, strY);
                return new(c < 0);
            }

            return LuaVirtualMachine.ExecuteCompareOperationMetaMethod(
                state,
                x,
                y,
                OpCode.Lt,
                cancellationToken
            );
        }

        public static ValueTask<LuaValue[]> CallAsync(
            this LuaState state,
            LuaValue function,
            ReadOnlySpan<LuaValue> arguments,
            CancellationToken cancellationToken = default
        )
        {
            var funcIndex = state.Stack.Count;
            state.Stack.Push(function);
            state.Stack.PushRange(arguments);
            return Impl(state, funcIndex, cancellationToken);

            [AsyncMethodBuilder(typeof(LightAsyncValueTaskMethodBuilder<>))]
            static async ValueTask<LuaValue[]> Impl(
                LuaState state,
                int funcIndex,
                CancellationToken cancellationToken
            )
            {
                await LuaVirtualMachine.Call(state, funcIndex, funcIndex, cancellationToken);
                var count = state.Stack.Count - funcIndex;
                using var results = state.ReadStack(count);
                return results.AsSpan().ToArray();
            }
        }
    }
}
