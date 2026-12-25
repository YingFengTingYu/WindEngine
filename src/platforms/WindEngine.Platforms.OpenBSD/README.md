# OpenBSD desktop host

This reconstructed platform targets classic Mono / .NET Standard 2.1 and
uses the installed Xenocara X11 and desktop OpenGL GLX libraries. No SDL
or native binary is distributed. GLX selects the default desktop OpenGL context. OpenGL 3.3 is recommended.

The host supplies native windows, resizing, fullscreen, pacing, icon/cursor
support, optional XInput2 touch, XKB keyboard and XIM text composition, and
UTF-8 clipboard and per-user storage. Newly reconstructed code has not
been run on an OpenBSD guest; results from the lost build are separate evidence.

sndio playback and explicitly opened capture use the default system audio device.
No recording permissions or kernel settings are changed. VM audio from the
previous, lost build was inconclusive; no audible or capture result is claimed.

Build the smoke on an SDK host, then copy its complete staged directory to
OpenBSD and run it on classic Mono with Xenocara:

```sh
dir=artifacts/openbsd-mono
dotnet publish tests/OpenBSDPortableSmoke -c Release -o "$dir"
python3 tools/stage-classic-mono.py --platform OpenBSD "$dir"
mono "$dir/OpenBSDPortableSmoke.dll"
```

Entry projects referencing this host and `WindEngine.Build` publish
`Game.content` alongside the assembly without needing a RID. Use
`-p:WindEnginePublishContentArchive=false` to publish loose assets.

Use `--managed` for assembly/default checks and `--abi` to print managed layouts.
Compare `--abi` against a guest build of `probe-abi.c` using its Xenocara headers
(`cc -Wall -Wextra -Werror -I/usr/X11R6/include probe-abi.c -o probe-abi`).

`OpenBSDHost.GetDisplays()` reports connected RandR outputs, positions and
supported modes/refresh rates. `StartupDisplayName` requests a preferred
display for initial placement before window-manager fullscreen; the window
manager may override placement. The smoke's `--displays` enumerates outputs.

Generic USB controller input uses the base `ujoy(4)` device and `libusbhid`.
Readable controller nodes are required. Hotplug, conventional buttons/hats and
analog sticks/triggers are supported by generic HID usage; no vendor-specific
mapping or force feedback is advertised. Physical controllers remain untested.

Existing GTK3/GIO desktop installations can provide native Open/Save As/error
dialogs and URL launching, plus D-Bus notifications with click payloads while
the app runs. None is a package prerequisite. No post-exit scheduling,
accessibility, GLES, Vulkan or native Wayland path is advertised.

Focused text editors retry XIM after an input method starts or reconnects.
Use `--audio` or `--capture` to diagnose sndio without X11. Playback probe checks
engine PCM consumption, not audible hardware output. Zero-valued capture
does not prove a working physical input; no OS recording policy is modified.
