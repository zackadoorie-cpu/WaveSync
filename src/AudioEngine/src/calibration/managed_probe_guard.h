#pragma once
#include <cmath>
#include <algorithm>
#include "render_probe.h"

namespace wavesync::calibration {
inline float bounded_probe_input(float v) noexcept {
    return std::isfinite(v) ? std::clamp(v,-test_amplitude,test_amplitude) : 0.f;
}
}
