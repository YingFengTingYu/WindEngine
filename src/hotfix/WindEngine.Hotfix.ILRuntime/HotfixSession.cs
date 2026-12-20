#nullable enable
using System;
using System.IO;
using System.Reflection;
using ILRuntime.Hybrid;
using Interpreter = ILRuntime.Runtime.Enviorment.AppDomain;

namespace WindEngine.Hotfix.ILRuntime;

/// <summary>Owns the interpreter for patches that remain active until gameplay ends.</summary>
public sealed class HotfixSession : IDisposable
{
    private Interpreter? interpreter;
    private bool disposed;

    /// <summary>Applies a verified patch before the target gameplay starts. Returns false for an incompatible baseline.</summary>
    public bool TryApply(Assembly assembly, Stream verifiedPatch)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(verifiedPatch);

        var patch = AssemblyPatch.LoadFromStream(verifiedPatch);
        if (!patch.CanApplyPatch(assembly))
            return false;

        this.interpreter ??= new Interpreter();
        patch.PatchAssembly(assembly, this.interpreter);
        return true;
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.interpreter?.Dispose();
        this.interpreter = null;
    }
}
