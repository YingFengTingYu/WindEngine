cmake_minimum_required(VERSION 3.15...3.31)

project(WindEngineSdl2 LANGUAGES C CXX)

include(FetchContent)
set(CMAKE_POLICY_VERSION_MINIMUM 3.5)
set(SDL_SHARED OFF CACHE BOOL "" FORCE)
set(SDL_STATIC ON CACHE BOOL "" FORCE)
set(SDL_STATIC_PIC ON CACHE BOOL "" FORCE)
set(SDL2_DISABLE_SDL2MAIN ON CACHE BOOL "" FORCE)
set(SDL2_DISABLE_INSTALL ON CACHE BOOL "" FORCE)
set(SDL2_DISABLE_UNINSTALL ON CACHE BOOL "" FORCE)
set(SDL_TEST OFF CACHE BOOL "" FORCE)
set(SDL_TESTS OFF CACHE BOOL "" FORCE)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
if(MSVC AND CMAKE_C_COMPILER_ARCHITECTURE_ID MATCHES "^ARM64")
    # SDL's fallback CRT does not supply the Arm64 runtime support needed by current MSVC.
    set(SDL_LIBC ON CACHE BOOL "" FORCE)
endif()

FetchContent_Declare(sdl2
    URL https://github.com/libsdl-org/SDL/releases/download/release-2.32.10/SDL2-2.32.10.tar.gz
    URL_HASH SHA256=5f5993c530f084535c65a6879e9b26ad441169b3e25d789d83287040a9ca5165
)
FetchContent_MakeAvailable(sdl2)

if(CMAKE_SYSTEM_NAME STREQUAL "Darwin")
    # Keep the build machine's SDL source path out of the distributed archive.
    target_compile_options(SDL2-static PRIVATE "-ffile-prefix-map=${sdl2_SOURCE_DIR}=.")
endif()

set_target_properties(SDL2-static PROPERTIES
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/$<CONFIG>"
    OUTPUT_NAME "WindEngineSDL2"
)
install(TARGETS SDL2-static ARCHIVE DESTINATION .)

if(CMAKE_SYSTEM_NAME STREQUAL "Linux" OR CMAKE_SYSTEM_NAME STREQUAL "Darwin")
    # SDL enables drivers according to the headers and libraries available at configure time.
    get_target_property(sdl_libraries SDL2-static LINK_LIBRARIES)
    set(sdl_link_args)
    foreach(library IN LISTS sdl_libraries)
        if(library STREQUAL "$<BUILD_INTERFACE:sdl-build-options>")
            continue()
        elseif(library MATCHES "^\\$<LINK_LIBRARY:FRAMEWORK,([^>]+)>$")
            list(APPEND sdl_link_args "-Wl,-framework,${CMAKE_MATCH_1}")
        elseif(library MATCHES "^\\$<LINK_LIBRARY:WEAK_FRAMEWORK,([^>]+)>$")
            list(APPEND sdl_link_args "-Wl,-weak_framework,${CMAKE_MATCH_1}")
        elseif(TARGET "${library}")
            list(APPEND sdl_link_args "\"$<TARGET_LINKER_FILE:${library}>\"")
        elseif(IS_ABSOLUTE "${library}")
            list(APPEND sdl_link_args "\"${library}\"")
        elseif(library MATCHES "^-")
            list(APPEND sdl_link_args "${library}")
        else()
            list(APPEND sdl_link_args "-l${library}")
        endif()
    endforeach()
    string(REPLACE ";" "\n" sdl_link_content "${sdl_link_args}")
    file(GENERATE OUTPUT "$<TARGET_FILE:SDL2-static>.link" CONTENT "${sdl_link_content}\n")
    install(FILES "$<TARGET_FILE:SDL2-static>.link" DESTINATION .)
endif()
