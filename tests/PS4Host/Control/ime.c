#include <stddef.h>
#include <orbis/Pad.h>
#include <orbis/UserService.h>
#include <orbis/libkernel.h>
#include <shadps4/ImeDialog.h>
#include <stdio.h>

// OpenOrbis v0.5.4 and the publicly documented shadPS4 11557f2 signatures.
int32_t sceImeDialogInit(const OrbisImeDialogSetting *param, OrbisImeSettingsExtended *extended);
int32_t sceImeDialogGetResult(OrbisDialogResult *result);

_Static_assert(sizeof(OrbisImeDialogSetting) == 96, "IME settings");
_Static_assert(offsetof(OrbisImeDialogSetting, inputTextBuffer) == 40, "IME text");
_Static_assert(sizeof(OrbisDialogResult) == 16, "IME result");
_Static_assert(sizeof(wchar_t) == 2, "UTF-16");

#define CHECK(expr) do { if (!(expr)) { printf("IME FAIL line=%d %s\n", __LINE__, #expr); return 1; } } while (0)

int main(void) {
    setvbuf(stdout, NULL, _IONBF, 0);
    int user = -1;
    CHECK(sceUserServiceInitialize(NULL) == 0);
    CHECK(sceUserServiceGetInitialUser(&user) == 0);
    CHECK(scePadInit() == 0);
    int pad = scePadOpen(user, ORBIS_PAD_PORT_TYPE_STANDARD, 0, NULL);
    CHECK(pad >= 0);
    for (int round = 0; round < 3; ++round) {
        if (round == 1) {
            puts("IME WAIT reopen");
            OrbisPadData state = {0};
            for (int i = 0; i < 700 && !(state.buttons & ORBIS_PAD_BUTTON_OPTIONS); ++i) {
                sceKernelUsleep(10000);
                CHECK(scePadReadState(pad, &state) == 0);
            }
            CHECK(state.buttons & ORBIS_PAD_BUTTON_OPTIONS);
        }
        wchar_t text[65] = L"Pad";
        OrbisImeDialogSetting options = {
            .userId = (uint32_t)user, .maxTextLength = 64, .inputTextBuffer = text,
            .posx = 960, .posy = 540, .horizontalAlignment = ORBIS_H_CENTER, .verticalAlignment = ORBIS_V_CENTER
        };
        CHECK(sceImeDialogGetStatus() == ORBIS_DIALOG_STATUS_NONE);
        int status = sceImeDialogInit(&options, NULL);
        printf("IME round=%d init=0x%x\n", round, status);
        CHECK(status == 0 && sceImeDialogGetStatus() == ORBIS_DIALOG_STATUS_RUNNING);
        if (round == 0) puts("IME WAIT edit");
        else if (round == 1) puts("IME WAIT cancel");
        else CHECK(sceImeDialogAbort() == 0);
        for (int i = 0; i < 700 && sceImeDialogGetStatus() == ORBIS_DIALOG_STATUS_RUNNING; ++i) {
            sceKernelUsleep(10000);
        }
        CHECK(sceImeDialogGetStatus() == ORBIS_DIALOG_STATUS_STOPPED);
        OrbisDialogResult result = {0};
        CHECK(sceImeDialogGetResult(&result) == 0);
        CHECK(sceImeDialogTerm() == 0);
        int length = 0;
        while (length < 65 && text[length]) ++length;
        printf("IME round=%d result=%d length=%d\n", round, result.endstatus, length);
        CHECK((int)result.endstatus == round);
        if (round == 0) CHECK(length == 4);
        else CHECK(length == 3 && text[0] == 'P' && text[1] == 'a' && text[2] == 'd');
    }
    CHECK(scePadClose(pad) == 0);
    CHECK(sceUserServiceTerminate() == 0);
    puts("IME PASS exit=0");
    return 0;
}
