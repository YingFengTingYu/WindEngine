#include <sys/types.h>
#include <sys/audioio.h>
#include <dev/usb/usb.h>
#include <X11/Xlib.h>
#include <X11/extensions/Xrandr.h>
#include <errno.h>
#include <fcntl.h>
#include <stddef.h>
#include <stdio.h>

#define EMIT(key, val) printf(key "=%llu\n", (unsigned long long)(val))
int main(void) {
    EMIT("audio-prinfo", sizeof(audio_prinfo_t));
    EMIT("audio-info", sizeof(audio_info_t));
    EMIT("audio-pause", offsetof(audio_prinfo_t, pause));
    EMIT("audio-record", offsetof(audio_info_t, record));
    EMIT("audio-mode", offsetof(audio_info_t, mode));
    EMIT("audio-setinfo", AUDIO_SETINFO);
    EMIT("uhid-getdesc", USB_GET_REPORT_DESC);
    EMIT("uhid-getid", USB_GET_REPORT_ID);
    EMIT("uhid-open", O_RDONLY | O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC);
    EMIT("again", EAGAIN);
    EMIT("interrupted", EINTR);
    EMIT("xclient", sizeof(XClientMessageEvent));
    EMIT("xbutton", sizeof(XButtonEvent));
    EMIT("rrmode", sizeof(XRRModeInfo));
    EMIT("rrscreen", sizeof(XRRScreenResources));
    EMIT("rroutput", sizeof(XRROutputInfo));
    EMIT("rrcrtc", sizeof(XRRCrtcInfo));
    EMIT("rrmode-flags", offsetof(XRRModeInfo, modeFlags));
    EMIT("rroutput-modes", offsetof(XRROutputInfo, modes));
    EMIT("rrcrtc-mode", offsetof(XRRCrtcInfo, mode));
    return 0;
}
