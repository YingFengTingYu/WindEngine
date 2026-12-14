#include "microphone.h"

#include <MediaRecorder.h>
#include <MediaRoster.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <memory>
#include <mutex>
#include <new>

namespace {
constexpr int32_t kMaxRate = 384000;
std::mutex controlLock, bufferLock;
std::unique_ptr<BMediaRecorder> recorder;
media_node source = media_node::null;
std::array<int16_t, kMaxRate> samples;
size_t head = 0, buffered = 0;
uintptr_t generation = 0, current = 0;
int32_t rate = 0;
bool failed = false;

bool supported_format(const media_raw_audio_format& format)
{
    return format.format == media_raw_audio_format::B_AUDIO_SHORT
        || format.format == media_raw_audio_format::B_AUDIO_FLOAT;
}

template<typename T>
T read_pcm(const uint8_t* data, bool swap)
{
    T sample;
    if (!swap)
        std::memcpy(&sample, data, sizeof(T));
    else {
        std::array<uint8_t, sizeof(T)> reordered;
        std::reverse_copy(data, data + sizeof(T), reordered.begin());
        std::memcpy(&sample, reordered.data(), sizeof(T));
    }
    return sample;
}

void capture(void* cookie, bigtime_t, void* buffer, size_t bytes, const media_format& format)
{
    if (!buffer || bytes == 0) return;
    // Never wait inside the real-time audio callback. Another chunk arrives shortly.
    std::unique_lock<std::mutex> lock(bufferLock, std::try_to_lock);
    if (!lock || current != reinterpret_cast<uintptr_t>(cookie) || failed)
        return;
    const media_raw_audio_format& raw = format.u.raw_audio;
    if (format.type != B_MEDIA_RAW_AUDIO || !supported_format(raw)
        || raw.frame_rate != rate || raw.channel_count == 0 || raw.channel_count > 32
        || (raw.byte_order != B_MEDIA_LITTLE_ENDIAN && raw.byte_order != B_MEDIA_BIG_ENDIAN)) {
        failed = true;
        return;
    }

    bool isFloat = raw.format == media_raw_audio_format::B_AUDIO_FLOAT;
    bool swap = raw.byte_order != B_MEDIA_HOST_ENDIAN;
    size_t scalar = isFloat ? sizeof(float) : sizeof(int16_t);
    size_t stride = raw.channel_count * scalar;
    size_t frames = bytes / stride;
    size_t retained = std::min(frames, static_cast<size_t>(rate)); // at most one second
    auto data = static_cast<const uint8_t*>(buffer) + (frames - retained) * stride;
    size_t discard = buffered + retained > static_cast<size_t>(rate) ? buffered + retained - rate : 0;
    head = (head + discard) % rate;
    buffered -= discard;
    size_t tail = (head + buffered) % rate;
    for (size_t i = 0; i < retained; ++i) {
        int32_t sum = 0;
        for (size_t channel = 0; channel < raw.channel_count; ++channel) {
            const uint8_t* payload = data + i * stride + channel * scalar;
            if (!isFloat)
                sum += read_pcm<int16_t>(payload, swap);
            else {
                float value = read_pcm<float>(payload, swap);
                if (std::isfinite(value))
                    sum += static_cast<int32_t>(std::clamp(value * 32768.f, -32768.f, 32767.f));
            }
        }
        samples[tail] = static_cast<int16_t>(sum / static_cast<int32_t>(raw.channel_count));
        if (++tail == static_cast<size_t>(rate)) tail = 0;
    }
    buffered += retained;
}

void capture_event(void* cookie, BMediaRecorder::notification event, ...)
{
    if (event != BMediaRecorder::B_WILL_STOP) return;
    std::lock_guard<std::mutex> lock(bufferLock);
    if (current == reinterpret_cast<uintptr_t>(cookie))
        failed = true;
}

void close_capture()
{
    {
        std::lock_guard<std::mutex> lock(bufferLock);
        current = 0;
        rate = 0;
        head = buffered = 0;
        failed = false;
    }
    if (recorder) {
        // Keep the source registration until Stop and Disconnect finish.
        recorder->Stop();
        recorder->Disconnect();
        recorder.reset();
    }
    if (source.node != media_node::null.node) {
        if (auto roster = BMediaRoster::CurrentRoster())
            roster->ReleaseNode(source);
        source = media_node::null;
    }
}

bool default_input(media_node& node)
{
    auto roster = BMediaRoster::Roster();
    return roster && roster->GetAudioInput(&node) == B_OK;
}

int32_t open_capture()
{
    if (recorder || !default_input(source)) return -1;
    recorder.reset(new (std::nothrow) BMediaRecorder("WindEngine microphone", B_MEDIA_RAW_AUDIO));
    media_format preferred{};
    preferred.type = B_MEDIA_RAW_AUDIO;
    preferred.u.raw_audio = media_raw_audio_format::wildcard;
    // Connect(format) taps the output mixer. Use the default input node explicitly.
    if (!recorder || recorder->InitCheck() != B_OK
        || recorder->Connect(source, nullptr, &preferred) != B_OK) {
        close_capture();
        return -1;
    }

    const media_format& actual = recorder->Format();
    const media_raw_audio_format& raw = actual.u.raw_audio;
    if (actual.type != B_MEDIA_RAW_AUDIO || !supported_format(raw)
        || !std::isfinite(raw.frame_rate) || raw.frame_rate < 8000 || raw.frame_rate > kMaxRate
        || std::floor(raw.frame_rate) != raw.frame_rate || raw.channel_count == 0 || raw.channel_count > 32
        || (raw.byte_order != B_MEDIA_LITTLE_ENDIAN && raw.byte_order != B_MEDIA_BIG_ENDIAN)) {
        close_capture();
        return -2;
    }

    int32_t negotiated = static_cast<int32_t>(raw.frame_rate);
    if (++generation == 0) ++generation;
    recorder->SetHooks(capture, capture_event, reinterpret_cast<void*>(generation));
    {
        std::lock_guard<std::mutex> lock(bufferLock);
        rate = negotiated;
        current = generation;
    }
    if (recorder->Start() != B_OK) {
        close_capture();
        return -1;
    }
    return negotiated;
}
}

int32_t microphone(int32_t operation, int16_t* destination, int32_t count)
{
    if (operation == 1) {
        std::lock_guard<std::mutex> lock(bufferLock);
        if (!current || failed || !destination || count < 0) return -1;
        size_t read = std::min(static_cast<size_t>(count), buffered);
        size_t beforeWrap = std::min(read, static_cast<size_t>(rate) - head);
        std::copy_n(samples.data() + head, beforeWrap, destination);
        std::copy_n(samples.data(), read - beforeWrap, destination + beforeWrap);
        buffered -= read;
        head = (head + read) % rate;
        return static_cast<int32_t>(read);
    }

    std::lock_guard<std::mutex> lock(controlLock);
    switch (operation) {
        case 0: return open_capture();
        case 2: close_capture(); return 0;
        case 3: {
            media_node input = media_node::null;
            if (!default_input(input)) return 0;
            if (auto roster = BMediaRoster::CurrentRoster()) roster->ReleaseNode(input);
            return 1;
        }
        default: return -1;
    }
}
