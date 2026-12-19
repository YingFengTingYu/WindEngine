// Route this test process to SDL's disk output driver, never to the speakers.
#include <orbis/AudioOut.h>
#include <stdio.h>

enum { Frames = 512, Rate = 48000 };
static int16_t wave[Frames * 2] __attribute__((aligned(64)));
static int16_t silence[Frames * 2] __attribute__((aligned(64)));

int main(void) {
    setvbuf(stdout, NULL, _IONBF, 0);
    if (sceAudioOutInit() != 0) return 1;
    int port = sceAudioOutOpen(ORBIS_USER_SERVICE_USER_ID_SYSTEM, ORBIS_AUDIO_OUT_PORT_TYPE_MAIN,
                               0, Frames, Rate, ORBIS_AUDIO_OUT_PARAM_FORMAT_S16_STEREO);
    if (port < 0) return 2;
    for (int i = 0; i < Frames; ++i) {
        wave[i * 2] = (i & 64) ? -2048 : 2048;     // 375 Hz
        wave[i * 2 + 1] = (i & 32) ? -1024 : 1024; // 750 Hz
    }
    for (int i = 0; i < 2; ++i) {
        for (int j = 0; j < 52; ++j) {
            if (sceAudioOutOutput(port, j < 32 ? wave : silence) != Frames * 2) return 3;
        }
    }
    if (sceAudioOutOutput(port, NULL) || sceAudioOutClose(port)) return 4;
    puts("TONE stereo 375/750 Hz two bursts with silence");
    puts("TONE PASS exit=0");
    return 0;
}
