#include <stdint.h>
#include <Security/SecRandom.h>

// Keep the .NET Apple RNG ABI while using the iOS 2+ Security API.
// Upstream pal_random.c uses CCRandomGenerateBytes, introduced in iOS 8.
int32_t AppleCryptoNative_GetRandomBytes(uint8_t *buffer, uint32_t count, int32_t *error)
{
    if (buffer == NULL || error == NULL)
    {
        return -1;
    }
    OSStatus status = SecRandomCopyBytes(kSecRandomDefault, count, buffer);
    *error = (int32_t)status;
    return status == 0;
}
