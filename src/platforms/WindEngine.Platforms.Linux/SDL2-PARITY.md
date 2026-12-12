# Native Linux parity with the existing SDL2 host

Baseline: Linux-visible branches in `WindEngine.Platforms.SDL` at `018ee89`.
Do not port Windows/macOS-only services. The native runtime package does not
include SDL, GLFW, an IM daemon, or extra .so files. System integrations may
be unavailable in headless/minimal sessions; probe them and report absence
rather than silently switching hosts.

| Area | Covered in code and smoke tests | Remaining acceptance |
| --- | --- | --- |
| Windows and rendering | Native X11/Wayland, GLES and desktop GL, Vulkan; Mesa rendered frames and focus/resize/close exercised. Auto preserves explicit choices, prefers saved compatible renderer and falls back on initialization failure. | Hardware GPU and compositor/window-manager matrix. |
| Display and appearance | RandR monitor selection and fullscreen/restore; Wayland integer/fractional scaling with logical pointer/caret conversion; cursor and icon SHM pixels checked by a separate compositor; native parent handles for portal dialogs where available. | Physical mixed-DPI displays and installed desktop shell presentation. |
| Input | X11 and Wayland live XKB layout and Num Lock, local Compose, compositor printable repeat, pointer/wheel/drag, native Wayland multitouch and X11 XI2 direct contact subscriptions/fixture, evdev rumble/hotplug fixture. | Physical touchscreen, mouse/controller variants and system IME UI. |
| Text and clipboard | XIM preedit and caret, Wayland text-input-v3, UTF-8 bounds and secure input. Wayland text and X11 INCR in both directions; X11 outgoing 160 KB and clipboard-manager SAVE_TARGETS verified. | Installed IME candidate surfaces; Wayland clipboard lifetime depends on compositor/manager. No DnD or non-text interchange. |
| Audio | Real PulseAudio monitor playback and test capture; ALSA fallback keeps the buses separate and passes explicit 48 kHz mono recording on a virtual PCM. | Actual PipeWire/ALSA hardware devices, default-device switching and microphone permissions. |
| Desktop integration | Compatible XDG storage and atomic legacy settings copy; GIO links and live notifications, optional user systemd scheduling, XDG file chooser, GTK exception box, AT-SPI and Speech Dispatcher. | Actual accessibility software/voices, desktop notification after process exit and portal/compositor variations. |
| Packaging and ABI | Standalone managed NuGet includes docs, no bundled .so. x64, ARM64 and ARM32 native layout and evdev fixture; ARM32 also checked with a time64 C build. No 32-bit x86 claim. | Shipping app hardware acceptance and mobile/other ABI coverage remain separate. |

The x64 MoleWorldReloaded regression passed all six X11/Wayland × GLES/desktop
GL/Vulkan combinations with software graphics. Each opened the title, accepted
a native click, entered the game, wrote a 920-byte isolated save, produced
non-silent PCM on a real PulseAudio null-sink monitor, and closed normally.
The process mapped no SDL/GLFW libraries. Test hardware and desktop service
limits are listed separately above.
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
in place of `--egl` to exercise the public LinuxHost with an engine Application, or
`--clipboard` for native clipboard transfers or `--ime` for text-input-v3.
Use `--host-vk` with a software Vulkan ICD (e.g. Mesa Lavapipe) for Vulkan.
`--scale` and `--scale-vk` exercise entering/leaving 1x/2x outputs.
`--fractional` and `--fractional-vk` verify 125% / 150% buffer dimensions,
logical viewporter sizes, cursor coordinates and fallback to normal scale. This is not a validation
on a desktop compositor or physical GPU.

Use `--appearance` to check premultiplied SHM icon and cursor pixels and the exported Wayland portal parent.
