#import <GameController/GameController.h>
#include <stdint.h>
#include <string.h>

// SDK 9.3 没有声明此属性；仅补充方法签名，调用前仍需检查运行时支持。
@interface GCController (LegacyProductCategory)
- (NSString *)productCategory;
@end

// Legacy SDK headers predate these optional selectors.
@interface GCExtendedGamepad (WindOptionalThumbstickButtons)
- (GCControllerButtonInput *)leftThumbstickButton;
- (GCControllerButtonInput *)rightThumbstickButton;
@end

// Fixed-width fields keep this ABI identical on ARMv7 and ARM64.
typedef struct
{
    int32_t deviceId;
    uint32_t buttons;
    float leftX, leftY, leftTrigger, rightTrigger, rightX, rightY;
    int32_t nintendoLayout;
    int32_t type; // WindEngine.Input.InputGamePadType: Xbox, Steam, PlayStation, Switch, left, right.
} LegacyGamepadState;

_Static_assert(sizeof(LegacyGamepadState) == 40, "Gamepad ABI size");

// Polling, reset and the default GameController callbacks run on the main thread.
static GCController *selectedControllers[4];
static NSMutableDictionary *deviceIds;
static int32_t generation;
static BOOL pausePending[4];
static BOOL pauseWasReported[4];
extern void WindLegacy_SetGamepadIdleTimerDisabled(int disabled);

static uint32_t ReadButtons(GCControllerDirectionPad *dpad, GCControllerButtonInput *a, GCControllerButtonInput *b,
                            GCControllerButtonInput *x, GCControllerButtonInput *y,
                            GCControllerButtonInput *leftShoulder, GCControllerButtonInput *rightShoulder)
{
    // Values match WindEngine.Input.InputGamePadButtons.
    return (dpad.up.isPressed ? 0x0001 : 0) | (dpad.down.isPressed ? 0x0002 : 0) | (dpad.left.isPressed ? 0x0004 : 0) |
           (dpad.right.isPressed ? 0x0008 : 0) | (leftShoulder.isPressed ? 0x0100 : 0) |
           (rightShoulder.isPressed ? 0x0200 : 0) | (a.isPressed ? 0x1000 : 0) | (b.isPressed ? 0x2000 : 0) |
           (x.isPressed ? 0x4000 : 0) | (y.isPressed ? 0x8000 : 0);
}

void WindLegacy_ResetGamepad(void)
{
    for (int slot = 0; slot < 4; slot++)
    {
        selectedControllers[slot].controllerPausedHandler = nil;
        selectedControllers[slot] = nil;
        pausePending[slot] = pauseWasReported[slot] = NO;
    }
    WindLegacy_SetGamepadIdleTimerDisabled(0);
}

int32_t WindLegacy_GetGamepadStateForPlayer(int32_t slot, LegacyGamepadState *state)
{
    @autoreleasepool
    {
        memset(state, 0, sizeof(*state));
        if (slot < 0 || slot >= 4)
        {
            return 0;
        }
        GCController *selected = nil;
        for (GCController *controller in [GCController controllers])
        {
            BOOL taken = NO;
            for (int other = 0; other < slot; other++)
                if (selectedControllers[other] == controller) taken = YES;
            if ((!controller.extendedGamepad && !controller.gamepad) || taken)
            {
                continue;
            }
            if (!selected || controller == selectedControllers[slot])
            {
                selected = controller;
            }
            if (controller == selectedControllers[slot])
            {
                break;
            }
        }
        if (selected != selectedControllers[slot])
        {
            BOOL stillAssigned = NO;
            for (int other = 0; other < 4; other++)
                if (other != slot && selectedControllers[other] == selectedControllers[slot]) stillAssigned = YES;
            if (!stillAssigned)
            {
                selectedControllers[slot].controllerPausedHandler = nil;
            }
            pausePending[slot] = pauseWasReported[slot] = NO;
            selectedControllers[slot] = selected;
            if (selected)
            {
                WindLegacy_SetGamepadIdleTimerDisabled(1);
                selected.controllerPausedHandler = ^(GCController *controller) {
                  if (controller == selectedControllers[slot])
                  {
                      pausePending[slot] = YES;
                  }
                };
            }
        }
        if (!selected)
        {
            return 0;
        }

        if (!deviceIds)
        {
            deviceIds = [NSMutableDictionary new];
        }
        NSValue *key = [NSValue valueWithNonretainedObject:selected];
        NSNumber *deviceId = [deviceIds objectForKey:key];
        if (!deviceId)
        {
            deviceId = @(++generation);
            [deviceIds setObject:deviceId forKey:key];
        }
        state->deviceId = [deviceId intValue];
        // 老系统没有 Nintendo 支持；新系统上运行 Legacy 客户端时使用系统产品分类。
        NSString *category = @"";
        if ([selected respondsToSelector:@selector(productCategory)])
        {
            category = [selected productCategory] ?: @"";
        }
        state->nintendoLayout =
            [category rangeOfString:@"Nintendo Switch" options:NSCaseInsensitiveSearch].location != NSNotFound;
        NSString *name = [[NSString stringWithFormat:@"%@ %@", category, selected.vendorName ?: @""] lowercaseString];
        if ([name rangeOfString:@"xbox"].location == NSNotFound &&
            [name rangeOfString:@"xinput"].location == NSNotFound)
        {
            if (state->nintendoLayout || [name rangeOfString:@"joy-con"].location != NSNotFound)
            {
                BOOL left = [name rangeOfString:@"(l)"].location != NSNotFound;
                BOOL right = [name rangeOfString:@"(r)"].location != NSNotFound;
                state->type = left && !right ? 4 : right && !left ? 5 : 3;
            }
            else if ([name rangeOfString:@"steam"].location != NSNotFound)
            {
                state->type = 1;
            }
            else if ([name rangeOfString:@"playstation"].location != NSNotFound ||
                     [name rangeOfString:@"dualshock"].location != NSNotFound ||
                     [name rangeOfString:@"dualsense"].location != NSNotFound)
            {
                state->type = 2;
            }
        }
        GCExtendedGamepad *extended = [selected.extendedGamepad saveSnapshot];
        if (extended)
        {
            state->buttons = ReadButtons(extended.dpad, extended.buttonA, extended.buttonB, extended.buttonX,
                                         extended.buttonY, extended.leftShoulder, extended.rightShoulder);
            if ([extended respondsToSelector:@selector(leftThumbstickButton)] && extended.leftThumbstickButton.isPressed) state->buttons |= 0x0040;
            if ([extended respondsToSelector:@selector(rightThumbstickButton)] && extended.rightThumbstickButton.isPressed) state->buttons |= 0x0080;
            state->leftX = extended.leftThumbstick.xAxis.value;
            state->leftY = extended.leftThumbstick.yAxis.value;
            state->rightX = extended.rightThumbstick.xAxis.value;
            state->rightY = extended.rightThumbstick.yAxis.value;
            state->leftTrigger = extended.leftTrigger.value;
            state->rightTrigger = extended.rightTrigger.value;
        }
        else
        {
            GCGamepad *standard = [selected.gamepad saveSnapshot];
            state->buttons = ReadButtons(standard.dpad, standard.buttonA, standard.buttonB, standard.buttonX,
                                         standard.buttonY, standard.leftShoulder, standard.rightShoulder);
        }
        // Old MFi controllers report a pause event, not a held button. Always
        // leave a released sample between pulses so shared edge detection works.
        BOOL reportPause = pausePending[slot] && !pauseWasReported[slot];
        if (reportPause)
        {
            state->buttons |= 0x0010;
            pausePending[slot] = NO;
        }
        pauseWasReported[slot] = reportPause;
        return 1;
    }
}

int WindLegacy_GetGamepadCapabilities(int deviceId, uint32_t *buttons, int *axes)
{
    for (int i = 0; i < 4; i++)
    {
        GCController *pad = selectedControllers[i];
        if (!pad) continue;
        NSValue *key = [NSValue valueWithNonretainedObject:pad];
        if ([[deviceIds objectForKey:key] intValue] != deviceId) continue;
        *buttons = 0xf31f; // face buttons, shoulders, d-pad and pause
        *axes = 0;
        GCExtendedGamepad *profile = pad.extendedGamepad;
        if (profile)
        {
            *axes = 15;
            if ([profile respondsToSelector:@selector(leftThumbstickButton)] && profile.leftThumbstickButton) *buttons |= 0x40;
            if ([profile respondsToSelector:@selector(rightThumbstickButton)] && profile.rightThumbstickButton) *buttons |= 0x80;
        }
        return 1;
    }
    return 0;
}
