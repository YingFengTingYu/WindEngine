// Fixed C ABI. No Haiku SDK layouts, C++ objects or STL types cross this boundary.
#ifndef WINDENGINE_HAIKU_HOST_H
#define WINDENGINE_HAIKU_HOST_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct wind_event {
    int32_t kind, key, buttons, count;
    float x, y, vertical, horizontal;
    uint8_t utf8[64];
} wind_event;

typedef struct wind_joystick wind_joystick;

typedef struct wind_haiku_v1 {
    uint32_t version, size;
    int32_t (*open)(const char*, int32_t, int32_t);
    int32_t (*poll)(wind_event*);
    int32_t (*status)(int32_t*, int32_t*, int32_t*, int32_t*);
    int32_t (*lock_gl)(void);
    void (*unlock_gl)(void);
    void (*swap)(void);
    void* (*proc)(const char*);
    void (*resize)(int32_t, int32_t);
    void (*fullscreen)(int32_t);
    int32_t (*read_clipboard)(char*, int32_t);
    int32_t (*write_clipboard)(const char*, int32_t);
    void (*set_cursor)(int32_t);
    void* (*window)(void);
    int32_t (*audio)(int32_t, int16_t*, int32_t);
    int32_t (*directory)(int32_t, char*, int32_t);
    /* Optional, append-only ABI 1 capabilities. Check size before using. */
    int32_t (*begin_file_panel)(int32_t, const char*);
    int32_t (*read_file_panel)(int32_t, char*, int32_t);
    int32_t (*desktop_action)(int32_t, const char*, const char*);
    int32_t (*notify)(const char*, const char*, const char*, const char*);
    int32_t (*read_joysticks)(wind_joystick*, int32_t);
    int32_t (*microphone)(int32_t, int16_t*, int32_t);
    int32_t (*set_custom_cursor)(const uint8_t*, int32_t, int32_t, int32_t, int32_t);
    void (*set_ime)(int32_t, int32_t, int32_t, int32_t, int32_t);
    int32_t (*read_ime)(char*, int32_t);
    int32_t (*has_retrace)(void);
    void (*swap_synced)(void);
} wind_haiku_v1;
#ifdef __cplusplus
}
#endif
#endif
