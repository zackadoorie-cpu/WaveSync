#include "calibration/acoustic_alignment.h"
#include <array>
#include <iostream>
#include <limits>
#include <random>
#include <stdexcept>
using namespace wavesync::calibration;
void check(bool b,const char* msg){if(!b)throw std::runtime_error(msg);}
int main(){try{
    const auto signal=probe();
    auto recording=[&](unsigned delay,float gain,float noise){
        std::vector<float> r(max_lag_samples+probe_samples);
        std::mt19937 random(42);
        std::uniform_real_distribution<float> d(-noise,noise);
        for(auto& s:r)s=d(random)+.005f;
        for(unsigned i=0;i<signal.size();++i)r[delay+i]+=gain*signal[i];
        return r;
    };
    for(unsigned lag:{0u,216u,1234u,7999u,16000u}){
        auto r=recording(lag,-.20f,.01f);
        auto result=detect(r,0,max_lag_samples);
        check(result.has_value()&&result->lag_samples==lag,"known lag, polarity and noise");
    }
    std::vector<float> silence(max_lag_samples+probe_samples,0);
    check(!detect(silence,0,max_lag_samples),"silence rejected");
    auto noise=recording(1000,0,.02f);
    check(!detect(noise,0,max_lag_samples),"noise rejected");
    auto twin=recording(1000,.2f,0);
    for(unsigned i=0;i<signal.size();++i)twin[5000+i]+=.2f*signal[i];
    check(!detect(twin,0,max_lag_samples),"ambiguous repeated arrival rejected");
    auto reflection=recording(1000,.2f,.005f);
    for(unsigned i=0;i<signal.size();++i)reflection[5000+i]+=.025f*signal[i];
    auto primary=detect(reflection,0,max_lag_samples);
    check(primary&&primary->lag_samples==1000,"weak echo tolerated");
    auto clip=recording(1000,10,0);
    for(auto& s:clip)s=std::clamp(s,-1.f,1.f);
    check(!detect(clip,0,max_lag_samples),"clipped probe rejected");
    noise[0]=std::numeric_limits<float>::quiet_NaN();
    check(!detect(noise,0,max_lag_samples),"nonfinite input");
    check(!detect(silence,5,4)&&!detect(silence,0,max_lag_samples+1),"invalid bounds");
    std::array<Detection,3> trials{{{800,.95,.2},{816,.91,.3},{808,.93,.2}}};
    check(repeat_median(trials)==808,"repeat median");
    trials[2].lag_samples=1100;
    check(!repeat_median(trials),"unstable timing rejected");
    trials[2]={808,.61,.58};
    check(!repeat_median(trials),"low confidence repeat rejected");
    std::array<Arrival,3> managed{{{800,false},{2400,false},{1200,false}}};
    auto p=plan(managed);
    check(p&&p->delay_ms==std::vector<unsigned>{200,0,150},"relative alignment");
    managed[0].direct=true;
    check(!plan(managed),"direct output too early");
    managed[0].direct=false;managed[1].direct=true;
    check(plan(managed).has_value(),"slow direct reference");
    managed[2].samples=6500;
    check(!plan(managed),"direct cannot follow later speaker");
    managed[1].direct=false;managed[2].samples=4801;
    check(!plan(managed),"over 500 ms rejected");
    managed[2].samples=4800;
    check(plan(managed).has_value(),"500 ms boundary");
    std::cout<<"Acoustic alignment checks passed\n";
}catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}}
