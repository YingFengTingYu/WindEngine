using System.Globalization;
using System.Text;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial record DotNetModProfile
    {
        internal TextWriter StandardOutput { get; init; } = TextWriter.Null;
        internal TextWriter StandardError { get; init; } = TextWriter.Null;
        internal (int Width, int Height)? ConsoleWindow { get; init; }
    }

    public sealed partial class DotNetModBackend
    {
        /// <summary>Routes mod output to game-owned writers. Each session can independently redirect its streams.</summary>
        public DotNetModBackend WithConsole(TextWriter output, TextWriter error)
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(error);
            return new(this, profile with { StandardOutput = TextWriter.Synchronized(output), StandardError = TextWriter.Synchronized(error) });
        }

        /// <summary>Exposes the given virtual console dimensions to mods on this backend.</summary>
        public DotNetModBackend WithConsoleWindow(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            return new(this, profile with { ConsoleWindow = (width, height) });
        }
    }

    internal sealed partial class ManagedVm
    {
        internal ManagedBcl.SessionConsole ConsoleStreams { get; } = new(profile);
    }

    internal static partial class ManagedBcl
    {
        internal static bool IsConsoleApi(DotNetModProfile profile, MethodReference method)
        {
            if (method.DeclaringType.FullName != "System.Console" || method.DeclaringType is TypeSpecification || method.HasThis ||
                method.CallingConvention != MethodCallingConvention.Default || method.ExplicitThis || method.HasGenericParameters ||
                method is MethodSpecification || !ScalarPlatformType(method.ReturnType) ||
                !method.Parameters.All(p => ScalarPlatformType(p.ParameterType)))
            {
                return false;
            }

            var scope = PackageAssemblies.Scope(method.DeclaringType);
            if (!ScalarPlatformType(method.DeclaringType) && !(scope.Name == "System.Console" && PackageAssemblies.IsFramework(scope)))
            {
                return false;
            }

            if (method.FullName is "System.Int32 System.Console::get_WindowWidth()" or "System.Int32 System.Console::get_WindowHeight()"
                or "System.Boolean System.Console::get_KeyAvailable()" or "System.Boolean System.Console::get_TreatControlCAsInput()"
                or "System.Void System.Console::set_TreatControlCAsInput(System.Boolean)")
            {
                return profile.ConsoleWindow.HasValue;
            }

            return method.FullName is "System.IO.TextWriter System.Console::get_Out()" or "System.IO.TextWriter System.Console::get_Error()"
                            or "System.IO.TextReader System.Console::get_In()" or "System.Void System.Console::SetOut(System.IO.TextWriter)"
                            or "System.Void System.Console::SetError(System.IO.TextWriter)" or "System.Void System.Console::SetIn(System.IO.TextReader)"
                            or "System.Int32 System.Console::Read()" or "System.String System.Console::ReadLine()" || IsTextWrite(method);
        }

        // The guest can change NewLine and close its view without modifying the game-owned writer.
        private sealed class BorrowedWriter(TextWriter destination) : TextWriter
        {
            public override Encoding Encoding => destination.Encoding;
            public override void Write(string? value) => destination.Write(value);
            public override void WriteLine(string? value) => destination.Write(string.Concat(value, NewLine));
            public override void Flush() => destination.Flush();
        }

        internal sealed class SessionConsole(DotNetModProfile profile)
        {
            private TextBuffer? output;
            private TextBuffer? error;
            private ReaderBuffer? input;
            private TextBuffer? nullWriter;
            private ReaderBuffer? nullReader;

            public object NullWriter(TypeReference type) => nullWriter ??= Borrow(type, TextWriter.Null);
            public object NullReader(TypeReference type) => nullReader ??= new(type, TextReader.Null);

            private TextBuffer Borrow(TypeReference type, TextWriter destination) =>
                new(type, new BorrowedWriter(destination) { NewLine = destination.NewLine }, profile.InvariantGlobalization ? CultureInfo.InvariantCulture : destination.FormatProvider as CultureInfo);

            private static TypeReference StreamType(MethodReference method, string name) =>
                new("System.IO", name, method.Module, method.Module.TypeSystem.CoreLibrary);

            public bool Invoke(ManagedVm vm, MethodReference method, object?[] args, out object? result)
            {
                result = null;
                switch (method.Name)
                {
                    case "get_WindowWidth": result = profile.ConsoleWindow!.Value.Width; return true;
                    case "get_WindowHeight": result = profile.ConsoleWindow!.Value.Height; return true;
                    case "get_KeyAvailable": result = false; return true; // TextReader redirection does not enqueue key events.
                    case "get_TreatControlCAsInput" or "set_TreatControlCAsInput":
                        throw new IOException("The virtual console has no interactive input handle.");
                    case "get_Out": result = output ??= Borrow(method.ReturnType, profile.StandardOutput); return true;
                    case "get_Error": result = error ??= Borrow(method.ReturnType, profile.StandardError); return true;
                    case "get_In": result = input ??= new(method.ReturnType, TextReader.Null); return true;
                    case "SetOut":
                    case "SetError":
                        if (args[0] is null)
                        {
                            throw new ArgumentNullException(method.Name == "SetOut" ? "newOut" : "newError");
                        }

                        if (args[0] is not TextBuffer writer)
                        {
                            return false;
                        }
                        // Console exposes a TextWriter view over the buffer, even for a StringWriter.
                        var view = writer.Type.FullName == "System.IO.TextWriter" ? writer : writer with { Type = method.Parameters[0].ParameterType };
                        if (method.Name == "SetOut")
                        {
                            output = view;
                        }
                        else
                        {
                            error = view;
                        }

                        return true;
                    case "SetIn":
                        if (args[0] is null)
                        {
                            throw new ArgumentNullException("newIn");
                        }

                        if (args[0] is not ReaderBuffer reader)
                        {
                            return false;
                        }

                        input = reader.Type.FullName == "System.IO.TextReader" ? reader : reader with { Type = method.Parameters[0].ParameterType };
                        return true;
                    case "Read":
                    case "ReadLine":
                        var source = (input ??= new(StreamType(method, "TextReader"), TextReader.Null)).Reader;
                        result = method.Name == "Read" ? source.Read() : source.ReadLine();
                        return true;
                    default:
                        output ??= Borrow(StreamType(method, "TextWriter"), profile.StandardOutput);
                        return WriteText(vm, method, output, args);
                }
            }
        }
    }
}
