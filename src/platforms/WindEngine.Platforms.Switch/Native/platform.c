#include <switch.h>
#include <stdint.h>
#include <string.h>
#include <errno.h>
#include <stdio.h>
#include <sys/stat.h>
#ifndef WIND_SWITCH_APPLICATION_ID
#define WIND_SWITCH_APPLICATION_ID 0ULL
#endif

uint32_t wind_nx_mount_user_save(void)
{
    uint64_t program = 0;
    Result rc = svcGetInfo(&program, InfoType_ProgramId, CUR_PROCESS_HANDLE, 0);
    if (R_FAILED(rc)) return rc;
    if (!WIND_SWITCH_APPLICATION_ID || program != WIND_SWITCH_APPLICATION_ID) return MAKERESULT(Module_Libnx, LibnxError_BadInput);

    rc = accountInitialize(AccountServiceType_Application);
    if (R_FAILED(rc)) return rc;
    AccountUid uid = {0};
    rc = accountGetPreselectedUser(&uid);
    if (R_SUCCEEDED(rc) && accountUidIsValid(&uid)) {
        // IApplicationFunctions::EnsureSaveData provisions this application's NACP-sized account save on first run.
        uint64_t required_space = 0;
        rc = serviceDispatchInOut(appletGetServiceSession_Functions(), 20, uid, required_space);
        if (R_SUCCEEDED(rc)) rc = fsdevMountSaveData("save", program, uid);
    }
    else if (R_SUCCEEDED(rc))
        rc = MAKERESULT(Module_Libnx, LibnxError_BadInput);
    accountExit();
    return rc;
}

// Pass device paths to libnx directly: a managed Unix path resolver can prepend the SD working directory.
int wind_nx_user_save_length(const char *path, int64_t *length)
{
    struct stat info;
    if (stat(path, &info) != 0) return errno == ENOENT ? 1 : -errno;
    *length = info.st_size;
    return 0;
}

int wind_nx_read_user_save(const char *path, void *bytes, size_t size)
{
    FILE *f = fopen(path, "rb");
    if (!f) return -errno;
    int rc = size && fread(bytes, 1, size, f) != size ? -EIO : 0;
    if (fclose(f) != 0) rc = -EIO;
    return rc;
}

int wind_nx_write_user_save(const char *path, const void *bytes, size_t size)
{
    char parent[FS_MAX_PATH];
    size_t length = strlen(path);
    if (length >= sizeof(parent)) return -ENAMETOOLONG;
    memcpy(parent, path, length + 1);
    for (char *end = parent + strlen("save:/"); *end; end++) {
        if (*end != '/') continue;
        *end = '\0';
        if (mkdir(parent, 0777) != 0 && errno != EEXIST) return -errno;
        *end = '/';
    }
    FILE *f = fopen(path, "wb");
    if (!f) return -errno;
    int rc = size && fwrite(bytes, 1, size, f) != size ? -EIO : 0;
    if (fclose(f) != 0) rc = -EIO;
    return rc;
}

uint32_t wind_nx_commit_user_save(void) { return fsdevCommitDevice("save"); }
void wind_nx_unmount_user_save(void) { fsdevUnmountDevice("save"); }

uint32_t wind_nx_show_error(const char *message, const char *details)
{
    if (!message)
    {
        return MAKERESULT(Module_Libnx, LibnxError_BadInput);
    }
    /* On 10.0.0+, ErrorType_Application is unsafe in hbmenu applet mode. */
    if (appletGetAppletType() == AppletType_Application || appletGetAppletType() == AppletType_SystemApplication)
    {
        ErrorApplicationConfig config;
        Result result = errorApplicationCreate(&config, message, details);
        return R_SUCCEEDED(result) ? errorApplicationShow(&config) : result;
    }
    ErrorSystemConfig config;
    Result result = errorSystemCreate(&config, message, details);
    return R_SUCCEEDED(result) ? errorSystemShow(&config) : result;
}
