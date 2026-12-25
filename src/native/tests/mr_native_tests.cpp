#include "mr_native_api.h"

#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

namespace {

int g_failures = 0;

void expect(bool condition, const char* expr, int line) {
    if (!condition) {
        std::fprintf(stderr, "FAIL (line %d): %s\n", line, expr);
        ++g_failures;
    }
}

#define EXPECT(cond) expect((cond), #cond, __LINE__)

void test_abi_and_metadata() {
    EXPECT(mr_native_get_abi_version() == MR_NATIVE_ABI_VERSION);
    EXPECT(mr_native_has_sph_solver() == 1);

    char info[256] = {};
    const int32_t len = mr_native_get_build_info(info, static_cast<int32_t>(sizeof(info)));
    EXPECT(len > 0);
    EXPECT(std::strstr(info, "modular_render_native") != nullptr);
}

void test_sph_null_and_invalid_args() {
    EXPECT(mr_sph_create(nullptr) == nullptr);
    EXPECT(mr_sph_reset(nullptr) == MR_ERR_INVALID_ARG);
    EXPECT(mr_sph_step(nullptr, nullptr, 0) == MR_ERR_INVALID_ARG);
    EXPECT(mr_sph_evaluate_at_time(nullptr, 1.0f, nullptr, 0) == MR_ERR_INVALID_ARG);
    EXPECT(mr_sph_copy_particles(nullptr, nullptr, 10) == 0);
    EXPECT(mr_sph_get_time(nullptr) == 0.0f);
    EXPECT(mr_sph_get_step_count(nullptr) == 0);
}

void test_sph_extreme_grid_and_time_clamping() {
    MrSphConfig cfg{};
    cfg.particle_count = 64;
    cfg.emitter_mode = MR_SPH_EMITTER_FOUNTAIN;
    cfg.seed = 42u;
    // Previously 40.0 / 0.06 -> 668^3 = 298M cells (~1.19 GB OOM). Must now stay bounded <= 2M cells.
    cfg.domain_width = 40.0f;
    cfg.domain_height = 40.0f;
    cfg.domain_depth = 40.0f;
    cfg.smoothing_radius = 0.06f;
    cfg.rest_density = 1000.0f;
    cfg.stiffness = 18.0f;
    cfg.viscosity = 1.8f;
    cfg.gravity = -9.81f;
    cfg.damping = 0.35f;
    cfg.fixed_dt = 1.0f / 60.0f;

    void* handle = mr_sph_create(&cfg);
    EXPECT(handle != nullptr);
    if (handle == nullptr) {
        return;
    }

    // Negative collider count or null colliders with positive count must fail safely.
    EXPECT(mr_sph_step(handle, nullptr, -1) == MR_ERR_INVALID_ARG);
    EXPECT(mr_sph_step(handle, nullptr, 2) == MR_ERR_INVALID_ARG);
    EXPECT(mr_sph_evaluate_at_time(handle, 0.1f, nullptr, 1) == MR_ERR_INVALID_ARG);

    // Huge finite time (1e20f) must clamp safely without lround UB/overflow.
    EXPECT(mr_sph_evaluate_at_time(handle, 1e20f, nullptr, 0) == MR_OK);
    EXPECT(mr_sph_get_step_count(handle) == 1800);

    // NaN / negative time resets cleanly to step 0.
    EXPECT(mr_sph_evaluate_at_time(handle, -5.0f, nullptr, 0) == MR_OK);
    EXPECT(mr_sph_get_step_count(handle) == 0);

    std::vector<float> buf(static_cast<size_t>(cfg.particle_count) * 4u, 0.0f);
    const int32_t copied = mr_sph_copy_particles(handle, buf.data(), cfg.particle_count);
    EXPECT(copied == cfg.particle_count);
    for (float v : buf) {
        EXPECT(std::isfinite(v));
    }

    mr_sph_destroy(handle);
}

void test_libav_invalid_configs() {
    char codec[64] = {};
    char err[256] = {};

    EXPECT(mr_libav_encoder_create(nullptr, codec, 64, err, 256) == nullptr);
    EXPECT(mr_libav_encoder_write_rgba8(nullptr, nullptr, 0, err, 256) == MR_ERR_INVALID_ARG);
    EXPECT(mr_libav_encoder_finish(nullptr, err, 256) == MR_ERR_INVALID_ARG);

    MrVideoConfig bad{};
    bad.output_path = "/tmp/mr_native_test_invalid.mp4";
    bad.codec_name = "libx264";
    bad.container_format = "mp4";
    bad.width = 32768; // Exceeds 16384 upper bound
    bad.height = 1080;
    bad.fps = 30;
    bad.crf = 23;
    bad.bitrate_kbps = 0;

    EXPECT(mr_libav_encoder_create(&bad, codec, 64, err, 256) == nullptr);
    EXPECT(err[0] != '\0');
}

} // namespace

int main() {
    test_abi_and_metadata();
    test_sph_null_and_invalid_args();
    test_sph_extreme_grid_and_time_clamping();
    test_libav_invalid_configs();

    if (g_failures > 0) {
        std::fprintf(stderr, "mr_native_tests: %d failure(s)\n", g_failures);
        return EXIT_FAILURE;
    }

    std::printf("mr_native_tests: all tests passed.\n");
    return EXIT_SUCCESS;
}
