# OpenBSD desktop host

This reconstructed platform targets classic Mono / .NET Standard 2.1 and
uses the installed Xenocara X11 and desktop OpenGL GLX libraries. No SDL
or native binary is distributed. Render with a desktop OpenGL 3.3 driver.

The host supplies native windows, resizing, fullscreen, pacing, icon/cursor
support, optional XInput2 touch, XKB keyboard and XIM text composition, and
UTF-8 clipboard and per-user storage. Newly reconstructed code has not
been run on an OpenBSD guest; results from the lost build are separate evidence.
