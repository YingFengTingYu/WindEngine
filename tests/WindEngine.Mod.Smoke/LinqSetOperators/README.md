# LINQ set operations and sequence equality in a mod DLL

The guest calls both overloads of `Union`, `Intersect`, `Except` and their `By` variants. It prints the results, source enumeration and disposal order, immediate argument errors, struct copy behavior, and the number of calls to guest comparers. The chained union keeps the first equivalent comparer. The intersection and subtraction tests use both guest iterators and a real `HashSet<T>` as the second input. [CoreCLR Union implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Linq/src/System/Linq/Union.cs) · [CoreCLR Intersect implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Linq/src/System/Linq/Intersect.cs)

The `SequenceEqual` cases cover ordered comparison with default and explicit comparers, differing lengths and values, and argument names for null sources. Guest iterators show where enumeration stops and when each iterator is disposed, including after a comparer throws. [CoreCLR SequenceEqual implementation](https://github.com/dotnet/runtime/blob/v10.0.8/src/libraries/System.Linq/src/System/Linq/SequenceEqual.cs)

Run from the repository root with PowerShell 7 and .NET 10. Use `-p:GuestTargetFramework=net11.0` when building the guest to compare with .NET 11.

```powershell
$out = 'artifacts/linq-set-queries'
$oracle = 'tests/WindEngine.Mod.Smoke/CoreClrOracle'
$cases = 'OrderAndDuplicates','ByKey','DeferredEnumeration','NullArguments','SetOperand','ChainedUnion','ElementCopies','SequenceEquality','SequenceEqualityEnumeration'
dotnet build tests/WindEngine.Mod.Smoke/LinqSetOperators -c Release --artifacts-path "$out/guest"
dotnet build "$oracle/WindRunner.csproj" -c Release --artifacts-path "$out/runtime"
& "$oracle/compare-guest.ps1" -Guest "$out/guest/bin/LinqSetOperators/release/LinqSetOperators.dll" `
    -GuestType SetQueries -Cases $cases -Runner "$out/runtime/bin/WindRunner/release/WindRunner.dll" `
    -OutputDirectory "$out/comparison"
```

Add `-CompareLeanClr` to compare the same DLL with the pinned .NET 10 LeanCLR CLI after preparing it with the [upstream oracle](../CoreClrOracle/README.md). Pass `-NativePlayer path/to/Hello.Mod.Game.exe` to run the same assertions through a Windows NativeAOT player built with `IncludeDelegateReplay=true`. The report retains the identity of the player, guest and managed backend, with stdout and stderr for each case.
