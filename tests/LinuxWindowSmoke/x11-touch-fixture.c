#include <stddef.h>
#include <X11/Xlib.h>
#include <X11/extensions/XInput2.h>

int check_xi_selection(Display *display, Window window) {
    int count;
    XIEventMask *list = XIGetSelectedEvents(display, window, &count);
    int found = 0;
    for (int i = 0; list && i < count; ++i) {
        XIEventMask e = list[i];
        if (e.deviceid == XIAllMasterDevices && e.mask_len * 8 > XI_TouchEnd &&
            XIMaskIsSet(e.mask, XI_TouchBegin) && XIMaskIsSet(e.mask, XI_TouchUpdate) &&
            XIMaskIsSet(e.mask, XI_TouchEnd)) found = 1;
    }
    if (list) XFree(list);
    return found;
}

void play_xi_contacts(void (*receive)(const XIDeviceEvent *)) {
    XIDeviceEvent e = {.detail = 7, .evtype = XI_TouchBegin, .event_x = 12.25, .event_y = 24.5, .sourceid = 11};
    receive(&e);
    e.sourceid = 12;
    receive(&e); // The other device may reuse the same touch detail.
    e.sourceid = 11;
    e.event_x = 301;
    e.evtype = XI_TouchUpdate;
    receive(&e);
    e.event_x = 320;
    e.evtype = XI_TouchEnd;
    receive(&e);
}
