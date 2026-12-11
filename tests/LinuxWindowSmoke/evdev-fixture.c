// Test-only implementation of the Linux input ioctl and event ABI. No root or uinput needed.
#include <linux/input.h>
#include <errno.h>
#include <fcntl.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/syscall.h>
#include <unistd.h>

static unsigned int phases[6];
static unsigned int seen[6];
static unsigned int closed;
static unsigned int uploads, starts, stops;
static int active_effect;

void fixture_phase(int device, unsigned int phase) { phases[device] = phase; }
unsigned int fixture_closed(void) { return closed; }
unsigned int fixture_effects(void) { return (uploads << 16) | (starts << 8) | stops; }
int fixture_open(const char *path, int flags, ...) __asm__("open");
int fixture_open(const char *path, int flags, ...)
{
    if ((flags & (O_NONBLOCK | O_CLOEXEC | O_NOFOLLOW)) != (O_NONBLOCK | O_CLOEXEC | O_NOFOLLOW)) {
        errno = EINVAL; return -1;
    }
    const char *name = strrchr(path, '/');
    if (name && !strncmp(name, "/event", 6) && name[6] >= '0' && name[6] <= '5' && !name[7]) {
        int i = name[6] - '0';
        if (i == 2 && (flags & O_ACCMODE) == O_RDWR) { errno = EACCES; return -1; }
        seen[i] = phases[i];
        return 500 + i;
    }
    errno = EACCES;
    return -1;
}
int close(int fd) { if (fd >= 500 && fd < 506) closed++; return 0; }
static void set(void *bits, int code) { ((unsigned char *)bits)[code / 8] |= 1u << (code % 8); }
int fixture_ioctl(int fd, unsigned long request, ...) __asm__("ioctl");
int fixture_ioctl(int fd, unsigned long request, ...)
{
    va_list args;
    va_start(args, request);
    void *data = va_arg(args, void *);
    va_end(args);
    unsigned int i = (unsigned int)(fd - 500);
    if (i == 1 && request == EVIOCSFF) {
        struct ff_effect *effect = data;
        const int initial = uploads == 0;
        if (effect->type != FF_RUMBLE || effect->id != (initial ? -1 : 7)
            || effect->replay.length != (initial ? 1 : UINT16_MAX)
            || effect->u.rumble.strong_magnitude != (initial ? UINT16_MAX : 32768)
            || effect->u.rumble.weak_magnitude != (initial ? 0 : UINT16_MAX)) {
            errno = EINVAL; return -1;
        }
        effect->id = 7;
        ++uploads;
        return 0;
    }
    if (i >= 6 || _IOC_TYPE(request) != 'E' || _IOC_DIR(request) != _IOC_READ) { errno = EINVAL; return -1; }
    switch (_IOC_NR(request)) {
    case 0x21:
        if (_IOC_SIZE(request) != (KEY_MAX + 1) / 8) break;
        if (i == 2) for (int b = 0; b < 12; ++b) set(data, BTN_JOYSTICK + b);
        else if (i == 3) for (int b = 0; b < 12; ++b) set(data, BTN_GAMEPAD + b);
        else if (i == 4) { set(data, BTN_SOUTH); set(data, BTN_NORTH); set(data, BTN_WEST); }
        else if (i != 0) { set(data, BTN_A); set(data, BTN_X); set(data, BTN_TL); set(data, BTN_DPAD_DOWN); }
        else set(data, KEY_A); // keyboard must not occupy a slot
        return _IOC_SIZE(request);
    case 0x23:
        if (_IOC_SIZE(request) != (ABS_MAX + 1) / 8) break;
        set(data, ABS_X); set(data, ABS_Y); set(data, ABS_Z); set(data, ABS_HAT0X);
        if (i == 2 || i == 3 || i == 4) set(data, ABS_RZ);
        if (i == 3 || i == 4) { set(data, ABS_RX); set(data, ABS_RY); }
        return _IOC_SIZE(request);
    case 0x35:
        if (_IOC_SIZE(request) != (FF_MAX + 1) / 8) break;
        if (i == 1 || i == 2) set(data, FF_RUMBLE);
        return _IOC_SIZE(request);
    case 0x18:
        if (_IOC_SIZE(request) != (KEY_MAX + 1) / 8) break;
        if (i == 2) { set(data, BTN_TRIGGER); set(data, BTN_JOYSTICK + 9); set(data, BTN_JOYSTICK + 6); }
        else if (i == 3) set(data, BTN_SOUTH);
        else if (i == 4) set(data, BTN_NORTH);
        else if (phases[i] == 1) set(data, BTN_A);
        if (phases[i] == 3) set(data, BTN_DPAD_DOWN);
        return _IOC_SIZE(request);
    case 0x02:
        if (_IOC_SIZE(request) != sizeof(struct input_id)) break;
        if (i == 2) *(struct input_id *)data = (struct input_id){BUS_USB, 0x046d, 0xc219, 0x0111};
        else if (i == 3 || i == 4) *(struct input_id *)data = (struct input_id){i == 3 ? BUS_USB : BUS_BLUETOOTH, 0x054c, 0x0ce6, i == 3 ? 0x0100 : 0x8100};
        else *(struct input_id *)data = (struct input_id){BUS_USB, 0x045e, 0x02ea, 1};
        return 0;
    case 0x06:
        if (i == 2) return snprintf(data, _IOC_SIZE(request), "Logitech F710") + 1;
        if (i == 3 || i == 4) return snprintf(data, _IOC_SIZE(request), "DualSense Wireless Controller") + 1;
        return snprintf(data, _IOC_SIZE(request), "Xbox Fixture %u", i) + 1;
    default:
        if (_IOC_SIZE(request) != sizeof(struct input_absinfo)) break;
        switch (_IOC_NR(request) - 0x40) {
            case ABS_X: *(struct input_absinfo *)data = (struct input_absinfo){.value = phases[i] == 1 ? 32767 : 0, .minimum = -32768, .maximum = 32767}; return 0;
            case ABS_Y: *(struct input_absinfo *)data = (struct input_absinfo){.value = phases[i] == 1 ? -32768 : 0, .minimum = -32768, .maximum = 32767}; return 0;
            case ABS_Z: *(struct input_absinfo *)data = (struct input_absinfo){.value = i == 2 || i == 3 || phases[i] == 1 ? 255 : 0, .minimum = 0, .maximum = 255}; return 0;
            case ABS_RZ: *(struct input_absinfo *)data = (struct input_absinfo){.value = 255, .minimum = 0, .maximum = 255}; return 0;
            case ABS_RX: *(struct input_absinfo *)data = (struct input_absinfo){.value = i == 3 ? 255 : 128, .minimum = 0, .maximum = 255}; return 0;
            case ABS_RY: *(struct input_absinfo *)data = (struct input_absinfo){.value = 0, .minimum = 0, .maximum = 255}; return 0;
            case ABS_HAT0X: *(struct input_absinfo *)data = (struct input_absinfo){.value = phases[i] == 1 ? -1 : 0, .minimum = -1, .maximum = 1}; return 0;
        }
    }
    errno = EINVAL;
    return -1;
}
ssize_t read(int fd, void *buffer, size_t count)
{
    unsigned int i = (unsigned int)(fd - 500);
    if (i >= 6 || phases[i] == 4) { errno = ENODEV; return -1; }
    if (seen[i] == phases[i]) { errno = EAGAIN; return -1; }
    if (count < sizeof(struct input_event)) { errno = EINVAL; return -1; }
    seen[i] = phases[i];
    *(struct input_event *)buffer = (struct input_event){
        .type = EV_SYN, .code = phases[i] == 2 ? SYN_DROPPED : SYN_REPORT
    };
    return sizeof(struct input_event);
}

ssize_t write(int fd, const void *buffer, size_t count)
{
    const struct input_event *ev = buffer;
    if (fd != 501 || count != sizeof(*ev) || ev->type != EV_FF || ev->code != 7 || !uploads) {
        errno = EINVAL; return -1;
    }
    if (ev->value == 1) { ++starts; active_effect = 1; }
    else if (ev->value == 0 && active_effect) { ++stops; active_effect = 0; }
    return count;
}
