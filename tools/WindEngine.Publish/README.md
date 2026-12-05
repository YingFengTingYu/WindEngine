# Windows NativeAOT 发布 SDK

游戏入口引用 `WindEngine.Platforms.SDL` 或 `WindEngine.Platforms.Switch`。从 0.1.0-dev.58 起，在 Windows x64 执行普通 `dotnet publish` 时，平台包自动选择配套的 `WindEngine.Publish.<目标>`。SDL 从 `-r` 读取架构和 libc，Switch 固定为 libnx。已有显式 SDK 引用的项目仍沿用它选择的版本。完整用法见[平台包与发布](../../docs/平台包与发布.md)。

| 目标 | 托管与原生输入 | 发布产物 |
| --- | --- | --- |
| linux-x64、linux-arm64 | .NET 10.0.15 官方 NativeAOT，Ubuntu 18.04 glibc 链接库 | 动态链接 ELF 和 SDL |
| linux-musl-x64、linux-musl-arm64 | .NET 10.0.15 官方 NativeAOT，Alpine 3.17 musl 1.2.3 | 动态链接 ELF 和 SDL |
| linux-riscv64、linux-musl-riscv64 | filipnavara 10.0.109 社区 SDK 中的 10.0.9 目标 pack，Bootlin RV64GC/LP64D | 动态链接 ELF 和 SDL |
| linux-loongarch64、linux-musl-loongarch64 | Loongson 10.0.110 社区 SDK 中的 10.0.10 目标 pack，LoongArch LP64D 链接库 | 动态链接 ELF 和 SDL |
| switch-arm64 | libnx fork 的 10.0.11、带 GC poll 补丁的 Windows JIT、Windows devkitA64 和 Switch Tools | 内嵌 RomFS 的 NRO 或 NSP |

Linux 采用 Windows ILC 及 ELF LLD 23.1.6。社区目标包内附目标 framework、runtime 和 Windows 主机 JIT；游戏开发机通过 NuGet 获得微软的对应版本 ILC。glibc 龙芯运行时需要 OpenSSL 3 链接库。GNU 与 musl 的启动对象和动态加载器各自独立。游戏的附加原生静态库通过 `NativeLibrary` 传入；直接给 LLD 的选项使用 `WindLldArg`。

Switch 由 Windows ILC 生成 ARM64 对象，沿用 fork 的 `--noinlinetls`、补丁 JIT、循环 GC poll 和按符号的直接 P/Invoke 清单。SDK 调用包内的 devkitA64 为当前平台包的 C 源以及游戏自己的应用 ID 编译，然后链接 libnx 目标静态库，默认使用 nacptool 和 elf2nro 生成 NRO。选择 NSP 时使用 elf2nso、npdmtool 和开发者提供的 hacBrewPack 与 keyset。账号存档的应用 ID、容量和 journal 继续使用平台包属性。包只包含发布时需要运行的 Windows 工具及目标文件；社区 runtime pack 里的 Linux 二进制作为目标数据处理。

## 在独立游戏或 CI 中发布

Windows x64 主机安装 .NET SDK 11 和 .NET 10 Runtime 后，可以调用同一入口发布 SDL 和 Switch 游戏。包源目录要包含游戏依赖的 WindEngine 包、对应版本的发布 SDK，以及社区架构首次还原需要的 runtime packs。

```powershell
$engine = 'D:/repos/WindEngine'
$feed = "$engine/artifacts/packages"
& "$engine/build/publish-nativeaot.ps1" -Project ./Game.SDL/Game.SDL.csproj -Target linux-musl-riscv64 -PackageFeed $feed -OutputDirectory ./dist/linux-musl-riscv64
& "$engine/build/publish-nativeaot.ps1" -Project ./Game.Switch/Game.Switch.csproj -Target switch-arm64 -PackageFeed $feed -OutputDirectory ./dist/switch
```

`-PackageFeed` 为本次发布生成 NuGet 源和社区包映射。如果游戏还使用私有源，可以传 `-NuGetConfig <完整配置文件>`。平台包在显式指定 `RestoreConfigFile` 时也使用该配置还原发布 SDK。省略这两个参数时沿用游戏自己的 NuGet 配置。可传 `-ArtifactsPath` 指定中间文件目录。

Linux CI 主机也可以通过 Docker 构建 Switch NRO。需要 Bash、Git、jq、Python 3、Docker 和对应版本的 dotnet SDK。脚本挂载游戏根目录、`RestoreConfigFile` 所在目录及 `NUGET_PACKAGES` 缓存。本地包源和项目引用应位于这些挂载目录内。容器包含 libnx 工具链和资源工具需要的 .NET 10 Runtime。

```bash
bash "$engine/build/publish-switch-nro.sh" "$PWD" Game.Switch/Game.Switch.csproj dist/Game.nro
```

## 制作本地 NuGet 包

Windows x64 runner 可执行 `./build/prepare-linux-publish-sdk.ps1 -RuntimeIdentifier linux-loongarch64 -Feed <本次作业包源>`，为一个 RID 准备并打包工具链。需要 Python 3.11+、Git 和 .NET SDK。社区架构还需要带 C++、CMake 和 Ninja 的 Visual Studio。下方列出手动制包时的输入。

以下步骤面向发布 SDK 的维护者。日常发布游戏直接消费制好的 NuGet 包。`build/pack-windows-aot.ps1` 一次创建一个目标包，默认写入 `artifacts/packages`，版本取 [Platform/Version.props](Platform/Version.props)。各目标可以分别制作。

[工具链锁文件](toolchains.json)记录 Windows LLVM、社区 SDK 和 devkitPro 包的下载地址及 SHA-256。解压前用 `Get-FileHash -Algorithm SHA256` 核对。社区工具链保留 Linux ELF 数据文件，全程使用 Windows 程序处理它们。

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

`$runtime` 为锁定在 `2fac67549650a080379267f7315963eff13d0634` 的 NativeAOT_libnx checkout。使用 x64 Visual Studio Developer PowerShell，确保 MSVC、Windows SDK、CMake、Ninja 和 Python 3 在 PATH 中。下面的命令以 x64 Windows 为主机，生成可由 Windows ILC 加载的 DLL。

```powershell
cmake -S "$runtime/src/coreclr" -B "$stage/jit-build" -G Ninja -DCMAKE_BUILD_TYPE=Release `
    -DCLR_CMAKE_HOST_ARCH=x64 -DCLR_CMAKE_TARGET_ARCH=x64 -DCLR_CMAKE_TARGET_OS=windows `
    -DCLI_CMAKE_FALLBACK_OS=win10 -DCLR_CMAKE_BUILD_COMMUNITY_ALTJITS=1
cmake --build "$stage/jit-build" --parallel 8 --target clrjit_universal_arm64_x64 clrjit_unix_riscv64_x64 clrjit_unix_loongarch64_x64
```

### Switch

将锁文件 `devkitPro` 下的包解压到同一暂存目录，`-DevkitPro` 指向其中的 `opt/devkitpro`。使用自维护运行时已准备的目标静态库与相应的互操作清单，分别位于 `artifacts/obj/libnx/runtime` 和 `artifacts/libnx/interop/directpinvoke.txt`。更新运行时后，目标库、导出清单、主机 JIT 和 ILC 必须配套重新验证。

```powershell
./build/pack-windows-aot.ps1 -Target switch-arm64 -LibnxRuntime $runtime `
    -JitDirectory "$stage/jit-build/jit" -DevkitPro "$stage/devkit/opt/devkitpro"
```

### 验证范围

在 Windows 上运行 `./build/verify-platform-publish.ps1 -PackageFeed <包源目录>` 会在临时目录为九个目标分别创建只有一个平台包引用的独立游戏项目。验证脚本通过公共发布入口还原 SDK，校验 ELF 架构或 NRO 及 RomFS，并检查游戏的发布后处理只执行一次。可用 `-Target linux-musl-arm64` 验证单个目标。

0.1.0-dev.58 在 Windows x64 SDK 11.0.100 上通过上述九个目标的首次发布。独立 SDL 示例的 ELF 和 SDL 库均通过下述 ABI 检查，Switch 示例在 Eden 中运行到第 120 帧。

0.1.0-dev.57.2 使用独立消费项目在 Windows x64 .NET SDK 11.0.100 上验收。八个 Linux 目标均检查了主程序和 SDL 的 ELF 机器类型、浮点 ABI、解释器和动态依赖。两份 ELF 引用的最高 glibc 符号版本在 x64、ARM64 上均为 2.27，在 RISC-V64、LoongArch64 上均为 2.38。四个 musl 目标均使用各自架构的 musl 加载器。以上记录为静态检查结果。

Switch 的正式验收使用 Eden v0.2.1 的 Vulkan 主机后端、游戏显式选择 OpenGL、独立模拟器数据目录。日志记录了托管模块初始化、EGL 初始化、48 kHz 立体声音频初始化和示例第 120 次绘制。模拟器同时报告了着色器解码告警。自动选择 Deko3d 的测试在这台机器上出现过模拟器异常退出。真机画面、账号存档及 Deko3d 需要独立验证。制包复用了固定版本的 libnx 目标静态库。

NuGet 审计对本次固定的社区及 Switch ILC 10.0.9、10.0.10、10.0.11 报告 NU1903。更新这些目标的运行时和 JIT 时应同时复验发布链。[上游公告](https://github.com/advisories/GHSA-p3jp-9v83-76w9)
