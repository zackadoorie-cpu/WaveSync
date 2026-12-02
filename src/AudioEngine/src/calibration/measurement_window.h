#pragma once
#include "acoustic_alignment.h"
#include <cstdint>

namespace wavesync::calibration {
// WASAPI capture packet QPC values are expressed in 100 ns units.
inline constexpr uint64_t ticks_per_second=10000000;
inline constexpr size_t window_samples=max_lag_samples+probe_samples;
inline std::optional<std::vector<float>> aligned_window(std::span<const float> input,unsigned rate,
                                                        uint64_t first_qpc,uint64_t marker_qpc){
    if(rate<8000||rate>384000||!first_qpc||marker_qpc<first_qpc||input.size()>size_t(rate)*5)
        return std::nullopt;
    const double start=double(marker_qpc-first_qpc)*rate/ticks_per_second;
    const double step=double(rate)/analysis_rate;
    if(start>input.size()||start+window_samples*step>input.size())return std::nullopt;
    std::vector<float> out(window_samples);
    // Area average over each analysis sample. Bounded lightweight downsampling;
    // not a calibrated measurement-grade anti-alias filter.
    for(size_t i=0;i<out.size();++i){
        const double a=start+i*step,b=start+(i+1)*step;
        double sum=0;
        for(size_t j=static_cast<size_t>(a);j<input.size()&&double(j)<b;++j){
            const double weight=std::min(b,double(j+1))-std::max(a,double(j));
            if(!std::isfinite(input[j])||std::abs(input[j])>=.999f)return std::nullopt;
            sum+=weight*input[j];
        }
        out[i]=static_cast<float>(sum/step);
    }
    return out;
}
inline bool packet_contiguous(uint64_t first_qpc,uint64_t qpc,uint64_t first_position,
                              uint64_t position,size_t collected,unsigned rate) noexcept {
    if(!first_qpc||qpc<first_qpc||position<first_position||position-first_position!=collected||!rate)return false;
    const double expected=double(collected)*ticks_per_second/rate;
    return std::abs(double(qpc-first_qpc)-expected)<=80000; // 8 ms guard, not accuracy guarantee
}
}
