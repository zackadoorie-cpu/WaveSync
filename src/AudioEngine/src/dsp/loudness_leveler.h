#pragma once
#include <algorithm>
#include <cmath>
#include <cstddef>
#include <stdexcept>

namespace wavesync::dsp {
// Slow, linked RMS leveling (not LUFS). Attenuation only, no makeup gain,
// no noise amplification, no allocations, and exact bypass when disabled.
// Gain is evaluated at fixed sample intervals, not WASAPI block boundaries.
class LoudnessLeveler {
    unsigned channels_=0, interval_=1, elapsed_=0;
    bool enabled_=false;
    double energy_=0, gain_=1, target_=1, meter_coeff_=0, attack_=0, release_=0;
    static constexpr double target_power_=0.0158489319246111; // -18 dBFS RMS
    static constexpr double min_gain_=0.251188643150958; // -12 dB
public:
    void configure(unsigned rate,unsigned channels,bool enabled) {
        if(rate<8000||rate>384000||channels==0||channels>32)
            throw std::invalid_argument("Invalid loudness settings");
        channels_=channels; enabled_=enabled; interval_=std::max(1u,rate/100);
        meter_coeff_=std::exp(-1.0/(rate*0.40));
        attack_=std::exp(-1.0/(rate*0.20));
        release_=std::exp(-1.0/(rate*2.0));
        reset();
    }
    void reset() noexcept {energy_=0;gain_=target_=1;elapsed_=0;}
    void process(float* data,std::size_t frames) noexcept {
        if(!enabled_||!data||!channels_)return;
        for(std::size_t i=0;i<frames;++i){
            double power=0;
            for(unsigned ch=0;ch<channels_;++ch){
                auto& s=data[i*channels_+ch];
                if(!std::isfinite(s))s=0;
                const double v=std::clamp(static_cast<double>(s),-16.0,16.0);
                power+=v*v;
            }
            energy_+=(1-meter_coeff_)*(power/channels_-energy_);
            if(++elapsed_>=interval_){
                elapsed_=0;
                target_=energy_>target_power_?std::max(min_gain_,std::sqrt(target_power_/energy_)):1.0;
            }
            const double coeff=target_<gain_?attack_:release_;
            gain_=std::clamp(target_+coeff*(gain_-target_),min_gain_,1.0);
            for(unsigned ch=0;ch<channels_;++ch)data[i*channels_+ch]=static_cast<float>(data[i*channels_+ch]*gain_);
        }
    }
};
}
