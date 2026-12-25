# WindEngine.Platforms.FreeBSD

An independent FreeBSD desktop host. Existing SDL and Linux backends are
unchanged. FreeBSD owns its platform source; the package contains managed
code only and references only WindEngine core and the existing graphics projects.

The package provides `net10.0` and `netstandard2.1` assets. Use a **native FreeBSD**
runtime; the Linux .NET or Mono build is not interchangeable. Use the .NET 10
asset with a community .NET 10 installation, or the portable asset with a
classic Mono implementation that provides .NET Standard 2.1 (FreeBSD Ports
`mono6.8`, not the older default `mono` metapackage).

For .NET 10, publish with `dotnet publish samples/Hello/platforms/Hello.FreeBSD -c Release`,
copy the full publish directory to FreeBSD and run `dotnet Hello.FreeBSD.dll`.
An entry project referencing this host and `WindEngine.Build` publishes
`Game.content` even without a RID. Development builds and publishes with
`-p:WindEnginePublishContentArchive=false` use `wind-assets/`.

```csharp
using WindEngine.Platforms.FreeBSD;

new FreeBSDHost(new FreeBSDWindowOptions
{
    Title = "My Game",
    ApplicationId = "my.game",
}).Run(services => new MyApp(services));
```

- **Display:** X11 is the default (including XWayland); select
  `FreeBSDWindowSystem.Wayland` for native Wayland. Auto graphics tries Vulkan,
  desktop OpenGL and OpenGL ES after any valid saved choice, skipping duplicates. The selected
  window server and graphics driver must expose their usual client libraries;
  a bare FreeBSD base installation does not supply a desktop or Mesa. Desktop GL
  tries 4.3, 3.3 and 3.2 core before a default compatibility context.
  GLES tries 3.0, then optionally 2.0 and 1.0. No GLX-only fallback or
  direct DRM/KMS access.
- **Window and input:** resize/fullscreen, display geometry and pacing, clipboard
  text, keyboard/pointer, XIM or Wayland text-input-v3, and touch use the display
  protocol and its available extensions. Some compositors do not support
  optional Wayland protocols (e.g. fractional scaling, application icons or IME).
- **Controller:** scan readable FreeBSD evdev devices on amd64 and arm64 and
  publish mapped buttons, axes and hotplug. This needs a controller exposing an
  evdev node readable by the app user. No raw USB-HID fallback. Vibration is not
  advertised: FreeBSD 14's evdev force-feedback ioctls are stubs.
- **Audio:** native OSS via FreeBSD's kernel `/dev/dsp`. No PulseAudio, ALSA,
  sndio, or bundled native code. Playback retries after a missing/failed
  device. Mono microphone access is opt-in through the engine microphone API;
  the native node must permit capture. An active output follows the open OSS
  stream until that device fails or the host restarts.
- **Desktop integration:** the host uses an already installed XDG file portal and
  GIO/GTK for file pick/save, URL opening and error dialogs where available.
  AT-SPI accessibility and Speech Dispatcher are conditional on available desktop
  services. If GIO and a local session bus already provide
  `org.freedesktop.Notifications`, the host can post reminders while the game is
  running. Where the notification service supports actions, clicking returns the
  game's opaque payload. X11 requests window activation through the window
  manager; native Wayland needs a desktop-provided activation token and
  `xdg_activation_v1`. A rejected or unavailable focus request does not discard
  the payload. There is no scheduler or relaunch after exit.

Build `samples/Hello/platforms/Hello.FreeBSD/Hello.FreeBSD.csproj` for a sample.
On FreeBSD pass `--x11` or `--wayland` and optionally
`--backend=auto|gl|gles|vulkan`.

FreeBSD ABI was taken from the system headers, including
[fcntl.h](https://cgit.freebsd.org/src/tree/sys/sys/fcntl.h),
[input.h](https://cgit.freebsd.org/src/tree/sys/dev/evdev/input.h) and
[soundcard.h](https://cgit.freebsd.org/src/tree/sys/sys/soundcard.h).
SDL2/SDL3 X11/Wayland, OSS and FreeBSD evdev backends were used as behavior
references, not added as a runtime dependency.

## Development checks

Build `tests/FreeBSDWindowSmoke/FreeBSDWindowSmoke.csproj` as a framework-dependent
.NET 10 application. The test output can be compiled on Linux.

- `dotnet FreeBSDWindowSmoke.dll --managed` tests device mapping, graphics
  preference/fallback and missing desktop services. On FreeBSD it also verifies
  a pixel round trip through the anonymous Wayland shared-memory buffer, dynamic
  symbol lookup, and a rooted managed callback passed to the FreeBSD C library.
- With Python GI installed, run
  `dbus-run-session -- python3 tests/FreeBSDWindowSmoke/check-notifications.py dotnet /path/to/FreeBSDWindowSmoke.dll`
  to test notification delivery and activation in a private session. To use an
  existing isolated test bus, pass `--fixture-address ADDRESS` before the
  `dotnet` command. The test runner forwards this address only to the test executable.
- On FreeBSD compile `tests/FreeBSDWindowSmoke/freebsd-abi.c` with
  `cc -std=gnu11 -Wall -Wextra -Werror freebsd-abi.c -o freebsd-abi`; then run
  `./freebsd-abi > abi.txt` and `dotnet FreeBSDWindowSmoke.dll --abi abi.txt` to
  compare the system ABI with the managed declarations.
- In an X11 or Wayland session run `dotnet FreeBSDWindowSmoke.dll X11 OpenGL`,
  replacing the protocol and backend as appropriate. The program renders four
  frames and exits. This works unfocused, so it can run in Xvfb with a Mesa
  software driver. For Vulkan software testing use the installed lavapipe ICD.

To build the actual host smoke executable for classic Mono, first build on a
.NET SDK machine:

```sh
dotnet publish tests/FreeBSDWindowSmoke -c Release -p:FreeBSDClassicMono=true -o artifacts/freebsd-mono
python3 tools/stage-classic-mono.py artifacts/freebsd-mono --platform FreeBSD
```

On FreeBSD, run `mono FreeBSDWindowSmoke.dll --managed` in the copied directory.
Pass `X11 OpenGL`, `X11 OpenGLES`, or `X11 Vulkan` to exercise the corresponding
desktop session; `--abi abi.txt` also works under Mono. Use the app's normal
working directory and keep `Game.content` alongside the executable.

Verified in QEMU on FreeBSD 15.1-RELEASE amd64 with a native community
.NET 10.0.14 runtime: all 22 native ABI checks, the anonymous shared-pixel
buffer round trip, and four rendered frames followed by a normal exit on
each of X11/OpenGL, X11/OpenGL ES and X11/Vulkan. These were software-rendered
Xvfb tests. They did not exercise a Wayland compositor, physical graphics or
audio hardware, gamepads, IME, or desktop accessibility services.

Classic Mono was verified on FreeBSD 14.5 amd64 in QEMU using the native
Mono 6.8.0.123 Ports package. The managed smoke passed all 22 native ABI checks,
a Wayland shared-memory pixel round trip, system loader exports, and a rooted
C callback after garbage collection. Native X11 with Mesa software drivers
rendered four frames and exited normally on OpenGL, OpenGL ES and Vulkan.
The shared-memory check does not establish full Wayland rendering under Mono.
