#pragma once

#include "mr_native_api.h"

#include <cstdint>
#include <string>

namespace modular_render::native {

class LibavVideoEncoder {
public:
    static bool is_compiled();
    static std::string version_string();
    static bool has_codec(const char* codec_name);

    static LibavVideoEncoder* create(
        const MrVideoConfig& config,
        std::string& resolved_codec,
        std::string& error_out);

    ~LibavVideoEncoder();

    LibavVideoEncoder(const LibavVideoEncoder&) = delete;
    LibavVideoEncoder& operator=(const LibavVideoEncoder&) = delete;

    int32_t write_rgba8(const uint8_t* rgba_data, int32_t byte_length, std::string& error_out);
    int32_t finish(std::string& error_out);

private:
    LibavVideoEncoder() = default;

    struct Impl;
    Impl* impl_ = nullptr;
};

} // namespace modular_render::native
