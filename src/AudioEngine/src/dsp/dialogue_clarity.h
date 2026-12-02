#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <numbers>
namespace wavesync::dsp {
class DialogueClarity {
    struct State { double low=0, high=0; };
    std::array<State,32> states_{};
    unsigned channels_=0;
    double low_alpha_=0,high_alpha_=0,step_=0,mix_=0;
public:
    void configure(unsigned rate,unsigned channels) noexcept {
        channels_=(rate>=8000&&rate<=384000&&channels>=1&&channels<=32)?channels:0;
        if(channels_){
            low_alpha_=1-std::exp(-2*std::numbers::pi*180.0/rate);
            high_alpha_=1-std::exp(-2*std::numbers::pi*std::min(4500.0,rate*.42)/rate);
            step_=1.0/(rate*.020);
        }
        reset();
    }
    void reset() noexcept { states_={};mix_=0; }
    void process(float* data,std::size_t frames,bool enabled) noexcept {
        if(!data||!channels_||(!enabled&&mix_==0))return;
        for(std::size_t i=0;i<frames;++i){
            mix_=enabled?std::min(1.0,mix_+step_):std::max(0.0,mix_-step_);
            if(mix_==0&&!enabled){reset();return;}
            for(unsigned ch=0;ch<channels_;++ch){
                auto& sample=data[i*channels_+ch];
                auto& s=states_[ch];
                double v=std::isfinite(sample)?sample:0.0;
                s.low+=low_alpha_*(v-s.low);
                s.high+=high_alpha_*(v-s.high);
                if(!std::isfinite(s.low)||!std::isfinite(s.high)){s={};v=0;}
                // For normalized input the contour and crossfade stay <= 1.
                double wet=.6*v+.2*(s.high-s.low);
                sample=static_cast<float>(v+mix_*(wet-v));
            }
        }
    }
};
}
