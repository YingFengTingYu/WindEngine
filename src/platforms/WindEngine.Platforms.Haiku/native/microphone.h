#ifndef WINDENGINE_HAIKU_MICROPHONE_H
#define WINDENGINE_HAIKU_MICROPHONE_H

#include <stdint.h>

// 0 opens the default configured input and returns its negotiated sample rate.
// 1 reads a non-blocking block of mono PCM16; 2 closes this session.
// 3 probes for a usable input without starting capture. Negative values indicate failure.
int32_t microphone(int32_t operation, int16_t* destination, int32_t count);

#endif
