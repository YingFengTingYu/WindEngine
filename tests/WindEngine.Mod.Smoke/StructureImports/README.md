# Registered by-value structure imports

A game can register fixed-layout structures with `DotNetModImport.PInvokeWithLayout` and `DotNetModImport.InternalCallWithLayout`. For P/Invoke, supply the library and entry point from the guest's `DllImport`. For a static method declared with `[MethodImpl(MethodImplOptions.InternalCall)]`, supply its full assembly identity, declaring metadata type name and method name. Both registrations also specify the game API name, return type and parameter types. Scalars use the usual `typeof(...)` spelling. The scalar-only registration methods are `DotNetModImport.PInvoke` and `InternalCall`.

```csharp
var position = DotNetModAbiType.Struct(
    "Gameplay.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
    "Gameplay.Contracts.Position", 8,
    new("X", typeof(int), 0),
    new("Y", typeof(int), 4));
var movement = DotNetModImport.PInvokeWithLayout(
    "gameplay", "move_x", "movement.moveX", position, position, typeof(int));
var managedMovement = DotNetModImport.InternalCallWithLayout(
    "Gameplay.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
    "Gameplay.Contracts.Movement", "MoveX", "movement.moveX", position, position, typeof(int));
var backend = new DotNetModBackend(movement, managedMovement);

using var session = new ModSession(gameplayAssembly)
{
    GameApi = (_, name, args) =>
    {
        if (name != "movement.moveX" || args is not [DotNetModStructValue input, int dx])
            throw new InvalidOperationException("Unrecognized game API.");
        var bytes = input.Bytes.ToArray();
        int x = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes, checked(x + dx));
        return position.CreateValue(bytes);
    }
};
session.Reload(backend, package);
```

`DotNetModStructValue.Bytes` contains a private little-endian copy. Returning a structure requires a value created by the exact return-layout descriptor supplied at registration. `CreateValue` checks the length, copies the declared field ranges and clears padding. The game controls the callback through `ModSession.GameApi` and can inspect its current receiver. Ordinary mod callbacks, string-addressed `ModApi.Call` and script API calls retain their scalar contract.

The guest structure must come from an interpreted assembly with the registered full assembly identity and metadata type name. Nested type names use Cecil's `Outer/Inner` spelling. Sequential and explicit layouts are accepted when every instance field, including private fields, matches the registered name, type and offset. The size limit per value is 1 MiB. Supported fields are signed and unsigned 8-, 16-, 32- and 64-bit integers, `float` and `double`. Each field occupies its own byte range. Validation runs before a replacement mod becomes active.

Both imports require a static, non-generic declaration and a by-value return. P/Invoke accepts by-value parameters, requires `PreserveSig` and uses `SetLastError = false`. An internal call uses its managed signature and can additionally take registered managed reference parameters. Each kind of import requires its own registration. Native-width integers, pointers, object references, `bool` and `char` fields, nested structures, unions, fixed buffers, custom marshalling and native callbacks are outside the structure ABI. The player dispatches to the registered game API through the active session.

## Managed reference parameters for internal calls

For a guest declaration such as `static extern void Add(ref int score, in int delta, out int updated)`, register each parameter's direction and element type.

```csharp
var add = DotNetModImport.InternalCallWithLayout(
    "Gameplay.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
    "Gameplay.Contracts.Score", "Add", "score.add", typeof(void),
    DotNetModAbiType.Ref(typeof(int)), DotNetModAbiType.In(typeof(int)), DotNetModAbiType.Out(typeof(int)));

using var session = new ModSession(gameplayAssembly)
{
    GameApi = (_, name, args) =>
    {
        if (name != "score.add" || args is not [DotNetModReference score, DotNetModReference delta, DotNetModReference updated])
            throw new InvalidOperationException("Unrecognized game API.");
        var sum = checked((int)score.Value! + (int)delta.Value!);
        score.Value = sum;
        updated.Value = sum;
        return null;
    }
};
session.Reload(new DotNetModBackend(add), package);
```

`Ref` permits reads and writes, `In` permits reads, and `Out` permits writes. A parameter marked with both CLI `In` and `Out` flags uses `Ref`. Elements can be any of the ten fixed-width numeric types above or a registered structure. Write the exact scalar type or a `DotNetModStructValue` created from the reference's `ElementType`. Only the synchronous callback thread can use the reference. Retaining the wrapper after the callback returns or throws makes subsequent reads and writes fail.

Each read observes the current guest storage. A structure read produces an independent copy. Assigning `Value` commits immediately, including when another argument refers to the same local, array element, or overlapping fields. Successful writes remain observable if the callback later throws. An `Out` registration neither clears the guest slot on entry nor synthesizes a write on return. A host that intends to produce a result must assign it. Passing a read-only guest slot to a writable parameter, using a different element type, or returning a reference is rejected.

## Desktop comparison

Run the following from the repository root with PowerShell 7 and .NET 10. The reference shim uses Visual C++ Build Tools on Windows or `cc` on Unix.

```powershell
./tests/WindEngine.Mod.Smoke/StructureImports/verify.ps1
```

The desktop CLR runs the P/Invoke hook against the compiled C reference library. The interpreter runs both the P/Invoke hook and a separate internal-call hook from those same guest DLL bytes. Both results must agree with the native reference for each input. The internal-call hook exercises a packed structure, an explicitly padded structure, mixed scalar and structure arguments, and a scalar return. The test also checks mismatched layouts and identities, by-reference metadata, custom marshalling, padding, return-type errors, session grants and continued operation of both hooks after a failed reload.

A second guest DLL compares registered managed reference parameters against CLR calls to the C shim. It exercises aliased and disjoint scalar slots, an unchanged out slot, a structure overlapping its field, and partially overlapping scalar fields. For the exception case, the CLR calls C to update both slots and then throws in managed code. The interpreted game callback writes both slots and throws within the callback. Both callers catch the exception and check the resulting values. The probe also checks access directions, wrong types, read-only storage, thread affinity, expiration on return and on throw, and per-session permission.
