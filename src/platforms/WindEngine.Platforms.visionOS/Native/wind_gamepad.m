#import <GameController/GameController.h>

// Same ABI as the managed Apple controller adapter, with the modern extended profile.
typedef struct
{
    int32_t deviceId;
    uint32_t buttons;
    float leftX, leftY, leftTrigger, rightTrigger, rightX, rightY;
    int32_t nintendoLayout, type;
} WindGamepad;

_Static_assert(sizeof(WindGamepad) == 40, "WindGamepad ABI");
static NSMapTable<GCController *, NSNumber *> *identifiers;
static int nextId;
static NSArray<GCController *> *connected;

void WindLegacy_ResetGamepad(void)
{
    connected = nil;
}

int WindLegacy_GetGamepadStateForPlayer(int slot, WindGamepad *state)
{
    if (slot == 0)
    {
        connected = GCController.controllers;
        if (!identifiers)
            identifiers = [NSMapTable weakToStrongObjectsMapTable];
    }
    if (slot < 0 || (NSUInteger)slot >= connected.count)
        return 0;
    GCController *controller = connected[slot];
    GCExtendedGamepad *pad = controller.extendedGamepad;
    if (!pad)
        return 0;
    NSNumber *deviceId = [identifiers objectForKey:controller];
    if (!deviceId)
    {
        deviceId = @(++nextId);
        [identifiers setObject:deviceId forKey:controller];
    }
    NSString *name = controller.productCategory.lowercaseString;
    BOOL nintendo = [name containsString:@"nintendo"] || [name containsString:@"joy-con"];
    *state = (WindGamepad){.deviceId = deviceId.intValue,
                           .buttons = (pad.dpad.up.pressed ? 1 : 0) | (pad.dpad.down.pressed ? 2 : 0) |
                                      (pad.dpad.left.pressed ? 4 : 0) | (pad.dpad.right.pressed ? 8 : 0) |
                                      (pad.buttonMenu.pressed ? 0x10 : 0) | (pad.buttonOptions.pressed ? 0x20 : 0) |
                                      (pad.leftThumbstickButton.pressed ? 0x40 : 0) |
                                      (pad.rightThumbstickButton.pressed ? 0x80 : 0) |
                                      (pad.leftShoulder.pressed ? 0x100 : 0) | (pad.rightShoulder.pressed ? 0x200 : 0) |
                                      (pad.buttonA.pressed ? 0x1000 : 0) | (pad.buttonB.pressed ? 0x2000 : 0) |
                                      (pad.buttonX.pressed ? 0x4000 : 0) | (pad.buttonY.pressed ? 0x8000 : 0),
                           .leftX = pad.leftThumbstick.xAxis.value,
                           .leftY = pad.leftThumbstick.yAxis.value,
                           .rightX = pad.rightThumbstick.xAxis.value,
                           .rightY = pad.rightThumbstick.yAxis.value,
                           .leftTrigger = pad.leftTrigger.value,
                           .rightTrigger = pad.rightTrigger.value,
                           .nintendoLayout = nintendo,
                           .type = nintendo                                                                  ? 3
                                   : ([name containsString:@"dual"] || [name containsString:@"playstation"]) ? 2
                                                                                                             : 0};
    return 1;
}

int WindLegacy_GetGamepadCapabilities(int deviceId, uint32_t *buttons, int *axes)
{
    for (GCController *controller in connected)
    {
        if ([identifiers objectForKey:controller].intValue != deviceId)
            continue;
        GCExtendedGamepad *pad = controller.extendedGamepad;
        *buttons = 0xf31f | (pad.buttonOptions ? 0x20 : 0) | (pad.leftThumbstickButton ? 0x40 : 0) |
                   (pad.rightThumbstickButton ? 0x80 : 0);
        *axes = 15;
        return 1;
    }
    return 0;
}
