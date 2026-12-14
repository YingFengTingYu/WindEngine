#include <stddef.h>
#include <stdio.h>
#include <poll.h>
#include <X11/Xlib.h>
#include <X11/Xutil.h>
#include <sndio.h>
#define SIZE(native, managed) printf("%s=%zu\n", #managed, sizeof(native))
#define FIELD(native, field, managed, name) printf("%s.%s=%zu\n", #managed, #name, offsetof(native, field))
int main(void) {
    SIZE(XVisualInfo, VisualInfo);
    FIELD(XVisualInfo, visualid, VisualInfo, Id);
    FIELD(XVisualInfo, red_mask, VisualInfo, RedMask);
    SIZE(XSetWindowAttributes, WindowAttributes);
    FIELD(XSetWindowAttributes, event_mask, WindowAttributes, EventMask);
    FIELD(XSetWindowAttributes, colormap, WindowAttributes, Colormap);
    SIZE(XWindowAttributes, WindowInfo);
    FIELD(XWindowAttributes, visual, WindowInfo, Visual);
    FIELD(XWindowAttributes, screen, WindowInfo, Screen);
    SIZE(struct sio_par, Parameters);
    FIELD(struct sio_par, rchan, Parameters, RecordChannels);
    FIELD(struct sio_par, appbufsz, Parameters, AppBuffer);
    SIZE(struct pollfd, PollDescriptor);
    FIELD(struct pollfd, revents, PollDescriptor, Returned);
    return 0;
}
