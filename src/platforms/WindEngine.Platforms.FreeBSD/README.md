# WindEngine.Platforms.FreeBSD

An independent FreeBSD desktop host. Existing SDL and Linux backends are
unchanged. FreeBSD owns its platform source; the package contains managed
code only and references only WindEngine core and the existing graphics projects.

A **native FreeBSD .NET 10 runtime** is required; the Linux .NET runtime is not
interchangeable. Check the available version on your installation: FreeBSD
ports/community .NET builds may lag Microsoft’s supported-platform releases.
Build the managed artifacts on Linux, then copy the full output directory,
including `wind-assets`, and use `dotnet Hello.FreeBSD.dll` on FreeBSD.

```csharp
using WindEngine.Platforms.FreeBSD;

new FreeBSDHost(new FreeBSDWindowOptions
{
    Title = "My Game",
    ApplicationId = "my.game",
}).Run(services => new MyApp(services));
```

- **Display:** X11 is the default (including XWayland); select
  `FreeBSDWindowSystem.Wayland` for native Wayland. Auto graphics tries desktop
  OpenGL, OpenGL ES, then Vulkan, after any previously saved backend. The selected
  window server and graphics driver must expose their usual client libraries;
  a bare FreeBSD base installation does not supply a desktop or Mesa. Desktop GL
  requires 3.3; GLES selects 3.x with optional 2.0 fallback. No GLX-only fallback or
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
  services. The base host does not supply persistent notifications.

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
  a pixel round trip through the anonymous Wayland shared-memory buffer.
- On FreeBSD compile `tests/FreeBSDWindowSmoke/freebsd-abi.c` with
  `cc -std=gnu11 -Wall -Wextra -Werror freebsd-abi.c -o freebsd-abi`; then run
  `./freebsd-abi > abi.txt` and `dotnet FreeBSDWindowSmoke.dll --abi abi.txt` to
  compare the system ABI with the managed declarations.
- In an X11 or Wayland session run `dotnet FreeBSDWindowSmoke.dll X11 OpenGL`,
  replacing the protocol and backend as appropriate. The program renders four
  frames and exits. This works unfocused, so it can run in Xvfb with a Mesa
  software driver. For Vulkan software testing use the installed lavapipe ICD.

Verified in QEMU on FreeBSD 15.1-RELEASE amd64 with a native community
.NET 10.0.14 runtime: all 22 native ABI checks, the anonymous shared-pixel
buffer round trip, and four rendered frames followed by a normal exit on
each of X11/OpenGL, X11/OpenGL ES and X11/Vulkan. These were software-rendered
Xvfb tests. They did not exercise a Wayland compositor, physical graphics or
audio hardware, gamepads, IME, or desktop accessibility services.
