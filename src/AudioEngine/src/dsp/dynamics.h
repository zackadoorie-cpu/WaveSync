#pragma once
#include <algorithm>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <stdexcept>

namespace wavesync::dsp {
// Stereo/multichannel linked peak compressor. Attenuation only: never boosts
// quiet samples or changes system volume. No lookahead, no heap, no locks.
// Mode 0 exact bypass; 1 gentle, 2 night. Independent state per renderer.
class Dynamics {
    unsigned channels_=0;
    uint32_t mode_=0;
    double gain_=1, threshold_=1, ratio_=1, attack_=0, release_=0;
public:
    void configure(unsigned rate,unsigned channels,uint32_t mode) {
        if(rate<8000||rate>384000||channels==0||channels>32||mode>2)
            throw std::invalid_argument("Invalid dynamics settings");
        channels_=channels; mode_=mode; gain_=1;
        threshold_=std::pow(10.0,(mode==2?-24.0:-12.0)/20);
        ratio_=mode==2?4.0:2.0;
        attack_=std::exp(-1.0/(rate*0.005));
        release_=std::exp(-1.0/(rate*0.180));
    }
    void reset() noexcept {gain_=1;}
    void process(float* data,std::size_t frames) noexcept {
        if(!mode_||!data||!channels_)return;
        for(std::size_t i=0;i<frames;++i){
            double peak=0;
            for(unsigned ch=0;ch<channels_;++ch){
                auto& s=data[i*channels_+ch];
                if(!std::isfinite(s))s=0;
                peak=std::max(peak,std::abs(static_cast<double>(s)));
            }
            const double target=peak>threshold_?std::pow(threshold_/peak,1.0-1.0/ratio_):1.0;
            const double coeff=target<gain_?attack_:release_;
            gain_=std::clamp(target+coeff*(gain_-target),0.0,1.0);
            for(unsigned ch=0;ch<channels_;++ch)data[i*channels_+ch]=static_cast<float>(data[i*channels_+ch]*gain_);
        }
    }
};
}
