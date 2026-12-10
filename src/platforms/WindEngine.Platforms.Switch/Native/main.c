#include <switch.h>
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GL/glcorearb.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <sys/stat.h>
#include <errno.h>
#include "input.h"

// NativeAOT/BCL workers live until process exit. Returning to hbloader would
// unmap this NRO while those threads still exist. Let libnx request application
// exit after normal cleanup, so Horizon terminates the whole process.
u32 __nx_applet_exit_mode = 1;

enum
{
    WIDTH = 1280,
    HEIGHT = 720
};
static EGLDisplay display = EGL_NO_DISPLAY;
static EGLSurface surface = EGL_NO_SURFACE;
static EGLContext context = EGL_NO_CONTEXT;
static int diagnostics;
static void log_result(const char *stage, uint32_t result);


static void log_result(const char *stage, uint32_t result)
{
    char text[160];
    int size = snprintf(text, sizeof(text), "[WIND-NX] %s=%u\n", stage, result);
    if (size > 0 && (size_t)size < sizeof(text))
        svcOutputDebugString(text, size);
}

void wind_nx_gl_close(void)
{
    if (display != EGL_NO_DISPLAY)
    {
        eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
        if (context != EGL_NO_CONTEXT)
        {
            eglDestroyContext(display, context);
        }
        if (surface != EGL_NO_SURFACE)
        {
            eglDestroySurface(display, surface);
        }
        eglTerminate(display);
    }
    context = EGL_NO_CONTEXT;
    surface = EGL_NO_SURFACE;
    display = EGL_NO_DISPLAY;
}

static bool open_graphics(void)
{
    NWindow *window = nwindowGetDefault();
    Result result = nwindowSetDimensions(window, WIDTH, HEIGHT);
    if (R_FAILED(result))
    {
        log_result("window.error", result);
        return false;
    }
    display = eglGetDisplay(EGL_DEFAULT_DISPLAY);
    if (display == EGL_NO_DISPLAY || !eglInitialize(display, NULL, NULL) || !eglBindAPI(EGL_OPENGL_API))
    {
        return false;
    }
    const EGLint attributes[] = {EGL_SURFACE_TYPE,
                                 EGL_WINDOW_BIT,
                                 EGL_RENDERABLE_TYPE,
                                 EGL_OPENGL_BIT,
                                 EGL_RED_SIZE,
                                 8,
                                 EGL_GREEN_SIZE,
                                 8,
                                 EGL_BLUE_SIZE,
                                 8,
                                 EGL_ALPHA_SIZE,
                                 8,
                                 EGL_DEPTH_SIZE,
                                 24,
                                 EGL_STENCIL_SIZE,
                                 0,
                                 EGL_NONE};
    EGLConfig config;
    EGLint count = 0;
    if (!eglChooseConfig(display, attributes, &config, 1, &count) || count != 1)
    {
        return false;
    }
    surface = eglCreateWindowSurface(display, config, window, NULL);
    if (surface == EGL_NO_SURFACE)
    {
        return false;
    }
    EGLint context_attributes[] = {EGL_CONTEXT_OPENGL_PROFILE_MASK_KHR,
                                         EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT_KHR,
                                         EGL_CONTEXT_MAJOR_VERSION_KHR,
                                         4,
                                         EGL_CONTEXT_MINOR_VERSION_KHR,
                                         3,
                                         EGL_NONE};
    context = eglCreateContext(display, config, EGL_NO_CONTEXT, context_attributes);
    if (context == EGL_NO_CONTEXT)
    {
        context_attributes[3] = 3;
        context_attributes[5] = 2;
        context = eglCreateContext(display, config, EGL_NO_CONTEXT, context_attributes);
    }
    if (context == EGL_NO_CONTEXT || !eglMakeCurrent(display, surface, surface, context))
    {
        return false;
    }
    return eglSwapInterval(display, 1) == EGL_TRUE;
}

int wind_nx_gl_init(void)
{
    if (open_graphics())
    {
        log_result("egl.ready", 1);
        return 1;
    }
    log_result("egl.error", eglGetError());
    wind_nx_gl_close();
    return 0;
}

int wind_nx_poll(WindInputSnapshot *state, int *active)
{
    memset(state, 0, sizeof(*state));
    if (!appletMainLoop())
    {
        return 0;
    }
    *active = appletGetFocusState() == AppletFocusState_InFocus;
    wind_nx_input_poll(state, *active);
    if (diagnostics)
    {
        static uint64_t previous_buttons = UINT64_MAX;
        static int previous_connected = -1;
        if (previous_buttons != state->buttons || previous_connected != state->connected)
        {
            log_result("hid.connected", state->connected);
            log_result("hid.buttons", (uint32_t)state->buttons);
            previous_buttons = state->buttons;
            previous_connected = state->connected;
        }
    }
    return 1;
}

uint32_t wind_nx_keyboard(const char *initial, int max_length, char *output, int capacity, int multiline, int secure)
{
    wind_nx_input_reset();
    SwkbdConfig keyboard;
    Result result = swkbdCreate(&keyboard, 0);
    if (R_FAILED(result))
    {
        log_result("keyboard.create.error", result);
        return result;
    }
    swkbdConfigMakePresetDefault(&keyboard);
    // The Normal mode does not expose the complete CJK language selection.
    swkbdConfigSetType(&keyboard, SwkbdType_All);
    swkbdConfigSetReturnButtonFlag(&keyboard, multiline != 0);
    swkbdConfigSetPasswordFlag(&keyboard, secure != 0);
    swkbdConfigSetInitialText(&keyboard, initial);
    swkbdConfigSetStringLenMax(&keyboard, max_length);
    swkbdConfigSetStringLenMin(&keyboard, 0);
    result = swkbdShow(&keyboard, output, capacity);
    swkbdClose(&keyboard);
    wind_nx_input_reset();
    log_result("keyboard.result", result);
    return result;
}

void *wind_nx_gl_proc(const char *name)
{
    return (void *)eglGetProcAddress(name);
}
int wind_nx_present(void)
{
    return eglSwapBuffers(display, surface) == EGL_TRUE;
}
int wind_nx_diagnostics(void)
{
    return diagnostics;
}

extern int wind_switch_main(void);
extern void SystemNative_LibnxQuiesceSocketEvents(void);
extern uint32_t wind_nx_show_error(const char *message, const char *details);
int main(int argc, char **argv)
{
    (void)argc;
    (void)argv;
    if (appletGetAppletType() != AppletType_Application)
    {
        wind_nx_show_error("This application requires full application mode.",
                           "Hold R while launching a game to open hbmenu, then launch this application.");
        return 1;
    }
    Result resources = romfsInit();
    if (R_FAILED(resources))
    {
        wind_nx_show_error("Could not mount application resources.", "The application package must contain its RomFS.");
        return 1;
    }
    bool network_ready = R_SUCCEEDED(socketInitializeDefault());
    wind_nx_input_init();
    Result result = appletSetFocusHandlingMode(AppletFocusHandlingMode_NoSuspend);
    bool exit_locked = R_SUCCEEDED(result) && R_SUCCEEDED(appletLockExit());
    int code = exit_locked ? wind_switch_main() : 2;
    wind_nx_gl_close();
    wind_nx_input_exit();
    if (exit_locked)
        appletUnlockExit();
    if (network_ready)
    {
        SystemNative_LibnxQuiesceSocketEvents();
        socketExit();
    }
    romfsExit();
    return code;
}
