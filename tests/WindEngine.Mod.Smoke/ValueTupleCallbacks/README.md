# ValueTuple callback side effects

The fixture compares side effects of mutable guest structure overrides reached through a typed value tuple, a boxed tuple, a reference into byte-backed storage, or a tuple read from that storage by value. A mutating getter runs before each override observes the surrounding box or byte view. Separate selectors check visibility during reentrant reads and persistence after the override throws.

Direct hashing updates fields in `Rest`, and interface formatting uses a copy of `Rest` while updating prefix fields on the original box. The structural comparers change both original boxes on the first callback and observe the second comparison's live left operand and snapshot of the right operand. A throwing comparer checks the writes already made to both boxes.

`BoxedItems` reads the same `ITuple` element twice. It checks box identity for integers, decimal, dates, nullable values and a completed value task, reference identity for a shared object, and the results of changing a returned box through `Unsafe.Unbox<T>`.

```powershell
./tests/WindEngine.Mod.Smoke/ValueTupleCallbacks/verify.ps1 `
    -Runner artifacts/mod-tuple-layouts/extensions/source/bin/WindRunner/release/WindRunner.dll `
    -CompareLeanClr -StagePlayer
```

Each framework report records the guest and Wind backend hashes, per-selector logs, and a `first-differences.json` file. The optional pinned LeanCLR `net10.0` comparison is reported separately because its runtime throws `PlatformNotSupportedException` on `Unsafe.Unbox<T>`. The script checks WindEngine against desktop CLR and stages guest DLLs, adapters and x86 CLR stdout under `player` when requested.
