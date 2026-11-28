#ifndef WIND_LEGACY_TRUST_H
#define WIND_LEGACY_TRUST_H
#include <Security/Security.h>
#include <stddef.h>
int WindLegacyTrust_Initialize(const char* directory, char* error, int capacity);
int WindLegacyTrust_Evaluate(SecTrustRef trust, const char* hostname, char* error, size_t capacity);
#endif
