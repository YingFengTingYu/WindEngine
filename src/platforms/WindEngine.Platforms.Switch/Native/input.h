#pragma once
#include <stdint.h>

// Shared with SwitchNative.InputSnapshot. Fixed-width fields keep the AOT ABI explicit.
typedef struct
{
    uint64_t buttons;
    int32_t connected, device_id, left_x, left_y, right_x, right_y;
    int32_t touch_count, touches[16 * 3];
    uint64_t keyboard_sampling_number, keyboard_keys[4], keyboard_modifiers;
    uint64_t mouse_sampling_number;
    int32_t mouse_connected, mouse_x, mouse_y;
    uint32_t mouse_buttons;
    int32_t mouse_wheel_value;
    uint32_t controller_style;
    int32_t mouse_horizontal_wheel_value;
} WindInputSnapshot;

void wind_nx_input_init(void);
void wind_nx_input_poll(WindInputSnapshot *state, int active);
void wind_nx_input_poll_additional(WindInputSnapshot *state, int active, int slot);
void wind_nx_input_reset(void);
void wind_nx_input_exit(void);
int wind_nx_read_device_gravity(float *x, float *y, float *z, uint64_t *sampling_number);
void wind_nx_stop_device_gravity(void);
uint32_t wind_nx_set_motors(int device_id, int milliseconds, float low, float high);
uint32_t wind_nx_vibrate(int device_id, int milliseconds);
