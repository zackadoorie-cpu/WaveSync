#include "dsp/speaker_filter.h"
#include <cmath>
#include <iostream>
#include <limits>
#include <numbers>
#include <stdexcept>
#include <vector>

using wavesync::dsp::SpeakerFilter;
void check(bool ok, const char* label) { if (!ok) throw std::runtime_error(label); }
double tone(unsigned rate, double hz, double cutoff) {
    SpeakerFilter f; f.configure(rate, 1, cutoff, false);
    std::vector<float> a(rate);
    for (unsigned i=0;i<rate;++i) a[i]=static_cast<float>(0.5*std::sin(2*std::numbers::pi*hz*i/rate));
    f.process(a.data(), a.size());
    double sum=0; for(unsigned i=rate/2;i<rate;++i) sum+=a[i]*a[i];
    return std::sqrt(sum/(rate/2));
}
int main() {
    try {
        SpeakerFilter f; f.configure(48000,2,0,false);
        std::vector<float> a={-0.5f,0.3f,1.5f,-2.f,0.f,0.1f}, orig=a;
        f.process(a.data(),3); check(a==orig,"exact bypass");
        f.configure(48000,2,0,true); f.process(a.data(),3);
        check(a[2]==1.f && a[3]==-1.f && a[0]==orig[0],"protection clamp");
        float invalid=std::numeric_limits<float>::quiet_NaN();
        f.configure(48000,1,0,true); f.process(&invalid,1); check(invalid==0,"nonfinite input");
        for(unsigned rate : {44100u,48000u,96000u}) {
            check(tone(rate,30,150)<0.025,"low frequency attenuation");
            check(tone(rate,1000,150)>0.34,"voice-band preservation");
        }
        f.configure(48000,2,150,false);
        std::vector<float> stereo(4096,0); stereo[0]=1;
        f.process(stereo.data(),2048);
        for(size_t i=1;i<stereo.size();i+=2) check(stereo[i]==0,"channel isolation");
        f.reset(); std::vector<float> zero(512,0); f.process(zero.data(),256);
        for(float s:zero) check(s==0,"reset clears history");
        f.configure(48000,1,150,false);
        std::vector<float> input(1024); for(size_t i=0;i<input.size();++i) input[i]=static_cast<float>(std::sin(i*.12));
        auto chunks=input; f.process(input.data(),input.size()); f.reset();
        f.process(chunks.data(),17); f.process(chunks.data()+17,chunks.size()-17); check(input==chunks,"block continuity");
        try { f.configure(48000,0,150,false); throw std::runtime_error("invalid channels accepted"); } catch(const std::invalid_argument&) {}
        std::cout<<"Speaker DSP checks passed\n";
    } catch(const std::exception& e) { std::cerr<<e.what()<<"\n"; return 1; }
}
