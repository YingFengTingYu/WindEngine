# WindEngine on Haiku

This package is a native Haiku Application Kit host. It uses a `BApplication` and `BWindow`, with `BGLView` for desktop OpenGL and the Media Kit's `BSoundPlayer` for PCM output. It does not call or depend on SDL, X11, Wayland, or a custom native shared library. The reference design for window ownership, GL context, input messages and text clipboard is [SDL's Haiku backend](https://github.com/libsdl-org/SDL/tree/main/src/video/haiku); no SDL source is compiled into the launcher.

## Requirements and launch

- A Haiku desktop with a system OpenGL Kit that exposes desktop OpenGL **3.3 or newer**; the launcher returns an error when the advertised context is older. VSync cannot be controlled through `BGLView`.
- A compatible Haiku-port **.NET 10 CoreCLR** runtime on the target machine, with working `hostfxr` embedding. A Linux/FreeBSD .NET runtime is not a substitute. This is a community runtime prerequisite, not a claim of official Microsoft Haiku support or Native AOT support.
- To build the launcher, use the Haiku SDK and C++17 compiler on Haiku or a Haiku cross-toolchain. For a cross-toolchain, set `CXX`, `CPPFLAGS`, and `LDFLAGS` for its sysroot. The only deployment artifact from this build is an **executable**. Its native dependencies are Haiku's existing C/C++ runtime, Application/Media/OpenGL kits, and the separately installed .NET runtime.

```sh
dotnet publish samples/Hello/platforms/Hello.Haiku -c Release -o /path/to/hello-publish
make -C src/platforms/WindEngine.Platforms.Haiku/native TARGET=/path/to/hello-publish/windengine-haiku
# On Haiku:
cd /path/to/hello-publish
./windengine-haiku --native-smoke
sh run-haiku.sh /absolute/path/to/dotnet/host/fxr/10.x.y/libhostfxr.so
```

The launcher accepts a runtime configuration, assembly path, assembly-qualified entry type and entry method. Implement the entry method as `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] public static int Run(nint services)` and call `new HaikuHost(services, options).Run(createApp)`. The native application looper stays responsive; the managed worker owns the engine and GL context. The size/version-checked C ABI passes only scalars, fixed-width buffers and function pointers.

## Capabilities

Windowed mode, resize/minimize/focus, borderless fullscreen, mouse buttons and wheel, keyboard and committed UTF-8 text, standard cursors, plain-text system clipboard, profile/cache directories and stereo PCM playback. No GLES/Vulkan, native preedit/IME candidate placement, microphone, file dialogs, gamepad, touch, custom cursor or accessibility bridge in this revision. Ordinary Haiku dead-key or IME output reaches the game only when the OS supplies a committed text event.
