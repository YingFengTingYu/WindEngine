cmake_minimum_required(VERSION 3.15...3.31)

project(WindEngineHlslcc LANGUAGES C CXX)

include(FetchContent)
set(HLSLCC_LIBRARY_SHARED OFF CACHE BOOL "Build HLSLcc as a static library." FORCE)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
set(CMAKE_POLICY_VERSION_MINIMUM 3.5)
FetchContent_Declare(hlslcc_source
    URL https://codeload.github.com/Unity-Technologies/HLSLcc/zip/3ea1fcd6bd0ac445bc078de0bf32f0950188577b
    URL_HASH SHA256=798c09fa2dbe9d9b81aff54b55e78359571b0d5d886f107db1d9c045fd0211c4
)
FetchContent_MakeAvailable(hlslcc_source)

add_executable(WindEngineHlslcc main.cpp)
set_target_properties(WindEngineHlslcc PROPERTIES OUTPUT_NAME Hlslcc)
target_compile_features(WindEngineHlslcc PRIVATE cxx_std_11)
target_link_libraries(WindEngineHlslcc PRIVATE hlslcc)

if(MSVC)
    target_compile_options(WindEngineHlslcc PRIVATE /W4 /permissive- /Brepro)
    target_link_options(WindEngineHlslcc PRIVATE /Brepro)
endif()
