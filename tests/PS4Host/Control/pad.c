#include <orbis/Pad.h>
#include <orbis/UserService.h>
#include <orbis/libkernel.h>
#include <stddef.h>
#include <stdio.h>
#include <string.h>

/* These offsets are also used by the blittable C# sample type. */
_Static_assert(sizeof(OrbisPadData) == 120, "OrbisPadData size");
_Static_assert(offsetof(OrbisPadData, buttons) == 0, "buttons");
_Static_assert(offsetof(OrbisPadData, leftStick) == 4, "leftStick");
_Static_assert(offsetof(OrbisPadData, rightStick) == 6, "rightStick");
_Static_assert(offsetof(OrbisPadData, analogButtons) == 8, "analogButtons");
_Static_assert(offsetof(OrbisPadData, connected) == 76, "connected");
_Static_assert(offsetof(OrbisPadData, timestamp) == 80, "timestamp");
_Static_assert(sizeof(OrbisUserServiceLoginUserIdList) == 16, "user slots");
_Static_assert(ORBIS_PAD_BUTTON_L3 == 0x02 && ORBIS_PAD_BUTTON_R3 == 0x04 &&
               ORBIS_PAD_BUTTON_OPTIONS == 0x08 && ORBIS_PAD_BUTTON_TOUCH_PAD == 0x100000,
               "system and stick button masks");
_Static_assert(ORBIS_PAD_BUTTON_UP == 0x10 && ORBIS_PAD_BUTTON_RIGHT == 0x20 &&
               ORBIS_PAD_BUTTON_DOWN == 0x40 && ORBIS_PAD_BUTTON_LEFT == 0x80,
               "direction button masks");
_Static_assert(ORBIS_PAD_BUTTON_L2 == 0x100 && ORBIS_PAD_BUTTON_R2 == 0x200 &&
               ORBIS_PAD_BUTTON_L1 == 0x400 && ORBIS_PAD_BUTTON_R1 == 0x800,
               "shoulder and trigger masks");
_Static_assert(ORBIS_PAD_BUTTON_TRIANGLE == 0x1000 && ORBIS_PAD_BUTTON_CIRCLE == 0x2000 &&
               ORBIS_PAD_BUTTON_CROSS == 0x4000 && ORBIS_PAD_BUTTON_SQUARE == 0x8000,
               "face button masks");

#define CHECK(expr) do { if (!(expr)) { printf("PAD FAIL line=%d %s\n", __LINE__, #expr); return 1; } } while (0)

int main(void) {
    setvbuf(stdout, NULL, _IONBF, 0);
    int rc = sceUserServiceInitialize(NULL);
    printf("PAD user-init=0x%08x size=%zu connected-offset=%zu\n",
           (unsigned)rc, sizeof(OrbisPadData), offsetof(OrbisPadData, connected));
    CHECK(rc == 0 || (unsigned)rc == ORBIS_USER_SERVICE_ERROR_ALREADY_INITIALIZED);
    int id = -1;
    CHECK(sceUserServiceGetInitialUser(&id) == 0 && id >= 0);
    OrbisUserServiceLoginUserIdList users;
    CHECK(sceUserServiceGetLoginUserIdList(&users) == 0);
    printf("PAD initial=%d slots=%d,%d,%d,%d\n", id, users.userId[0], users.userId[1],
           users.userId[2], users.userId[3]);
    CHECK(scePadInit() == 0);
    int handle = scePadOpen(id, ORBIS_PAD_PORT_TYPE_STANDARD, 0, NULL);
    printf("PAD handle=%d\n", handle);
    CHECK(handle >= 0);
    OrbisPadInformation info = {0};
    CHECK(scePadGetControllerInformation(handle, &info) == 0);
    printf("PAD connected=%d type=%u class=%d dead-zone=%u,%u touch=%ux%u\n",
           info.connected, info.connectionType, info.deviceClass, info.stickDeadzoneL,
           info.stickDeadzoneR, info.touchResolutionX, info.touchResolutionY);
    OrbisPadData sample;
    int connected = 0;
    for (int i = 0; i < 8; ++i) {
        memset(&sample, 0xcd, sizeof(sample));
        CHECK(scePadReadState(handle, &sample) == 0);
        CHECK(sample.connected <= 1);
        if (sample.connected) ++connected;
        if (!i || i == 7) {
            printf("PAD sample=%d connected=%u buttons=0x%08x L=%u,%u R=%u,%u L2=%u R2=%u time=%llu\n",
                   i, sample.connected, sample.buttons, sample.leftStick.x, sample.leftStick.y,
                   sample.rightStick.x, sample.rightStick.y, sample.analogButtons.l2,
                   sample.analogButtons.r2, (unsigned long long)sample.timestamp);
        }
        sceKernelUsleep(16000);
    }
    CHECK(scePadClose(handle) == 0);
    CHECK((unsigned)scePadReadState(handle, &sample) == ORBIS_PAD_ERROR_INVALID_HANDLE);
    if (!rc) CHECK(sceUserServiceTerminate() == 0);
    printf("PAD %d/8 connected reports, closed handle rejected\n", connected);
    if (!connected) {
        puts("PAD no connected reports, mapping unverified");
        return 2;
    }
    puts("PAD PASS exit=0");
    return 0;
}
