#pragma once
#include <algorithm>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <numbers>
#include <optional>
#include <span>
#include <vector>

namespace wavesync::calibration {
// Offline estimator only. Input must be mono, resampled to the same rate,
// and aligned to a common playback marker by a future WASAPI measurement layer.
// Never run this search on an audio capture/render callback.
inline constexpr unsigned analysis_rate = 8000;
inline constexpr unsigned probe_samples = 800;
inline constexpr unsigned max_lag_samples = 2 * analysis_rate;
inline constexpr double min_score = .60;
inline constexpr double min_margin = .10;
inline constexpr unsigned repeat_spread_samples = 96; // 12 ms
inline constexpr unsigned direct_tolerance_samples = 16; // 2 ms

inline std::vector<float> probe() {
    std::vector<float> result(probe_samples);
    // 100 ms tapered chirp, 600–2600 Hz. Playback amplitude is a separate
    // safety control; normalized reference here is not a playback volume.
    for(unsigned i=0;i<probe_samples;++i) {
        double t=static_cast<double>(i)/analysis_rate;
        double window=.5-.5*std::cos(2*std::numbers::pi*i/(probe_samples-1));
        result[i]=static_cast<float>(window*std::sin(2*std::numbers::pi*(600*t+10000*t*t)));
    }
    return result;
}

struct Detection {
    unsigned lag_samples = 0;
    double score = 0, competing_score = 0;
};

inline std::optional<Detection> detect(std::span<const float> recording,
                                      unsigned first_lag, unsigned last_lag) {
    if(first_lag>last_lag || last_lag>max_lag_samples ||
       recording.size()<static_cast<size_t>(last_lag)+probe_samples ||
       recording.size()>max_lag_samples+probe_samples)
        return std::nullopt;
    unsigned clipped_total=0;
    for(float s:recording) {
        if(!std::isfinite(s)) return std::nullopt;
        if(std::abs(s)>=.999f)++clipped_total;
    }
    if(clipped_total>probe_samples/100)return std::nullopt;
    const auto ref=probe();
    double mean=0;
    for(float s:ref)mean+=s;
    mean/=ref.size();
    std::vector<double> centered(ref.size());
    double ref_power=0;
    for(size_t j=0;j<ref.size();++j){centered[j]=ref[j]-mean;ref_power+=centered[j]*centered[j];}
    std::vector<double> scores(last_lag-first_lag+1);
    std::vector<double> strengths(scores.size());
    Detection best{};
    double best_strength=0;
    for(unsigned lag=first_lag;lag<=last_lag;++lag){
        double sum=0,power=0,dot=0;
        unsigned clipped=0;
        for(size_t j=0;j<ref.size();++j){
            double s=recording[lag+j];
            sum+=s;power+=s*s;dot+=s*centered[j];
            if(std::abs(s)>=.999)++clipped;
        }
        const double centered_power=power-sum*sum/ref.size();
        if(centered_power<ref.size()*1e-8 || clipped>ref.size()/100)continue;
        const double score=std::min(1.0,std::abs(dot)/std::sqrt(centered_power*ref_power));
        const double strength=std::abs(dot)/ref_power;
        scores[lag-first_lag]=score;
        strengths[lag-first_lag]=strength;
        if(score>=min_score&&strength>best_strength){best.lag_samples=lag;best.score=score;best_strength=strength;}
    }
    // Nearby autocorrelation sidelobes are not separate arrivals. Competing
    // distinct echoes/probes outside 5 ms must be clearly weaker.
    if(best_strength<=0)return std::nullopt;
    for(unsigned lag=first_lag;lag<=last_lag;++lag){
        const unsigned distance=lag>best.lag_samples?lag-best.lag_samples:best.lag_samples-lag;
        if(distance>analysis_rate/200){
            const auto i=lag-first_lag;
            const double weighted=scores[i]*std::min(1.0,strengths[i]/best_strength);
            best.competing_score=std::max(best.competing_score,weighted);
        }
    }
    if(best.score<min_score || best.score-best.competing_score<min_margin)return std::nullopt;
    return best;
}

inline std::optional<unsigned> repeat_median(std::span<const Detection> trials) {
    if(trials.size()<3||trials.size()>7)return std::nullopt;
    std::vector<unsigned> lags;
    for(const auto& t:trials){
        if(t.lag_samples>max_lag_samples||!std::isfinite(t.score)||!std::isfinite(t.competing_score)||
           t.score<min_score||t.score>1||t.competing_score<0||t.score-t.competing_score<min_margin)
            return std::nullopt;
        lags.push_back(t.lag_samples);
    }
    std::sort(lags.begin(),lags.end());
    if(lags.back()-lags.front()>repeat_spread_samples)return std::nullopt;
    return lags[lags.size()/2];
}

struct Arrival {
    unsigned samples = 0;
    bool direct = false; // immutable Windows direct playback endpoint
};
struct DelayPlan {
    std::vector<unsigned> delay_ms; // absolute additional delays, not increments
    unsigned reference_samples = 0;
};
inline std::optional<DelayPlan> plan(std::span<const Arrival> arrivals) {
    if(arrivals.size()<2||arrivals.size()>16)return std::nullopt;
    unsigned latest=0,direct_count=0;
    for(const auto& a:arrivals){
        if(a.samples>max_lag_samples)return std::nullopt;
        latest=std::max(latest,a.samples);
        if(a.direct&&++direct_count>1)return std::nullopt;
    }
    DelayPlan result;
    result.reference_samples=latest;
    for(const auto& a:arrivals){
        unsigned delta=latest-a.samples;
        if(a.direct&&delta>direct_tolerance_samples)return std::nullopt;
        if(delta>analysis_rate/2)return std::nullopt; // engine limit: 500 ms
        result.delay_ms.push_back(a.direct?0:(delta*1000+analysis_rate/2)/analysis_rate);
    }
    return result;
}
}
