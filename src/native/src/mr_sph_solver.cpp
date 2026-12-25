#include "mr_sph_solver.hpp"

#include <algorithm>
#include <cmath>
#include <limits>

namespace modular_render::native {

namespace {
constexpr float kPi = 3.14159265358979323846f;
constexpr float kMaxSpeed = 14.0f;
constexpr int32_t kMaxStepsPerEvaluate = 1800; // 30s at 60Hz safeguard
} // namespace

MrSphConfig SphLiquidSolver::sanitize_config(const MrSphConfig& cfg) {
    MrSphConfig out = cfg;
    out.particle_count = std::clamp(cfg.particle_count > 0 ? cfg.particle_count : 512, 16, 8192);
    out.emitter_mode = std::clamp(cfg.emitter_mode, 0, 2);
    out.seed = cfg.seed == 0u ? 1337u : cfg.seed;
    out.domain_width = std::isfinite(cfg.domain_width) ? std::clamp(cfg.domain_width, 0.4f, 40.0f) : 2.6f;
    out.domain_height = std::isfinite(cfg.domain_height) ? std::clamp(cfg.domain_height, 0.4f, 40.0f) : 2.0f;
    out.domain_depth = std::isfinite(cfg.domain_depth) ? std::clamp(cfg.domain_depth, 0.4f, 40.0f) : 2.6f;
    out.smoothing_radius = std::isfinite(cfg.smoothing_radius) ? std::clamp(cfg.smoothing_radius, 0.06f, 1.0f) : 0.22f;
    out.rest_density = std::isfinite(cfg.rest_density) ? std::clamp(cfg.rest_density, 100.0f, 5000.0f) : 1000.0f;
    out.stiffness = std::isfinite(cfg.stiffness) ? std::clamp(cfg.stiffness, 0.5f, 200.0f) : 18.0f;
    out.viscosity = std::isfinite(cfg.viscosity) ? std::clamp(cfg.viscosity, 0.0f, 20.0f) : 1.8f;
    out.gravity = std::isfinite(cfg.gravity) ? std::clamp(cfg.gravity, -30.0f, 30.0f) : -9.81f;
    out.damping = std::isfinite(cfg.damping) ? std::clamp(cfg.damping, 0.0f, 1.0f) : 0.35f;
    out.fixed_dt = std::isfinite(cfg.fixed_dt) ? std::clamp(cfg.fixed_dt, 1.0f / 240.0f, 1.0f / 20.0f) : (1.0f / 60.0f);
    return out;
}

uint32_t SphLiquidSolver::next_rand(uint32_t& state) {
    // Deterministic Xorshift32
    uint32_t x = state;
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    state = x;
    return x;
}

float SphLiquidSolver::rand_unit(uint32_t& state) {
    return static_cast<float>(next_rand(state) & 0x00FFFFFFu) / static_cast<float>(0x01000000u);
}

SphLiquidSolver::SphLiquidSolver(const MrSphConfig& raw_config)
    : config_(sanitize_config(raw_config)) {
    h_ = config_.smoothing_radius;
    h2_ = h_ * h_;
    const float h6 = h2_ * h2_ * h2_;
    const float h9 = h6 * h2_ * h_;

    poly6_coeff_ = 315.0f / (64.0f * kPi * h9);
    spiky_grad_coeff_ = -45.0f / (kPi * h6);
    visc_lap_coeff_ = 45.0f / (kPi * h6);

    // Choose particle mass so typical neighbor packing yields near rest_density
    const float spacing = h_ * 0.56f;
    particle_mass_ = config_.rest_density * spacing * spacing * spacing;

    half_w_ = config_.domain_width * 0.5f;
    half_d_ = config_.domain_depth * 0.5f;

    // Ensure the spatial hash grid stays bounded in memory (<= 2M cells) even for large domains
    // with small smoothing radii, while keeping cell_size >= h_ so 3x3x3 neighbor queries stay exact.
    constexpr uint64_t kMaxGridCells = 2000000ull;
    float cell_size = h_;
    while (true) {
        const double inv = 1.0 / static_cast<double>(cell_size);
        const uint64_t nx = static_cast<uint64_t>(std::max(1.0, std::ceil(config_.domain_width * inv) + 1.0));
        const uint64_t ny = static_cast<uint64_t>(std::max(1.0, std::ceil(config_.domain_height * inv) + 1.0));
        const uint64_t nz = static_cast<uint64_t>(std::max(1.0, std::ceil(config_.domain_depth * inv) + 1.0));
        if (nx * ny <= kMaxGridCells / std::max<uint64_t>(1, nz)) {
            grid_nx_ = static_cast<int32_t>(nx);
            grid_ny_ = static_cast<int32_t>(ny);
            grid_nz_ = static_cast<int32_t>(nz);
            break;
        }
        cell_size *= 1.25f;
    }
    inv_cell_size_ = 1.0f / cell_size;

    const auto n = static_cast<size_t>(config_.particle_count);
    pos_.resize(n);
    vel_.resize(n);
    force_.resize(n);
    density_.resize(n, config_.rest_density);
    pressure_.resize(n, 0.0f);
    particle_next_.resize(n, -1);
    cell_head_.resize(static_cast<size_t>(grid_nx_) * grid_ny_ * grid_nz_, -1);

    reset();
}

void SphLiquidSolver::reset() {
    current_time_ = 0.0f;
    step_count_ = 0;
    rng_state_ = config_.seed;

    const int32_t n = config_.particle_count;
    const float spacing = h_ * 0.56f;
    const float wall_pad = std::min(h_ * 0.35f, 0.12f);

    if (config_.emitter_mode == MR_SPH_EMITTER_BASIN_POOL) {
        const float usable_w = std::max(spacing, config_.domain_width - wall_pad * 2.0f);
        const float usable_d = std::max(spacing, config_.domain_depth - wall_pad * 2.0f);
        const int32_t max_nx = std::max(1, static_cast<int32_t>(std::floor(usable_w / spacing)));
        const int32_t max_nz = std::max(1, static_cast<int32_t>(std::floor(usable_d / spacing)));
        const int32_t layer_cap = std::max(1, max_nx * max_nz);
        const int32_t used_in_layer = std::min(n, layer_cap);
        const int32_t used_rows = std::max(1, (used_in_layer + max_nx - 1) / max_nx);

        const float start_x = -0.5f * (std::min(max_nx, used_in_layer) - 1) * spacing;
        const float start_z = -0.5f * (used_rows - 1) * spacing;

        for (int32_t i = 0; i < n; ++i) {
            const int32_t layer = i / layer_cap;
            const int32_t rem = i % layer_cap;
            const int32_t ix = rem % max_nx;
            const int32_t iz = rem / max_nx;
            const float jx = (rand_unit(rng_state_) - 0.5f) * spacing * 0.18f;
            const float jz = (rand_unit(rng_state_) - 0.5f) * spacing * 0.18f;

            pos_[i] = {
                std::clamp(start_x + ix * spacing + jx, -half_w_ + wall_pad, half_w_ - wall_pad),
                std::clamp(wall_pad + layer * spacing * 0.92f, wall_pad, config_.domain_height - wall_pad),
                std::clamp(start_z + iz * spacing + jz, -half_d_ + wall_pad, half_d_ - wall_pad)
            };
            vel_[i] = {0.0f, 0.0f, 0.0f};
        }
    } else if (config_.emitter_mode == MR_SPH_EMITTER_FOUNTAIN) {
        // Start with a shallow settled base and continuously recycle jet particles at nozzle
        const int32_t side = std::max(1, static_cast<int32_t>(std::ceil(std::sqrt(static_cast<float>(n)))));
        for (int32_t i = 0; i < n; ++i) {
            const float u = (static_cast<float>(i % side) + 0.5f) / static_cast<float>(side) - 0.5f;
            const float v = (static_cast<float>(i / side) + 0.5f) / static_cast<float>(side) - 0.5f;
            const float jx = (rand_unit(rng_state_) - 0.5f) * 0.03f;
            const float jz = (rand_unit(rng_state_) - 0.5f) * 0.03f;
            pos_[i] = {
                std::clamp(u * (config_.domain_width * 0.72f) + jx, -half_w_ + wall_pad, half_w_ - wall_pad),
                wall_pad + (rand_unit(rng_state_) * 0.10f),
                std::clamp(v * (config_.domain_depth * 0.72f) + jz, -half_d_ + wall_pad, half_d_ - wall_pad)
            };
            vel_[i] = {0.0f, 0.0f, 0.0f};
        }
    } else {
        // Dam-Break Block: raised column on -X side that collapses and splashes across the tank
        const float block_w = std::max(spacing, config_.domain_width * 0.42f);
        const float block_d = std::max(spacing, config_.domain_depth * 0.78f);
        const int32_t nx = std::max(1, static_cast<int32_t>(std::floor(block_w / spacing)));
        const int32_t nz = std::max(1, static_cast<int32_t>(std::floor(block_d / spacing)));

        for (int32_t i = 0; i < n; ++i) {
            const int32_t layer = i / (nx * nz);
            const int32_t rem = i % (nx * nz);
            const int32_t ix = rem % nx;
            const int32_t iz = rem / nx;
            const float jx = (rand_unit(rng_state_) - 0.5f) * spacing * 0.16f;
            const float jy = (rand_unit(rng_state_) - 0.5f) * spacing * 0.12f;
            const float jz = (rand_unit(rng_state_) - 0.5f) * spacing * 0.16f;

            const float start_x = -half_w_ + wall_pad + 0.02f;
            const float start_z = -0.5f * (nz - 1) * spacing;
            pos_[i] = {
                std::clamp(start_x + ix * spacing + jx, -half_w_ + wall_pad, half_w_ - wall_pad),
                std::clamp(wall_pad + 0.04f + layer * spacing * 0.94f + jy, wall_pad, config_.domain_height - wall_pad),
                std::clamp(start_z + iz * spacing + jz, -half_d_ + wall_pad, half_d_ - wall_pad)
            };
            vel_[i] = {0.0f, 0.0f, 0.0f};
        }
    }

    std::fill(density_.begin(), density_.end(), config_.rest_density);
    std::fill(pressure_.begin(), pressure_.end(), 0.0f);
}

int32_t SphLiquidSolver::cell_index(int32_t cx, int32_t cy, int32_t cz) const {
    return (cy * grid_nz_ + cz) * grid_nx_ + cx;
}

void SphLiquidSolver::pos_to_cell(const Vec3& p, int32_t& cx, int32_t& cy, int32_t& cz) const {
    cx = std::clamp(static_cast<int32_t>(std::floor((p.x + half_w_) * inv_cell_size_)), 0, grid_nx_ - 1);
    cy = std::clamp(static_cast<int32_t>(std::floor(p.y * inv_cell_size_)), 0, grid_ny_ - 1);
    cz = std::clamp(static_cast<int32_t>(std::floor((p.z + half_d_) * inv_cell_size_)), 0, grid_nz_ - 1);
}

void SphLiquidSolver::build_spatial_grid() {
    std::fill(cell_head_.begin(), cell_head_.end(), -1);
    const int32_t n = config_.particle_count;
    // Insert in reverse order so linked lists traverse in ascending particle index order (100% deterministic)
    for (int32_t i = n - 1; i >= 0; --i) {
        int32_t cx, cy, cz;
        pos_to_cell(pos_[i], cx, cy, cz);
        const int32_t cidx = cell_index(cx, cy, cz);
        particle_next_[i] = cell_head_[cidx];
        cell_head_[cidx] = i;
    }
}

void SphLiquidSolver::compute_density_and_pressure() {
    const int32_t n = config_.particle_count;
    const float self_density = particle_mass_ * poly6_coeff_ * (h2_ * h2_ * h2_);

    for (int32_t i = 0; i < n; ++i) {
        const Vec3 pi = pos_[i];
        int32_t cx, cy, cz;
        pos_to_cell(pi, cx, cy, cz);

        float rho = self_density;

        const int32_t min_x = std::max(0, cx - 1);
        const int32_t max_x = std::min(grid_nx_ - 1, cx + 1);
        const int32_t min_y = std::max(0, cy - 1);
        const int32_t max_y = std::min(grid_ny_ - 1, cy + 1);
        const int32_t min_z = std::max(0, cz - 1);
        const int32_t max_z = std::min(grid_nz_ - 1, cz + 1);

        for (int32_t ny = min_y; ny <= max_y; ++ny) {
            for (int32_t nz = min_z; nz <= max_z; ++nz) {
                for (int32_t nx = min_x; nx <= max_x; ++nx) {
                    int32_t j = cell_head_[cell_index(nx, ny, nz)];
                    while (j != -1) {
                        if (j != i) {
                            const float dx = pi.x - pos_[j].x;
                            const float dy = pi.y - pos_[j].y;
                            const float dz = pi.z - pos_[j].z;
                            const float r2 = dx * dx + dy * dy + dz * dz;
                            if (r2 < h2_) {
                                const float diff = h2_ - r2;
                                rho += particle_mass_ * poly6_coeff_ * (diff * diff * diff);
                            }
                        }
                        j = particle_next_[j];
                    }
                }
            }
        }

        density_[i] = std::max(rho, config_.rest_density * 0.25f);
        pressure_[i] = std::max(0.0f, config_.stiffness * (density_[i] - config_.rest_density));
    }
}

void SphLiquidSolver::compute_forces_and_integrate(const MrSphCollider* colliders, int32_t collider_count) {
    const int32_t n = config_.particle_count;
    const float dt = config_.fixed_dt;
    const float wall_pad = std::min(h_ * 0.25f, 0.08f);
    const float bounce = 1.0f - config_.damping;
    const float drag = std::clamp(1.0f - 0.12f * dt, 0.85f, 1.0f);

    for (int32_t i = 0; i < n; ++i) {
        const Vec3 pi = pos_[i];
        const Vec3 vi = vel_[i];
        const float pres_i = pressure_[i];
        const float rho_i = density_[i];

        int32_t cx, cy, cz;
        pos_to_cell(pi, cx, cy, cz);

        float fx = 0.0f;
        float fy = config_.gravity * rho_i;
        float fz = 0.0f;

        const int32_t min_x = std::max(0, cx - 1);
        const int32_t max_x = std::min(grid_nx_ - 1, cx + 1);
        const int32_t min_y = std::max(0, cy - 1);
        const int32_t max_y = std::min(grid_ny_ - 1, cy + 1);
        const int32_t min_z = std::max(0, cz - 1);
        const int32_t max_z = std::min(grid_nz_ - 1, cz + 1);

        for (int32_t ny = min_y; ny <= max_y; ++ny) {
            for (int32_t nz = min_z; nz <= max_z; ++nz) {
                for (int32_t nx = min_x; nx <= max_x; ++nx) {
                    int32_t j = cell_head_[cell_index(nx, ny, nz)];
                    while (j != -1) {
                        if (j != i) {
                            const float dx = pi.x - pos_[j].x;
                            const float dy = pi.y - pos_[j].y;
                            const float dz = pi.z - pos_[j].z;
                            const float r2 = dx * dx + dy * dy + dz * dz;
                            if (r2 < h2_ && r2 > 1e-10f) {
                                const float r = std::sqrt(r2);
                                const float inv_r = 1.0f / r;
                                const float hr = h_ - r;
                                const float rho_j = density_[j];

                                // Symmetric pressure force
                                const float p_mag = -particle_mass_ * (pres_i + pressure_[j]) / (2.0f * rho_j)
                                    * spiky_grad_coeff_ * (hr * hr);
                                fx += p_mag * dx * inv_r;
                                fy += p_mag * dy * inv_r;
                                fz += p_mag * dz * inv_r;

                                // Viscosity force
                                const float v_mag = config_.viscosity * particle_mass_ / rho_j * visc_lap_coeff_ * hr;
                                fx += v_mag * (vel_[j].x - vi.x);
                                fy += v_mag * (vel_[j].y - vi.y);
                                fz += v_mag * (vel_[j].z - vi.z);
                            }
                        }
                        j = particle_next_[j];
                    }
                }
            }
        }

        force_[i] = {fx, fy, fz};
    }

    // Symplectic Euler integration + boundary & actor sphere collisions
    const int32_t active_colliders = (colliders != nullptr && collider_count > 0)
        ? std::min(collider_count, 32)
        : 0;

    for (int32_t i = 0; i < n; ++i) {
        const float inv_rho = 1.0f / std::max(density_[i], 1.0f);
        Vec3 v = {
            (vel_[i].x + force_[i].x * inv_rho * dt) * drag,
            (vel_[i].y + force_[i].y * inv_rho * dt) * drag,
            (vel_[i].z + force_[i].z * inv_rho * dt) * drag
        };

        const float speed2 = v.x * v.x + v.y * v.y + v.z * v.z;
        if (speed2 > kMaxSpeed * kMaxSpeed) {
            const float scale = kMaxSpeed / std::sqrt(speed2);
            v.x *= scale;
            v.y *= scale;
            v.z *= scale;
        }

        Vec3 p = {
            pos_[i].x + v.x * dt,
            pos_[i].y + v.y * dt,
            pos_[i].z + v.z * dt
        };

        // Dynamic actor / prop sphere colliders
        for (int32_t c = 0; c < active_colliders; ++c) {
            const MrSphCollider& col = colliders[c];
            if (col.radius <= 0.01f) {
                continue;
            }
            const float dx = p.x - col.x;
            const float dy = p.y - col.y;
            const float dz = p.z - col.z;
            const float dist2 = dx * dx + dy * dy + dz * dz;
            const float min_r = col.radius + wall_pad * 0.5f;
            if (dist2 < min_r * min_r) {
                const float dist = std::sqrt(std::max(dist2, 1e-8f));
                const float nx = dx / dist;
                const float ny = dy / dist;
                const float nz = dz / dist;

                p.x = col.x + nx * min_r;
                p.y = col.y + ny * min_r;
                p.z = col.z + nz * min_r;

                const float rvx = v.x - col.vx;
                const float rvy = v.y - col.vy;
                const float rvz = v.z - col.vz;
                const float vn = rvx * nx + rvy * ny + rvz * nz;
                if (vn < 0.0f) {
                    const float impulse = -(1.0f + bounce * 0.5f) * vn;
                    v.x += nx * impulse + col.vx * 0.35f;
                    v.y += ny * impulse + col.vy * 0.35f;
                    v.z += nz * impulse + col.vz * 0.35f;
                }
            }
        }

        // Domain bounding box constraints
        const float min_x = -half_w_ + wall_pad;
        const float max_x = half_w_ - wall_pad;
        const float min_y = wall_pad;
        const float max_y = config_.domain_height - wall_pad;
        const float min_z = -half_d_ + wall_pad;
        const float max_z = half_d_ - wall_pad;

        if (p.x < min_x) { p.x = min_x; if (v.x < 0.0f) v.x = -v.x * bounce; }
        else if (p.x > max_x) { p.x = max_x; if (v.x > 0.0f) v.x = -v.x * bounce; }

        if (p.y < min_y) {
            p.y = min_y;
            if (v.y < 0.0f) v.y = -v.y * bounce;
            v.x *= 0.94f;
            v.z *= 0.94f;
        } else if (p.y > max_y) {
            p.y = max_y;
            if (v.y > 0.0f) v.y = -v.y * bounce;
        }

        if (p.z < min_z) { p.z = min_z; if (v.z < 0.0f) v.z = -v.z * bounce; }
        else if (p.z > max_z) { p.z = max_z; if (v.z > 0.0f) v.z = -v.z * bounce; }

        pos_[i] = p;
        vel_[i] = v;
    }
}

void SphLiquidSolver::emit_fountain_particles() {
    if (config_.emitter_mode != MR_SPH_EMITTER_FOUNTAIN) {
        return;
    }

    const int32_t n = config_.particle_count;
    const int32_t batch = std::clamp(n / 90, 2, 16);
    const float nozzle_y = std::min(config_.domain_height * 0.22f, 0.35f);
    const float jet_speed = std::sqrt(2.0f * std::abs(config_.gravity) * std::max(0.5f, config_.domain_height * 0.65f));

    for (int32_t k = 0; k < batch; ++k) {
        const uint64_t linear_idx = static_cast<uint64_t>(std::max(0, step_count_)) * static_cast<uint64_t>(batch) + static_cast<uint64_t>(k);
        const int32_t idx = static_cast<int32_t>(linear_idx % static_cast<uint64_t>(n));
        const float angle = rand_unit(rng_state_) * 2.0f * kPi;
        const float spread = 0.04f + rand_unit(rng_state_) * 0.08f;
        const float radial_v = 0.55f + rand_unit(rng_state_) * 0.55f;

        pos_[idx] = {
            std::cos(angle) * spread,
            nozzle_y,
            std::sin(angle) * spread
        };
        vel_[idx] = {
            std::cos(angle) * radial_v,
            jet_speed * (0.90f + rand_unit(rng_state_) * 0.18f),
            std::sin(angle) * radial_v
        };
    }
}

void SphLiquidSolver::step(const MrSphCollider* colliders, int32_t collider_count) {
    emit_fountain_particles();
    build_spatial_grid();
    compute_density_and_pressure();
    compute_forces_and_integrate(colliders, collider_count);
    ++step_count_;
    current_time_ = static_cast<float>(step_count_) * config_.fixed_dt;
}

void SphLiquidSolver::evaluate_at_time(
    float target_time_seconds,
    const MrSphCollider* colliders,
    int32_t collider_count) {
    const double max_time = static_cast<double>(kMaxStepsPerEvaluate) * static_cast<double>(config_.fixed_dt);
    const double safe_time = (std::isfinite(target_time_seconds) && target_time_seconds > 0.0f)
        ? std::min(static_cast<double>(target_time_seconds), max_time)
        : 0.0;
    const int32_t target_step = std::clamp(
        static_cast<int32_t>(std::lround(safe_time / static_cast<double>(config_.fixed_dt))),
        0,
        kMaxStepsPerEvaluate);

    if (target_step < step_count_) {
        reset();
    }

    while (step_count_ < target_step) {
        step(colliders, collider_count);
    }
}

int32_t SphLiquidSolver::copy_particles(float* out_xyz_speed, int32_t max_particles) const {
    if (out_xyz_speed == nullptr || max_particles <= 0) {
        return 0;
    }

    const int32_t count = std::min(config_.particle_count, max_particles);
    for (int32_t i = 0; i < count; ++i) {
        const Vec3& p = pos_[i];
        const Vec3& v = vel_[i];
        const float speed = std::sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        const size_t base = static_cast<size_t>(i) * 4u;
        out_xyz_speed[base + 0] = p.x;
        out_xyz_speed[base + 1] = p.y;
        out_xyz_speed[base + 2] = p.z;
        out_xyz_speed[base + 3] = speed;
    }
    return count;
}

} // namespace modular_render::native
