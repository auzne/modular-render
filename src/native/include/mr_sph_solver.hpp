#pragma once

#include "mr_native_api.h"

#include <cstdint>
#include <vector>

namespace modular_render::native {

/// Deterministic 3D Weakly-Compressible Smoothed Particle Hydrodynamics (WCSPH) fluid solver
/// accelerated with a flat O(N) spatial hash grid (zero nondeterministic map ordering).
class SphLiquidSolver {
public:
    explicit SphLiquidSolver(const MrSphConfig& raw_config);

    void reset();
    void step(const MrSphCollider* colliders, int32_t collider_count);
    void evaluate_at_time(float target_time_seconds, const MrSphCollider* colliders, int32_t collider_count);

    int32_t copy_particles(float* out_xyz_speed, int32_t max_particles) const;
    float current_time() const { return current_time_; }
    int32_t step_count() const { return step_count_; }
    int32_t particle_count() const { return config_.particle_count; }

private:
    struct Vec3 {
        float x = 0.0f;
        float y = 0.0f;
        float z = 0.0f;
    };

    static MrSphConfig sanitize_config(const MrSphConfig& cfg);
    static uint32_t next_rand(uint32_t& state);
    static float rand_unit(uint32_t& state);

    void build_spatial_grid();
    void compute_density_and_pressure();
    void compute_forces_and_integrate(const MrSphCollider* colliders, int32_t collider_count);
    void emit_fountain_particles();

    int32_t cell_index(int32_t cx, int32_t cy, int32_t cz) const;
    void pos_to_cell(const Vec3& p, int32_t& cx, int32_t& cy, int32_t& cz) const;

    MrSphConfig config_;
    float particle_mass_ = 1.0f;
    float h_ = 0.18f;
    float h2_ = 0.0324f;
    float poly6_coeff_ = 1.0f;
    float spiky_grad_coeff_ = -1.0f;
    float visc_lap_coeff_ = 1.0f;

    int32_t grid_nx_ = 1;
    int32_t grid_ny_ = 1;
    int32_t grid_nz_ = 1;
    float inv_cell_size_ = 1.0f;
    float half_w_ = 1.0f;
    float half_d_ = 1.0f;

    float current_time_ = 0.0f;
    int32_t step_count_ = 0;
    uint32_t rng_state_ = 1337u;

    std::vector<Vec3> pos_;
    std::vector<Vec3> vel_;
    std::vector<Vec3> force_;
    std::vector<float> density_;
    std::vector<float> pressure_;

    // Flat deterministic spatial hash linked-list storage
    std::vector<int32_t> cell_head_;
    std::vector<int32_t> particle_next_;
};

} // namespace modular_render::native
