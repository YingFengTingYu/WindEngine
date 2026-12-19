#pragma once

#include <cinttypes>
#include <cstdio>
#include <dlfcn.h>

// The embedding library is provided by the installed Mono runtime. Keep it loaded
// until process exit; Mono retains process-wide state after JIT cleanup.
inline int wind_haiku_run_mono(const char* runtime, char* game, const void* services, char* argument)
{
    if (runtime[0] != '/' || game[0] != '/') {
        std::fputs("Mono runtime and game paths must be absolute.\n", stderr);
        return 2;
    }
    void* library = dlopen(runtime, RTLD_NOW | RTLD_GLOBAL);
    if (!library) {
        std::fprintf(stderr, "Cannot open classic Mono: %s\n", dlerror());
        return 1;
    }

    struct Domain;
    struct Assembly;
    auto configure = reinterpret_cast<void (*)(const char*)>(dlsym(library, "mono_config_parse"));
    auto init = reinterpret_cast<Domain* (*)(const char*, const char*)>(dlsym(library, "mono_jit_init_version"));
    auto load = reinterpret_cast<Assembly* (*)(Domain*, const char*)>(dlsym(library, "mono_domain_assembly_open"));
    auto run = reinterpret_cast<int (*)(Domain*, Assembly*, int, char**)>(dlsym(library, "mono_jit_exec"));
    auto close = reinterpret_cast<void (*)(Domain*)>(dlsym(library, "mono_jit_cleanup"));
    if (!configure || !init || !load || !run || !close) {
        std::fputs("The supplied runtime is missing classic Mono hosting exports.\n", stderr);
        dlclose(library);
        return 1;
    }

    configure(nullptr);
    Domain* domain = init("WindEngine Haiku", "v4.0.30319");
    if (!domain) {
        std::fputs("Cannot initialize classic Mono.\n", stderr);
        return 1;
    }

    Assembly* assembly = load(domain, game);
    int result = 1;
    if (assembly) {
        char option[] = "--haiku-host-services";
        char address[3 * sizeof(uintptr_t) + 1];
        std::snprintf(address, sizeof(address), "%" PRIuPTR, reinterpret_cast<uintptr_t>(services));
        // mono_jit_exec uses argv[0] as the assembly path, not a Main argument.
        char* arguments[] = {game, option, address, argument, nullptr};
        result = run(domain, assembly, argument ? 4 : 3, arguments);
    } else {
        std::fprintf(stderr, "Cannot load the Mono game: %s\n", game);
    }
    close(domain);
    return result;
}
