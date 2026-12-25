#include "mr_native_api.h"
#include "mr_libav_encoder.hpp"
#include "mr_sph_solver.hpp"

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <exception>
#include <new>
#include <string>

namespace {

int32_t copy_str(const std::string& src, char* dst, int32_t dst_len) {
    if (dst == nullptr || dst_len <= 0) {
        return static_cast<int32_t>(src.size());
    }
    const size_t n = std::min(src.size(), static_cast<size_t>(dst_len - 1));
    if (n > 0) {
        std::memcpy(dst, src.data(), n);
    }
    dst[n] = '\0';
    return static_cast<int32_t>(n);
}

} // namespace

extern "C" {

MR_API int32_t mr_native_get_abi_version(void) {
    return MR_NATIVE_ABI_VERSION;
}

MR_API int32_t mr_native_has_sph_solver(void) {
    return 1;
}

MR_API int32_t mr_native_has_libav_encoder(void) {
    return modular_render::native::LibavVideoEncoder::is_compiled() ? 1 : 0;
}

MR_API int32_t mr_native_get_libav_version(char* out_buffer, int32_t buffer_len) {
    try {
        return copy_str(modular_render::native::LibavVideoEncoder::version_string(), out_buffer, buffer_len);
    } catch (...) {
        return 0;
    }
}

MR_API int32_t mr_native_get_build_info(char* out_buffer, int32_t buffer_len) {
    try {
        std::string info = "modular_render_native ABI v" + std::to_string(MR_NATIVE_ABI_VERSION)
            + " | SPH=enabled | libav="
            + (modular_render::native::LibavVideoEncoder::is_compiled()
                ? modular_render::native::LibavVideoEncoder::version_string()
                : std::string("disabled"));
        return copy_str(info, out_buffer, buffer_len);
    } catch (...) {
        return 0;
    }
}

MR_API void* mr_sph_create(const MrSphConfig* config) {
    if (config == nullptr) {
        return nullptr;
    }
    try {
        return new modular_render::native::SphLiquidSolver(*config);
    } catch (...) {
        return nullptr;
    }
}

MR_API void mr_sph_destroy(void* handle) {
    try {
        delete static_cast<modular_render::native::SphLiquidSolver*>(handle);
    } catch (...) {
    }
}

MR_API int32_t mr_sph_reset(void* handle) {
    if (handle == nullptr) {
        return MR_ERR_INVALID_ARG;
    }
    try {
        static_cast<modular_render::native::SphLiquidSolver*>(handle)->reset();
        return MR_OK;
    } catch (...) {
        return MR_ERR_STATE;
    }
}

MR_API int32_t mr_sph_step(void* handle, const MrSphCollider* colliders, int32_t collider_count) {
    if (handle == nullptr || collider_count < 0 || (collider_count > 0 && colliders == nullptr)) {
        return MR_ERR_INVALID_ARG;
    }
    try {
        static_cast<modular_render::native::SphLiquidSolver*>(handle)->step(colliders, collider_count);
        return MR_OK;
    } catch (...) {
        return MR_ERR_STATE;
    }
}

MR_API int32_t mr_sph_evaluate_at_time(
    void* handle,
    float target_time_seconds,
    const MrSphCollider* colliders,
    int32_t collider_count) {
    if (handle == nullptr || collider_count < 0 || (collider_count > 0 && colliders == nullptr)) {
        return MR_ERR_INVALID_ARG;
    }
    try {
        static_cast<modular_render::native::SphLiquidSolver*>(handle)->evaluate_at_time(
            target_time_seconds, colliders, collider_count);
        return MR_OK;
    } catch (...) {
        return MR_ERR_STATE;
    }
}

MR_API int32_t mr_sph_copy_particles(const void* handle, float* out_xyz_speed, int32_t max_particles) {
    if (handle == nullptr || out_xyz_speed == nullptr || max_particles <= 0) {
        return 0;
    }
    try {
        return static_cast<const modular_render::native::SphLiquidSolver*>(handle)->copy_particles(
            out_xyz_speed, max_particles);
    } catch (...) {
        return 0;
    }
}

MR_API float mr_sph_get_time(const void* handle) {
    if (handle == nullptr) {
        return 0.0f;
    }
    return static_cast<const modular_render::native::SphLiquidSolver*>(handle)->current_time();
}

MR_API int32_t mr_sph_get_step_count(const void* handle) {
    if (handle == nullptr) {
        return 0;
    }
    return static_cast<const modular_render::native::SphLiquidSolver*>(handle)->step_count();
}

MR_API int32_t mr_libav_has_codec(const char* codec_name) {
    return modular_render::native::LibavVideoEncoder::has_codec(codec_name) ? 1 : 0;
}

MR_API void* mr_libav_encoder_create(
    const MrVideoConfig* config,
    char* resolved_codec_buf,
    int32_t resolved_codec_buf_len,
    char* error_buf,
    int32_t error_buf_len) {
    if (config == nullptr) {
        copy_str("MrVideoConfig is null.", error_buf, error_buf_len);
        return nullptr;
    }

    try {
        std::string resolved;
        std::string error;
        auto* encoder = modular_render::native::LibavVideoEncoder::create(*config, resolved, error);
        if (encoder == nullptr) {
            copy_str(error, error_buf, error_buf_len);
            return nullptr;
        }

        copy_str(resolved, resolved_codec_buf, resolved_codec_buf_len);
        copy_str("", error_buf, error_buf_len);
        return encoder;
    } catch (const std::exception& ex) {
        copy_str(ex.what(), error_buf, error_buf_len);
        return nullptr;
    } catch (...) {
        copy_str("Unexpected native exception in mr_libav_encoder_create.", error_buf, error_buf_len);
        return nullptr;
    }
}

MR_API int32_t mr_libav_encoder_write_rgba8(
    void* handle,
    const uint8_t* rgba_data,
    int32_t byte_length,
    char* error_buf,
    int32_t error_buf_len) {
    if (handle == nullptr) {
        copy_str("Encoder handle is null.", error_buf, error_buf_len);
        return MR_ERR_INVALID_ARG;
    }

    try {
        std::string error;
        const int32_t status = static_cast<modular_render::native::LibavVideoEncoder*>(handle)->write_rgba8(
            rgba_data, byte_length, error);
        if (status != MR_OK) {
            copy_str(error, error_buf, error_buf_len);
        }
        return status;
    } catch (const std::exception& ex) {
        copy_str(ex.what(), error_buf, error_buf_len);
        return MR_ERR_ENCODE;
    } catch (...) {
        copy_str("Unexpected native exception in mr_libav_encoder_write_rgba8.", error_buf, error_buf_len);
        return MR_ERR_ENCODE;
    }
}

MR_API int32_t mr_libav_encoder_finish(void* handle, char* error_buf, int32_t error_buf_len) {
    if (handle == nullptr) {
        copy_str("Encoder handle is null.", error_buf, error_buf_len);
        return MR_ERR_INVALID_ARG;
    }

    try {
        std::string error;
        const int32_t status = static_cast<modular_render::native::LibavVideoEncoder*>(handle)->finish(error);
        if (status != MR_OK) {
            copy_str(error, error_buf, error_buf_len);
        }
        return status;
    } catch (const std::exception& ex) {
        copy_str(ex.what(), error_buf, error_buf_len);
        return MR_ERR_ENCODE;
    } catch (...) {
        copy_str("Unexpected native exception in mr_libav_encoder_finish.", error_buf, error_buf_len);
        return MR_ERR_ENCODE;
    }
}

MR_API void mr_libav_encoder_destroy(void* handle) {
    try {
        delete static_cast<modular_render::native::LibavVideoEncoder*>(handle);
    } catch (...) {
    }
}

} // extern "C"
