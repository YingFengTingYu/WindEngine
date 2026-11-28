#include <napi/native_api.h>
#include <dlfcn.h>
#include <hilog/log.h>

#ifndef WIND_GAME_LIBRARY
#define WIND_GAME_LIBRARY "libgame.so"
#endif

namespace
{
napi_value Initialize(napi_env env, napi_value exports)
{
    static void *optionalOpenGL = dlopen("libGLv4.so", RTLD_NOW | RTLD_GLOBAL);
    (void)optionalOpenGL;
    // Process-lifetime NativeAOT code must remain mapped while its workers exist.
    static void *game = dlopen(WIND_GAME_LIBRARY, RTLD_NOW);
    if (!game)
    {
        OH_LOG_Print(LOG_APP, LOG_ERROR, 0, "WindEngine", "Cannot load game: %{public}s", dlerror());
        return exports;
    }
    auto initialize = reinterpret_cast<napi_value (*)(napi_env, napi_value)>(dlsym(game, "wind_oh_initialize"));
    if (!initialize)
    {
        napi_throw_error(env, nullptr, "The game does not export wind_oh_initialize.");
        return exports;
    }
    return initialize(env, exports);
}
} // namespace
NAPI_MODULE(entry, Initialize)
