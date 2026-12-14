#if NETSTANDARD2_1
using System;

namespace System.Runtime.CompilerServices
{
    // netstandard2.1's declaration predates method-level builder overrides.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Struct |
                    AttributeTargets.Enum | AttributeTargets.Interface | AttributeTargets.Delegate,
                    Inherited = false)]
    internal sealed class AsyncMethodBuilderAttribute(Type builderType) : Attribute
    {
        public Type BuilderType { get; } = builderType;
    }
}
#endif
