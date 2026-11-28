using System.Diagnostics;

namespace WindEngine
{
    // No process-global application logger; platform hosts can install normal Trace listeners.
    internal static class Debug
    {
        public static void Log(object message) => Trace.WriteLine(message);
        public static void Log(DebugType type, object message) => Trace.WriteLine($"[{type}] {message}");
        [Conditional("DEBUG")]
        public static void OutputDebug<T>(T value) => Trace.WriteLine(value);
        [Conditional("DEBUG")]
        public static void OutputDebug(string format, params object[] args) => Trace.WriteLine(string.Format(format, args));
        [Conditional("DEBUG")]
        public static void ASSERT(bool condition) => System.Diagnostics.Debug.Assert(condition);
    }

    internal enum DebugType
    {
        Debug,
        Info,
        Warn,
        Error,
        Fatal
    }
}
