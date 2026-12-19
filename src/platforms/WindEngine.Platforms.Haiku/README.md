# WindEngine on Haiku

This package is a native Haiku Application Kit host. It uses a `BApplication` and `BWindow`, with `BGLView` for desktop OpenGL and the Media Kit's `BSoundPlayer` for PCM output. It does not call or depend on SDL, X11, Wayland, or a custom native shared library. The reference design for window ownership, GL context, input messages and text clipboard is [SDL's Haiku backend](https://github.com/libsdl-org/SDL/tree/main/src/video/haiku); no SDL source is compiled into the launcher.

## Requirements and launch

- A Haiku desktop with a system OpenGL Kit that exposes desktop OpenGL **3.3 or newer**; the launcher returns an error when the advertised context is older. Vertical sync is opt-in via `FramePacingOptions.VerticalSync`: the host waits up to 25 ms for Haiku screen retrace just before presenting on screens reporting a retrace semaphore, and otherwise uses normal presentation. The Haiku driver controls the actual retrace behavior.
- A compatible Haiku-port **.NET 10 CoreCLR** runtime on the target machine, with working `hostfxr` embedding. A Linux/FreeBSD .NET runtime is not a substitute. This is a community runtime prerequisite, not a claim of official Microsoft Haiku support or Native AOT support.
- To build the launcher, use the Haiku SDK and C++17 compiler on Haiku or a Haiku cross-toolchain. For a cross-toolchain, set `CXX`, `CPPFLAGS`, and `LDFLAGS` for its sysroot. The only deployment artifact from this build is an **executable**. Its native dependencies are Haiku's existing C/C++ runtime, Application/Media/OpenGL kits and system Tracker and Device libraries, and the separately installed .NET runtime.

```sh
dotnet publish samples/Hello/platforms/Hello.Haiku -c Release -f net10.0 -o /path/to/hello-publish
make -C src/platforms/WindEngine.Platforms.Haiku/native TARGET=/path/to/hello-publish/windengine-haiku
# On Haiku, install the signature, version, and Tracker icons into the launcher:
make -C src/platforms/WindEngine.Platforms.Haiku/native TARGET=/path/to/hello-publish/windengine-haiku metadata
cd /path/to/hello-publish
./windengine-haiku --native-smoke
sh run-haiku.sh /absolute/path/to/dotnet/host/fxr/10.x.y/libhostfxr.so
```

Keep `Game.content` beside the managed entry assembly. Entry projects referencing this host and `WindEngine.Build` publish the archive without a RID, including CoreCLR entry libraries with `EnableDynamicLoading=true`. Use `-p:WindEnginePublishContentArchive=false` for loose assets.

The default `Run` entry displays Hello until the window closes. Append `--smoke` to the `run-haiku.sh` command to select `RunSmoke`, which draws a rectangle and multilingual text and exits after 240 frames. Append `--desktop-smoke` to select the interactive `RunDesktopSmoke` entry.

The launcher accepts a runtime configuration, assembly path, assembly-qualified entry type and entry method. Implement the entry method as `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] public static int Run(nint services)` and call `new HaikuHost(services, options).Run(createApp)`. The native application looper stays responsive; the managed worker owns the engine and GL context. The size/version-checked C ABI passes only scalars, fixed-width buffers and function pointers.

### Experimental classic Mono launch

The package also exposes `netstandard2.1` assets. Running those assets on Haiku with classic Mono requires a compatible **Haiku build** of Mono, including its separately installed `libmonosgen-2.0.so.1` and class libraries. The [HaikuPorts Mono 6.14.1 proposal](https://github.com/haikuports/haikuports/pull/14779) is not merged; do not assume the runtime is available from the default package repositories. The launcher still has no new native link-time dependencies and does not bundle Mono. The `.NET 10` / hostfxr mode continues to work independently.

```sh
dotnet publish samples/Hello/platforms/Hello.Haiku -c Release -f netstandard2.1 -o /path/to/hello-mono
python3 tools/stage-classic-mono.py /path/to/hello-mono --platform Haiku
make -C src/platforms/WindEngine.Platforms.Haiku/native TARGET=/path/to/hello-mono/windengine-haiku
# On Haiku, with a matching Mono runtime already installed:
cd /path/to/hello-mono
./windengine-haiku --mono /absolute/path/to/libmonosgen-2.0.so.1 "$PWD/Hello.Haiku.dll"
```

In Mono mode, the launcher runs a managed `Main(string[] args)` on the engine worker and supplies `--haiku-host-services` and the process-local ABI table address. It forwards one optional argument after the address. The portable sample opens the same Hello screen by default. Append `--smoke` or `--desktop-smoke` after `"$PWD/Hello.Haiku.dll"` to select a test. Use the native Haiku launcher for the service table required by `HaikuHost`.

The 240-frame portable Hello smoke passed with classic Mono 6.12 and Mesa software OpenGL in a Linux fixture that provided the native ABI. This did not validate Haiku's Application/Media/OpenGL Kits or the unmerged Haiku runtime. The Haiku-native results below describe the CoreCLR path.

## Capabilities

Windowed mode, resize/minimize/focus, borderless fullscreen, mouse buttons and wheel, keyboard and native IME preedit/committed UTF-8 text, standard and custom bitmap cursors, plain-text system clipboard, profile/cache directories and stereo PCM playback. Haiku Tracker provides asynchronous single-file Open and Save As dialogs, the system browser handles HTTP(S) links, and a native alert displays errors. The Haiku notification server can display one-shot notifications scheduled while the game is running; there is no post-exit scheduling or activation payload routing. No GLES/Vulkan, touch or accessibility bridge in this revision. Default microphone capture uses the Media Kit when a system input node exists. Capture opens only when the game requests it, with bounded mono PCM16 buffering. Gamepads use the system `BJoystick` API, with hotplug enumeration and a generic directional/face-button mapping. Set `HaikuHostOptions.MapGamepad` to describe model-specific raw button/axis indices; no rumble is advertised. IME candidate positioning uses the game caret translated to screen coordinates; it does not expose glyph-by-glyph geometry to the native add-on.

## Validation on Linux

Cross-built the launcher against the official Haiku hrev60623 headers and Mesa 22.0.5. In a QEMU x86-64 TCG VM booted from Haiku hrev60623, the native smoke test read back the expected RGBA pixel `32,64,128,255` using Mesa llvmpipe OpenGL 4.5. Using the Haiku port of [.NET 10.0.7-servicing.26258.2](https://github.com/trungnt2910/dotnet-builds/releases/tag/net10-haiku-x64-20260508.2-Release), the managed smoke test completed 240 frames and exited normally; the VM screenshot shows the solid rectangle, CJK text, and a color emoji. The Media Kit playback device was opened, but this sample plays silence and does not prove audible playback. Follow the runtime port's installation instructions. A prerelease .NET 10 build can be tested against the stable sample runtime configuration with `DOTNET_ROLL_FORWARD_TO_PRERELEASE=1`.

Use an installed Haiku disk or mount a real BFS image for the runtime and sample. The writable shadow directories on the live CD failed to execute copied ELF files (`Could not map image: Invalid Argument`), even for byte-identical binaries that ran from a mounted BFS disk. No native library or executable is included in the NuGet package; it contains the managed platform assemblies and the launcher source.

With `--desktop-smoke`, the sample asks you to open a file with a name containing `测试` and body `WindEngine File Panel`, cancel a second panel, then save `保存-test.txt`. The saved file should contain just `WindEngine Save Panel` (the source starts at a nonzero offset). The fixture also requests a notification while running.

The desktop interaction smoke passed on Haiku hrev60623 under QEMU: opened and read a UTF-8 filename, canceled the next panel, confirmed Tracker's own overwrite prompt, and replaced the saved file with the exact stream suffix. The notification was visible in the native notification server. On this community .NET build, `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` bypassed the long ICU-version search in the minimal live guest; it is not part of the platform package.

Run `./windengine-haiku --native-smoke --input` for protocol and capability checks. The test sends synthetic native input-method messages through the real window looper, verifies preedit, commit, stop and candidate caret replies, installs a native bitmap cursor, and reports the joystick count, screen retrace capability and negotiated microphone rate/frames. Testing an installed IME or physical input device requires a separate check.

In the QEMU input smoke, the IME protocol and custom cursor checks passed, no controller was attached, and the virtual display reported no retrace semaphore. The virtual HDA input negotiated 96 kHz but supplied no frames or read errors during a three-second probe, including with a host synthetic audio source configured. Captured audio and physical joystick/retrace behavior have not been validated.
