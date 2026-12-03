namespace VmSemantics
{
    public enum DifferentialCase
    {
        Nullable = -1,
        Linq = -2,
        Reflection = -3,
        Arrays = -4,
        Success = -5,
        Overflow = -6,
        ReadHistory = -7,
        EnumIdentity = -8,
        EnumApi = -9,
        Sets = -10,
        Ordering = -11,
        Keys = -12,
        Scalars = -13,
        Variance = -14,
        DefaultInterfaces = -15,
        GenericReflection = -16,
        Indirect = -17,
        Tuples = -18,
        MetadataAndMemory = -19,
        Expressions = -20,
        Spans = -21,
        InteropMemory = -22,
        Domain = -23,
        BoundReflection = -24,
        BoundPrivate = -25,
        ConsoleStreams = -26,
        ConsoleRedirect = -27,
        ModernRuntime = -28
    }

    public static class DifferentialPlan
    {
        public static DifferentialCase[] Stateless => [
            DifferentialCase.Nullable, DifferentialCase.Linq, DifferentialCase.Reflection, DifferentialCase.Arrays,
            DifferentialCase.EnumIdentity, DifferentialCase.EnumApi, DifferentialCase.Sets,
            DifferentialCase.Ordering, DifferentialCase.Keys, DifferentialCase.Scalars,
            DifferentialCase.Variance, DifferentialCase.DefaultInterfaces, DifferentialCase.GenericReflection,
            DifferentialCase.Indirect, DifferentialCase.Tuples, DifferentialCase.MetadataAndMemory, DifferentialCase.Expressions,
            DifferentialCase.Spans, DifferentialCase.InteropMemory, DifferentialCase.Domain, DifferentialCase.BoundReflection,
            DifferentialCase.ConsoleStreams, DifferentialCase.ModernRuntime
        ];
    }
}
