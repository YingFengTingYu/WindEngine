using WindEngine.Mod;

namespace VmSemantics
{
    public static class DifferentialCases
    {
        private static int history;

        [ModCallback("score.award.v1")]
        public static int Evaluate(int input) => (DifferentialCase)input switch
        {
            DifferentialCase.Nullable => NullableCases.Validate(),
            DifferentialCase.Linq => LinqCases.Validate(),
            DifferentialCase.Reflection => ReflectionCases.Validate(),
            DifferentialCase.Arrays => ArrayCases.Validate(),
            DifferentialCase.EnumIdentity => EnumIdentityCases.Validate(),
            DifferentialCase.EnumApi => EnumApiCases.Validate(),
            DifferentialCase.Sets => SetCases.Validate(),
            DifferentialCase.Ordering => OrderingCases.Validate(),
            DifferentialCase.Keys => KeyCases.Validate(),
            DifferentialCase.Scalars => ScalarBindingCases.Validate(),
            DifferentialCase.Variance => VarianceCases.Validate(),
            DifferentialCase.DefaultInterfaces => DefaultInterfaceCases.Validate(),
            DifferentialCase.GenericReflection => GenericReflectionCases.Validate(),
            DifferentialCase.Indirect => IndirectCases.Validate(),
            DifferentialCase.Tuples => MetadataAndMemoryCases.Tuples(),
            DifferentialCase.MetadataAndMemory => MetadataAndMemoryCases.Validate(),
            DifferentialCase.Expressions => ExpressionCases.Validate(),
            DifferentialCase.Spans => SpanCases.Validate(),
            DifferentialCase.InteropMemory => InteropMemoryCases.Validate(),
            DifferentialCase.Domain => GuestDomainCases.Validate(),
            DifferentialCase.BoundReflection => BoundReflectionCases.Validate(),
            DifferentialCase.BoundPrivate => BoundReflectionCases.PrivateMemberCount(),
            DifferentialCase.ConsoleStreams => ConsoleCases.Validate(),
            DifferentialCase.ConsoleRedirect => ConsoleCases.RedirectSession(),
            DifferentialCase.ModernRuntime => ModernRuntimeCases.Check(),
            DifferentialCase.Success => Multiply(1),
            DifferentialCase.Overflow => Multiply(2),
            DifferentialCase.ReadHistory => history,
            _ => Semantics.Run(input)
        };

        private static int Multiply(int factor)
        {
            try
            {
                return checked(int.MaxValue * factor);
            }
            catch (OverflowException)
            {
                history = history * 10 + 3;
                throw;
            }
            finally
            {
                history = history * 10 + 4;
            }
        }
    }
}
