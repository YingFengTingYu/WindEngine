# Native Linux desktop host

See [the comparison with the existing SDL2 host](SDL2-PARITY.md) for remaining work.

`WindEngine.Platforms.Linux` is independent from the SDL2 host. The first
stage owns the X11 window and EGL surface, runs the engine loop and existing
OpenGL ES renderer, and handles keyboard, mouse, wheel, resize, focus and
window close. Fullscreen is requested through EWMH when the window manager
advertises support. Application data and cache use XDG locations.

This project does not reference `WindEngine.Platforms.SDL`, link host source
files from it, or include native binaries in its package. At runtime it uses
the existing system SONAMEs `libX11.so.6`, `libEGL.so.1`, and
`libGLESv2.so.2`. The default X11 window system requires an X11 display (XWayland via `DISPLAY` also
provides X11). The host requests GLES 3
first and can fall back to GLES 2. Set `LinuxWindowOptions.Backend` to
`GraphicsBackend.OpenGL` for desktop GL on EGL, using system `libGL.so.1`.
The existing desktop renderer needs a 3.3+ core context. Pick
`GraphicsBackend.Vulkan` to use the system `libvulkan.so.1` and an installed
driver exposing `VK_KHR_xlib_surface`; no EGL is needed on that route.
Auto still selects GLES in this native host. There is no SDL fallback in
this project.
When updating the original SDL host, nothing from this host needs to be
compiled or loaded. The engine and managed GLES driver are regular project
references.

## Run the sample

From the repository root, in an X11 session:

```sh
dotnet run --project samples/Hello/platforms/Hello.Linux
```

For the native Wayland route, opt in explicitly:

```sh
dotnet run --project samples/Hello/platforms/Hello.Linux -- --wayland
```

In a host application set `LinuxWindowOptions.WindowSystem` to
`LinuxWindowSystem.Wayland`. It requires a Wayland session with xdg-shell
and system `libwayland-client.so.0`. The EGL path for GLES or desktop GL also
requires `libwayland-egl.so.1` and a Wayland-capable EGL driver. For Vulkan use
`GraphicsBackend.Vulkan` with system `libvulkan.so.1` and a driver exposing
`VK_KHR_wayland_surface`; EGL is not used by that path. The host
handles compositor fullscreen, resize and close, supports mouse buttons, motion,
two-axis scrolling, native multitouch and keyboard layouts through system
`libxkbcommon.so.0`,
and uses the same evdev,
storage and audio services as the X11 route. Printable text from the keyboard layout reaches the engine editor. The normal,
link and text cursors use the system theme when `libwayland-cursor.so.0` and
Wayland shared memory are available. Native
On compositors exposing `text-input-v3`, editors support native composition,
UTF-8 surrounding edits and cursor placement. Secure fields send only
password/sensitive hints, not surrounding text. XKB printable text remains
available otherwise. Compose/dead-key sequences, text repetition, a
compositor-requested hidden preedit caret, custom cursors and fractional
output scaling are not implemented yet. If libxkbcommon is absent, Wayland rendering
and the mouse still work, but keyboard layout translation is unavailable.
The host does not implicitly fall back to X11. Programmatic preferred
window size and custom icon requests are currently X11-only. For integer
Wayland scaling the surface uses the highest scale of its current outputs;
framebuffer sizes and input coordinates are in output pixels. The fullscreen
layout still uses the compositor's logical size, and the app's preferred
logical size is not changed by a monitor transition.

### Wayland clipboard

Copy and paste use the seat's system text selection through
`wl_data_device_manager`. Copy requires a focused surface and an actual
button/key serial. UTF-8 transfers are asynchronous, with a 16 MiB limit
and a short timeout if a peer stops responding. Clipboard history,
persistence after exit, non-text data and drag-and-drop are not provided.

## Desktop links

Both window systems ask the desktop's existing GIO launcher to open
HTTP(S) URLs. Opening a link returns false when GIO or the default handler
is unavailable. There is no shell or bundled launcher. File pick/save
dialogs use the desktop's XDG portal. Errors use an optional system GTK3 modal dialog
and report to standard error when GTK or a display is unavailable. X11 dialogs
use the native parent window ID; Wayland uses a native xdg-foreign parent when the compositor supports it and
otherwise falls back to an unparented portal dialog. Native Wayland cursor PNGs
and toplevel icons use optional wl_shm/xdg-toplevel-icon support.

Desktop reminders use the session notification service through GIO. When a
systemd user manager and an installed system notification command are present,
scheduled reminders can survive app exit, but not a restart of the user
manager. The optional integrations do not require bundled system binaries.

The native X11 clipboard supports UTF-8 and Latin-1 text, plus bounded INCR
transfers in both directions. A running desktop clipboard manager can preserve
a copied value after the app closes through SAVE_TARGETS; without a manager,
clipboard ownership still ends when the window closes.

## Accessibility

Both native hosts expose the engine UI tree and actions through the desktop AT-SPI
bus when available. Password fields do not expose text interfaces. Wayland
does not advertise screen-global coordinates; window-relative geometry remains
available. Speech uses the existing user Speech Dispatcher session. These
features are optional and do not start or bundle a speech service.

## Gamepads

On Linux x64, ARM64 and ARM32, the host reads up to four standard gamepads through
kernel evdev (`/dev/input/event*`), using the existing system C library. It
does not grab devices or change permissions. If the desktop session does not
grant access to a controller, keyboard and mouse still work. Buttons, sticks,
triggers and D-pad are normalized to WindEngine's existing controller layout
and device IDs remain stable while connected. The DirectInput mapping
database in the Windows host is intentionally not used: its axis and button
indices do not describe Linux input devices. Devices with kernel `FF_RUMBLE` and write access
can use dual-motor vibration. Read-only devices still provide input. The host
stops its own vibration on focus loss; driver-specific HID features are not
implemented.

Run the deterministic input tests with a C compiler and Linux UAPI headers:

```sh
dotnet build tests/LinuxWindowSmoke
cc -shared -fPIC -o /tmp/wind-evdev-fixture.so tests/LinuxWindowSmoke/evdev-fixture.c
dotnet tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll --evdev-fixture /tmp/wind-evdev-fixture.so
```

The fixture exercises the native ABI but does not replace physical gamepad
testing. Its shared library is test-only and is not shipped with a game.

For the native layout regression, use a C compiler and the development headers
for X11 (including Xi), Xrandr, Xcursor, Wayland, Vulkan, PulseAudio and GIO. Build and run the C
probe and run the managed comparison using a .NET process of the **same**
architecture (QEMU userspace works for this focused test):

```sh
cc -std=gnu11 $(pkg-config --cflags gio-2.0) -o /tmp/wind-linux-layout tests/LinuxWindowSmoke/linux-abi-layout.c
/tmp/wind-linux-layout > /tmp/wind-linux-layout.txt
dotnet tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll --native-abi /tmp/wind-linux-layout.txt
```

The comparison covers selected sizes, alignments and field offsets, plus evdev
open flags and rumble ioctl encoding. In particular, evdev event/effect sizes
are 16/44 bytes on ARM32 and 24/48 on x64 and ARM64. The 32-bit event format
remains the same with 64-bit libc time enabled. Re-run with
`-D_TIME_BITS=64 -D_FILE_OFFSET_BITS=64` to check that ABI. The fixtures are not
an end-to-end game or physical-device test.

## Audio playback

When available, the host connects to the desktop session's PulseAudio server
(or PipeWire's PulseAudio-compatible server) through system `libpulse.so.0`.
The shared engine mixes music and sound effects separately, then the Linux
worker submits stereo PCM to the default sink. If a PulseAudio-compatible
stream cannot run, it tries the default ALSA device through the installed
`libasound.so.2`. If neither can be opened, the window still runs. Set `EnableAudio = false` for a
headless or silent application, or set `MusicDecoders` to supply extra codec
registrations.

For an isolated test server with an existing null sink named `wind_test`:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-pulse.py wind_test.monitor dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll --pulse-smoke
```

The test records the sink monitor and checks distinct tones from both buses,
rather than just checking that the server accepts a stream.

## Microphone

Games can explicitly call `Microphone.StartAsync()` to open the desktop's
default PulseAudio-compatible recording source, falling back to the default
ALSA capture PCM if startup fails (48 kHz, mono PCM16). Merely
starting the host does not record. The engine stops recording when the app
loses focus or disposes the microphone. Set `EnableMicrophone = false` to
disable the input service. A missing library or recording server does not
prevent running a game.

On an isolated audio server with a null sink named `wind_test`, feed a test
tone and record its monitor without using a physical microphone:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-microphone.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## Text input

Focused engine editors receive committed UTF-8 text from Xlib's input method
(XIM). Without a compatible XIM context, the host falls back to basic X11 text
lookup. Editing keys and shortcuts still travel as keyboard events, and
losing focus discards unfinished text. The host negotiates the styles offered
by the input method. Callback-style IMs can show preedit inside WindEngine;
position-style IMs receive caret coordinates and draw their own UI. When the
IM also accepts caret coordinates in callback mode, we send them there too.
A separate protocol server exercised both styles on Xvfb. Desktop IBus/Fcitx
and multi-monitor candidate windows have not been visually verified.

Test a real WindEngine editor against an isolated Xvfb display with XTEST:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-xim.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

The external XIM fixture additionally tests preedit deltas, astral characters,
UTF-16 caret mapping, focus loss, commit and caret coordinates. On a test system
with xcb-imdkit development headers (test-only):

```sh
cc tests/LinuxWindowSmoke/xim-server-fixture.c -lxcb-imdkit -lxcb -o /tmp/wind-xim
python3 tests/LinuxWindowSmoke/check-xim-preedit.py /tmp/wind-xim callbacks dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
python3 tests/LinuxWindowSmoke/check-xim-preedit.py /tmp/wind-xim position dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## System clipboard

Text editors use the X11 `CLIPBOARD` selection, not `PRIMARY`. The host
serves UTF-8 text and supports Latin-1 fallback for older clients. Reads run
asynchronously through the window event loop, with a bounded timeout and
support for incoming incremental (`INCR`) transfers. The paste limit is
1 MiB. Copy has the lower of that limit and the server's single-request limit;
outgoing `INCR`, non-text formats, and clipboard-manager handoff on exit are
not implemented.

Test an actual WindEngine editor exchanging data with an independent X11
client on an isolated Xvfb display:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-clipboard.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## Window appearance

Window titles use the EWMH UTF-8 property. `LinuxHost.SetIcon` accepts an
encoded image during the app factory or on the render thread, and writes an
ARGB icon for the window manager. Native system arrow, hand and I-beam
cursors work through Xlib. Color PNG cursors use the existing system
`libXcursor.so.1` when available; absent support or an invalid image uses the
requested system fallback. No cursor library is shipped with the host.

Verify native window properties and the cursor image/hotspot through XFixes
on an isolated Xvfb display:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-appearance.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## Fullscreen

The native host uses EWMH for fullscreen on supporting X11 window managers.
`StartFullScreen` sets the initial state before the first window map;
`SetFullScreen` and `ToggleFullScreen` request changes from the running
window manager. Bare X11 without a supporting WM stays windowed. Tested
with Openbox on Xvfb, including return to the original drawable size.

With an EWMH WM already running on a private 1280×900 X11 test display:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-fullscreen.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## Monitor dimensions

`DisplayWidth` and `DisplayHeight` report the RandR monitor that overlaps
the largest part of the window, when system XRandR 1.5+ is available. Without
it, the host reports the X11 screen dimensions. This is monitor geometry,
not a per-monitor DPI override.

Test with two logical RandR monitors on a private 1280×900 Xvfb display:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-monitors.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## Frame pacing

`LinuxWindowOptions.FramePacing` accepts the engine's desktop pacing options:
a foreground cap (zero leaves timing to the display), a separate inactive
cap, and vertical sync. With no explicit policy, the existing `VerticalSync`
option still controls EGL. Rendering normally stops out of focus unless the
game requests `RunWhenInactive`, and always stops while unmapped. Posted
continuations still run and do not trigger extra frames.

Verify the 24/7 FPS test configuration, wake-up behavior and hide/show:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-pacing.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

## Window smoke test

On an isolated X11/Xvfb test display (not a shared desktop), with the XTEST
extension and Python 3:

```sh
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-x11.py dotnet \
  tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

Pass `--desktop-gl` or `--vulkan` as the final argument to exercise
desktop OpenGL or Vulkan. Vulkan window presentation has been tested with
Mesa's software driver on Xvfb, not on a physical GPU. With software Mesa,
set `MESA_GLES_VERSION_OVERRIDE=2.0` and pass `--gles2-smoke` to exercise and
assert the actual ES2 renderer. Starting the test host with
`--gles3-required` in the same configuration rejects the unsupported GLES3
request instead of silently substituting ES2.
The test reads a presented pixel from the actual X window, resizes the
surface, sends keyboard and pointer events (including a drag and release outside the window), closes through WM_DELETE_WINDOW,
and checks the process's mapped libraries. Xvfb and XTEST are test tools only,
not runtime dependencies of the host.

Not yet implemented: native Wayland, touch, per-monitor DPI, and full Linux desktop
integration. Hardware acceleration and window-manager fullscreen behavior
need validation outside the software-rendered smoke test.

The same mixer/capture APIs can be checked without a PulseAudio server or a
physical sound card using the optional ALSA file-PCM smoke test:

```sh
python3 tests/LinuxWindowSmoke/check-alsa.py dotnet   tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```
