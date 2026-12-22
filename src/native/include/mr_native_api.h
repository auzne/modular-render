#pragma once

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32) || defined(__CYGWIN__)
  #if defined(MR_NATIVE_EXPORTS)
    #define MR_API __declspec(dllexport)
  #else
    #define MR_API __declspec(dllimport)
  #endif
#else
  #define MR_API __attribute__((visibility("default")))
#endif

#define MR_NATIVE_ABI_VERSION 1

typedef enum MrStatus {
    MR_OK = 0,
    MR_ERR_INVALID_ARG = -1,
    MR_ERR_UNAVAILABLE = -2,
    MR_ERR_ALLOC = -3,
    MR_ERR_IO = -4,
    MR_ERR_ENCODE = -5,
    MR_ERR_STATE = -6
} MrStatus;

typedef enum MrSphEmitterMode {
    MR_SPH_EMITTER_DAM_BREAK = 0,
    MR_SPH_EMITTER_BASIN_POOL = 1,
    MR_SPH_EMITTER_FOUNTAIN = 2
} MrSphEmitterMode;

typedef struct MrSphConfig {
    int32_t particle_count;
    int32_t emitter_mode;
    uint32_t seed;
    float domain_width;
    float domain_height;
    float domain_depth;
    float smoothing_radius;
    float rest_density;
    float stiffness;
    float viscosity;
    float gravity;
    float damping;
    float fixed_dt;
} MrSphConfig;

typedef struct MrSphCollider {
    float x;
    float y;
    float z;
    float radius;
    float vx;
    float vy;
    float vz;
} MrSphCollider;

typedef struct MrVideoConfig {
    const char* output_path;
    const char* codec_name;
    const char* container_format;
    int32_t width;
    int32_t height;
    int32_t fps;
    int32_t crf;
    int32_t bitrate_kbps;
} MrVideoConfig;

/* --- Runtime & Capabilities --- */
MR_API int32_t mr_native_get_abi_version(void);
MR_API int32_t mr_native_has_sph_solver(void);
MR_API int32_t mr_native_has_libav_encoder(void);
MR_API int32_t mr_native_get_libav_version(char* out_buffer, int32_t buffer_len);
MR_API int32_t mr_native_get_build_info(char* out_buffer, int32_t buffer_len);

/* --- Deterministic 3D SPH Liquid Solver --- */
MR_API void* mr_sph_create(const MrSphConfig* config);
MR_API void mr_sph_destroy(void* handle);
MR_API int32_t mr_sph_reset(void* handle);
MR_API int32_t mr_sph_step(void* handle, const MrSphCollider* colliders, int32_t collider_count);
MR_API int32_t mr_sph_evaluate_at_time(
    void* handle,
    float target_time_seconds,
    const MrSphCollider* colliders,
    int32_t collider_count);
MR_API int32_t mr_sph_copy_particles(const void* handle, float* out_xyz_speed, int32_t max_particles);
MR_API float mr_sph_get_time(const void* handle);
MR_API int32_t mr_sph_get_step_count(const void* handle);

/* --- Optional Native libav Video Encoder --- */
MR_API int32_t mr_libav_has_codec(const char* codec_name);
MR_API void* mr_libav_encoder_create(
    const MrVideoConfig* config,
    char* resolved_codec_buf,
    int32_t resolved_codec_buf_len,
    char* error_buf,
    int32_t error_buf_len);
MR_API int32_t mr_libav_encoder_write_rgba8(
    void* handle,
    const uint8_t* rgba_data,
    int32_t byte_length,
    char* error_buf,
    int32_t error_buf_len);
MR_API int32_t mr_libav_encoder_finish(void* handle, char* error_buf, int32_t error_buf_len);
MR_API void mr_libav_encoder_destroy(void* handle);

#ifdef __cplusplus
}
#endif
