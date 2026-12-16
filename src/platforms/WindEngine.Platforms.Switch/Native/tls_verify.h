#pragma once
#include <switch.h>

/* Client-owned Result descriptions in the homebrew/libnx module. */
#define WIND_TLS_CHAIN_MISSING MAKERESULT(Module_Libnx, 4001)
#define WIND_TLS_CHAIN_INVALID MAKERESULT(Module_Libnx, 4002)
#define WIND_TLS_TRUST_INVALID MAKERESULT(Module_Libnx, 4003)
#define WIND_TLS_CERT_REJECTED MAKERESULT(Module_Libnx, 4004)
#define WIND_TLS_NOT_AUTHENTICATED MAKERESULT(Module_Libnx, 4005)
#define WIND_TLS_CLOCK_INVALID MAKERESULT(Module_Libnx, 4006)

Result wind_nx_verify_server_chain(const void *const *certificates, const u32 *sizes, u32 certificate_count, const char *hostname);
