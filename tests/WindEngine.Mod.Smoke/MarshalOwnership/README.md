# Structure marshalling in guest memory

The .NET backend reads and writes formatted guest structures in bounded VM memory. Pointer-sized fields can contain LPStr, LPWStr, LPTStr, LPUTF8Str or BSTR data. A null field is represented by a zero pointer. Wide strings preserve UTF-16 code units. BSTR uses a four-byte byte-length prefix and preserves embedded nulls. UTF-8 decoding replaces invalid sequences. The marshaller also supports fixed-length ByValTStr fields and ByValArray fields, including arrays of string pointers and nested formatted structures.

Each successful `Marshal.StructureToPtr` write records the string allocations associated with the destination. With `fDeleteOld: true`, replacement releases the prior resources after the complete new structure has been copied. A failed conversion releases its temporary allocations and preserves the prior bytes and child pointers. As on the CLR, callers should use `fDeleteOld: false` only for fresh or explicitly destroyed destinations. Overwriting an initialized destination with that flag leaves the caller responsible for the prior resources.

`DestroyStructure` frees the currently recorded child allocations. Guest-provided pointers read by `PtrToStructure` remain owned by their original allocator. Reallocating a VM heap region moves the ownership records of structures that still fit. Releasing the owning region also releases its recorded children. Numeric fields store session-local virtual addresses. String reads are bounded by the corresponding live allocation, including reads of terminated ANSI/UTF-8 and UTF-16 data. The tests that check released allocations run only inside the interpreter.

## Verification

```powershell
./tests/WindEngine.Mod.Smoke/MarshalOwnership/verify.ps1
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -Filter StructMarshalTests
```

The ownership probe exercises borrowed pointers, failed replacement, reallocation, explicit destruction and release of a parent. The separate standalone comparison runs the original 24 upstream selectors. GC permission and instruction limits are part of each recorded profile. Its desktop CLR comparison excludes the upstream `FailureCleanup` selector, which expects stronger rollback guarantees than the CLR provides.
