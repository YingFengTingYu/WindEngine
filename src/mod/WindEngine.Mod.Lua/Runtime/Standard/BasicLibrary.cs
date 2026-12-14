using System.Globalization;
using System.Runtime.CompilerServices;
using Lua.Internal;
using Lua.Internal.CompilerServices;
using Lua.Runtime;

// ReSharper disable MethodHasAsyncOverloadWithCancellation

namespace Lua.Standard
{
    internal sealed class BasicLibrary
    {
        public static readonly BasicLibrary Instance = new();

        public BasicLibrary()
        {
            Functions =
            [
                new("assert", Assert),
            new("error", Error),
            new("ipairs", IPairs),
            new("next", Next),
            new("pairs", Pairs),
            new("select", Select),
            new("tonumber", ToNumber),
            new("tostring", ToString),
            new("type", Type),
        ];

            IPairsIterator = new(
                "iterator",
                (context, cancellationToken) =>
                {
                    var table = context.GetArgument<LuaTable>(0);
                    var i = context.GetArgument<double>(1);

                    i++;
                    if (table.TryGetValue(i, out var value))
                    {
                        return new(context.Return(i, value));
                    }
                    else
                    {
                        return new(context.Return(LuaValue.Nil, LuaValue.Nil));
                    }
                }
            );

            PairsIterator = new("iterator", Next);
        }

        public readonly LuaFunction[] Functions;
        readonly LuaFunction IPairsIterator;
        readonly LuaFunction PairsIterator;

        public ValueTask<int> Assert(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument(0);

            if (!arg0.ToBoolean())
            {
                var message = "assertion failed!";
                if (context.HasArgument(1))
                {
                    message = context.GetArgument<string>(1);
                }

                throw new LuaAssertionException(context.State, message);
            }

            return new(context.Return(context.Arguments));
        }

        public ValueTask<int> Error(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var value = context.ArgumentCount == 0 ? LuaValue.Nil : PortableLibraryCompat.ReadAt(context.Arguments, 0);
            var level = context.HasArgument(1) ? context.GetArgument<int>(1) : 1;

            throw new LuaRuntimeException(context.State, value, level);
        }

        [AsyncMethodBuilder(typeof(LightAsyncValueTaskMethodBuilder<>))]
        public async ValueTask<int> IPairs(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument(0);

            // If table has a metamethod __ipairs, calls it with table as argument and returns the first three results from the call.
            if (
                context.State.GlobalState.TryGetMetatable(arg0, out var metaTable)
                && metaTable.TryGetValue(Metamethods.IPairs, out var metamethod)
            )
            {
                var stack = context.State.Stack;
                var top = stack.Count;
                stack.Push(metamethod);
                stack.Push(arg0);

                await LuaVirtualMachine.Call(
                    context.State,
                    top,
                    context.ReturnFrameBase,
                    cancellationToken
                );
                stack.SetTop(context.ReturnFrameBase + 3);
                return 3;
            }

            if (arg0.Type != LuaValueType.Table)
            {
                LuaRuntimeException.BadArgument(context.State, 1, LuaValueType.Table, arg0.Type);
            }

            return context.Return(IPairsIterator, arg0, 0);
        }

        public ValueTask<int> Next(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument<LuaTable>(0);
            var arg1 = context.HasArgument(1) ? PortableLibraryCompat.ReadAt(context.Arguments, 1) : LuaValue.Nil;

            if (arg0.TryGetNext(arg1, out var kv))
            {
                return new(context.Return(kv.Key, kv.Value));
            }
            else
            {
                return new(context.Return(LuaValue.Nil));
            }
        }

        [AsyncMethodBuilder(typeof(LightAsyncValueTaskMethodBuilder<>))]
        public async ValueTask<int> Pairs(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument(0);

            // If table has a metamethod __pairs, calls it with table as argument and returns the first three results from the call.
            if (
                context.State.GlobalState.TryGetMetatable(arg0, out var metaTable)
                && metaTable.TryGetValue(Metamethods.Pairs, out var metamethod)
            )
            {
                var stack = context.State.Stack;
                var top = stack.Count;
                stack.Push(metamethod);
                stack.Push(arg0);

                await LuaVirtualMachine.Call(
                    context.State,
                    top,
                    context.ReturnFrameBase,
                    cancellationToken
                );
                stack.SetTop(context.ReturnFrameBase + 3);
                return 3;
            }

            if (arg0.Type != LuaValueType.Table)
            {
                LuaRuntimeException.BadArgument(context.State, 1, LuaValueType.Table, arg0.Type);
            }

            return context.Return(PairsIterator, arg0, LuaValue.Nil);
        }

        public ValueTask<int> Select(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument(0);

            if (arg0.TryRead<int>(out var index))
            {
                if (Math.Abs(index) > context.ArgumentCount)
                {
                    throw new LuaRuntimeException(
                        context.State,
                        "bad argument #1 to 'select' (index out of range)"
                    );
                }

                var span =
                    index >= 0
                        ? context.Arguments[index..]
                        : context.Arguments[(context.ArgumentCount + index)..];

                return new(context.Return(span));
            }
            else if (arg0.TryRead<string>(out var str) && str == "#")
            {
                return new(context.Return(context.ArgumentCount - 1));
            }
            else
            {
                LuaRuntimeException.BadArgument(context.State, 1, LuaValueType.Number, arg0.Type);
                return default;
            }
        }

        public ValueTask<int> ToNumber(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var e = context.GetArgument(0);
            int? toBase = context.HasArgument(1) ? (int)context.GetArgument<double>(1) : null;

            if (toBase != null && (toBase < 2 || toBase > 36))
            {
                throw new LuaRuntimeException(
                    context.State,
                    "bad argument #2 to 'tonumber' (base out of range)"
                );
            }

            double? value = null;
            if (e.Type is LuaValueType.Number)
            {
                value = e.UnsafeReadDouble();
            }
            else if (e.TryRead<string>(out var str))
            {
                if (toBase == null)
                {
                    if (e.TryRead<double>(out var result))
                    {
                        value = result;
                    }
                }
                else if (toBase == 10)
                {
                    if (
                        double.TryParse(
                            str,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var result
                        )
                    )
                    {
                        value = result;
                    }
                }
                else
                {
                    try
                    {
                        // if the base is not 10, str cannot contain a minus sign
                        var span = str.AsSpan().Trim();
                        if (span.Length == 0)
                        {
                            goto END;
                        }

                        var first = PortableLibraryCompat.ReadAt(span, 0);
                        var sign = first == '-' ? -1 : 1;
                        if (first is '+' or '-')
                        {
                            span = span[1..];
                        }

                        if (span.Length == 0)
                        {
                            goto END;
                        }

                        if (toBase == 16 && span.Length > 2 && PortableLibraryCompat.ReadAt(span, 0) is '0' && PortableLibraryCompat.ReadAt(span, 1) is 'x' or 'X')
                        {
                            value = sign * HexConverter.ToDouble(span);
                        }
                        else
                        {
                            value = sign * StringToDouble(span, toBase.Value);
                        }
                    }
                    catch (FormatException)
                    {
                        goto END;
                    }
                }
            }
            else
            {
                goto END;
            }

        END:
            if (value is double.NaN)
            {
                value = null;
            }

            return new(context.Return(value ?? LuaValue.Nil));
        }

        static double StringToDouble(ReadOnlySpan<char> text, int toBase)
        {
            var value = 0.0;
            for (var i = 0; i < text.Length; i++)
            {
                var v = PortableLibraryCompat.ReadAt(text, i) switch
                {
                    '0' => 0,
                    '1' => 1,
                    '2' => 2,
                    '3' => 3,
                    '4' => 4,
                    '5' => 5,
                    '6' => 6,
                    '7' => 7,
                    '8' => 8,
                    '9' => 9,
                    'a' or 'A' => 10,
                    'b' or 'B' => 11,
                    'c' or 'C' => 12,
                    'd' or 'D' => 13,
                    'e' or 'E' => 14,
                    'f' or 'F' => 15,
                    'g' or 'G' => 16,
                    'h' or 'H' => 17,
                    'i' or 'I' => 18,
                    'j' or 'J' => 19,
                    'k' or 'K' => 20,
                    'l' or 'L' => 21,
                    'm' or 'M' => 22,
                    'n' or 'N' => 23,
                    'o' or 'O' => 24,
                    'p' or 'P' => 25,
                    'q' or 'Q' => 26,
                    'r' or 'R' => 27,
                    's' or 'S' => 28,
                    't' or 'T' => 29,
                    'u' or 'U' => 30,
                    'v' or 'V' => 31,
                    'w' or 'W' => 32,
                    'x' or 'X' => 33,
                    'y' or 'Y' => 34,
                    'z' or 'Z' => 35,
                    _ => 0,
                };

                if (v >= toBase)
                {
                    throw new FormatException();
                }

                value += v * Math.Pow(toBase, text.Length - i - 1);
            }

            return value;
        }

        public ValueTask<int> ToString(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument(0);
            context.Return();
            return arg0.CallToStringAsync(context, cancellationToken);
        }

        public ValueTask<int> Type(
            LuaFunctionExecutionContext context,
            CancellationToken cancellationToken
        )
        {
            var arg0 = context.GetArgument(0);

            return new(
                context.Return(
                    arg0.Type switch
                    {
                        LuaValueType.Nil => "nil",
                        LuaValueType.Boolean => "boolean",
                        LuaValueType.String => "string",
                        LuaValueType.Number => "number",
                        LuaValueType.Function => "function",
                        LuaValueType.Thread => "thread",
                        LuaValueType.LightUserData => "userdata",
                        LuaValueType.UserData => "userdata",
                        LuaValueType.Table => "table",
                        _ => throw new NotImplementedException(),
                    }
                )
            );
        }
    }
}
