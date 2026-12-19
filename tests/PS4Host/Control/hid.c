// Read the pinned shadPS4 public ABI. Keyboard.h has a shorter read buffer
// and OpenOrbis v0.5.4 Mouse.h contains only parameterless declarations.
#include <shadps4/Keyboard.h>
#include <shadps4/Mouse.h>
#include <orbis/UserService.h>
#include <orbis/libkernel.h>
#include <stdio.h>
#include <string.h>

// Matched OpenOrbis v0.5.4 orbis/Keyboard.h functions.
int32_t sceKeyboardInit(void);
int32_t sceKeyboardOpen(int32_t userID, int32_t type, int32_t index, void* param);
int32_t sceKeyboardClose(int32_t handle);

_Static_assert(sizeof(OrbisMouseOpenParam) == 8, "mouse mode");
_Static_assert(sizeof(OrbisMouseData) == 40, "mouse report");
_Static_assert(sizeof(OrbisKeyboardReadBuffer) == 1056, "keyboard report");
#define CHECK(expr) do { if (!(expr)) { printf("HID FAIL line=%d %s\n", __LINE__, #expr); return 1; } } while (0)

int main(int argc, char **argv) {
    setvbuf(stdout, NULL, _IONBF, 0);
    int user = -1;
    CHECK(sceUserServiceInitialize(NULL) == 0);
    CHECK(sceUserServiceGetInitialUser(&user) == 0);
    int pointer = argc > 1 && !strcmp(argv[1], "mouse");
    CHECK(sceKeyboardInit() == 0 && sceMouseInit() == 0);
    OrbisMouseOpenParam merged = {.flag = 1};
    int keyboard = sceKeyboardOpen(user, 0, 0, NULL);
    int mouse = sceMouseOpen(user, 0, 0, &merged);
    CHECK(keyboard >= 0 && mouse >= 0);
    printf("HID keyboard=%d mouse=%d\n", keyboard, mouse);
    OrbisKeyboardReadBuffer buffer = {0};
    OrbisMouseData samples[32] = {0};
    int b = 0, n = 0, wheel = 0, down = 0, up = 0, move = 0;
    puts("HID WAIT press");
    for (int i = 0; i < 700 && (pointer ? !wheel : !b || !n); ++i) {
        sceKernelUsleep(10000);
        CHECK(sceKeyboardReadState(keyboard, &buffer) == 0);
        for (uint32_t j = 0; j < buffer.state.nkeys && j < 32; ++j) {
            if (buffer.state.keycodes[j] == 5) b = 1;
            if (buffer.state.keycodes[j] == 17) n = 1;
        }
        int count = sceMouseRead(mouse, samples, 32);
        CHECK(count >= 0 && count <= 32);
        for (int j = 0; j < count; ++j) {
            if (!samples[j].connected) continue;
            wheel += samples[j].wheel;
            if (samples[j].buttons & 1) down = 1;
            else if (down) up = 1;
            if (samples[j].x_axis || samples[j].y_axis) move = 1;
        }
    }
    printf("HID B=%d N=%d wheel=%d move=%d down=%d up=%d\n", b, n, wheel, move, down, up);
    CHECK(pointer ? wheel == 1 && down && up && move : b && n);
    puts("HID WAIT release");
    for (int i = 0; i < 500 && buffer.state.nkeys; ++i) {
        sceKernelUsleep(10000);
        CHECK(sceKeyboardReadState(keyboard, &buffer) == 0);
    }
    CHECK(!buffer.state.nkeys);
    CHECK(sceKeyboardClose(keyboard) == 0 && sceMouseClose(mouse) == 0);
    CHECK((unsigned)sceMouseRead(mouse, samples, 32) == 0x80df0003);
    CHECK(sceUserServiceTerminate() == 0);
    puts("HID PASS exit=0");
    return 0;
}
