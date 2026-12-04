#include <switch.h>
#include <stddef.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>
#include "input.h"

_Static_assert(sizeof(WindInputSnapshot) == 320, "InputSnapshot ABI size");
_Static_assert(offsetof(WindInputSnapshot, keyboard_keys) == 240, "InputSnapshot keyboard ABI");
_Static_assert(offsetof(WindInputSnapshot, mouse_wheel_value) == 304, "InputSnapshot mouse ABI");
_Static_assert(offsetof(WindInputSnapshot, controller_style) == 308, "InputSnapshot controller style ABI");

static PadState handheld_pad, player_pad, additional_pads[3];
static HidSixAxisSensorHandle handheld_motion;
static bool handheld_motion_started;
static Mutex vibration_mutex;
static Thread vibration_thread;
static bool vibration_thread_started, vibration_exit, input_active;
static int current_device = -1;
static u32 current_style;
static u64 vibration_deadline, vibration_revision, previous_mouse_sample;
static u32 mouse_wheel_value;
static u32 mouse_horizontal_wheel_value;
static bool mouse_sample_initialized;
static bool input_diagnostics, keyboard_seen;
static u32 previous_key_count;

static void log_result(const char *stage, Result result)
{
    char text[128];
    int length = snprintf(text, sizeof(text), "[WIND-NX] %s=%u\n", stage, result);
    if (length > 0 && length < (int)sizeof(text))
    {
        svcOutputDebugString(text, length);
    }
}

typedef struct
{
    int device_id;
    u32 style;
    u64 deadline, revision;
    bool active, exit;
} VibrationRequest;

// 共享锁只保护请求；震动句柄及所有 HID 输出均由后台线程独占。
static VibrationRequest read_vibration_request(void)
{
    mutexLock(&vibration_mutex);
    VibrationRequest request = {.device_id = current_device,
                                .style = current_style,
                                .deadline = vibration_deadline,
                                .revision = vibration_revision,
                                .active = input_active,
                                .exit = vibration_exit};
    mutexUnlock(&vibration_mutex);
    return request;
}

static void cancel_vibration_request(u64 revision)
{
    mutexLock(&vibration_mutex);
    if (vibration_revision == revision && vibration_deadline)
    {
        vibration_deadline = 0;
        vibration_revision++;
    }
    mutexUnlock(&vibration_mutex);
}

static bool vibration_request_is_current(const VibrationRequest *request)
{
    bool focused = appletGetFocusState() == AppletFocusState_InFocus;
    mutexLock(&vibration_mutex);
    if (vibration_revision == request->revision && vibration_deadline &&
        (!focused || vibration_deadline <= armGetSystemTick()))
    {
        vibration_deadline = 0;
        vibration_revision++;
    }
    bool current = !vibration_exit && input_active && focused && vibration_revision == request->revision &&
                   vibration_deadline > armGetSystemTick();
    mutexUnlock(&vibration_mutex);
    return current;
}

static void stop_vibration(HidVibrationDeviceHandle *handles, int count, bool *running)
{
    if (!*running)
    {
        return;
    }
    *running = false;
    const HidVibrationValue silence = {0.0f, 160.0f, 0.0f, 320.0f};
    for (int i = 0; i < count; i++)
    {
        Result result = hidSendVibrationValue(handles[i], &silence);
        if (R_FAILED(result))
        {
            log_result("vibration.stop.error", result);
        }
    }
}

static void vibration_worker(void *argument)
{
    (void)argument;
    HidVibrationDeviceHandle handles[2] = {0};
    int handle_count = 0, handle_device = -1;
    u32 handle_style = 0;
    u64 applied_revision = 0;
    bool running = false;
    for (;;)
    {
        VibrationRequest request = read_vibration_request();
        bool wanted = !request.exit && request.active && request.device_id >= 0 &&
                      request.deadline > armGetSystemTick() && appletGetFocusState() == AppletFocusState_InFocus;
        if (!wanted)
        {
            cancel_vibration_request(request.revision);
        }
        if (!wanted || applied_revision != request.revision)
        {
            stop_vibration(handles, handle_count, &running);
        }
        if (request.exit)
        {
            return;
        }

        if (wanted && applied_revision != request.revision && vibration_request_is_current(&request))
        {
            if (handle_device != request.device_id || handle_style != request.style)
            {
                handle_count = 0;
                handle_device = request.device_id;
                handle_style = request.style;
            }
            Result result = 0;
            if (!handle_count)
            {
                int count = request.style & (HidNpadStyleTag_NpadJoyLeft | HidNpadStyleTag_NpadJoyRight) ? 1 : 2;
                result = hidInitializeVibrationDevices(handles, count, (HidNpadIdType)request.device_id,
                                                       (HidNpadStyleTag)request.style);
                if (R_SUCCEEDED(result))
                {
                    handle_count = count;
                }
            }
            const HidVibrationValue value = {0.3f, 160.0f, 0.3f, 320.0f};
            // 初始化或上一只马达的 IPC 可能很慢；每次输出前重新核对代次、焦点和截止时间。
            for (int i = 0; R_SUCCEEDED(result) && i < handle_count; i++)
            {
                if (!vibration_request_is_current(&request))
                {
                    break;
                }
                running = true; // 失败也可能已发送部分数据，仍需尝试停止。
                result = hidSendVibrationValue(handles[i], &value);
            }
            if (R_FAILED(result) || !vibration_request_is_current(&request))
            {
                if (R_FAILED(result))
                {
                    log_result("vibration.error", result);
                }
                cancel_vibration_request(request.revision);
                stop_vibration(handles, handle_count, &running);
            }
            else
            {
                applied_revision = request.revision;
            }
        }
        svcSleepThread(10000000); // A blocked renderer or system applet cannot prolong the effect.
    }
}

void wind_nx_input_init(void)
{
    input_diagnostics = access("diagnostics.flag", F_OK) == 0;
    padConfigureInput(4, HidNpadStyleSet_NpadStandard);
    padInitialize(&handheld_pad, HidNpadIdType_Handheld);
    padInitialize(&player_pad, HidNpadIdType_No1);
    padInitialize(&additional_pads[0], HidNpadIdType_No2);
    padInitialize(&additional_pads[1], HidNpadIdType_No3);
    padInitialize(&additional_pads[2], HidNpadIdType_No4);
    hidInitializeTouchScreen();
    hidInitializeKeyboard();
    hidInitializeMouse();
    Result result = threadCreate(&vibration_thread, vibration_worker, NULL, NULL, 0x4000, 0x2c, -2);
    if (R_SUCCEEDED(result))
    {
        result = threadStart(&vibration_thread);
        if (R_SUCCEEDED(result))
        {
            mutexLock(&vibration_mutex);
            vibration_thread_started = true;
            mutexUnlock(&vibration_mutex);
        }
        else
        {
            threadClose(&vibration_thread);
        }
    }
    log_result("vibration.worker.init", result);
}

static void update_vibration_device(int device_id, u32 style, bool active)
{
    mutexLock(&vibration_mutex);
    if (input_active != active || current_device != device_id || current_style != style)
    {
        vibration_deadline = 0;
        vibration_revision++;
    }
    input_active = active;
    current_device = device_id;
    current_style = style;
    mutexUnlock(&vibration_mutex);
}

static void poll_mouse(WindInputSnapshot *state, bool active)
{
    state->mouse_wheel_value = (int32_t)mouse_wheel_value;
    state->mouse_horizontal_wheel_value = (int32_t)mouse_horizontal_wheel_value;
    HidMouseState history[17];
    size_t count = hidGetMouseStates(history, 17);
    if (count == 0)
    {
        mouse_sample_initialized = false;
        return;
    }
    const HidMouseState *latest = &history[0];
    state->mouse_sampling_number = latest->sampling_number;
    state->mouse_connected = (latest->attributes & HidMouseAttribute_IsConnected) != 0;
    if (active && state->mouse_connected)
    {
        state->mouse_x = latest->x;
        state->mouse_y = latest->y;
        state->mouse_buttons = latest->buttons;
        if (mouse_sample_initialized)
        {
            for (size_t i = 0; i < count; i++)
            {
                if (history[i].sampling_number <= previous_mouse_sample)
                {
                    break;
                }
                // The shared-memory wheel is a delta. Accumulate each sample only once.
                mouse_horizontal_wheel_value += (u32)history[i].wheel_delta_x * 120u;
                mouse_wheel_value += (u32)history[i].wheel_delta_y * 120u;
            }
        }
    }
    previous_mouse_sample = latest->sampling_number;
    mouse_sample_initialized = true;
    state->mouse_wheel_value = (int32_t)mouse_wheel_value;
    state->mouse_horizontal_wheel_value = (int32_t)mouse_horizontal_wheel_value;
}

void wind_nx_input_poll(WindInputSnapshot *state, int active)
{
    memset(state, 0, sizeof(*state));
    padUpdate(&handheld_pad);
    padUpdate(&player_pad);
    // Do not merge two devices' buttons and then send feedback to only one of them.
    PadState *pad = padIsConnected(&player_pad) ? &player_pad : &handheld_pad;
    int connected = padIsConnected(pad);
    int device_id = pad == &handheld_pad ? HidNpadIdType_Handheld : HidNpadIdType_No1;
    u32 style = connected ? padGetStyleSet(pad) : 0;
    update_vibration_device(connected ? device_id : -1, style, active != 0);
    poll_mouse(state, active != 0);
    if (!active)
    {
        return;
    }
    state->connected = connected;
    state->device_id = device_id;
    state->buttons = padGetButtons(pad);
    state->controller_style = style;
    HidAnalogStickState left = padGetStickPos(pad, 0), right = padGetStickPos(pad, 1);
    state->left_x = left.x;
    state->left_y = left.y;
    state->right_x = right.x;
    state->right_y = right.y;
    HidTouchScreenState touch = {0};
    if (hidGetTouchScreenStates(&touch, 1))
    {
        state->touch_count = touch.count < 16 ? touch.count : 16;
        for (int i = 0; i < state->touch_count; i++)
        {
            state->touches[i * 3] = touch.touches[i].finger_id;
            state->touches[i * 3 + 1] = touch.touches[i].x;
            state->touches[i * 3 + 2] = touch.touches[i].y;
        }
    }
    HidKeyboardState keyboard = {0};
    if (hidGetKeyboardStates(&keyboard, 1))
    {
        state->keyboard_sampling_number = keyboard.sampling_number;
        memcpy(state->keyboard_keys, keyboard.keys, sizeof(state->keyboard_keys));
        state->keyboard_modifiers = keyboard.modifiers;
        if (input_diagnostics)
        {
            u32 key_count = 0;
            for (int i = 0; i < 4; i++)
            {
                key_count += __builtin_popcountll(keyboard.keys[i]);
            }
            if (!keyboard_seen || key_count != previous_key_count)
            {
                log_result("keyboard.active_keys", key_count);
                previous_key_count = key_count;
                keyboard_seen = true;
            }
        }
    }
}

void wind_nx_input_poll_additional(WindInputSnapshot *state, int active, int slot)
{
    memset(state, 0, sizeof(*state));
    if (slot < 1 || slot > 3) return;
    PadState *pad = &additional_pads[slot - 1];
    padUpdate(pad);
    if (!active || !padIsConnected(pad))
    {
        return;
    }
    state->connected = 1;
    state->device_id = HidNpadIdType_No1 + slot;
    state->buttons = padGetButtons(pad);
    state->controller_style = padGetStyleSet(pad);
    HidAnalogStickState left = padGetStickPos(pad, 0), right = padGetStickPos(pad, 1);
    state->left_x = left.x;
    state->left_y = left.y;
    state->right_x = right.x;
    state->right_y = right.y;
}

void wind_nx_stop_device_gravity(void)
{
    if (!handheld_motion_started) return;
    hidStopSixAxisSensor(handheld_motion);
    handheld_motion_started = false;
}

int wind_nx_read_device_gravity(float *x, float *y, float *z, uint64_t *sampling_number)
{
    // The Handheld Npad slot follows the integrated screen. Wireless pads use other slots.
    if (appletGetOperationMode() != AppletOperationMode_Handheld ||
        !padIsConnected(&handheld_pad) || !(padGetStyleSet(&handheld_pad) & HidNpadStyleTag_NpadHandheld))
    {
        wind_nx_stop_device_gravity();
        return 0;
    }
    if (!handheld_motion_started)
    {
        if (R_FAILED(hidGetSixAxisSensorHandles(&handheld_motion, 1, HidNpadIdType_Handheld, HidNpadStyleTag_NpadHandheld)) ||
            R_FAILED(hidStartSixAxisSensor(handheld_motion))) return 0;
        handheld_motion_started = true;
    }

    HidSixAxisSensorState state;
    if (hidGetSixAxisSensorStates(handheld_motion, &state, 1) == 0 ||
        !(state.attributes & HidSixAxisSensorAttribute_IsConnected)) return 0;
    *x = state.acceleration.x;
    *y = state.acceleration.y;
    *z = state.acceleration.z;
    *sampling_number = state.sampling_number;
    return 1;
}

void wind_nx_input_reset(void)
{
    wind_nx_stop_device_gravity();
    mutexLock(&vibration_mutex);
    input_active = false;
    vibration_deadline = 0;
    vibration_revision++;
    mutexUnlock(&vibration_mutex);
    // The next sample establishes a baseline instead of replaying wheel events from an applet.
    mouse_sample_initialized = false;
}

uint32_t wind_nx_vibrate(int device_id, int milliseconds)
{
    if (milliseconds > 5000)
    {
        milliseconds = 5000;
    }
    mutexLock(&vibration_mutex);
    if (device_id == current_device && vibration_thread_started && !vibration_exit)
    {
        vibration_deadline =
            milliseconds > 0 && input_active ? armGetSystemTick() + armNsToTicks((u64)milliseconds * 1000000) : 0;
        vibration_revision++;
    }
    mutexUnlock(&vibration_mutex);
    // 保留 ABI；成功只代表请求处理完成，实际设备错误由后台线程记录。
    return 0;
}

void wind_nx_input_exit(void)
{
    wind_nx_input_reset();
    mutexLock(&vibration_mutex);
    bool started = vibration_thread_started;
    vibration_exit = true;
    mutexUnlock(&vibration_mutex);
    if (started)
    {
        threadWaitForExit(&vibration_thread);
        threadClose(&vibration_thread);
        mutexLock(&vibration_mutex);
        vibration_thread_started = false;
        mutexUnlock(&vibration_mutex);
    }
}
