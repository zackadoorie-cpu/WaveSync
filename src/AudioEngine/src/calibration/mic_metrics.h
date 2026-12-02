#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>

namespace wavesync::calibration {
struct MicMetrics {
    uint64_t frames=0, samples=0, clipped=0;
    double energy=0, peak=0;
    unsigned invalid=0;
    void add(float sample) noexcept {
        ++samples;
        if(!std::isfinite(sample)){++invalid;return;}
        const double v=std::abs(static_cast<double>(sample));
        peak=std::max(peak,v);
        energy+=v*v;
        if(v>=.999)++clipped;
    }
    void silence(unsigned n,unsigned channels) noexcept {samples+=uint64_t(n)*channels;frames+=n;}
    double rms() const noexcept {return samples?std::sqrt(energy/samples):0;}
};
}
