// The header in NativeAOT_OpenOrbis accounts for the simulator's 64-byte
// mount result, including the fields absent from OpenOrbis v0.5.4.
#include <shadps4/SaveData.h>
#include <orbis/UserService.h>
#include <fcntl.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

int32_t sceSaveDataUmount(OrbisSaveDataMountPoint *point); // orbis/SaveData.h

#define CHECK(expr) do { if (!(expr)) { printf("SAVE FAIL line=%d %s\n", __LINE__, #expr); return 1; } } while (0)

int main(int argc, char **argv) {
    setvbuf(stdout, NULL, _IONBF, 0);
    int restore = argc > 1 && !strcmp(argv[1], "restore");
    int user = -1;
    CHECK(sceUserServiceInitialize(NULL) == 0);
    CHECK(sceUserServiceGetInitialUser(&user) == 0);
    CHECK(sceSaveDataInitialize3(NULL) == 0);
    OrbisSaveDataDirName directory = {"WindNativeTest"};
    OrbisSaveDataMount2 request = {
        .userId = user, .dirName = &directory, .blocks = ORBIS_SAVE_DATA_BLOCKS_MIN2,
        .mountMode = ORBIS_SAVE_DATA_MOUNT_MODE_RDWR
    };
    OrbisSaveDataMountResult result = {0};
    int error = sceSaveDataMount2(&request, &result);
    printf("SAVE user=%d initial=0x%08x restore=%d\n", user, (unsigned)error, restore);
    if (!restore) {
        CHECK((unsigned)error == 0x809f0008); // NOT_FOUND
        request.mountMode |= ORBIS_SAVE_DATA_MOUNT_MODE_CREATE;
        CHECK(sceSaveDataMount2(&request, &result) == 0);
    } else {
        CHECK(error == 0);
    }
    CHECK(!strncmp(result.mountPoint.data, "/savedata", 9));
    OrbisSaveDataMountInfo info = {0};
    CHECK(sceSaveDataGetMountInfo(&result.mountPoint, &info) == 0);
    CHECK(info.blocks == request.blocks && info.freeBlocks <= info.blocks);
    printf("SAVE path=%s blocks=%llu free=%llu\n", result.mountPoint.data,
           (unsigned long long)info.blocks, (unsigned long long)info.freeBlocks);
    OrbisSaveDataMountResult busy = {0};
    CHECK((unsigned)sceSaveDataMount2(&request, &busy) == 0x809f0003); // BUSY
    char path[64], pending[64];
    snprintf(path, sizeof(path), "%s/game.dat", result.mountPoint.data);
    snprintf(pending, sizeof(pending), "%s/temp.dat", result.mountPoint.data);
    static const char payload[] = "WindEngine Native";
    if (!restore) {
        int file = open(pending, O_CREAT | O_WRONLY | O_TRUNC, 0600);
        CHECK(file >= 0 && write(file, payload, sizeof(payload)) == (ssize_t)sizeof(payload));
        CHECK(fsync(file) == 0 && close(file) == 0);
        CHECK(rename(pending, path) == 0);
    }
    FILE *readback = fopen(path, "rb");
    char bytes[sizeof(payload)];
    CHECK(readback && fread(bytes, 1, sizeof(bytes), readback) == sizeof(bytes));
    CHECK(!memcmp(bytes, payload, sizeof(bytes)) && fclose(readback) == 0);
    CHECK(sceSaveDataUmount(&result.mountPoint) == 0);
    CHECK((unsigned)sceSaveDataGetMountInfo(&result.mountPoint, &info) == 0x809f0004); // NOT_MOUNTED
    CHECK(sceSaveDataTerminate() == 0);
    CHECK(sceUserServiceTerminate() == 0);
    puts("SAVE PASS exit=0");
    return 0;
}
