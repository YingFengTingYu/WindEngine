// Emit the Linux ABI from target C headers. Compare with LinuxAbiSmoke on the same architecture.
#include <stddef.h>
#include <stdio.h>
#include <fcntl.h>
#include <linux/input.h>
#include <poll.h>
#include <X11/Xlib.h>
#include <X11/extensions/Xrandr.h>
#include <X11/extensions/XInput2.h>
#include <X11/Xcursor/Xcursor.h>
#include <wayland-util.h>
#include <wayland-cursor.h>
#include <pulse/sample.h>
#include <pulse/def.h>
#include <pulse/introspect.h>
#include <gio/gio.h>
#define VK_USE_PLATFORM_XLIB_KHR
#define VK_USE_PLATFORM_WAYLAND_KHR
#include <vulkan/vulkan.h>

#define V(k, v) printf("%s=%zu\n", k, (size_t)(v))
#define S(m, t) V(m ".size", sizeof(t)); V(m ".align", _Alignof(t))
#define F(m, t, field, native) V(m "." field, offsetof(t, native))
#define X11_HEAD(m, t) F(m,t,"Type",type); F(m,t,"Serial",serial); F(m,t,"Send",send_event); F(m,t,"Display",display)
#define XK(m, t, detail) \
    S(m,t); F(m,t,"Header",type); F(m,t,"Window",window); F(m,t,"Root",root); F(m,t,"Child",subwindow); \
    F(m,t,"Time",time); F(m,t,"X",x); F(m,t,"Y",y); F(m,t,"RootX",x_root); F(m,t,"RootY",y_root); \
    F(m,t,"State",state); F(m,t,"Detail",detail); F(m,t,"SameScreen",same_screen)
#define CLIP(m, t) S("X11Clipboard+" m,t); F("X11Clipboard+" m,t,"Header",type)
#define CF(m,t,field,native) F("X11Clipboard+" m,t,field,native)
#define VP(m, t) S(m,t); F(m,t,"Type",sType); F(m,t,"Next",pNext); F(m,t,"Flags",flags); F(m,t,"Display",dpy)

int main(void)
{
    V("@XEvent", sizeof(XEvent));
    V("@OpenFlags", O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW);
    V("@UploadEffect", EVIOCSFF);
    V("X11+Header.align", _Alignof(XAnyEvent));
    X11_HEAD("X11+Header", XAnyEvent);
    V("X11+Header.size", offsetof(XAnyEvent, window));
    XK("X11+PointerEvent", XKeyEvent, keycode);
    XK("X11+PointerEvent", XButtonEvent, button);

    S("X11+ConfigureEvent", XConfigureEvent);
    F("X11+ConfigureEvent",XConfigureEvent,"Header",type);
    F("X11+ConfigureEvent",XConfigureEvent,"Event",event);
    F("X11+ConfigureEvent",XConfigureEvent,"Window",window);
    F("X11+ConfigureEvent",XConfigureEvent,"X",x);
    F("X11+ConfigureEvent",XConfigureEvent,"Y",y);
    F("X11+ConfigureEvent",XConfigureEvent,"Width",width);
    F("X11+ConfigureEvent",XConfigureEvent,"Height",height);
    F("X11+ConfigureEvent",XConfigureEvent,"Border",border_width);
    F("X11+ConfigureEvent",XConfigureEvent,"Above",above);
    F("X11+ConfigureEvent",XConfigureEvent,"OverrideRedirect",override_redirect);

    S("X11+ClientEvent", XClientMessageEvent);
    F("X11+ClientEvent",XClientMessageEvent,"Header",type);
    F("X11+ClientEvent",XClientMessageEvent,"Window",window);
    F("X11+ClientEvent",XClientMessageEvent,"Message",message_type);
    F("X11+ClientEvent",XClientMessageEvent,"Format",format);
    F("X11+ClientEvent",XClientMessageEvent,"Data0",data.l[0]);
    F("X11+ClientEvent",XClientMessageEvent,"Data1",data.l[1]);
    F("X11+ClientEvent",XClientMessageEvent,"Data2",data.l[2]);
    F("X11+ClientEvent",XClientMessageEvent,"Data3",data.l[3]);
    F("X11+ClientEvent",XClientMessageEvent,"Data4",data.l[4]);

    CLIP("ClearEvent",XSelectionClearEvent);
    CF("ClearEvent",XSelectionClearEvent,"Window",window);
    CF("ClearEvent",XSelectionClearEvent,"Selection",selection);
    CF("ClearEvent",XSelectionClearEvent,"Time",time);
    CLIP("RequestEvent",XSelectionRequestEvent);
    CF("RequestEvent",XSelectionRequestEvent,"Owner",owner);
    CF("RequestEvent",XSelectionRequestEvent,"Requestor",requestor);
    CF("RequestEvent",XSelectionRequestEvent,"Selection",selection);
    CF("RequestEvent",XSelectionRequestEvent,"Target",target);
    CF("RequestEvent",XSelectionRequestEvent,"Property",property);
    CF("RequestEvent",XSelectionRequestEvent,"Time",time);
    CLIP("NotifyEvent",XSelectionEvent);
    CF("NotifyEvent",XSelectionEvent,"Requestor",requestor);
    CF("NotifyEvent",XSelectionEvent,"Selection",selection);
    CF("NotifyEvent",XSelectionEvent,"Target",target);
    CF("NotifyEvent",XSelectionEvent,"Property",property);
    CF("NotifyEvent",XSelectionEvent,"Time",time);
    CLIP("PropertyEvent",XPropertyEvent);
    CF("PropertyEvent",XPropertyEvent,"Window",window);
    CF("PropertyEvent",XPropertyEvent,"Atom",atom);
    CF("PropertyEvent",XPropertyEvent,"Time",time);
    CF("PropertyEvent",XPropertyEvent,"State",state);

    #define M "X11Touch+EventMask"
    S(M, XIEventMask);
    F(M,XIEventMask,"DeviceId",deviceid); F(M,XIEventMask,"Length",mask_len); F(M,XIEventMask,"Mask",mask);
    #undef M
    #define M "X11Touch+DeviceInfo"
    S(M, XIDeviceInfo);
    F(M,XIDeviceInfo,"Id",deviceid); F(M,XIDeviceInfo,"Name",name); F(M,XIDeviceInfo,"Use",use);
    F(M,XIDeviceInfo,"Attachment",attachment); F(M,XIDeviceInfo,"Enabled",enabled);
    F(M,XIDeviceInfo,"ClassCount",num_classes); F(M,XIDeviceInfo,"Classes",classes);
    #undef M
    #define M "X11Touch+GenericCookie"
    S(M, XGenericEventCookie);
    F(M,XGenericEventCookie,"Header",type); F(M,XGenericEventCookie,"Extension",extension);
    F(M,XGenericEventCookie,"EventType",evtype); F(M,XGenericEventCookie,"Cookie",cookie); F(M,XGenericEventCookie,"Data",data);
    #undef M
    #define M "X11Touch+TouchInfo"
    S(M, XITouchClassInfo);
    F(M,XITouchClassInfo,"Type",type); F(M,XITouchClassInfo,"SourceId",sourceid);
    F(M,XITouchClassInfo,"Mode",mode); F(M,XITouchClassInfo,"Count",num_touches);
    #undef M
    #define M "X11Touch+TouchPrefix"
    V(M ".align", _Alignof(XIDeviceEvent));
    F(M,XIDeviceEvent,"Header",type); F(M,XIDeviceEvent,"Extension",extension); F(M,XIDeviceEvent,"EventType",evtype);
    F(M,XIDeviceEvent,"Time",time); F(M,XIDeviceEvent,"DeviceId",deviceid); F(M,XIDeviceEvent,"SourceId",sourceid);
    F(M,XIDeviceEvent,"Detail",detail); F(M,XIDeviceEvent,"Root",root); F(M,XIDeviceEvent,"Window",event); F(M,XIDeviceEvent,"Child",child);
    F(M,XIDeviceEvent,"RootX",root_x); F(M,XIDeviceEvent,"RootY",root_y); F(M,XIDeviceEvent,"X",event_x); F(M,XIDeviceEvent,"Y",event_y);
    F(M,XIDeviceEvent,"Flags",flags);
    #undef M

    #define M "X11Monitors+MonitorInfo"
    S(M, XRRMonitorInfo);
    F(M,XRRMonitorInfo,"Name",name); F(M,XRRMonitorInfo,"Primary",primary); F(M,XRRMonitorInfo,"Automatic",automatic);
    F(M,XRRMonitorInfo,"OutputCount",noutput); F(M,XRRMonitorInfo,"X",x); F(M,XRRMonitorInfo,"Y",y);
    F(M,XRRMonitorInfo,"Width",width); F(M,XRRMonitorInfo,"Height",height);
    F(M,XRRMonitorInfo,"MillimeterWidth",mwidth); F(M,XRRMonitorInfo,"MillimeterHeight",mheight);
    F(M,XRRMonitorInfo,"Outputs",outputs);
    #undef M

    #define M "X11WindowAppearance+CursorImage"
    S(M, XcursorImage);
    F(M,XcursorImage,"Version",version); F(M,XcursorImage,"Size",size); F(M,XcursorImage,"Width",width);
    F(M,XcursorImage,"Height",height); F(M,XcursorImage,"HotX",xhot); F(M,XcursorImage,"HotY",yhot);
    F(M,XcursorImage,"Delay",delay); F(M,XcursorImage,"Pixels",pixels);
    #undef M

    #define M "X11TextInput+"
    S(M "Styles",XIMStyles);
    F(M "Styles",XIMStyles,"Count",count_styles); F(M "Styles",XIMStyles,"Values",supported_styles);
    S(M "NativePoint",XPoint);
    F(M "NativePoint",XPoint,"X",x); F(M "NativePoint",XPoint,"Y",y);
    S(M "Callback",XIMCallback);
    F(M "Callback",XIMCallback,"User",client_data); F(M "Callback",XIMCallback,"Function",callback);
    S(M "PreeditCallback",XIMCallback);
    F(M "PreeditCallback",XIMCallback,"User",client_data); F(M "PreeditCallback",XIMCallback,"Callback",callback);
    S(M "PreeditText",XIMText);
    F(M "PreeditText",XIMText,"Length",length); F(M "PreeditText",XIMText,"Feedback",feedback);
    F(M "PreeditText",XIMText,"Wide",encoding_is_wchar); F(M "PreeditText",XIMText,"String",string);
    S(M "PreeditDraw",XIMPreeditDrawCallbackStruct);
    F(M "PreeditDraw",XIMPreeditDrawCallbackStruct,"Caret",caret); F(M "PreeditDraw",XIMPreeditDrawCallbackStruct,"First",chg_first);
    F(M "PreeditDraw",XIMPreeditDrawCallbackStruct,"Length",chg_length); F(M "PreeditDraw",XIMPreeditDrawCallbackStruct,"Text",text);
    S(M "CaretMove",XIMPreeditCaretCallbackStruct);
    F(M "CaretMove",XIMPreeditCaretCallbackStruct,"Position",position); F(M "CaretMove",XIMPreeditCaretCallbackStruct,"Direction",direction);
    F(M "CaretMove",XIMPreeditCaretCallbackStruct,"Style",style);
    #undef M

    #define M "WaylandWindow+WlInterface"
    S(M,struct wl_interface);
    F(M,struct wl_interface,"Name",name); F(M,struct wl_interface,"Version",version);
    F(M,struct wl_interface,"RequestCount",method_count); F(M,struct wl_interface,"Requests",methods);
    F(M,struct wl_interface,"EventCount",event_count); F(M,struct wl_interface,"Events",events);
    #undef M
    #define M "WaylandWindow+"
    S(M "WlMessage",struct wl_message);
    F(M "WlMessage",struct wl_message,"Name",name); F(M "WlMessage",struct wl_message,"Signature",signature); F(M "WlMessage",struct wl_message,"Types",types);
    S(M "WlArray",struct wl_array);
    F(M "WlArray",struct wl_array,"Size",size); F(M "WlArray",struct wl_array,"Capacity",alloc); F(M "WlArray",struct wl_array,"Data",data);
    S(M "PollFd",struct pollfd);
    F(M "PollFd",struct pollfd,"Fd",fd); F(M "PollFd",struct pollfd,"Events",events); F(M "PollFd",struct pollfd,"Returned",revents);
    S(M "CursorImage",struct wl_cursor_image);
    F(M "CursorImage",struct wl_cursor_image,"Width",width); F(M "CursorImage",struct wl_cursor_image,"Height",height);
    F(M "CursorImage",struct wl_cursor_image,"HotX",hotspot_x); F(M "CursorImage",struct wl_cursor_image,"HotY",hotspot_y); F(M "CursorImage",struct wl_cursor_image,"Delay",delay);
    S(M "Cursor",struct wl_cursor);
    F(M "Cursor",struct wl_cursor,"ImageCount",image_count); F(M "Cursor",struct wl_cursor,"Images",images); F(M "Cursor",struct wl_cursor,"Name",name);
    #undef M

    #define M "X11GraphicsSession+XlibVulkanSurface+CreateInfo"
    VP(M,VkXlibSurfaceCreateInfoKHR);
    F(M,VkXlibSurfaceCreateInfoKHR,"Window",window);
    #undef M
    #define M "WaylandGraphicsSession+VulkanSurface+CreateInfo"
    S(M,VkWaylandSurfaceCreateInfoKHR);
    F(M,VkWaylandSurfaceCreateInfoKHR,"Type",sType); F(M,VkWaylandSurfaceCreateInfoKHR,"Next",pNext);
    F(M,VkWaylandSurfaceCreateInfoKHR,"Flags",flags); F(M,VkWaylandSurfaceCreateInfoKHR,"Display",display);
    F(M,VkWaylandSurfaceCreateInfoKHR,"Surface",surface);
    #undef M

    #define M "AtSpiNative+VTable"
    S(M,GDBusInterfaceVTable);
    F(M,GDBusInterfaceVTable,"Method",method_call);
    F(M,GDBusInterfaceVTable,"GetProperty",get_property);
    F(M,GDBusInterfaceVTable,"SetProperty",set_property);
    F(M,GDBusInterfaceVTable,"pad0",padding[0]);
    F(M,GDBusInterfaceVTable,"pad1",padding[1]);
    F(M,GDBusInterfaceVTable,"pad2",padding[2]);
    F(M,GDBusInterfaceVTable,"pad3",padding[3]);
    F(M,GDBusInterfaceVTable,"pad4",padding[4]);
    F(M,GDBusInterfaceVTable,"pad5",padding[5]);
    F(M,GDBusInterfaceVTable,"pad6",padding[6]);
    F(M,GDBusInterfaceVTable,"pad7",padding[7]);
    #undef M

    #define M "PulsePlayback+"
    S(M "SampleSpec",pa_sample_spec);
    F(M "SampleSpec",pa_sample_spec,"Format",format); F(M "SampleSpec",pa_sample_spec,"Rate",rate); F(M "SampleSpec",pa_sample_spec,"Channels",channels);
    F(M "ServerInfoPrefix",pa_server_info,"DefaultSinkName",default_sink_name);
    S(M "BufferAttr",pa_buffer_attr);
    F(M "BufferAttr",pa_buffer_attr,"MaxLength",maxlength); F(M "BufferAttr",pa_buffer_attr,"TargetLength",tlength);
    F(M "BufferAttr",pa_buffer_attr,"Prebuffer",prebuf); F(M "BufferAttr",pa_buffer_attr,"MinimumRequest",minreq);
    F(M "BufferAttr",pa_buffer_attr,"FragmentSize",fragsize);
    #undef M

    #define M "EvdevGamepads+InputId"
    S(M,struct input_id);
    F(M,struct input_id,"Bus",bustype); F(M,struct input_id,"Vendor",vendor); F(M,struct input_id,"Product",product); F(M,struct input_id,"Version",version);
    #undef M
    #define M "EvdevGamepads+InputEvent"
    S(M,struct input_event);
    F(M,struct input_event,"Seconds",input_event_sec); F(M,struct input_event,"Microseconds",input_event_usec);
    F(M,struct input_event,"Type",type); F(M,struct input_event,"Code",code); F(M,struct input_event,"Value",value);
    #undef M
    S("EvdevAxis",struct input_absinfo);
    F("EvdevAxis",struct input_absinfo,"Value",value); F("EvdevAxis",struct input_absinfo,"Minimum",minimum);
    F("EvdevAxis",struct input_absinfo,"Maximum",maximum); F("EvdevAxis",struct input_absinfo,"Fuzz",fuzz);
    F("EvdevAxis",struct input_absinfo,"Flat",flat); F("EvdevAxis",struct input_absinfo,"Resolution",resolution);
    #define M "EvdevGamepads+FfEffect"
    S(M,struct ff_effect);
    F(M,struct ff_effect,"Type",type); F(M,struct ff_effect,"Id",id); F(M,struct ff_effect,"Direction",direction);
    F(M,struct ff_effect,"TriggerButton",trigger.button); F(M,struct ff_effect,"TriggerInterval",trigger.interval);
    F(M,struct ff_effect,"Milliseconds",replay.length); F(M,struct ff_effect,"Delay",replay.delay); F(M,struct ff_effect,"Data",u);
    V("EvdevGamepads+FfEffectData.size",sizeof(((struct ff_effect *)0)->u));
    V("EvdevGamepads+FfEffectData.align",__alignof__(((struct ff_effect *)0)->u));
    V("EvdevGamepads+FfEffectData.Strong",offsetof(struct ff_effect,u.rumble.strong_magnitude)-offsetof(struct ff_effect,u));
    V("EvdevGamepads+FfEffectData.Weak",offsetof(struct ff_effect,u.rumble.weak_magnitude)-offsetof(struct ff_effect,u));
    #undef M
    #define M "EvdevGamepads+FfPeriodicEffect"
    S(M,struct ff_periodic_effect);
    F(M,struct ff_periodic_effect,"Waveform",waveform); F(M,struct ff_periodic_effect,"Period",period);
    F(M,struct ff_periodic_effect,"Magnitude",magnitude); F(M,struct ff_periodic_effect,"Offset",offset);
    F(M,struct ff_periodic_effect,"Phase",phase); F(M,struct ff_periodic_effect,"AttackLength",envelope.attack_length);
    F(M,struct ff_periodic_effect,"AttackLevel",envelope.attack_level); F(M,struct ff_periodic_effect,"FadeLength",envelope.fade_length);
    F(M,struct ff_periodic_effect,"FadeLevel",envelope.fade_level); F(M,struct ff_periodic_effect,"CustomLength",custom_len);
    F(M,struct ff_periodic_effect,"CustomData",custom_data);
    return 0;
}
