# WindEngine native NetBSD

The standalone X11 host targets .NET Standard 2.1 (classic Mono). It uses
system libraries, not SDL or a bundled native library. Install the NetBSD X11
sets and a compatible classic Mono such as the NetBSD 11 amd64 pkgsrc port.
The optional Xlib Vulkan path needs both a loader and an ICD; it is not a
guarantee that either is present. No native Wayland backend is included.

- Auto tries a valid saved choice, then Vulkan, desktop GL and OpenGL ES,
  skipping duplicates. Desktop GL tries GLX before X11 EGL. OpenGL ES uses X11 EGL.
- Window lifecycle, EWMH fullscreen, RandR output names/geometry/modes and
  best-effort startup display selection, frame pacing, pointer/keyboard,
  optional XI2 direct touch, XIM composition/caret and UTF-8 X11 clipboard.
- PCM playback and explicit microphone capture via NetBSD audio(4).
- Generic read-only USB HID gamepads via /dev/uhid; no rumble or vendor mapping.
- XDG storage; optional GIO URL launch, file dialogs, GTK error dialogs, AT-SPI
  and speech where available. Session-bus notifications can activate while the
  game is running, not after process exit.

Publish and stage on a .NET SDK machine, then copy the output to NetBSD.

```sh
out=artifacts/hello-netbsd
dotnet publish samples/Hello/platforms/Hello.NetBSD -c Release -o "$out"
python3 tools/stage-classic-mono.py "$out" --platform NetBSD
# In the copied directory on NetBSD
mono Hello.NetBSD.dll OpenGL
```

Entry projects referencing this host and `WindEngine.Build` publish
`Game.content` alongside the assembly without needing a RID. Use
`-p:WindEnginePublishContentArchive=false` to publish loose assets.

For the graphics, native layout, input and audio tests, publish
`tests/NetBSDWindowSmoke` and stage its output the same way.

```sh
cc -I/usr/X11R7/include netbsd-abi.c -o abi
./abi >abi.txt
mono NetBSDWindowSmoke.dll --abi abi.txt
mono NetBSDWindowSmoke.dll --displays
mono NetBSDWindowSmoke.dll OpenGL
mono NetBSDWindowSmoke.dll OpenGLES
mono NetBSDWindowSmoke.dll --audio-playback
mono NetBSDWindowSmoke.dll --audio-capture
```

The renderer smoke reads back an offscreen pixel and presents four frames.
`--managed` does not open a native window or device. Capture needs a
working input stream, which QEMU's WAV backend does not supply.
