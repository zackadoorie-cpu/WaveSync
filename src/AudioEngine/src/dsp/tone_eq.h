#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstddef>
#include <numbers>
#include <stdexcept>

namespace wavesync::dsp {
struct ToneSettings {
    int bass = 0, mid = 0, treble = 0;
    bool enabled = false;
    constexpr bool valid() const noexcept {
        return bass >= -6 && bass <= 6 && mid >= -6 && mid <= 6 && treble >= -6 && treble <= 6;
    }
    constexpr uint32_t pack() const noexcept {
        return static_cast<uint32_t>(bass+6) | (static_cast<uint32_t>(mid+6)<<4) |
            (static_cast<uint32_t>(treble+6)<<8) | (enabled ? 0x1000u : 0u);
    }
    static constexpr ToneSettings unpack(uint32_t word) noexcept {
        return {static_cast<int>(word&15)-6,static_cast<int>((word>>4)&15)-6,
            static_cast<int>((word>>8)&15)-6,(word&0x1000u)!=0};
    }
};

// Three broad peaking bands; fixed storage and render-thread ownership.
// Positive boosts reserve conservative digital headroom. No lookahead or allocation.
class ToneEq {
    struct State { double z1=0,z2=0; };
    struct Band {
        double b0=1,b1=0,b2=0,a1=0,a2=0;
        bool active=false;
        std::array<State,32> state{};
        void configure(unsigned rate,double hz,int db) noexcept {
            state={}; active=db!=0;
            if(!active) return;
            const double A=std::pow(10.0,db/40.0);
            const double w=2*std::numbers::pi*hz/rate;
            const double alpha=std::sin(w)/(2*0.8);
            const double a0=1+alpha/A;
            b0=(1+alpha*A)/a0; b1=-2*std::cos(w)/a0; b2=(1-alpha*A)/a0;
            a1=b1; a2=(1-alpha/A)/a0;
        }
        double tick(double x,unsigned ch) noexcept {
            if(!active) return x;
            auto& s=state[ch];
            const double y=b0*x+s.z1;
            s.z1=b1*x-a1*y+s.z2; s.z2=b2*x-a2*y;
            if(!std::isfinite(y)||!std::isfinite(s.z1)||!std::isfinite(s.z2)) {s={};return 0;}
            return y;
        }
    };
    std::array<Band,3> bands_{};
    unsigned channels_=0;
    bool active_=false;
    double headroom_=1;
public:
    void configure(unsigned rate,unsigned channels,ToneSettings settings) {
        if(rate<8000||rate>384000||channels==0||channels>32||!settings.valid())
            throw std::invalid_argument("Invalid tone EQ settings");
        channels_=channels;
        active_=settings.enabled && (settings.bass||settings.mid||settings.treble);
        bands_[0].configure(rate,120,settings.bass);
        bands_[1].configure(rate,1000,settings.mid);
        bands_[2].configure(rate,std::min(6000.0,rate*0.4),settings.treble);
        const int boost=std::max(0,settings.bass)+std::max(0,settings.mid)+std::max(0,settings.treble);
        headroom_=std::pow(10.0,-boost/20.0);
    }
    void reset() noexcept { for(auto& b:bands_) b.state={}; }
    void process(float* data,std::size_t frames) noexcept {
        if(!active_||!data) return;
        for(std::size_t i=0;i<frames;++i) for(unsigned ch=0;ch<channels_;++ch) {
            auto& s=data[i*channels_+ch];
            double v=(std::isfinite(s)?s:0)*headroom_;
            for(auto& b:bands_) v=b.tick(v,ch);
            s=static_cast<float>(v);
        }
    }
};
}
