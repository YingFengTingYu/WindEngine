namespace WindEngine.Mod
{

    /// <summary>Values allowed to cross a mod API boundary. Wide integers stay exact inside .NET mods.</summary>
    public static class ModValues
    {
        private const long MaxSafeInteger = (1L << 53) - 1;

        internal static object? RequireScalar(object? value) => value is null or bool or string or
            sbyte or byte or short or ushort or int or uint or long or ulong or float or double ? value :
            throw new InvalidCastException($"Unsupported mod value '{value.GetType().Name}'. Return a scalar or a game-issued handle.");

        public static object? ToScriptScalar(object? value) => RequireScalar(value) switch
        {
            sbyte n => (double)n,
            byte n => (double)n,
            short n => (double)n,
            ushort n => (double)n,
            int n => (double)n,
            uint n => (double)n,
            float n => (double)n,
            long n when n is >= -MaxSafeInteger and <= MaxSafeInteger => (double)n,
            ulong n when n <= MaxSafeInteger => (double)n,
            long or ulong => throw new OverflowException("The integer exceeds the exact Lua/JavaScript number range."),
            var scalar => scalar
        };

        internal static T Read<T>(object? value, string key, string action = "return a value")
        {
            if (value is T result)
            {
                return result;
            }

            if (value is null && typeof(T) == typeof(string))
            {
                return default!;
            }

            if (value is double n)
            {
                if (typeof(T) == typeof(float) && (!double.IsFinite(n) || Math.Abs(n) <= float.MaxValue))
                {
                    return (T)(object)(float)n;
                }

                if (Math.Truncate(n) == n)
                {
                    if (typeof(T) == typeof(int) && n is >= int.MinValue and <= int.MaxValue)
                    {
                        return (T)(object)(int)n;
                    }

                    if (typeof(T) == typeof(uint) && n is >= uint.MinValue and <= uint.MaxValue)
                    {
                        return (T)(object)(uint)n;
                    }

                    if (typeof(T) == typeof(long) && n is >= -MaxSafeInteger and <= MaxSafeInteger)
                    {
                        return (T)(object)(long)n;
                    }

                    if (typeof(T) == typeof(ulong) && n is >= 0 and <= MaxSafeInteger)
                    {
                        return (T)(object)(ulong)n;
                    }

                    if (typeof(T) == typeof(short) && n is >= short.MinValue and <= short.MaxValue)
                    {
                        return (T)(object)(short)n;
                    }

                    if (typeof(T) == typeof(ushort) && n is >= ushort.MinValue and <= ushort.MaxValue)
                    {
                        return (T)(object)(ushort)n;
                    }

                    if (typeof(T) == typeof(sbyte) && n is >= sbyte.MinValue and <= sbyte.MaxValue)
                    {
                        return (T)(object)(sbyte)n;
                    }

                    if (typeof(T) == typeof(byte) && n is >= byte.MinValue and <= byte.MaxValue)
                    {
                        return (T)(object)(byte)n;
                    }
                }
            }
            throw new InvalidCastException($"Mod hook '{key}' must {action} representable as {typeof(T).Name}.");
        }

        // Restore the declared CLR type at every step. An outer .NET callback can unbox
        // Proceed() even when the inner interpreter uses double for all its numbers.
        internal static object? ReadHookResult(object? value, string typeName, string key) => typeName switch
        {
            "System.Void" => null,
            "System.Boolean" => Read<bool>(value, key),
            "System.String" => Read<string>(value, key),
            "System.SByte" => Read<sbyte>(value, key),
            "System.Byte" => Read<byte>(value, key),
            "System.Int16" => Read<short>(value, key),
            "System.UInt16" => Read<ushort>(value, key),
            "System.Int32" => Read<int>(value, key),
            "System.UInt32" => Read<uint>(value, key),
            "System.Int64" => Read<long>(value, key),
            "System.UInt64" => Read<ulong>(value, key),
            "System.Single" => Read<float>(value, key),
            "System.Double" => Read<double>(value, key),
            _ => throw new NotSupportedException($"Unsupported hook return type '{typeName}' on '{key}'.")
        };
    }
}
