// Build on FreeBSD with: cc -std=gnu11 -Wall -Wextra -Werror freebsd-abi.c -o freebsd-abi
#include <sys/types.h>
#include <sys/time.h>
#include <sys/soundcard.h>
#include <sys/mman.h>
#include <dev/evdev/input.h>
#include <poll.h>
#include <fcntl.h>
#include <errno.h>
#include <locale.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>

#define NUM(key, value) printf(key "=%llu\n", (unsigned long long)(value))
int main(void)
{
    NUM("evdev-open", O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC);
    NUM("evdev-id-request", EVIOCGID);
    NUM("evdev-abs-request", EVIOCGABS(0));
    NUM("evdev-keys-request", EVIOCGKEY((KEY_MAX + 8) / 8));
    NUM("input-id", sizeof(struct input_id));
    NUM("input-event", sizeof(struct input_event));
    NUM("input-event-type", offsetof(struct input_event, type));
    NUM("input-event-value", offsetof(struct input_event, value));
    NUM("input-axis", sizeof(struct input_absinfo));
    NUM("oss-format", SNDCTL_DSP_SETFMT);
    NUM("oss-channels", SNDCTL_DSP_CHANNELS);
    NUM("oss-rate", SNDCTL_DSP_SPEED);
    NUM("oss-fragment", SNDCTL_DSP_SETFRAGMENT);
    NUM("oss-s16le", AFMT_S16_LE);
    NUM("oss-s16be", AFMT_S16_BE);
    NUM("shm-anon", (uintptr_t)SHM_ANON);
    NUM("errno-again", EAGAIN);
    NUM("errno-interrupted", EINTR);
    NUM("lc-ctype", LC_CTYPE);
    NUM("pollfd", sizeof(struct pollfd));
    NUM("nfds-t", sizeof(nfds_t));
    NUM("off-t", sizeof(off_t));
    return 0;
}
