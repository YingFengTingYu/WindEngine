#include <shadps4/SystemService.h>
#include <stdio.h>

_Static_assert(sizeof(OrbisSystemServiceEvent) == 8196, "SystemService event");
_Static_assert(sizeof(OrbisSystemServiceDisplaySafeAreaInfo) == 132, "safe-area info");

int main(void) {
    OrbisSystemServiceDisplaySafeAreaInfo info = {0};
    OrbisSystemServiceEvent event = {0};
    int rc = sceSystemServiceGetDisplaySafeAreaInfo(&info);
    int empty = sceSystemServiceReceiveEvent(&event);
    printf("SYSTEM safe area status=0x%x ratio=%.2f event=0x%x\n", rc, (double)info.ratio, empty);
    if (rc != 0 || info.ratio != 1.0f || (unsigned)empty != 0x80a10004U) return 1;
    puts("SYSTEM PASS exit=0");
    return 0;
}
