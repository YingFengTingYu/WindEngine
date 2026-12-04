# Interpreted mod tasks

Run the compiled C# fixture and the original CoreCLR-branch test assemblies on the managed player.

```powershell
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/TaskContracts/Runner
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/TaskContracts/Combinators
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/TaskContracts/CompletionSources/Runner
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/TaskContracts/Cancellation
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/TaskContracts/EventAwaiters
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/TaskContracts/GameFrames
./tests/WindEngine.Mod.Smoke/AggregateErrors/verify.ps1
./tests/WindEngine.Mod.Smoke/CoreClrContracts/verify.ps1 -Filter Task
./tests/WindEngine.Mod.Smoke/CoreClrContracts/verify.ps1 -Filter Async
./tests/WindEngine.Mod.Smoke/CoreClrContracts/verify.ps1 -Filter YieldAwaiter
```

`Task` and `ValueTask` methods run on the calling mod session. A completed await continues inline. `Task.Yield()` schedules the next state-machine step at the end of the session's queue. `ConfigureAwait(bool)` uses the same logical thread. Task results copy guest value types, and a suspended method retains its own state-machine storage. Awaiting a fault propagates its guest exception. Synchronous `Task.Wait()` and `Task<T>.Result` expose aggregate exceptions.

The VM drains runnable continuations before returning from the outermost mod callback, including when the mod discards a task. A synchronous wait pumps this same queue. When a wait has no runnable producer it raises a VM fault. A mod can retain a completion source and signal it from a later game hook. That hook's budget applies to the resumed work. Failed callbacks and disposed sessions discard queued work. The 22-tick GameFrames fixture checks cross-frame awards, failed replacement, successful replacement, unload, and quest cancellation when an entity is removed.

`Task.WhenAll` and `Task.WhenAny` accept the generic and non-generic array, sequence and read-only span overloads. The DLL fixtures check input order, the identity of the winning task, cancellation, and the original exceptions and saved stacks. `TaskCompletionSource` and `TaskCompletionSource<T>` let a mod complete a promise with a result, a cancellation token, or one or more faults. The first eligible continuation of a default completion source can run inside the setter. `RunContinuationsAsynchronously` uses the session queue.

`CancellationTokenSource` supports manual cancellation, callbacks, linked tokens, and disposal within the session. `CancelAsync()` marks the token as canceled immediately and runs registered callbacks on the session queue. `SemaphoreSlim.WaitAsync()` and `WaitAsync(CancellationToken)` grant permits in arrival order. A canceled wait preserves the token and semaphore count. The Cancellation fixture compares 24 cases with the CLR and runs four VM-specific cases. These cover a chain of 5,000 linked sources and rejection of timed construction, `CancelAfter`, and `CancellationToken.WaitHandle`.

Guest awaiters can implement `INotifyCompletion` or `ICriticalNotifyCompletion` for compiler-generated `Task` and `ValueTask` methods. An awaiter can invoke the continuation inside its registration method or save it for a later hook. Successive registrations on the same async method receive the same delegate. The awaiter must invoke it once per registration. Deep synchronous nesting is subject to a VM call-depth limit. A registration exception fails the active hook and discards the registration. Exceptions from `GetResult` flow through the task. The EventAwaiters fixture compares struct and class awaiters with the CLR and checks nested hooks, serialized access, call depth, and reload.

`AggregateException.InnerExceptions` retains the original guest exception objects and returns a read-only collection. The separate DLL comparison covers partial `Handle`, exceptions thrown by the predicate, flattening a nested aggregate, and virtual message properties on mod-defined exceptions.

The bindings cover completed values, `Task.FromResult`, `Task.FromException`, `Task.FromCanceled`, task-backed value tasks, task awaiters and `Task.Yield`. The supported sources run entirely inside the session. Game hooks retain their synchronous scalar signature. Threads, worker-pool tasks, timers, external I/O completion, `IValueTaskSource` and `async void` are outside this task surface.

## NativeAOT game player

From the repository root, use the version of the mod packages in your local NuGet feed. The first command builds the independent guest DLLs and obtains their expected results on the desktop CLR. The second publishes a single WindEngine player. It reads the cross-frame mod and its portable PDB from the published `mods` directory. Running the player with `--replay` also compares 52 observations from four external mod packages. The earlier native player ran the initial 13 game ticks. The current GameFrames source includes nine additional quest ticks and requires a mod package with cancellation source support.

```powershell
$modVersion = '<local version with cancellation source support>'
$frames = 'tests/WindEngine.Mod.Smoke/TaskContracts/GameFrames'
dotnet run -c Release --project "$frames/Reference/StageReplay.csproj" "-p:Version=$modVersion" -- artifacts/gameframes-replay-data
dotnet publish "$frames/GameFrames.csproj" -c Release -r win-x64 -p:PublishAot=true "-p:ModPackageVersion=$modVersion" -o artifacts/gameframes-native
& ./artifacts/gameframes-native/GameFrames.exe --replay artifacts/gameframes-replay-data
```

## .NET 11 runtime async in game frames

Run this PowerShell 7 script using the .NET 11 SDK. It builds the .NET 10 game host from source and compiles `FrameAwards.cs` twice for .NET 11 with `runtime-async=off` and `runtime-async=on`. After checking the method metadata, it stages each guest DLL and portable PDB in a temporary copy of the player and verifies all 22 game ticks.

```powershell
./tests/WindEngine.Mod.Smoke/TaskContracts/GameFrames/verify-runtime-async.ps1
```

Pass `-Player` with the path to a published GameFrames executable to verify that player. Use `-ModPackageVersion` to compile against the version of `WindEngine.Mod` used for the publish.

## Variable-argument calls

Interpreted CIL can call managed variable-argument methods and constructors using `__arglist`. `ArgIterator` reads optional arguments using the call-site signature. `GetNextArgType()` peeks, both `GetNextArg` overloads advance, and copying an iterator preserves an independent cursor. The typed references share the argument slots and preserve aliases passed as by-reference arguments or `TypedReference` values. The arguments are accessible while the issuing frame is active on the current thread in the same mod session.

Constructing an iterator with a default `RuntimeArgumentHandle` raises `ArgumentException`. Fabricated and expired handles raise `NotSupportedException`. The TaskContracts runner covers these errors, reload, and invalid variable-argument call sites. The pinned LeanCLR `TestVarargsRejected` stops at its assertion that a legal empty call must fail. Variable-argument `calli` and `jmp`, the pointer-based iterator constructor, and the unmanaged C variadic ABI are unsupported.

## Collections and address values

The same compiled guest exercises `Stack<T>` LIFO order, source and destination arrays, copied struct elements and enumerators, invalidation after a pop, empty `TryPop`, LINQ and interface iteration. It also checks comparison-based list sorting, reference-key hash sets, standard HTTP and relative URI parsing, and numeric endpoint values against the desktop CLR.

URI parsing accepts standard schemes and relative paths. Guest IP addresses accept numeric IPv6 scopes. The upstream NKG Hosting probe reaches construction of its TCP listener, which requires a network capability beyond this value-type surface. To exercise the original DLL exclusively in the VM, pass `--filter RunHostingWebDebugStartSmoke --vm-only` to the CoreClrContracts runner.

## Interface metadata

`Type.GetInterfaces()` reads interpreted classes, structs, interfaces and generic constraints from their package metadata. The fixture compares diamond inheritance, distinct constructed interfaces, generic substitution, constrained parameters, pointer and by-reference types, vectors and rectangular arrays on both runtimes. The returned array can be modified independently on each call.

For platform types, interface information comes from the interpreter's modeled framework relationships and, for primitive and common scalar types, the host target's public reference assemblies at build time. This includes the public generic-math interfaces on .NET 10. Private implementation interfaces in the desktop core library are outside that metadata surface.

## Binary interchange

The runner compares a compiled guest's binary payload byte-for-byte with the desktop CLR. Both runtimes read the other's payload through a memory-backed `BinaryReader`. The fixture includes little-endian scalar values, `decimal`, UTF-16 text with a multibyte string-length prefix, an interpolated command, 7-bit integers and byte-array slices. It also checks stream ownership, truncated input, end-of-stream behavior and the guest size limits on sparse writes and length-prefixed reads.
