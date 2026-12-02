#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <numbers>
namespace wavesync::calibration {
// 100 ms tapered chirp preceded by 250 ms of silence. Conservative digital
// amplitude ceiling, not a guarantee of acoustic sound pressure.
inline constexpr float test_amplitude=.02f;
inline float render_probe_sample(uint64_t frame,unsigned rate) noexcept {
    if(rate<8000||rate>384000)return 0;
    const uint64_t lead=rate/4, length=rate/10;
    if(frame<lead||frame-lead>=length)return 0;
    const auto i=frame-lead;
    const double t=static_cast<double>(i)/rate;
    const double window=.5-.5*std::cos(2*std::numbers::pi*i/(length-1));
    return static_cast<float>(test_amplitude*window*std::sin(2*std::numbers::pi*(600*t+10000*t*t)));
}
}
