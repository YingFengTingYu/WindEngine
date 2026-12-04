# Span references

Run `pwsh -File tests/WindEngine.Mod.Smoke/SpanReferences/verify.ps1` to compare the same .NET 10 guest with the desktop CLR and the interpreter on Windows x64 and x86. Pass `-X86Dotnet` for a nonstandard x86 SDK location, `-Runner` to reuse a managed WindRunner, or `-CompareLeanClr` to include the pinned x64 LeanCLR baseline for the core span cases.

The guest checks both `MemoryMarshal.GetReference` overloads, null references, empty and nonempty slice identity, raw byte and `Unsafe.AsPointer` aliasing, inline arrays, covariant arrays, a stack-backed view borrowed across a call, and in-place reversal of slices. Empty references are compared without reading their contents. Wind-only cases verify rejection of an out-of-region write, expired stack memory, immutable backing, an incompatible store in a covariant array, and byte access to managed references through `Unsafe.AsPointer`.

The element offset overloads of `Unsafe.Add` and `Unsafe.Subtract` and the span descriptor form of `Unsafe.BitCast` are compared on both .NET 10 and .NET 11. The guest also verifies Wind's rejection of offsets outside a bounded region, bit casts whose target elements extend beyond the source span, and writes into a module data table or through a bit cast of immutable storage.

A same-width cast of a string suffix preserves the physical UTF-16 terminator when pinned. The guest checks the suffix address, unchanged logical length, the terminating zero, and Wind's rejection of an overread of an interior cast or a write to the terminator.

`NativePointerSlots` checks native indirect loads and stores through local, argument, and field slots with stack-backed pointers. `ExpiredPointerSlotDefense` copies a stack pointer through a typed slot and verifies that dereferencing it after the owning frame returns is rejected.

`SpanIndexSingleValue` checks slice-relative indices, empty and missing matches, and the comparison order of `IndexOf` and `LastIndexOf` with and without an explicit comparer.
