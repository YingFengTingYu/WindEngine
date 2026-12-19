# Windows NativeAOT 发布 SDK

在 Windows x64 上发布 Linux 游戏时，`WindEngine.Platforms.Linux` 和 `WindEngine.Hosts.SDL2` 都会按 `-r` 选择配套的 `WindEngine.Publish.<目标>`。原生 Linux 宿主使用系统提供的 X11 或 Wayland 以及图形库。SDL2 宿主包随附对应的 SDL2 库。已有显式 SDK 引用的项目继续使用自己选择的版本。Switch 入口使用 [.NET 11 libnx 工作负载](../../docs/platforms/OpenHarmony与Switch.md#switch)。

| 目标 | 托管与原生输入 | 发布产物 |
| --- | --- | --- |
| linux-x64、linux-arm64 | .NET 10.0.15 官方 NativeAOT，Ubuntu 18.04 glibc 链接库 | 动态链接 ELF |
| linux-musl-x64、linux-musl-arm64 | .NET 10.0.15 官方 NativeAOT，Alpine 3.17 musl 1.2.3 | 动态链接 ELF |
| linux-riscv64、linux-musl-riscv64 | filipnavara 10.0.109 社区 SDK 中的 10.0.9 目标 pack，Bootlin RV64GC/LP64D | 动态链接 ELF |
| linux-loongarch64、linux-musl-loongarch64 | Loongson 10.0.110 社区 SDK 中的 10.0.10 目标 pack，LoongArch LP64D 链接库 | 动态链接 ELF |

Linux 采用 Windows ILC 及 ELF LLD 23.1.6。社区目标包内附目标 framework、runtime 和 Windows 主机 JIT；游戏开发机通过 NuGet 获得微软的对应版本 ILC。glibc 龙芯运行时需要 OpenSSL 3 链接库。GNU 与 musl 的启动对象和动态加载器各自独立。游戏的附加原生静态库通过 `NativeLibrary` 传入；直接给 LLD 的选项使用 `WindLldArg`。

## 在独立游戏或 CI 中发布

Windows x64 主机安装 .NET SDK 11 和 .NET 10 Runtime 后，可以调用同一入口发布原生 Linux 或 SDL2 游戏。包源目录要包含游戏依赖的 WindEngine 包、对应版本的发布 SDK，以及社区架构首次还原需要的 runtime packs。

```powershell
$engine = 'D:/repos/WindEngine'
$feed = "$engine/artifacts/packages"
& "$engine/build/publish-nativeaot.ps1" -Project ./Game.Linux/Game.Linux.csproj -Target linux-musl-riscv64 -PackageFeed $feed -OutputDirectory ./dist/linux-musl-riscv64
```

`-PackageFeed` 为本次发布生成 NuGet 源和社区包映射。如果游戏还使用私有源，可以传 `-NuGetConfig <完整配置文件>`。平台包在显式指定 `RestoreConfigFile` 时也使用该配置还原发布 SDK。省略这两个参数时沿用游戏自己的 NuGet 配置。可传 `-ArtifactsPath` 指定中间文件目录。

## 制作本地 NuGet 包

Windows x64 runner 可执行 `./build/prepare-linux-publish-sdk.ps1 -RuntimeIdentifier linux-loongarch64 -Feed <本次作业包源>`，为一个 RID 准备并打包工具链。需要 Python 3.11+、Git 和 .NET SDK。社区架构还需要带 C++、CMake 和 Ninja 的 Visual Studio。下方列出手动制包时的输入。

以下步骤面向发布 SDK 的维护者。日常发布游戏直接消费制好的 NuGet 包。`build/pack-windows-aot.ps1` 一次创建一个目标包，默认写入 `artifacts/packages`，默认使用 [Directory.Build.props](../../Directory.Build.props) 中的引擎版本。各目标可以分别制作。若使用 `-Version`，请与平台包和宿主包保持一致。

[工具链锁文件](toolchains.json)记录 Windows LLVM 和社区 SDK 的下载地址及 SHA-256。解压前用 `Get-FileHash -Algorithm SHA256` 核对。社区工具链保留 Linux ELF 数据文件，全程使用 Windows 程序处理它们。

### Linux

在 Windows 上用 Python 3.11 或更新版本运行链接库准备脚本。该脚本使用 Windows 的 curl.exe 和 tar.exe，下载记录在[目标库清单](syslibs.json)中的归档，校验哈希，输出各 RID 的 CRT、链接库及许可证。

```powershell
$rid = 'linux-musl-x64'
$stage = 'D:/WindToolchains'
python tools/WindEngine.Publish/prepare-syslib.py $rid $stage
$llvm = "$stage/llvm-mingw-20261117-ucrt-x86_64"
./build/pack-windows-aot.ps1 -Target $rid -SysLib "$stage/syslib/$rid" -LlvmMingw $llvm
```

`$llvm` 是锁文件中 llvm-mingw ZIP 的解压目录。打包器用该工具链的 llvm-objcopy 去除启动对象内的 DWARF，以兼容压缩调试段的 Alpine CRT。

对 RISC-V64 和 LoongArch64，从锁文件选择匹配 RID 的社区 SDK 归档。每个 RID 使用独立目录，保留 `packs`、`shared/Microsoft.NETCore.App` 和 `host/fxr` 的相对位置。SDK 中的普通 runtime pack 含有指向后两者的符号链接，Windows 解压工具需要能还原链接，或者在相同位置写入目标文件内容。打包时会把实际文件内容写入 NuGet 包。

```powershell
$rid = 'linux-loongarch64'
python tools/WindEngine.Publish/prepare-syslib.py $rid $stage
./build/pack-windows-aot.ps1 -Target $rid -SysLib "$stage/syslib/$rid" -LlvmMingw $llvm `
    -CommunityPacks "$stage/$rid/packs" -JitDirectory "$stage/jit-build/jit" -LibnxRuntime $runtime
```

### 社区架构的首次还原

`dotnet publish -r` 会先还原项目的常规依赖，此时 NuGet 尚未导入平台包的构建规则。Windows .NET SDK 11.0.100 对 net10.0 请求 10.0.15 的目标 apphost。准备 RISC-V64 和 LoongArch64 的每个 RID 时，将同版本社区发行版中的原始 apphost、runtime、NativeAOT runtime 和 ASP.NET runtime NuGet 包放入游戏使用的源。

```powershell
python tools/WindEngine.Publish/prepare-syslib.py $rid $stage --restore-feed artifacts/packages
```

脚本按工具链锁文件的 SHA-256 校验上游归档，并复制对应 RID 的原始 nupkg。更新开发机 .NET SDK 后，如果 SDK 请求不同的 pack 版本，包源也需要提供对应版本。首次普通还原完成后，平台包用固定的发布 SDK 单独还原目标 NativeAOT 依赖并发布。目标还原结果位于入口项目的 `obj/WindPublish/<目标>/` 下，社区编译器、目标库和 libc 仍使用上表的版本。

### Windows 主机 JIT

`$runtime` 为锁定在 `2fac67549650a080379267f7315963eff13d0634` 的 NativeAOT_libnx_old checkout，仅用于 Linux 社区架构。使用 x64 Visual Studio Developer PowerShell，确保 MSVC、Windows SDK、CMake、Ninja 和 Python 3 在 PATH 中。下面的命令以 x64 Windows 为主机，生成可由 Windows ILC 加载的 DLL。

```powershell
cmake -S "$runtime/src/coreclr" -B "$stage/jit-build" -G Ninja -DCMAKE_BUILD_TYPE=Release `
    -DCLR_CMAKE_HOST_ARCH=x64 -DCLR_CMAKE_TARGET_ARCH=x64 -DCLR_CMAKE_TARGET_OS=windows `
    -DCLI_CMAKE_FALLBACK_OS=win10 -DCLR_CMAKE_BUILD_COMMUNITY_ALTJITS=1
cmake --build "$stage/jit-build" --parallel 8 --target clrjit_unix_riscv64_x64 clrjit_unix_loongarch64_x64
```

## 验证范围

在 Windows 上运行 `./build/verify-platform-publish.ps1 -PackageFeed <包源目录>` 会在临时目录为八个目标分别创建只有一个平台包或宿主包引用的独立游戏项目。验证脚本通过公共发布入口还原 SDK，校验 ELF 架构，并检查游戏的发布后处理只执行一次。可用 `-Target linux-musl-arm64` 验证单个目标。默认使用 `-Backend SDL2` 验证宿主包，并检查输出目录中有 SDL2 动态库。用 `-Backend Linux` 验证原生 Linux 包，检查输出目录中没有 SDL 动态库。

0.1.0-dev.58 在 Windows x64 SDK 11.0.100 上通过上述八个目标的首次发布。独立 SDL 示例的 ELF 和 SDL 库均通过下述 ABI 检查。

0.1.0-dev.57.2 使用独立消费项目在 Windows x64 .NET SDK 11.0.100 上验收。八个 Linux 目标均检查了主程序和 SDL 的 ELF 机器类型、浮点 ABI、解释器和动态依赖。两份 ELF 引用的最高 glibc 符号版本在 x64、ARM64 上均为 2.27，在 RISC-V64、LoongArch64 上均为 2.38。四个 musl 目标均使用各自架构的 musl 加载器。以上记录为静态检查结果。

NuGet 审计对本次固定的社区 ILC 10.0.9、10.0.10 报告 NU1903。更新这些目标的运行时和 JIT 时应同时复验发布链。[上游公告](https://github.com/advisories/GHSA-p3jp-9v83-76w9)
