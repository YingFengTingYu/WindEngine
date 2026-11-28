#include <switch.h>
#include <errno.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include "tls_verify.h"

enum { WIND_TLS_CERTIFICATE_CAPACITY = 64 * 1024 };
static const Result wind_tls_would_block = (204U << 9) | 123U;

typedef struct {
    SslContext context;
    SslConnection connection;
    int returned_fd;
    char hostname[0x100];
    unsigned char *certificate_response;
    unsigned char *certificate_chain;
    u32 certificate_size;
    u32 certificate_count;
    bool authenticated;
    Result authentication_error;
} WindTlsConnection;

void wind_nx_tls_close(WindTlsConnection *tls)
{
    if (!tls) { return; }
    // libnx documents that an optional descriptor returned by SetSocketDescriptor
    // must be closed before the SSL connection. The original managed Socket is separate.
    if (tls->returned_fd >= 0) { close(tls->returned_fd); }
    if (serviceIsActive(&tls->connection.s)) { sslConnectionClose(&tls->connection); }
    if (serviceIsActive(&tls->context.s)) { sslContextClose(&tls->context); }
    free(tls->certificate_response);
    free(tls->certificate_chain);
    free(tls);
    sslExit();
}

Result wind_nx_tls_open(int fd, const char *hostname, WindTlsConnection **output)
{
    *output = NULL;
    size_t length = hostname ? strlen(hostname) : 0;
    if (length == 0 || length > 0xff) { return MAKERESULT(Module_Libnx, LibnxError_BadInput); }
    Result result = sslInitialize(4);
    if (R_FAILED(result)) { return result; }
    WindTlsConnection *tls = calloc(1, sizeof(*tls));
    if (!tls) { sslExit(); return MAKERESULT(Module_Libnx, LibnxError_OutOfMemory); }
    tls->returned_fd = -1;
    memcpy(tls->hostname, hostname, length + 1);
    tls->certificate_response = malloc(WIND_TLS_CERTIFICATE_CAPACITY);
    if (!tls->certificate_response) {
        wind_nx_tls_close(tls);
        return MAKERESULT(Module_Libnx, LibnxError_OutOfMemory);
    }
    u32 versions = SslVersion_TlsV12;
    if (hosversionAtLeast(11, 0, 0)) { versions |= SslVersion_TlsV13; }
    result = sslCreateContext(&tls->context, versions);
    if (R_SUCCEEDED(result)) { result = sslContextCreateConnection(&tls->context, &tls->connection); }
    if (R_SUCCEEDED(result)) {
        result = sslConnectionSetOption(&tls->connection, SslOptionType_DoNotCloseSocket, true);
    }
    if (R_SUCCEEDED(result)) {
        tls->returned_fd = socketSslConnectionSetSocketDescriptor(&tls->connection, fd);
        if (tls->returned_fd < 0 && errno != ENOENT) {
            result = socketGetLastResult();
            if (R_SUCCEEDED(result)) { result = MAKERESULT(Module_Libnx, LibnxError_BadInput); }
        }
    }
    if (R_SUCCEEDED(result)) {
        result = sslConnectionSetHostName(&tls->connection, hostname, length);
    }
    if (R_SUCCEEDED(result)) {
        result = sslConnectionSetVerifyOption(&tls->connection,
            SslVerifyOption_PeerCa | SslVerifyOption_HostName | SslVerifyOption_DateCheck);
    }
    if (R_SUCCEEDED(result)) {
        result = sslConnectionSetOption(&tls->connection, SslOptionType_GetServerCertChain, true);
    }
    if (R_SUCCEEDED(result)) {
        result = sslConnectionSetIoMode(&tls->connection, SslIoMode_NonBlocking);
    }
    if (R_FAILED(result)) { wind_nx_tls_close(tls); return result; }
    *output = tls;
    return 0;
}

Result wind_nx_tls_handshake(WindTlsConnection *tls)
{
    if (tls->authenticated) { return 0; }
    if (R_FAILED(tls->authentication_error)) { return tls->authentication_error; }
    u32 size = 0, count = 0;
    Result result = sslConnectionDoHandshake(&tls->connection, &size, &count,
        tls->certificate_response, WIND_TLS_CERTIFICATE_CAPACITY);
    if (size != 0) {
        if (size > WIND_TLS_CERTIFICATE_CAPACITY || !count || count > 32) {
            tls->authentication_error = WIND_TLS_CHAIN_INVALID;
            return tls->authentication_error;
        }
        if (tls->certificate_chain) {
            if (size != tls->certificate_size || count != tls->certificate_count ||
                memcmp(tls->certificate_chain, tls->certificate_response, size) != 0) {
                tls->authentication_error = WIND_TLS_CHAIN_INVALID;
                return tls->authentication_error;
            }
        } else {
            tls->certificate_chain = malloc(size);
            if (!tls->certificate_chain) { return MAKERESULT(Module_Libnx, LibnxError_OutOfMemory); }
            memcpy(tls->certificate_chain, tls->certificate_response, size);
            tls->certificate_size = size;
            tls->certificate_count = count;
        }
    }
    if (R_FAILED(result)) {
        if (result != wind_tls_would_block) { tls->authentication_error = result; }
        return result;
    }
    /* Non-blocking libnx can return certificates before the final successful
     * handshake call; validate the retained chain rather than the last buffer. */
    result = wind_nx_verify_server_chain(tls->certificate_chain, tls->certificate_size,
        tls->certificate_count, tls->hostname);
    tls->authentication_error = result;
    tls->authenticated = R_SUCCEEDED(result);
    free(tls->certificate_response);
    tls->certificate_response = NULL;
    return result;
}

Result wind_nx_tls_read(WindTlsConnection *tls, void *buffer, u32 size, u32 *read)
{
    if (!tls->authenticated) { *read = 0; return WIND_TLS_NOT_AUTHENTICATED; }
    return sslConnectionRead(&tls->connection, buffer, size, read);
}

Result wind_nx_tls_write(WindTlsConnection *tls, const void *buffer, u32 size, u32 *written)
{
    if (!tls->authenticated) { *written = 0; return WIND_TLS_NOT_AUTHENTICATED; }
    return sslConnectionWrite(&tls->connection, buffer, size, written);
}
