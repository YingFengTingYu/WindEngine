#nullable enable
using System.Reflection;

namespace VmSemantics
{
    public static class BoundReflectionCases
    {
        public static int Validate()
        {
            const BindingFlags statics = BindingFlags.Static | BindingFlags.Public;
            var abs = typeof(Math).GetMethod(nameof(Math.Abs), statics, null, [typeof(int)], null)!;
            var parse = typeof(Guid).GetMethod(nameof(Guid.TryParse), statics, null,
                [typeof(string), typeof(Guid).MakeByRefType()], null)!;
            var parameters = parse.GetParameters();
            if (!abs.IsStatic || !parse.IsPublic || parse.ReturnType != typeof(bool) || parameters.Length != 2 || !parameters[1].IsOut
                || parameters[1].ParameterType != typeof(Guid).MakeByRefType()
                || typeof(Guid).GetMethod(nameof(Guid.TryParse), BindingFlags.NonPublic | BindingFlags.Static, null,
                    [typeof(string), typeof(Guid).MakeByRefType()], null) != null)
            {
                throw new Exception("Scalar reflection signature or visibility.");
            }

            const string text = "1945e834-81e2-4755-8c10-70d34b6fb2f4";
            object?[] values = [text, null];
            if (!(bool)parse.Invoke(null, values)! || (Guid)values[1]! != new Guid(text))
            {
                throw new Exception("Generated out parameter did not copy back.");
            }

            var ctor = typeof(Guid).GetConstructor([typeof(string)])!;
            if ((Guid)ctor.Invoke([text])! != (Guid)values[1]!)
            {
                throw new Exception("Generated constructor.");
            }

            var ticks = typeof(TimeSpan).GetProperty(nameof(TimeSpan.Ticks), BindingFlags.Instance | BindingFlags.Public)!;
            if (ticks.GetMethod == null || ticks.CanWrite || ticks.PropertyType != typeof(long))
            {
                throw new Exception("Generated getter.");
            }

            var split = typeof(string).GetMethod(nameof(string.Split), [typeof(char), typeof(StringSplitOptions)])!;
            var options = split.GetParameters()[1];
            if (!options.IsOptional || !options.HasDefaultValue)
            {
                throw new Exception("Generated optional parameter flags.");
            }

            if ((StringSplitOptions)options.DefaultValue! != StringSplitOptions.None)
            {
                throw new Exception("Generated enum default.");
            }

            if (((string[])split.Invoke("a|b", ['|', Type.Missing])!)[1] != "b")
            {
                throw new Exception("Reflected optional argument binding.");
            }

            if (Type.GetType("System.Math") != typeof(Math))
            {
                throw new Exception("Mapped owner name lookup.");
            }

            return (int)abs.Invoke(null, [-19])! + (int)(long)ticks.GetValue(new TimeSpan(6))!;
        }

        // Private framework declarations are visible as metadata through their declared type.
        public static int PrivateMemberCount() => typeof(Guid).GetMethods(BindingFlags.NonPublic | BindingFlags.Static
            | BindingFlags.Instance | BindingFlags.DeclaredOnly).Length;
    }
}
