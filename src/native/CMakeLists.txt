cmake_minimum_required(VERSION 3.20)
project(modular_render_native VERSION 1.10.1 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

option(MR_ENABLE_LIBAV "Link FFmpeg libavcodec/libavformat/libavutil/libswscale when available" ON)
set(MR_GDEXTENSION_OUTPUT_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../ModularRender.App/addons/modular_render_native/bin"
    CACHE PATH "Output root directory for Godot GDExtension binaries")

# Platform-specific output subdirectory matching modular_render_native.gdextension
if(WIN32)
    set(MR_PLATFORM_SUBDIR "windows")
elseif(APPLE)
    set(MR_PLATFORM_SUBDIR "macos")
else()
    set(MR_PLATFORM_SUBDIR "linux")
endif()

add_library(modular_render_native SHARED
    src/mr_sph_solver.cpp
    src/mr_libav_encoder.cpp
    src/mr_native_api.cpp
    src/mr_gdextension_entry.cpp
)

target_include_directories(modular_render_native PRIVATE
    "${CMAKE_CURRENT_SOURCE_DIR}/include"
)

target_compile_definitions(modular_render_native PRIVATE
    MR_NATIVE_EXPORTS=1
)

if(MSVC)
    target_compile_options(modular_render_native PRIVATE /W4 $<$<NOT:$<CONFIG:Debug>>:/O2>)
else()
    target_compile_options(modular_render_native PRIVATE -Wall -Wextra -fvisibility=hidden $<$<NOT:$<CONFIG:Debug>>:-O3>)
endif()

# Optional libav detection via pkg-config
set(MR_LIBAV_FOUND OFF)
if(MR_ENABLE_LIBAV)
    find_package(PkgConfig QUIET)
    if(PkgConfig_FOUND)
        pkg_check_modules(MR_LIBAV QUIET IMPORTED_TARGET libavcodec libavformat libavutil libswscale)
        if(MR_LIBAV_FOUND)
            message(STATUS "modular_render_native: libav found (${MR_LIBAV_VERSION}) — native video encoder ENABLED")
            target_compile_definitions(modular_render_native PRIVATE MR_HAS_LIBAV=1)
            target_link_libraries(modular_render_native PRIVATE PkgConfig::MR_LIBAV)
        else()
            message(STATUS "modular_render_native: libav dev packages not found — native video encoder disabled (FFmpeg CLI fallback active)")
            target_compile_definitions(modular_render_native PRIVATE MR_HAS_LIBAV=0)
        endif()
    else()
        message(STATUS "modular_render_native: pkg-config not found — native video encoder disabled (FFmpeg CLI fallback active)")
        target_compile_definitions(modular_render_native PRIVATE MR_HAS_LIBAV=0)
    endif()
else()
    target_compile_definitions(modular_render_native PRIVATE MR_HAS_LIBAV=0)
endif()

set(MR_FINAL_BIN_DIR "${MR_GDEXTENSION_OUTPUT_DIR}/${MR_PLATFORM_SUBDIR}")
set_target_properties(modular_render_native PROPERTIES
    PREFIX "${CMAKE_SHARED_LIBRARY_PREFIX}"
    OUTPUT_NAME "modular_render_native"
    RUNTIME_OUTPUT_DIRECTORY "${MR_FINAL_BIN_DIR}"
    LIBRARY_OUTPUT_DIRECTORY "${MR_FINAL_BIN_DIR}"
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}/lib"
)

foreach(CFG DEBUG RELEASE RELWITHDEBINFO MINSIZEREL)
    set_target_properties(modular_render_native PROPERTIES
        RUNTIME_OUTPUT_DIRECTORY_${CFG} "${MR_FINAL_BIN_DIR}"
        LIBRARY_OUTPUT_DIRECTORY_${CFG} "${MR_FINAL_BIN_DIR}"
    )
endforeach()

option(MR_BUILD_NATIVE_TESTS "Build standalone C++20 CTest suite for modular_render_native" ON)
if(MR_BUILD_NATIVE_TESTS)
    enable_testing()
    add_executable(mr_native_tests tests/mr_native_tests.cpp)
    target_include_directories(mr_native_tests PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/include")
    target_link_libraries(mr_native_tests PRIVATE modular_render_native)
    if(NOT WIN32 AND NOT APPLE)
        set_target_properties(mr_native_tests PROPERTIES
            BUILD_RPATH "${MR_FINAL_BIN_DIR}"
        )
    elseif(APPLE)
        set_target_properties(mr_native_tests PROPERTIES
            BUILD_RPATH "${MR_FINAL_BIN_DIR}"
        )
    endif()
    add_test(NAME mr_native_tests COMMAND mr_native_tests)
    if(WIN32)
        set_tests_properties(mr_native_tests PROPERTIES
            ENVIRONMENT_MODIFICATION "PATH=path_list_prepend:${MR_FINAL_BIN_DIR}"
        )
    endif()
endif()
