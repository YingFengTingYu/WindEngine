#include "tls_verify.h"
#include <mbedtls/x509_crt.h>
#include <mbedtls/oid.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

#if !defined(MBEDTLS_HAVE_TIME_DATE)
#error The independent TLS verifier requires certificate date verification.
#endif

extern const unsigned char wind_nx_ca_bundle[];
extern const size_t wind_nx_ca_bundle_size;

/* The managed caller serializes access to the shared trust store. */
static mbedtls_x509_crt trusted_roots;
static bool trust_initialized;
static int trust_parse_result;

static void log_verification(const char *hostname, int result, uint32_t flags, u32 certificates)
{
    char description[512] = {0};
    if (flags) { mbedtls_x509_crt_verify_info(description, sizeof(description), "", flags); }
    for (char *character = description; *character; ++character) {
        if (*character == '\r' || *character == '\n') { *character = ' '; }
    }
    char message[1024];
    int length = snprintf(message, sizeof(message),
        "[WIND-NX] tls.verify host=%s certificates=%u result=%d flags=0x%08x detail=%s\n",
        hostname, certificates, result, flags, description);
    if (length > 0 && length < (int)sizeof(message)) {
        fputs(message, stderr);
        fflush(stderr);
    }
}

Result wind_nx_verify_server_chain(const void *const *certificates, const u32 *sizes, u32 certificate_count, const char *hostname)
{
    if (time(NULL) < 1577836800) { return WIND_TLS_CLOCK_INVALID; }

    if (!trust_initialized) {
        mbedtls_x509_crt_init(&trusted_roots);
        trust_parse_result = mbedtls_x509_crt_parse(&trusted_roots, wind_nx_ca_bundle, wind_nx_ca_bundle_size);
        trust_initialized = true;
    }
    if (trust_parse_result != 0) {
        log_verification(hostname, trust_parse_result, UINT32_MAX, 0);
        return WIND_TLS_TRUST_INVALID;
    }

    mbedtls_x509_crt peer_chain;
    mbedtls_x509_crt_init(&peer_chain);
    Result result = 0;
    for (u32 index = 0; index < certificate_count; index++) {
        int parse = mbedtls_x509_crt_parse_der(&peer_chain, certificates[index], sizes[index]);
        if (parse != 0) {
            log_verification(hostname, parse, UINT32_MAX, index);
            result = WIND_TLS_CHAIN_INVALID;
            break;
        }
    }
    if (R_SUCCEEDED(result)) {
        uint32_t flags = 0;
        /* Only the separately pinned Mozilla bundle is trusted. Certificates
         * supplied by the peer, including a self-signed root, remain untrusted. */
        int verified = mbedtls_x509_crt_verify(&peer_chain, &trusted_roots, NULL, hostname, &flags, NULL, NULL);
        int purpose = mbedtls_x509_crt_check_extended_key_usage(&peer_chain,
            MBEDTLS_OID_SERVER_AUTH, MBEDTLS_OID_SIZE(MBEDTLS_OID_SERVER_AUTH));
        if (purpose != 0) { flags |= MBEDTLS_X509_BADCERT_EXT_KEY_USAGE; }
        log_verification(hostname, verified, flags, certificate_count);
        if (verified != 0 || flags != 0) { result = WIND_TLS_CERT_REJECTED; }
    }
    mbedtls_x509_crt_free(&peer_chain);
    return result;
}
