// shadPS4 v.0.21.0 SceAudioOut conformance probe. Only submit zero PCM.
#include <orbis/AudioOut.h>
#include <stdio.h>

enum { Frames = 512, Channels = 2, Blocks = 8, Rate = 48000 };
static const int16_t silence[Frames * Channels] __attribute__((aligned(64)));

static int verify_port(void)
{
    int port = sceAudioOutOpen(ORBIS_USER_SERVICE_USER_ID_SYSTEM,
        ORBIS_AUDIO_OUT_PORT_TYPE_MAIN, 0, Frames, Rate, ORBIS_AUDIO_OUT_PARAM_FORMAT_S16_STEREO);
    printf("AUDIO open=0x%08x frames=%d rate=%d channels=%d\n", (unsigned)port, Frames, Rate, Channels);
    if (port < 0) return 2;
    int status = 0;
    uint64_t first = 0, last = 0;
    for (int i = 0; i < Blocks; ++i) {
        int result = sceAudioOutOutput(port, silence);
        if (result != Frames * Channels) {
            printf("AUDIO block=%d unexpected sample count=0x%08x\n", i, (unsigned)result);
            status = 3;
            break;
        }
        // A null buffer waits for the host consumer to release the submitted block.
        int drained = sceAudioOutOutput(port, NULL);
        if (drained != 0) {
            printf("AUDIO drain failed=0x%08x\n", (unsigned)drained);
            status = 4;
            break;
        }
        uint64_t current = 0;
        int clock = sceAudioOutGetLastOutputTime(port, &current);
        if (clock != 0 || current <= last) {
            printf("AUDIO clock=0x%08x old=%llu new=%llu\n", (unsigned)clock,
                (unsigned long long)last, (unsigned long long)current);
            status = 5;
            break;
        }
        last = current;
        if (!i) first = current;
    }
    if (!status)
        printf("AUDIO silent pcm16 blocks=%d samples=%d first=%llu last=%llu\n", Blocks,
            Blocks * Frames * Channels, (unsigned long long)first, (unsigned long long)last);
    int closed = sceAudioOutClose(port);
    printf("AUDIO close=0x%08x\n", (unsigned)closed);
    return status ? status : closed ? 6 : 0;
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    int result = sceAudioOutInit();
    printf("AUDIO init=0x%08x\n", (unsigned)result);
    if (result != 0) return 1;
    for (int i = 0; i < 2; ++i) {
        result = verify_port();
        if (result != 0) return result;
    }
    puts("AUDIO PASS exit=0");
    return 0;
}
