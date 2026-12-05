#include <switch.h>
#include <malloc.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

enum
{
    AUDIO_BUFFERS = 3,
    AUDIO_FRAMES = 960,
    AUDIO_CHANNELS = 2,
    AUDIO_BYTES = 3840
};
static AudioOutBuffer buffers[AUDIO_BUFFERS];
static int buffer_state[AUDIO_BUFFERS]; // 0 free, 1 owned by mixer, 2 owned by audout.
static bool opened;
static _Atomic uint64_t submitted_frames;
static _Atomic uint64_t released_frames;
static _Atomic uint64_t nonzero_frames;

void wind_nx_audio_close(void)
{
    // The managed mixer has joined before this function is called.
    if (opened)
    {
        audoutStopAudioOut();
        audoutExit();
        opened = false;
    }
    for (int i = 0; i < AUDIO_BUFFERS; i++)
    {
        free(buffers[i].buffer);
        buffers[i] = (AudioOutBuffer){0};
        buffer_state[i] = 0;
    }
}

static AudioInBuffer microphone_buffers[3];
static int microphone_channels;
static bool microphone_open;

void wind_nx_microphone_close(void)
{
    if (!microphone_open) return;
    audinStopAudioIn();
    audinExit();
    for (size_t i = 0; i < 3; ++i) {
        free(microphone_buffers[i].buffer);
        microphone_buffers[i] = (AudioInBuffer){0};
    }
    microphone_open = false;
}

uint32_t wind_nx_microphone_open(int *sample_rate)
{
    if (microphone_open) return MAKERESULT(Module_Libnx, LibnxError_BadInput);
    Result rc = audinInitialize();
    if (R_FAILED(rc)) return rc;
    microphone_open = true;
    *sample_rate = audinGetSampleRate();
    microphone_channels = audinGetChannelCount();
    if (audinGetPcmFormat() != PcmFormat_Int16 || *sample_rate <= 0 ||
        (microphone_channels != 1 && microphone_channels != 2)) {
        rc = MAKERESULT(Module_Libnx, LibnxError_BadInput);
        goto failed;
    }
    for (size_t i = 0; i < 3; ++i) {
        AudioInBuffer *b = &microphone_buffers[i];
        b->buffer = memalign(0x1000, 0x1000);
        if (!b->buffer) { rc = MAKERESULT(Module_Libnx, LibnxError_OutOfMemory); goto failed; }
        b->buffer_size = 0x1000;
        b->data_size = 1024 * microphone_channels * sizeof(int16_t);
        memset(b->buffer, 0, 0x1000);
        armDCacheFlush(b->buffer, 0x1000);
        rc = audinAppendAudioInBuffer(b);
        if (R_FAILED(rc)) goto failed;
    }
    rc = audinStartAudioIn();
    if (R_SUCCEEDED(rc)) return rc;
failed:
    wind_nx_microphone_close();
    return rc;
}

// Called by one capture worker. The finite wait lets the owner join before freeing service buffers.
uint32_t wind_nx_microphone_read(int16_t *destination, int *frames)
{
    AudioInBuffer *b = NULL;
    u32 released = 0;
    *frames = 0;
    Result rc = audinWaitCaptureFinish(&b, &released, 50000000);
    if (rc == KERNELRESULT(TimedOut)) return 0;
    if (R_FAILED(rc) || !released || !b) return rc;
    // libnx cleans and invalidates data-cache lines. The CPU only reads queued capture
    // buffers after the initial flush, so none of its lines contain pending writes.
    armDCacheFlush(b->buffer, b->buffer_size);
    const int16_t *pcm = b->buffer;
    for (int i = 0; i < 1024; ++i)
        destination[i] = microphone_channels == 1 ? pcm[i] : (int16_t)(((int)pcm[2*i] + pcm[2*i+1]) / 2);
    *frames = 1024;
    return audinAppendAudioInBuffer(b);
}

uint32_t wind_nx_audio_open(int diagnostics)
{
    Result result = audoutInitialize();
    if (R_FAILED(result))
    {
        return result;
    }
    opened = true;
    if (audoutGetSampleRate() != 48000 || audoutGetChannelCount() != AUDIO_CHANNELS ||
        audoutGetPcmFormat() != PcmFormat_Int16)
    {
        wind_nx_audio_close();
        return MAKERESULT(Module_Libnx, LibnxError_BadInput);
    }
    (void)diagnostics;
    atomic_store(&submitted_frames, 0);
    atomic_store(&released_frames, 0);
    atomic_store(&nonzero_frames, 0);
    for (int i = 0; i < AUDIO_BUFFERS; i++)
    {
        buffers[i].buffer = memalign(0x1000, 0x1000);
        if (!buffers[i].buffer)
        {
            wind_nx_audio_close();
            return MAKERESULT(Module_Libnx, LibnxError_OutOfMemory);
        }
        buffers[i].buffer_size = 0x1000;
        buffers[i].data_size = AUDIO_BYTES;
        memset(buffers[i].buffer, 0, 0x1000);
        armDCacheFlush(buffers[i].buffer, 0x1000);
        result = audoutAppendAudioOutBuffer(&buffers[i]);
        if (R_FAILED(result))
        {
            wind_nx_audio_close();
            return result;
        }
        buffer_state[i] = 2;
        atomic_fetch_add(&submitted_frames, AUDIO_FRAMES);
    }
    result = audoutStartAudioOut();
    if (R_FAILED(result))
    {
        wind_nx_audio_close();
    }
    return result;
}

uint32_t wind_nx_audio_acquire(int *index, int16_t **samples)
{
    *index = -1;
    *samples = NULL;
    if (!opened)
    {
        return MAKERESULT(Module_Libnx, LibnxError_BadInput);
    }
    AudioOutBuffer *released = NULL;
    uint32_t count = 0;
    Result result = audoutWaitPlayFinish(&released, &count, 20000000ULL);
    if (result == KERNELRESULT(TimedOut))
    {
        return 0;
    }
    if (R_FAILED(result))
    {
        return result;
    }
    if (count && released)
    {
        for (int i = 0; i < AUDIO_BUFFERS; i++)
        {
            if (released == &buffers[i] && buffer_state[i] == 2)
            {
                buffer_state[i] = 1;
                *index = i;
                *samples = buffers[i].buffer;
                atomic_fetch_add(&released_frames, AUDIO_FRAMES);
                return 0;
            }
        }
        return MAKERESULT(Module_Libnx, LibnxError_BadInput);
    }
    return 0;
}

uint32_t wind_nx_audio_submit(int index)
{
    if (!opened || index < 0 || index >= AUDIO_BUFFERS || buffer_state[index] != 1)
    {
        return MAKERESULT(Module_Libnx, LibnxError_BadInput);
    }
    const int16_t *samples = buffers[index].buffer;
    bool nonzero = false;
    for (int i = 0; i < AUDIO_FRAMES * AUDIO_CHANNELS; i++)
    {
        nonzero |= samples[i] != 0;
    }
    if (nonzero)
    {
        atomic_fetch_add(&nonzero_frames, AUDIO_FRAMES);
    }
    armDCacheFlush(buffers[index].buffer, buffers[index].buffer_size);
    Result result = audoutAppendAudioOutBuffer(&buffers[index]);
    if (R_SUCCEEDED(result))
    {
        buffer_state[index] = 2;
        atomic_fetch_add(&submitted_frames, AUDIO_FRAMES);
    }
    return result;
}

void wind_nx_audio_stats(uint64_t *submitted, uint64_t *released, uint64_t *nonzero)
{
    *submitted = atomic_load(&submitted_frames);
    *released = atomic_load(&released_frames);
    *nonzero = atomic_load(&nonzero_frames);
}
