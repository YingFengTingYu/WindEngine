# Native Linux parity with the existing SDL2 host

Baseline: Linux-visible branches in `WindEngine.Platforms.SDL` at `018ee89`.
Do not port Windows/macOS-only services. The native runtime package does not
include SDL, GLFW, an IM daemon, or extra .so files. System integrations may
be unavailable in headless/minimal sessions; probe them and report absence
rather than silently switching hosts.

| Area | Verified or present | Remaining acceptance |
| --- | --- | --- |
| X11 window and game loop | Xvfb window creation, app update, resize, focus, close, EGL/GLES, UTF-8 title, icon, native/custom cursors, drag release outside the X11 window, separate foreground/inactive frame caps, unmapped behavior and geometry following the current RandR monitor and fullscreen/restore on a real Openbox WM; MoleWorld plays and saves | Wayland game and desktop compositor acceptance; actual XWayland and physical multi-monitor fullscreen; monitor DPI scale, remaining window/storage options |
| Wayland window protocol | Independent libwayland-server fixture: xdg-shell registry, initial configure/ack, title, app ID, resize, fullscreen/restore and close over real Wayland IPC; opt-in LinuxHost renders without X; MoleWorld reaches its title, accepts a Wayland click, enters the manor, saves and plays audio with GLES, desktop GL and Vulkan; integer monitor scale and rotated mode sizes verified | Fractional scaling, desktop integrations and real desktop compositor testing |
| Rendering | EGL with GLES3 preferred; GLES2 fallback tested under Mesa; explicit native desktop GL 3.3+ and Xlib Vulkan tested on software renderers; Wayland EGL/GLES, desktop GL and Vulkan frames verified at two sizes over Wayland SHM | Physical GLES2-only GPU and hardware presentation |
| Keyboard and pointer | X11 basic key events, buttons and wheel; Wayland pointer motion, buttons, outside drag, two-axis scroll, system cursor buffers and focus/seat loss cancellation verified over real IPC; compositor German QWERTZ keyboard with key edges and reset; Wayland multitouch motion, up and protocol/seat cancellation passed | Wayland IME, custom cursor and cursor scaling; Physical keyboard layout coverage, better non-letter mappings, XInput2 touch; accept missing device capabilities on hardware with no usable sensors |
| Controllers | Standard evdev device input, four slots, rumble; ABI fixture verified | Real devices and quirks, permissions under desktop sessions, architectures/ABIs other than current x64/ARM64/ARM32 support |
| Text and clipboard | Local Compose, UTF-8 commits, inline preedit and caret spot negotiation with external XIM fixture; real two-client X11 clipboard copy/paste, incoming INCR, in-game nickname saved; Wayland keyboard-layout Unicode with shortcut filtering, native UTF-8 clipboard paste and 160 KB copy, peer cancellation and timeout; Wayland text-input-v3 preedit, commit, UTF-8 deletion/cursor location and secure-field privacy verified with protocol peer | Actual IBus/Fcitx on Wayland, text repeat, Compose and protocol variants; Visually verify IBus/Fcitx and multi-monitor candidate windows; large outgoing clipboard and handoff on close |
| Audio | PulseAudio-protocol playback, separate buses, sample and game capture; opt-in microphone capture from a real server monitor | Physical microphone, desktop permissions, default-device changes, actual PipeWire and speakers |
| Desktop integration | XDG storage, current UI culture, system GIO HTTP(S) launcher verified in isolated XDG profile | File dialogs, error UI, notifications, AT-SPI accessibility, Speech Dispatcher, relevant storage migration |
| Compatibility and packaging | Framework-dependent x64 smoke, no bundled .so at baseline | Recheck finished package and native maps, real desktop and architectures, demo/game regression and documented capability limits |

Use the native sample and a real game regression before marking areas done.
Test desktop-only behavior on the appropriate session or log the limitation
instead of treating an Xvfb build as a native hardware pass. Local commits
should each describe one independently testable increment.

## Wayland protocol smoke

With the test machine's Wayland development tools, xkbcommon development
package and wayland-protocols installed (test-only build dependencies):

```sh
test_dir="$(mktemp -d)"
protocols="$(pkg-config --variable=pkgdatadir wayland-protocols)"
xml="$protocols/stable/xdg-shell/xdg-shell.xml"
ime="$protocols/unstable/text-input/text-input-unstable-v3.xml"
wayland-scanner server-header "$xml" "$test_dir/xdg-shell-server-protocol.h"
wayland-scanner private-code "$xml" "$test_dir/xdg-shell-protocol.c"
wayland-scanner server-header "$ime" "$test_dir/text-input-unstable-v3-server-protocol.h"
wayland-scanner private-code "$ime" "$test_dir/text-input-unstable-v3-protocol.c"
for protocol in staging/fractional-scale/fractional-scale-v1 stable/viewporter/viewporter \
    staging/xdg-toplevel-icon/xdg-toplevel-icon-v1 unstable/xdg-foreign/xdg-foreign-unstable-v2; do
  name="${protocol##*/}"
  wayland-scanner server-header "$protocols/$protocol.xml" "$test_dir/$name-server-protocol.h"
  wayland-scanner private-code "$protocols/$protocol.xml" "$test_dir/$name-protocol.c"
done
cc -I"$test_dir" $(pkg-config --cflags wayland-server) \
  tests/LinuxWindowSmoke/wayland-window-fixture.c "$test_dir/xdg-shell-protocol.c" \
  "$test_dir/text-input-unstable-v3-protocol.c" "$test_dir/fractional-scale-v1-protocol.c" \
  "$test_dir/viewporter-protocol.c" "$test_dir/xdg-toplevel-icon-v1-protocol.c" \
  "$test_dir/xdg-foreign-unstable-v2-protocol.c" \
  $(pkg-config --libs wayland-server xkbcommon) -o "$test_dir/wayland-fixture"
dotnet build tests/LinuxWindowSmoke
python3 tests/LinuxWindowSmoke/check-wayland-window.py "$test_dir/wayland-fixture" \
  dotnet tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
LIBGL_ALWAYS_SOFTWARE=1 python3 tests/LinuxWindowSmoke/check-wayland-window.py --egl \
  "$test_dir/wayland-fixture" dotnet tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
LIBGL_ALWAYS_SOFTWARE=1 python3 tests/LinuxWindowSmoke/check-wayland-window.py --gl \
  "$test_dir/wayland-fixture" dotnet tests/LinuxWindowSmoke/bin/Debug/net10.0/LinuxWindowSmoke.dll
```

The fixture runs a separate Wayland server on inherited local IPC. The
optional EGL modes verify real software Mesa frames by reading Wayland SHM
buffers on the server side before and after resize. Use `--host` or `--host-gl`
in place of `--egl` to exercise the public LinuxHost with an engine App, or
`--clipboard` for native clipboard transfers or `--ime` for text-input-v3.
Use `--host-vk` with a software Vulkan ICD (e.g. Mesa Lavapipe) for Vulkan.
`--scale` and `--scale-vk` exercise entering/leaving 1x/2x outputs.
`--fractional` and `--fractional-vk` verify 125% / 150% buffer dimensions,
logical viewporter sizes, cursor coordinates and fallback to normal scale. This is not a validation
on a desktop compositor or physical GPU.

Use `--appearance` to check premultiplied SHM icon and cursor pixels and the exported Wayland portal parent.
