#pragma once
#include <algorithm>
#include <cmath>
#include <cstddef>
#include <numbers>
#include <stdexcept>
#include <array>

namespace wavesync::dsp {
// Foundation only: configure/reset outside the render callback. One instance
// per output; process interleaved float samples without allocation or locks.
// Zero cutoff and disabled protection are an exact bypass.
class SpeakerFilter {
    struct State { double z1 = 0, z2 = 0; };
    std::array<State, 32> state_{};
    unsigned channels_ = 0;
    double b0_ = 1, b1_ = 0, b2_ = 0, a1_ = 0, a2_ = 0;
    bool highpass_ = false, protect_ = false;
public:
    void configure(unsigned rate, unsigned channels, double cutoff, bool protection) {
        if (rate < 8000 || rate > 384000 || channels == 0 || channels > 32 ||
            !std::isfinite(cutoff) || cutoff < 0 || cutoff > 500)
            throw std::invalid_argument("Invalid speaker filter settings");
        channels_ = channels;
        reset();
        protect_ = protection;
        highpass_ = cutoff > 0;
        if (!highpass_) { b0_ = 1; b1_ = b2_ = a1_ = a2_ = 0; return; }
        // RBJ second-order Butterworth high pass, Q=1/sqrt(2).
        const double w = 2 * std::numbers::pi * cutoff / rate;
        const double cosine = std::cos(w), alpha = std::sin(w) / std::sqrt(2.0);
        const double a0 = 1 + alpha;
        b0_ = (1 + cosine) / (2 * a0);
        b1_ = -(1 + cosine) / a0;
        b2_ = b0_;
        a1_ = -2 * cosine / a0;
        a2_ = (1 - alpha) / a0;
    }
    void reset() noexcept { for (auto& s : state_) s = {}; }
    void process(float* data, std::size_t frames) noexcept {
        if ((!highpass_ && !protect_) || !data || channels_ == 0) return;
        for (std::size_t i = 0; i < frames; ++i)
            for (std::size_t ch = 0; ch < channels_; ++ch) {
                auto& sample = data[i * channels_ + ch];
                auto& s = state_[ch];
                double x = std::isfinite(sample) ? sample : 0.0;
                if (highpass_) {
                    const double y = b0_ * x + s.z1;
                    s.z1 = b1_ * x - a1_ * y + s.z2;
                    s.z2 = b2_ * x - a2_ * y;
                    x = y;
                    if (!std::isfinite(x) || !std::isfinite(s.z1) || !std::isfinite(s.z2)) { s = {}; x = 0; }
                }
                // A safety clamp, not a compressor or predictive hardware limiter.
                if (protect_) x = std::clamp(x, -1.0, 1.0);
                sample = static_cast<float>(x);
            }
    }
};
}
