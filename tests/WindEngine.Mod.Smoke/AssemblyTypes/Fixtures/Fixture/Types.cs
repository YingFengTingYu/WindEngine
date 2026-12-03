using System.Runtime.InteropServices;
using ExternalRules;

namespace StreamedRules;

public class First;

#if PRIVATE_FAILURES
internal
#else
public
#endif
class RuleFromBase : BaseRule
{
    public class NestedRule;
}

public class Second;
internal class InterfaceRule : IRule;
public class ReferenceFieldRule { public BaseRule? Item; }
internal class ValueFieldRule { public RuleValue Item; }
internal class StaticValueFieldRule { public static RuleValue Item; }
public class MethodSignatureRule { public BaseRule? GetItem() => null; }
internal class ConstrainedRule<T> where T : BaseRule;

[StructLayout(LayoutKind.Explicit)]
#if PRIVATE_FAILURES
internal
#else
public
#endif
struct InvalidLayoutRule
{
    [FieldOffset(0)] public string Text;
    [FieldOffset(0)] public int Number;
}

internal class ContainsInvalidLayout { public InvalidLayoutRule Item; }
public class Last;
