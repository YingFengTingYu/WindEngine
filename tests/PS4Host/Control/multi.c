// No physical devices needed. The harness uses shadPS4's F5/F4 virtual user hotkeys.
#include <orbis/Pad.h>
#include <orbis/UserService.h>
#include <orbis/libkernel.h>
#include <stddef.h>
#include <stdio.h>

_Static_assert(offsetof(OrbisPadData, touch) == 52, "touch");
_Static_assert(sizeof(OrbisPadTouch) == 8, "touch point");
_Static_assert(sizeof(OrbisPadVibeParam) == 2, "rumble");
_Static_assert(offsetof(OrbisPadVibeParam, smMotor) == 1, "small motor");

#define CHECK(expr) do { if (!(expr)) { printf("MULTI FAIL line=%d %s\n", __LINE__, #expr); return 1; } } while (0)

int main(void) {
    setvbuf(stdout, NULL, _IONBF, 0);
    CHECK(sceUserServiceInitialize(NULL) == 0);
    CHECK(scePadInit() == 0);
    OrbisUserServiceLoginUserIdList users;
    CHECK(sceUserServiceGetLoginUserIdList(&users) == 0);
    CHECK(users.userId[0] >= 0 && users.userId[1] < 0);
    int first = scePadOpen(users.userId[0], ORBIS_PAD_PORT_TYPE_STANDARD, 0, NULL);
    CHECK(first >= 0);
    puts("MULTI WAIT attach");
    for (int i = 0; i < 1000 && users.userId[1] < 0; ++i) {
        sceKernelUsleep(10000);
        CHECK(sceUserServiceGetLoginUserIdList(&users) == 0);
    }
    CHECK(users.userId[1] >= 0 && users.userId[1] != users.userId[0]);
    int second = scePadOpen(users.userId[1], ORBIS_PAD_PORT_TYPE_STANDARD, 0, NULL);
    CHECK(second >= 0 && second != first);
    CHECK(users.userId[2] < 0 && users.userId[3] < 0);
    printf("MULTI users=%d,%d handles=%d,%d\n", users.userId[0], users.userId[1], first, second);
    puts("MULTI WAIT full");
    for (int i = 0; i < 1000 && users.userId[3] < 0; ++i) {
        sceKernelUsleep(10000);
        CHECK(sceUserServiceGetLoginUserIdList(&users) == 0);
    }
    for (int i = 0; i < 4; ++i) {
        CHECK(users.userId[i] >= 0);
        for (int j = 0; j < i; ++j) CHECK(users.userId[i] != users.userId[j]);
    }
    int third = scePadOpen(users.userId[2], ORBIS_PAD_PORT_TYPE_STANDARD, 0, NULL);
    int fourth = scePadOpen(users.userId[3], ORBIS_PAD_PORT_TYPE_STANDARD, 0, NULL);
    CHECK(third >= 0 && fourth >= 0 && third != fourth);
    printf("MULTI users=%d,%d,%d,%d\n", users.userId[0], users.userId[1], users.userId[2], users.userId[3]);
    OrbisPadInformation info = {0};
    CHECK(scePadGetControllerInformation(first, &info) == 0);
    CHECK(info.touchResolutionX > 0 && info.touchResolutionY > 0);
    OrbisPadData a = {0}, b = {0}, c = {0}, d = {0};
    puts("MULTI WAIT press");
    for (int i = 0; i < 1000; ++i) {
        sceKernelUsleep(10000);
        CHECK(scePadReadState(first, &a) == 0 && scePadReadState(second, &b) == 0);
        CHECK(scePadReadState(third, &c) == 0 && scePadReadState(fourth, &d) == 0);
        if (a.connected && b.connected && c.connected && d.connected && a.touch.fingers == 1 && c.touch.fingers == 1 &&
            (a.buttons & ORBIS_PAD_BUTTON_CROSS) && (b.buttons & ORBIS_PAD_BUTTON_CIRCLE) &&
            (c.buttons & ORBIS_PAD_BUTTON_SQUARE) && (d.buttons & ORBIS_PAD_BUTTON_TRIANGLE)) break;
    }
    printf("MULTI buttons=0x%x/0x%x touch=%u,%u of %ux%u\n", a.buttons, b.buttons,
           a.touch.touch[0].x, a.touch.touch[0].y, info.touchResolutionX, info.touchResolutionY);
    printf("MULTI buttons=0x%x/0x%x touch=%u,%u\n", c.buttons, d.buttons, c.touch.touch[0].x, c.touch.touch[0].y);
    CHECK(a.connected && b.connected && c.connected && d.connected);
    CHECK(a.buttons == (ORBIS_PAD_BUTTON_CROSS | ORBIS_PAD_BUTTON_TOUCH_PAD));
    CHECK(b.buttons == ORBIS_PAD_BUTTON_CIRCLE);
    CHECK(c.buttons == (ORBIS_PAD_BUTTON_SQUARE | ORBIS_PAD_BUTTON_TOUCH_PAD));
    CHECK(d.buttons == ORBIS_PAD_BUTTON_TRIANGLE);
    CHECK(a.touch.fingers == 1 && b.touch.fingers == 0 && c.touch.fingers == 1 && d.touch.fingers == 0);
    CHECK(c.touch.touch[0].x > 0 && c.touch.touch[0].x < a.touch.touch[0].x);
    CHECK(a.touch.touch[0].x > 0 && a.touch.touch[0].x < info.touchResolutionX);
    CHECK(a.touch.touch[0].y > 0 && a.touch.touch[0].y < info.touchResolutionY);
    OrbisPadVibeParam left = {48, 0}, right = {0, 32}, stop = {0, 0};
    CHECK(scePadSetVibration(first, &left) == 0);
    CHECK(scePadSetVibration(second, &right) == 0);
    sceKernelUsleep(40000);
    CHECK(scePadSetVibration(first, &stop) == 0);
    CHECK(scePadSetVibration(second, &stop) == 0);
    puts("MULTI WAIT release");
    for (int i = 0; i < 1000; ++i) {
        sceKernelUsleep(10000);
        CHECK(scePadReadState(first, &a) == 0 && scePadReadState(second, &b) == 0);
        CHECK(scePadReadState(third, &c) == 0 && scePadReadState(fourth, &d) == 0);
        if (!a.buttons && !b.buttons && !c.buttons && !d.buttons && !a.touch.fingers && !c.touch.fingers) break;
    }
    CHECK(!a.buttons && !b.buttons && !c.buttons && !d.buttons && !a.touch.fingers && !c.touch.fingers);
    puts("MULTI WAIT detach");
    for (int i = 0; i < 1000 && users.userId[1] >= 0; ++i) {
        sceKernelUsleep(10000);
        CHECK(sceUserServiceGetLoginUserIdList(&users) == 0);
    }
    CHECK(users.userId[0] >= 0 && users.userId[1] < 0 && users.userId[2] < 0 && users.userId[3] < 0);
    CHECK(scePadClose(fourth) == 0 && scePadClose(third) == 0);
    CHECK(scePadClose(second) == 0);
    CHECK((unsigned)scePadSetVibration(second, &stop) == ORBIS_PAD_ERROR_INVALID_HANDLE);
    CHECK(scePadReadState(first, &a) == 0 && a.connected);
    CHECK(scePadClose(first) == 0 && sceUserServiceTerminate() == 0);
    puts("MULTI PASS exit=0");
    return 0;
}
